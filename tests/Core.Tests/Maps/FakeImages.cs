using System.Buffers.Binary;
using System.IO.Compression;
using ERConventionChecker.Core.Maps;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Real image files for <see cref="FakeCodec"/>, so tests that go through <c>ercc</c> (which reads each image's own
/// header) can use images as texconv sees them. It reads what <see cref="ImageBytes"/> writes (unfiltered PNG, palette
/// PNG, TGA raw or RLE, one-strip TIF), giving the values as texconv decodes them (8-bit values times 257; grey as red,
/// green and blue alike; a missing alpha solid) and the format texconv's reading line gives each kind (as
/// <c>RealTexconvTests.EveryKindOfImageIsRead</c> recorded with the real texconv). It writes images back in the format
/// asked, as texconv's image encode does.
/// </summary>
static class FakeImages
{
    /// <summary>The image's top level and the format texconv reads it as; null for bytes that aren't such an image.</summary>
    public static (MapImage Image, string Format)? Read(string fileName, byte[] bytes) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" when bytes.Length > 8 && bytes[1] == 'P' => Png(bytes),
            ".tga" when bytes.Length > 18 => Tga(bytes),
            ".tif" or ".tiff" when bytes.Length > 8 && bytes[0] == 'I' => Tif(bytes),
            _ => null,
        };

    /// <summary>An image of <paramref name="fileType"/> in <paramref name="format"/> holding <paramref name="top"/>; null for a kind it can't write.</summary>
    public static byte[]? Write(string fileType, string format, MapLevel top)
    {
        int w = top.Width;
        bool sixteen = format == "R16G16B16A16_UNORM", opaque = format == "B8G8R8X8_UNORM";
        ImageBytes.Sample sample = (x, y, c) =>
        {
            ushort v = (c switch { 0 => top.Red, 1 => top.Green, 2 => top.Blue, _ => top.Alpha })[y * w + x];
            return sixteen ? v : DdsWriter.To8(v);
        };
        return fileType switch
        {
            "png" => ImageBytes.Png(w, top.Height, opaque ? 3 : 4, sixteen ? 16 : 8, sample),
            "tga" when !sixteen => ImageBytes.Tga(w, top.Height, opaque ? 3 : 4, sample),
            "tif" when !sixteen => ImageBytes.Tif(w, top.Height, opaque ? 3 : 4, sample),
            _ => null,
        };
    }

    static MapImage Level(int w, int h, Func<int, int, (int R, int G, int B, int A)> pixel)
    {
        int n = w * h;
        var (r, g, b, a) = (new ushort[n], new ushort[n], new ushort[n], new ushort[n]);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var p = pixel(x, y);
                int i = y * w + x;
                (r[i], g[i], b[i], a[i]) = ((ushort)p.R, (ushort)p.G, (ushort)p.B, (ushort)p.A);
            }
        return new MapImage(new[] { new MapLevel(w, h, r, g, b, a) });
    }

    static (MapImage, string)? Png(byte[] b)
    {
        int at = 8, w = 0, h = 0, bits = 0, colour = 0;
        byte[]? palette = null;
        var idat = new MemoryStream();
        while (at + 8 <= b.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at));
            string kind = System.Text.Encoding.ASCII.GetString(b, at + 4, 4);
            var data = b.AsSpan(at + 8, length);
            if (kind == "IHDR")
                (w, h, bits, colour) = (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data[4..]), data[8], data[9]);
            else if (kind == "PLTE")
                palette = data.ToArray();
            else if (kind == "IDAT")
                idat.Write(data);
            at += 12 + length;
        }
        using var z = new ZLibStream(new MemoryStream(idat.ToArray()), CompressionMode.Decompress);
        var raw = new MemoryStream();
        z.CopyTo(raw);
        var rows = raw.ToArray();
        int channels = colour switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (channels == 0)
            return null;
        int bytesPer = bits / 8, stride = 1 + w * channels * bytesPer;
        int Sample(int x, int y, int c)
        {
            int i = y * stride + 1 + (x * channels + c) * bytesPer;
            return bytesPer == 2 ? rows[i] << 8 | rows[i + 1] : rows[i] * 257;
        }
        var image = Level(w, h, (x, y) => colour switch
        {
            0 => (Sample(x, y, 0), Sample(x, y, 0), Sample(x, y, 0), 65535),
            4 => (Sample(x, y, 0), Sample(x, y, 0), Sample(x, y, 0), Sample(x, y, 1)),
            2 => (Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2), 65535),
            6 => (Sample(x, y, 0), Sample(x, y, 1), Sample(x, y, 2), Sample(x, y, 3)),
            _ => (palette![rows[y * stride + 1 + x] * 3] * 257, palette[rows[y * stride + 1 + x] * 3 + 1] * 257, palette[rows[y * stride + 1 + x] * 3 + 2] * 257, 65535),
        });
        string format = bits == 16 ? "R16G16B16A16_UNORM" : colour switch { 0 => "R8_UNORM", 4 or 6 => "B8G8R8A8_UNORM", _ => "R8G8B8A8_UNORM" };
        return (image, format);
    }

    static (MapImage, string)? Tga(byte[] b)
    {
        int type = b[2], w = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(12)), h = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(14));
        int channels = b[16] / 8;
        if (type is not (2 or 10) || channels is not (3 or 4))
            return null;
        var pixels = new byte[w * h * channels];
        int at = 18 + b[0], o = 0;
        if (type == 2)
            Array.Copy(b, at, pixels, 0, pixels.Length);
        else
            while (o < pixels.Length)
            {
                int head = b[at++], count = (head & 0x7F) + 1;
                for (int k = 0; k < count; k++)
                {
                    Array.Copy(b, at, pixels, o, channels);
                    o += channels;
                    if ((head & 0x80) == 0)
                        at += channels;
                }
                if ((head & 0x80) != 0)
                    at += channels;
            }
        bool topFirst = (b[17] & 0x20) != 0;
        var image = Level(w, h, (x, y) =>
        {
            int i = ((topFirst ? y : h - 1 - y) * w + x) * channels;
            return (pixels[i + 2] * 257, pixels[i + 1] * 257, pixels[i] * 257, channels == 4 ? pixels[i + 3] * 257 : 65535);
        });
        return (image, "R8G8B8A8_UNORM");
    }

    static (MapImage, string)? Tif(byte[] b)
    {
        int ifd = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)), count = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(ifd));
        int w = 0, h = 0, channels = 0, data = 0;
        for (int i = 0; i < count; i++)
        {
            int at = ifd + 2 + i * 12, tag = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at)), type = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 2));
            int value = type == 3 ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 8)) : (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at + 8));
            switch (tag)
            {
                case 256: w = value; break;
                case 257: h = value; break;
                case 273: data = value; break;
                case 277: channels = value; break;
            }
        }
        if (channels is not (3 or 4))
            return null;
        var image = Level(w, h, (x, y) =>
        {
            int i = data + (y * w + x) * channels;
            return (b[i] * 257, b[i + 1] * 257, b[i + 2] * 257, channels == 4 ? b[i + 3] * 257 : 65535);
        });
        return (image, channels == 4 ? "B8G8R8A8_UNORM" : "R8G8B8A8_UNORM");
    }
}
