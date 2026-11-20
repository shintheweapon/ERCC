using System.Buffers.Binary;
using System.Globalization;
using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// A DDS pixel format the tool knows: its name, whether it is sRGB or signed, and its size (bytes per 4 x 4 block for
/// block-compressed formats, bits per pixel otherwise); <paramref name="UnormDxgi"/> is the UNORM format an sRGB one is
/// read as.
/// </summary>
public sealed record DdsFormat(string Name, bool Srgb, bool Signed, int BlockBytes, int BitsPerPixel, int? UnormDxgi = null);

/// <summary>What a DDS header says, after <see cref="DdsHeader.Read"/>'s guards.</summary>
/// <param name="Dxgi">The DXGI format number: the DX10 header's, or the one the legacy header maps to; null when unknown.</param>
public sealed record DdsInfo(int Width, int Height, int Mips, bool Dx10, int? Dxgi, DdsFormat Format);

/// <summary>The DDS formats the tool knows, by DXGI number and by legacy fourCC.</summary>
public static class DdsFormats
{
    /// <summary>By DXGI number. Built with <c>Add</c>, so a number listed twice throws when the class loads.</summary>
    public static readonly IReadOnlyDictionary<int, DdsFormat> Dxgi = new Dictionary<int, DdsFormat>
    {
        { 2, new("R32G32B32A32_FLOAT", false, false, 0, 128) },
        { 10, new("R16G16B16A16_FLOAT", false, false, 0, 64) },
        { 11, new("R16G16B16A16_UNORM", false, false, 0, 64) },
        { 13, new("R16G16B16A16_SNORM", false, true, 0, 64) },
        { 24, new("R10G10B10A2_UNORM", false, false, 0, 32) },
        { 28, new("R8G8B8A8_UNORM", false, false, 0, 32) },
        { 29, new("R8G8B8A8_UNORM_SRGB", true, false, 0, 32, 28) },
        { 31, new("R8G8B8A8_SNORM", false, true, 0, 32) },
        { 35, new("R16G16_UNORM", false, false, 0, 32) },
        { 37, new("R16G16_SNORM", false, true, 0, 32) },
        { 49, new("R8G8_UNORM", false, false, 0, 16) },
        { 51, new("R8G8_SNORM", false, true, 0, 16) },
        { 56, new("R16_UNORM", false, false, 0, 16) },
        { 61, new("R8_UNORM", false, false, 0, 8) },
        { 71, new("BC1_UNORM", false, false, 8, 0) },
        { 72, new("BC1_UNORM_SRGB", true, false, 8, 0, 71) },
        { 74, new("BC2_UNORM", false, false, 16, 0) },
        { 75, new("BC2_UNORM_SRGB", true, false, 16, 0, 74) },
        { 77, new("BC3_UNORM", false, false, 16, 0) },
        { 78, new("BC3_UNORM_SRGB", true, false, 16, 0, 77) },
        { 80, new("BC4_UNORM", false, false, 8, 0) },
        { 81, new("BC4_SNORM", false, true, 8, 0) },
        { 83, new("BC5_UNORM", false, false, 16, 0) },
        { 84, new("BC5_SNORM", false, true, 16, 0) },
        { 87, new("B8G8R8A8_UNORM", false, false, 0, 32) },
        { 88, new("B8G8R8X8_UNORM", false, false, 0, 32) },
        { 91, new("B8G8R8A8_UNORM_SRGB", true, false, 0, 32, 87) },
        { 93, new("B8G8R8X8_UNORM_SRGB", true, false, 0, 32, 88) },
        { 95, new("BC6H_UF16", false, false, 16, 0) },
        { 96, new("BC6H_SF16", false, true, 16, 0) },
        { 98, new("BC7_UNORM", false, false, 16, 0) },
        { 99, new("BC7_UNORM_SRGB", true, false, 16, 0, 98) },
    };

    /// <summary>
    /// The DXGI number of a legacy fourCC (as its 4 ASCII letters, or a number such as 36 written as a fourCC), with
    /// <c>Add</c> as <see cref="Dxgi"/>.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, int> FourCC = new Dictionary<uint, int>
    {
        { Code("DXT1"), 71 },
        { Code("DXT2"), 74 },
        { Code("DXT3"), 74 },
        { Code("DXT4"), 77 },
        { Code("DXT5"), 77 },
        { Code("ATI1"), 80 },
        { Code("BC4U"), 80 },
        { Code("BC4S"), 81 },
        { Code("ATI2"), 83 },
        { Code("BC5U"), 83 },
        { Code("BC5S"), 84 },
        { 36, 11 },
        { 110, 13 },
        { 113, 10 },
        { 116, 2 },
    };

    /// <summary>A fourCC's four letters as the header stores them.</summary>
    public static uint Code(string letters) =>
        (uint)(letters[0] | letters[1] << 8 | letters[2] << 16 | letters[3] << 24);
}

/// <summary>Reads a DDS header and guards it before texconv is run on the file.</summary>
public static class DdsHeader
{
    /// <summary>The largest width or height read: 16,384 pixels.</summary>
    public const int MaxSide = 16384;

    /// <summary>
    /// The header of <paramref name="bytes"/>, after the guards: the DDS magic and header sizes; width and height from
    /// 1 to <see cref="MaxSide"/>; a mip count no more than a full chain (0 read as 1); one 2D texture (no cubemap,
    /// volume or array; an array size of 0 read as 1); and every level the header announces present, for formats of
    /// known size.
    /// </summary>
    /// <exception cref="FlverReadException">With <see cref="ReadErrorKind.NotDds"/>, <see cref="ReadErrorKind.Truncated"/>,
    /// <see cref="ReadErrorKind.Not2D"/> or <see cref="ReadErrorKind.TooLarge"/>.</exception>
    public static DdsInfo Read(string fileName, byte[] bytes) => Read(fileName, bytes, bytes.LongLength);

    /// <summary>
    /// <see cref="Read(string, byte[])"/> from the file's first bytes (<paramref name="bytes"/>: all of them, or at
    /// least its first 148) and its length, for a file read as a stream.
    /// </summary>
    public static DdsInfo Read(string fileName, byte[] bytes, long fileLength)
    {
        FlverReadException Error(ReadErrorKind kind, string message) => new(fileName, kind, message, null);
        if (bytes.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != DdsFormats.Code("DDS "))
            throw Error(ReadErrorKind.NotDds, "no DDS magic");
        if (bytes.Length < HeaderEnd)
            throw Error(ReadErrorKind.Truncated, $"{fileLength} bytes, shorter than a DDS header");
        if (U32(bytes, 4) != 124 || U32(bytes, 76) != 32)
            throw Error(ReadErrorKind.NotDds, "the header sizes are not 124 and 32");
        uint flags = U32(bytes, 8), height = U32(bytes, 12), width = U32(bytes, 16), depth = U32(bytes, 24), mipCount = U32(bytes, 28);
        uint pfFlags = U32(bytes, 80), fourCC = U32(bytes, 84), caps2 = U32(bytes, 112);
        if (width == 0 || height == 0)
            throw Error(ReadErrorKind.NotDds, $"width {width}, height {height}");
        if (width > MaxSide || height > MaxSide)
            throw Error(ReadErrorKind.TooLarge, string.Create(CultureInfo.InvariantCulture,
                $"{width} x {height} pixels, over the limit of {MaxSide:#,0} a side"));
        int fullChain = 1 + (int)Math.Floor(Math.Log2(Math.Max(width, height)));
        int mips = mipCount == 0 ? 1 : mipCount <= fullChain ? (int)mipCount : throw Error(ReadErrorKind.NotDds,
            $"{mipCount} mip levels, more than the {fullChain} of a full chain");
        if ((caps2 & (CubeMap | Volume)) != 0 || ((flags & DepthFlag) != 0 && depth > 1))
            throw Error(ReadErrorKind.Not2D, "a cubemap or volume texture");
        bool dx10 = (pfFlags & FourCCFlag) != 0 && fourCC == DdsFormats.Code("DX10");
        int? dxgi;
        DdsFormat format;
        int dataAt = HeaderEnd;
        if (dx10)
        {
            if (bytes.Length < Dx10End)
                throw Error(ReadErrorKind.Truncated, $"{fileLength} bytes, shorter than a DX10 DDS header");
            dxgi = (int)U32(bytes, 128);
            uint dimension = U32(bytes, 132), misc = U32(bytes, 136), arraySize = U32(bytes, 140);
            if (dimension != Texture2D || (misc & TextureCube) != 0 || arraySize > 1)
                throw Error(ReadErrorKind.Not2D, $"resource dimension {dimension}, array size {arraySize}, flags 0x{misc:X}");
            format = DdsFormats.Dxgi.TryGetValue(dxgi.Value, out var known) ? known
                : new DdsFormat(string.Create(CultureInfo.InvariantCulture, $"DXGI {dxgi}"), false, false, 0, 0);
            dataAt = Dx10End;
        }
        else
            (dxgi, format) = Legacy(pfFlags, fourCC, bytes);
        long? needed = DataBytes(format, (int)width, (int)height, mips);
        if (needed is { } n && fileLength - dataAt < n)
            throw Error(ReadErrorKind.Truncated, string.Create(CultureInfo.InvariantCulture,
                $"{fileLength - dataAt:#,0} bytes of data, {n:#,0} announced"));
        return new DdsInfo((int)width, (int)height, mips, dx10, dxgi, format);
    }

    /// <summary>The bytes of every level from the top for <paramref name="mips"/> levels, or null for a format of unknown size.</summary>
    public static long? DataBytes(DdsFormat format, int width, int height, int mips)
    {
        if (format.BlockBytes == 0 && format.BitsPerPixel == 0)
            return null;
        long total = 0;
        for (int level = 0; level < mips; level++)
        {
            long w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            total += format.BlockBytes > 0
                ? ((w + 3) / 4) * ((h + 3) / 4) * format.BlockBytes
                : (w * format.BitsPerPixel + 7) / 8 * h;
        }
        return total;
    }

    /// <summary>
    /// A copy of <paramref name="bytes"/> with an sRGB DX10 format relabelled as its UNORM counterpart, so texconv
    /// decodes the stored values unchanged (decoding sRGB to UNORM bends them; 5a probe); the bytes themselves when
    /// there is nothing to relabel.
    /// </summary>
    public static byte[] AsUnorm(byte[] bytes, DdsInfo info)
    {
        if (!info.Dx10 || info.Format.UnormDxgi is not { } unorm)
            return bytes;
        var copy = (byte[])bytes.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(128), unorm);
        return copy;
    }

    const int HeaderEnd = 128, Dx10End = 148;
    const uint FourCCFlag = 0x4, RgbFlag = 0x40, LuminanceFlag = 0x20000, DepthFlag = 0x800000;
    const uint CubeMap = 0x200, Volume = 0x200000, Texture2D = 3, TextureCube = 0x4;

    static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));

    /// <summary>The format of a legacy header: by fourCC, or by its RGB masks as texconv and older tools write them.</summary>
    static (int? Dxgi, DdsFormat Format) Legacy(uint pfFlags, uint fourCC, byte[] bytes)
    {
        if ((pfFlags & FourCCFlag) != 0)
        {
            if (DdsFormats.FourCC.TryGetValue(fourCC, out int d))
                return (d, DdsFormats.Dxgi[d]);
            string letters = new(Enumerable.Range(0, 4).Select(i => (char)((fourCC >> (8 * i)) & 0xFF)).ToArray());
            string name = letters.All(c => c is >= ' ' and <= '~') ? letters : fourCC.ToString(CultureInfo.InvariantCulture);
            return (null, new DdsFormat($"fourCC {name}", false, false, 0, 0));
        }
        int bits = (int)U32(bytes, 88);
        uint r = U32(bytes, 92), g = U32(bytes, 96), b = U32(bytes, 100), a = U32(bytes, 104);
        if ((pfFlags & RgbFlag) != 0 && bits == 32)
        {
            if ((r, g, b) == (0xFFu, 0xFF00u, 0xFF0000u))
                return a == 0 ? (null, new DdsFormat("R8G8B8X8_UNORM", false, false, 0, 32)) : (28, DdsFormats.Dxgi[28]);
            if ((r, g, b) == (0xFF0000u, 0xFF00u, 0xFFu))
                return a == 0 ? (88, DdsFormats.Dxgi[88]) : (87, DdsFormats.Dxgi[87]);
        }
        if ((pfFlags & RgbFlag) != 0 && bits == 24 && (r, g, b) == (0xFF0000u, 0xFF00u, 0xFFu))
            return (null, new DdsFormat("B8G8R8_UNORM", false, false, 0, 24));
        if ((pfFlags & LuminanceFlag) != 0 && bits == 8)
            return (61, DdsFormats.Dxgi[61]);
        return (null, new DdsFormat(string.Create(CultureInfo.InvariantCulture, $"legacy {bits}-bit"), false, false, 0, bits is > 0 and <= 128 ? bits : 0));
    }
}
