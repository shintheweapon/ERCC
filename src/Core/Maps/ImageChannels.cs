using System.Buffers.Binary;

namespace ERConventionChecker.Core.Maps;

/// <summary>How an image file stores its pixels, from its own header.</summary>
public enum ImageLayout
{
    /// <summary>Red, green and blue, no alpha.</summary>
    Rgb,
    /// <summary>Red, green, blue and alpha.</summary>
    Rgba,
    /// <summary>One grey channel.</summary>
    Grey,
    /// <summary>Grey and alpha.</summary>
    GreyAlpha,
    /// <summary>Indexes into a colour list (a palette PNG, a colour-mapped TGA or TIF).</summary>
    Palette,
    /// <summary>Anything else (CMYK, 16-bit TGA and the like), which the fixes don't write.</summary>
    Other,
}

/// <summary>An image's layout and bits per channel.</summary>
public sealed record ImageChannelsInfo(ImageLayout Layout, int Bits);

/// <summary>
/// Reads an image file's channels from its own header, without texconv: the PNG IHDR, the TGA header, or the first
/// TIF directory, as <see cref="DdsHeader.Read(string, byte[], long)"/> reads a DDS header. texconv reads every image as
/// RGBA, so its output can't tell an RGB file from an RGBA one; the fixes need to, to write the file back as it was.
/// </summary>
public static class ImageChannels
{
    /// <summary>The channels of the image in <paramref name="bytes"/>, by the file's extension; null when its header can't be read.</summary>
    public static ImageChannelsInfo? Read(string fileName, byte[] bytes)
    {
        try
        {
            return Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".png" => Png(bytes),
                ".tga" => Tga(bytes),
                ".tif" or ".tiff" => Tif(bytes),
                _ => null,
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            // A header cut short.
            return null;
        }
    }

    /// <summary>
    /// The size of the image at <paramref name="path"/>, from its header (moved from <c>ercc to-dds</c> in 5c part 4, so
    /// the window reads it the same way); null when the file or its header can't be read.
    /// </summary>
    public static (int Width, int Height)? SizeOf(string path)
    {
        try
        {
            return Size(path, File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The image's width and height from its own header (the PNG IHDR, the TGA header, or the first TIF directory's
    /// ImageWidth and ImageLength), read before any texconv call; null when the header can't be read.
    /// </summary>
    public static (int Width, int Height)? Size(string fileName, byte[] bytes)
    {
        try
        {
            var size = Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".png" => PngSize(bytes),
                ".tga" => TgaSize(bytes),
                ".tif" or ".tiff" => TifSize(bytes),
                _ => null,
            };
            return size is { Width: > 0, Height: > 0 } ? size : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            // A header cut short.
            return null;
        }
    }

    /// <summary>The IHDR's width and height, big-endian at bytes 16 and 20.</summary>
    static (int Width, int Height)? PngSize(byte[] b) =>
        Png(b) == null ? null
        : ((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16)), (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20)));

    /// <summary>The TGA header's width and height, little-endian at bytes 12 and 14.</summary>
    static (int Width, int Height)? TgaSize(byte[] b) =>
        Tga(b) == null ? null
        : (BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(12)), BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(14)));

    /// <summary>The first TIF directory's ImageWidth (256) and ImageLength (257), each a SHORT or a LONG.</summary>
    static (int Width, int Height)? TifSize(byte[] b)
    {
        if (Tif(b) == null)
            return null;
        bool little = b[0] == 'I';
        ushort U16(int at) => little ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));
        uint U32(int at) => little ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
        int ifd = (int)U32(4), count = U16(ifd), width = 0, height = 0;
        for (int i = 0; i < count; i++)
        {
            int at = ifd + 2 + i * 12;
            int tag = U16(at), value = U16(at + 2) == 3 ? U16(at + 8) : (int)U32(at + 8);
            if (tag == 256)
                width = value;
            else if (tag == 257)
                height = value;
        }
        return (width, height);
    }

    static readonly byte[] PngSignature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>The IHDR chunk, which a PNG must have first: bit depth at byte 24, colour type at 25.</summary>
    static ImageChannelsInfo? Png(byte[] b)
    {
        if (b.Length < 26 || !b.AsSpan(0, 8).SequenceEqual(PngSignature) || !b.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            return null;
        int bits = b[24];
        var layout = b[25] switch
        {
            0 => ImageLayout.Grey,
            2 => ImageLayout.Rgb,
            3 => ImageLayout.Palette,
            4 => ImageLayout.GreyAlpha,
            6 => ImageLayout.Rgba,
            _ => ImageLayout.Other,
        };
        return new(layout, layout == ImageLayout.Palette ? 8 : bits);
    }

    /// <summary>The 18-byte TGA header: image type at byte 2, pixel depth at 16, alpha bits in the low nibble of 17.</summary>
    static ImageChannelsInfo? Tga(byte[] b)
    {
        if (b.Length < 18)
            return null;
        int type = b[2], depth = b[16], alphaBits = b[17] & 0x0F;
        return type switch
        {
            1 or 9 => new(ImageLayout.Palette, 8),
            2 or 10 => depth switch
            {
                24 => new(ImageLayout.Rgb, 8),
                32 => new(alphaBits > 0 ? ImageLayout.Rgba : ImageLayout.Rgb, 8),
                _ => new(ImageLayout.Other, depth),
            },
            3 or 11 => depth switch
            {
                8 => new(ImageLayout.Grey, 8),
                16 => new(ImageLayout.GreyAlpha, 8),
                _ => new(ImageLayout.Other, depth),
            },
            _ => null,
        };
    }

    /// <summary>
    /// The first TIF directory: samples per pixel (277), bits per sample (258, the first one), photometric (262: 0 or 1
    /// grey, 2 RGB, 3 palette) and extra samples (338), which mark the last sample as alpha.
    /// </summary>
    static ImageChannelsInfo? Tif(byte[] b)
    {
        if (b.Length < 8)
            return null;
        bool little = b[0] == 'I' && b[1] == 'I';
        if (!little && !(b[0] == 'M' && b[1] == 'M'))
            return null;
        ushort U16(int at) => little ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));
        uint U32(int at) => little ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
        if (U16(2) != 42)
            return null;
        int ifd = (int)U32(4), count = U16(ifd);
        int samples = 1, bits = 1, photometric = -1;
        bool extra = false;
        for (int i = 0; i < count; i++)
        {
            int at = ifd + 2 + i * 12;
            int tag = U16(at), type = U16(at + 2);
            uint n = U32(at + 4);
            // The values sit in the entry when they fit in four bytes (up to two SHORTs, one LONG); otherwise the entry
            // holds their offset. A LONG list was read as its offset (2026-11-23 review, bug 10).
            int First() => type == 3 ? (n <= 2 ? U16(at + 8) : U16((int)U32(at + 8)))
                : n <= 1 ? (int)U32(at + 8) : (int)U32((int)U32(at + 8));
            switch (tag)
            {
                case 258: bits = First(); break;
                case 262: photometric = First(); break;
                case 277: samples = First(); break;
                case 338: extra = true; break;
            }
        }
        var layout = (photometric, samples) switch
        {
            (0 or 1, 1) => ImageLayout.Grey,
            (0 or 1, 2) when extra => ImageLayout.GreyAlpha,
            (2, 3) => ImageLayout.Rgb,
            (2, 4) when extra => ImageLayout.Rgba,
            (3, 1) => ImageLayout.Palette,
            _ => ImageLayout.Other,
        };
        return new(layout, layout == ImageLayout.Palette ? 8 : bits);
    }
}
