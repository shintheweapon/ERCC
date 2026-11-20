using System.Buffers.Binary;
using ERConventionChecker.Core.Maps;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Hand-built DDS files for the map tests.</summary>
static class DdsBytes
{
    /// <summary>
    /// A DDS with a DX10 header: <paramref name="dxgi"/>, the given levels and dimension, and the data the header
    /// announces (zeros), less <paramref name="shortBy"/> bytes.
    /// </summary>
    public static byte[] Dx10(int width, int height, int mips = 1, int dxgi = 98, int dimension = 3, int arraySize = 1,
        int misc = 0, uint caps2 = 0, int shortBy = 0)
    {
        var header = Header(width, height, mips, 0x4, DdsFormats.Code("DX10"), 0, 0, 0, 0, 0, caps2);
        var dx10 = new byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(dx10, dxgi);
        BinaryPrimitives.WriteInt32LittleEndian(dx10.AsSpan(4), dimension);
        BinaryPrimitives.WriteInt32LittleEndian(dx10.AsSpan(8), misc);
        BinaryPrimitives.WriteInt32LittleEndian(dx10.AsSpan(12), arraySize);
        long data = DdsFormats.Dxgi.TryGetValue(dxgi, out var f)
            ? DdsHeader.DataBytes(f, width, height, Math.Max(mips, 1)) ?? 64 : 64;
        return Join(header, dx10, new byte[Math.Max(0, data - shortBy)]);
    }

    /// <summary>A DDS with a legacy header naming a fourCC (letters or a number), with its data.</summary>
    public static byte[] LegacyFourCC(int width, int height, uint fourCC, int mips = 1, long dataBytes = 0) =>
        Join(Header(width, height, mips, 0x4, fourCC, 0, 0, 0, 0, 0, 0), new byte[dataBytes]);

    /// <summary>A DDS with a legacy header of RGB masks, as texconv writes R8G8B8A8_UNORM (and B8G8R8A8 with others).</summary>
    public static byte[] LegacyMasks(int width, int height, uint r, uint g, uint b, uint a, int bits = 32) =>
        Join(Header(width, height, 1, 0x41, 0, bits, r, g, b, a, 0), new byte[(long)width * height * bits / 8]);

    /// <summary>
    /// The 32 bpp kind the game loads (as texconv writes R8G8B8A8_UNORM): legacy header, RGBA masks red first, a full
    /// mip chain, each level's pixel (x, y) given as RGBA bytes.
    /// </summary>
    public static byte[] Rgba32WithMips(int width, int height, Func<int, int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        int mips = 1 + (int)Math.Floor(Math.Log2(Math.Max(width, height)));
        var data = new List<byte>();
        for (int level = 0; level < mips; level++)
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var (r, g, b, a) = pixel(level, x, y);
                    data.AddRange(new[] { r, g, b, a });
                }
        }
        return Join(Header(width, height, mips, 0x41, 0, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000, 0), data.ToArray());
    }

    /// <summary>
    /// texconv's R16G16B16A16_UNORM output (legacy header, fourCC 36) of a map whose red and green at (x, y) are given;
    /// blue and alpha are 65535.
    /// </summary>
    public static byte[] R16(int width, int height, Func<int, int, (ushort R, ushort G)> pixel)
    {
        var data = new byte[width * height * 8];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var (r, g) = pixel(x, y);
                int at = (y * width + x) * 8;
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), r);
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at + 2), g);
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at + 4), 65535);
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at + 6), 65535);
            }
        return Join(Header(width, height, 1, 0x4, 36, 0, 0, 0, 0, 0, 0), data);
    }

    /// <summary>
    /// texconv's R16G16B16A16_UNORM output with <paramref name="mips"/> levels, each level's pixel (x, y) given as its
    /// four 16-bit values; <paramref name="shortBy"/> bytes cut off the end.
    /// </summary>
    public static byte[] R16Levels(int width, int height, int mips, Func<int, int, int, (ushort R, ushort G, ushort B, ushort A)> pixel, int shortBy = 0)
    {
        var data = new List<byte>();
        var value = new byte[8];
        for (int level = 0; level < mips; level++)
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var (r, g, b, a) = pixel(level, x, y);
                    BinaryPrimitives.WriteUInt16LittleEndian(value, r);
                    BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(2), g);
                    BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(4), b);
                    BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(6), a);
                    data.AddRange(value);
                }
        }
        var bytes = Join(Header(width, height, mips, 0x4, 36, 0, 0, 0, 0, 0, 0), data.ToArray());
        return bytes[..(bytes.Length - shortBy)];
    }

    static byte[] Header(int width, int height, int mips, uint pfFlags, uint fourCC, int bits, uint r, uint g, uint b, uint a, uint caps2)
    {
        var h = new byte[128];
        "DDS "u8.CopyTo(h);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(4), 124);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(8), 0x1007 | (mips > 1 ? 0x20000 : 0));
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(12), height);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(16), width);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(28), mips);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(80), pfFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(84), fourCC);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(88), bits);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(92), r);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(96), g);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(100), b);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(104), a);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(108), 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(112), caps2);
        return h;
    }

    static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
