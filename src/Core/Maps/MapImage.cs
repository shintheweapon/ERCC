using System.Buffers.Binary;
using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// One level of a map: its size and its four channels as 16-bit values, row 0 at the top, pixel (x, y) at
/// <c>y * Width + x</c>.
/// </summary>
public sealed record MapLevel(int Width, int Height, ushort[] Red, ushort[] Green, ushort[] Blue, ushort[] Alpha);

/// <summary>
/// Every level of a map, as texconv decodes it to R16G16B16A16_UNORM, for the fixes. The checks read only the top
/// level's red and green (<see cref="MapPixels"/>).
/// </summary>
public sealed class MapImage(IReadOnlyList<MapLevel> levels)
{
    /// <summary>The levels from the top, each half the size of the one before (at least 1).</summary>
    public IReadOnlyList<MapLevel> Levels { get; } = levels;

    public int Width => Levels[0].Width;

    public int Height => Levels[0].Height;

    /// <summary>
    /// Reads texconv's R16G16B16A16_UNORM output (legacy header with fourCC 36, or DX10 with DXGI 11), streaming every
    /// level, as <see cref="MapPixels.ReadDecoded"/> does the top one, and checks it is <paramref name="width"/> by
    /// <paramref name="height"/> with <paramref name="levels"/> levels.
    /// </summary>
    /// <exception cref="FlverReadException">With <see cref="ReadErrorKind.TexconvFailed"/> when the output isn't as asked.</exception>
    public static MapImage ReadDecoded(string fileName, string path, int width, int height, int levels)
    {
        FlverReadException Failed(string message) => new(fileName, ReadErrorKind.TexconvFailed, $"texconv's output: {message}", null);
        using var stream = File.OpenRead(path);
        var head = new byte[148];
        int got = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        DdsInfo info;
        try
        {
            info = DdsHeader.Read(fileName, head[..got], stream.Length);
        }
        catch (FlverReadException e)
        {
            throw Failed(e.ReaderMessage);
        }
        if (info.Dxgi != 11)
            throw Failed($"{info.Format.Name}, not R16G16B16A16_UNORM");
        if (info.Width != width || info.Height != height || info.Mips != levels)
            throw Failed($"{info.Width} x {info.Height} with {info.Mips} levels, not {width} x {height} with {levels}");
        stream.Position = info.Dx10 ? 148 : 128;
        var read = new List<MapLevel>(levels);
        for (int level = 0; level < levels; level++)
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            var red = new ushort[(long)w * h];
            var green = new ushort[(long)w * h];
            var blue = new ushort[(long)w * h];
            var alpha = new ushort[(long)w * h];
            var row = new byte[w * 8];
            for (int y = 0; y < h; y++)
            {
                if (stream.ReadAtLeast(row, row.Length, throwOnEndOfStream: false) < row.Length)
                    throw Failed($"cut short at level {level}, row {y}");
                for (int x = 0; x < w; x++)
                {
                    int at = y * w + x;
                    red[at] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(x * 8));
                    green[at] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(x * 8 + 2));
                    blue[at] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(x * 8 + 4));
                    alpha[at] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(x * 8 + 6));
                }
            }
            read.Add(new MapLevel(w, h, red, green, blue, alpha));
        }
        return new MapImage(read);
    }

    /// <summary>The number of levels in a full chain for a map of the given size: 1 + floor(log2(the longer side)).</summary>
    public static int FullChain(int width, int height) => 1 + (int)Math.Floor(Math.Log2(Math.Max(width, height)));
}
