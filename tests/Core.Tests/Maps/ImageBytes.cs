using System.Buffers.Binary;
using System.IO.Compression;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Image files written by hand, as other tools write them, for the tests that feed images to the real texconv. They
/// are never made by texconv itself: texconv writes only RGBA, so images it made hid the 5a bug with images that have
/// no alpha (probe 2a). Each sample is given at the file's bit depth (0 to 255, or 0 to 65535).
/// </summary>
static class ImageBytes
{
    /// <summary>A sample function: the value of channel <c>c</c> at pixel (x, y).</summary>
    public delegate int Sample(int x, int y, int c);

    /// <summary>
    /// A PNG with 1 (grey), 2 (grey and alpha), 3 (RGB) or 4 (RGBA) channels at 8 or 16 bits, unfiltered rows in one
    /// zlib stream; <paramref name="srgb"/> adds an sRGB chunk, as image editors often write it.
    /// </summary>
    public static byte[] Png(int width, int height, int channels, int bits, Sample sample, bool srgb = false)
    {
        byte colour = channels switch { 1 => 0, 2 => 4, 3 => 2, 4 => 6, _ => throw new ArgumentOutOfRangeException(nameof(channels)) };
        int bytesPerSample = bits / 8;
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
                for (int c = 0; c < channels; c++)
                    WriteSample(raw, sample(x, y, c), bytesPerSample);
        }
        var chunks = new List<(string, byte[])> { ("IHDR", Ihdr(width, height, (byte)bits, colour)) };
        if (srgb)
            chunks.Add(("sRGB", new byte[] { 0 }));
        chunks.Add(("IDAT", Zlib(raw.ToArray())));
        return PngFile(chunks);
    }

    /// <summary>
    /// An 8-bit palette PNG: red and green each rounded to one of 16 steps (256 colours), blue 255. The steps are what
    /// keep it within one palette, as a tool's quantizing would.
    /// </summary>
    public static byte[] PalettePng(int width, int height, Func<int, int, (int R, int G)> colour)
    {
        static int Step(int v) => Math.Clamp((v + 8) / 17, 0, 15);
        var palette = new byte[256 * 3];
        for (int i = 0; i < 256; i++)
            (palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2]) = ((byte)(i / 16 * 17), (byte)(i % 16 * 17), 255);
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                var (r, g) = colour(x, y);
                raw.WriteByte((byte)(Step(r) * 16 + Step(g)));
            }
        }
        return PngFile(new List<(string, byte[])>
        {
            ("IHDR", Ihdr(width, height, 8, 3)),
            ("PLTE", palette),
            ("IDAT", Zlib(raw.ToArray())),
        });
    }

    /// <summary>
    /// A TGA with 3 (BGR) or 4 (BGRA) channels at 8 bits, top row first; <paramref name="rle"/> writes it run-length
    /// encoded (image type 10), runs of equal pixels as run packets and the rest as raw packets.
    /// </summary>
    public static byte[] Tga(int width, int height, int channels, Sample sample, bool rle = false)
    {
        var header = new byte[18];
        header[2] = (byte)(rle ? 10 : 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), (ushort)height);
        header[16] = (byte)(channels * 8);
        header[17] = (byte)(0x20 | (channels == 4 ? 8 : 0));
        var output = new MemoryStream();
        output.Write(header);
        byte[] Pixel(int x, int y)
        {
            var p = new byte[channels];
            p[0] = (byte)sample(x, y, 2);
            p[1] = (byte)sample(x, y, 1);
            p[2] = (byte)sample(x, y, 0);
            if (channels == 4)
                p[3] = (byte)sample(x, y, 3);
            return p;
        }
        for (int y = 0; y < height; y++)
        {
            var row = Enumerable.Range(0, width).Select(x => Pixel(x, y)).ToList();
            if (!rle)
            {
                row.ForEach(p => output.Write(p));
                continue;
            }
            // Packets don't cross rows, as the format advises.
            int i = 0;
            while (i < width)
            {
                int run = 1;
                while (i + run < width && run < 128 && row[i + run].AsSpan().SequenceEqual(row[i]))
                    run++;
                if (run > 1)
                {
                    output.WriteByte((byte)(0x80 | (run - 1)));
                    output.Write(row[i]);
                    i += run;
                    continue;
                }
                int raw = 1;
                while (i + raw < width && raw < 128 && !(i + raw + 1 < width && row[i + raw].AsSpan().SequenceEqual(row[i + raw + 1])))
                    raw++;
                output.WriteByte((byte)(raw - 1));
                for (int k = 0; k < raw; k++)
                    output.Write(row[i + k]);
                i += raw;
            }
        }
        return output.ToArray();
    }

    /// <summary>
    /// An uncompressed little-endian TIF with 3 (RGB) or 4 (RGBA, unassociated alpha) channels at 8 bits, one strip.
    /// With <paramref name="longValues"/>, BitsPerSample (one value per channel, stored at an offset), Photometric and
    /// SamplesPerPixel (one value each, stored in the entry) are written as LONG, 4 bytes a value, as some writers do.
    /// </summary>
    public static byte[] Tif(int width, int height, int channels, Sample sample, bool longValues = false)
    {
        var data = new byte[width * height * channels];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                for (int c = 0; c < channels; c++)
                    data[(y * width + x) * channels + c] = (byte)sample(x, y, c);
        ushort small = longValues ? (ushort)4 : (ushort)3;
        int bitsSize = longValues ? 4 : 2;
        var entries = new List<(ushort Tag, ushort Type, uint Count, uint Value)>
        {
            (256, 4, 1, (uint)width),
            (257, 4, 1, (uint)height),
            (258, small, (uint)channels, 0),
            (259, 3, 1, 1),
            (262, small, 1, 2),
            (273, 4, 1, 0),
            (277, small, 1, (uint)channels),
            (278, 4, 1, (uint)height),
            (279, 4, 1, (uint)data.Length),
            (284, 3, 1, 1),
        };
        if (channels == 4)
            entries.Add((338, 3, 1, 2));
        int ifdAt = 8, ifdLength = 2 + entries.Count * 12 + 4, bitsAt = ifdAt + ifdLength, dataAt = bitsAt + channels * bitsSize;
        var output = new byte[dataAt + data.Length];
        "II"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), (uint)ifdAt);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(ifdAt), (ushort)entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var (tag, type, count, value) = entries[i];
            value = tag switch { 258 => (uint)bitsAt, 273 => (uint)dataAt, _ => value };
            int at = ifdAt + 2 + i * 12;
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(at + 4), count);
            if (type == 3 && count == 1)
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at + 8), (ushort)value);
            else
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(at + 8), value);
        }
        for (int c = 0; c < channels; c++)
            if (longValues)
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(bitsAt + c * 4), 8);
            else
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(bitsAt + c * 2), 8);
        data.CopyTo(output, dataAt);
        return output;
    }

    static void WriteSample(Stream output, int value, int bytes)
    {
        if (bytes == 2)
            output.WriteByte((byte)(value >> 8));
        output.WriteByte((byte)value);
    }

    static byte[] Ihdr(int width, int height, byte bits, byte colour)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        (ihdr[8], ihdr[9]) = (bits, colour);
        return ihdr;
    }

    static byte[] Zlib(byte[] raw)
    {
        var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw);
        return output.ToArray();
    }

    static byte[] PngFile(IEnumerable<(string Kind, byte[] Data)> chunks)
    {
        var output = new MemoryStream();
        output.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A });
        foreach (var (kind, data) in chunks.Append(("IEND", Array.Empty<byte>())))
        {
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            output.Write(length);
            var typed = System.Text.Encoding.ASCII.GetBytes(kind).Concat(data).ToArray();
            output.Write(typed);
            var crc = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
            output.Write(crc);
        }
        return output.ToArray();
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    /// <summary>The CRC-32 PNG chunks carry (the same as zlib's).</summary>
    static uint Crc32(byte[] bytes)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in bytes)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
