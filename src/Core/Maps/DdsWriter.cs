using System.Buffers.Binary;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// Writes a <see cref="MapImage"/> as a DDS with every one of its levels, in the legacy header that texconv writes (the
/// writing side of <see cref="DdsHeader.Read(string, byte[], long)"/>):
/// <list type="bullet">
/// <item><see cref="WriteR16"/>: R16G16B16A16_UNORM (fourCC 36), the values unchanged, for texconv to encode;</item>
/// <item><see cref="WriteRgba32"/>: the 32 bpp kind the game loads (R8G8B8A8_UNORM, RGBA masks red first), each value
/// v written as round(v / 257), which gives b back exactly for a value decoded from 8 bits (257 x b).</item>
/// </list>
/// The header is texconv's (5b probe, a 64 x 32 file with 7 levels): flags 0x2100F, the pitch (width x bytes per
/// pixel), depth 1, the level count, and caps 0x401008, or 0x1000 for one level (DirectXTex adds the mipmap caps only
/// for more than one level).
/// </summary>
public static class DdsWriter
{
    /// <summary>Writes <paramref name="image"/> as R16G16B16A16_UNORM.</summary>
    public static void WriteR16(Stream output, MapImage image)
    {
        output.Write(Header(image, bytesPerPixel: 8, FourCCFlag, fourCC: 36, bits: 0, masks: (0, 0, 0, 0)));
        foreach (var level in image.Levels)
        {
            var row = new byte[level.Width * 8];
            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    int at = y * level.Width + x;
                    BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(x * 8), level.Red[at]);
                    BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(x * 8 + 2), level.Green[at]);
                    BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(x * 8 + 4), level.Blue[at]);
                    BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(x * 8 + 6), level.Alpha[at]);
                }
                output.Write(row);
            }
        }
    }

    /// <summary>Writes <paramref name="image"/> as 32 bpp R8G8B8A8_UNORM.</summary>
    public static void WriteRgba32(Stream output, MapImage image)
    {
        output.Write(Header(image, bytesPerPixel: 4, RgbFlag | AlphaPixelsFlag, fourCC: 0, bits: 32,
            masks: (0xFF, 0xFF00, 0xFF0000, 0xFF000000)));
        foreach (var level in image.Levels)
        {
            var row = new byte[level.Width * 4];
            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    int at = y * level.Width + x;
                    row[x * 4] = To8(level.Red[at]);
                    row[x * 4 + 1] = To8(level.Green[at]);
                    row[x * 4 + 2] = To8(level.Blue[at]);
                    row[x * 4 + 3] = To8(level.Alpha[at]);
                }
                output.Write(row);
            }
        }
    }

    /// <summary>A 16-bit value as 8 bits: round(v / 257). No value falls halfway, since 257 is odd.</summary>
    public static byte To8(ushort value) => (byte)((value * 2 + 257) / 514);

    const uint FourCCFlag = 0x4, RgbFlag = 0x40, AlphaPixelsFlag = 0x1;
    const uint Flags = 0x2100F, TextureCaps = 0x1000, MipmapCaps = 0x400008;

    static byte[] Header(MapImage image, int bytesPerPixel, uint pfFlags, uint fourCC, int bits, (uint R, uint G, uint B, uint A) masks)
    {
        var h = new byte[128];
        "DDS "u8.CopyTo(h);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), Flags);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(12), image.Height);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(16), image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(20), image.Width * bytesPerPixel);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(24), 1);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(28), image.Levels.Count);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(80), pfFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(84), fourCC);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(88), bits);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(92), masks.R);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(96), masks.G);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(100), masks.B);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(104), masks.A);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(108), image.Levels.Count > 1 ? TextureCaps | MipmapCaps : TextureCaps);
        return h;
    }
}
