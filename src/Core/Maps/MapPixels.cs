using System.Buffers.Binary;
using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// A map's red and green channels as 16-bit values, row 0 at the top. A value v reads as <c>v / 65535.0</c>, which
/// for a value decoded from 8 bits (v = 257 x b) is exactly b / 255.
/// </summary>
public sealed class MapPixels(int width, int height, ushort[] red, ushort[] green)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    /// <summary>Red, row by row: pixel (x, y) at <c>y * Width + x</c>.</summary>
    public ushort[] Red { get; } = red;

    /// <summary>Green, laid out as <see cref="Red"/>.</summary>
    public ushort[] Green { get; } = green;

    /// <summary>
    /// Reads texconv's R16G16B16A16_UNORM output (legacy header with fourCC 36, or DX10 with DXGI 11), streaming its
    /// top level, and checks it is <paramref name="width"/> by <paramref name="height"/>.
    /// </summary>
    /// <exception cref="FlverReadException">With <see cref="ReadErrorKind.TexconvFailed"/> when the output isn't as asked.</exception>
    public static MapPixels ReadDecoded(string fileName, string path, int width, int height)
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
        if (info.Width != width || info.Height != height)
            throw Failed($"{info.Width} x {info.Height}, not {width} x {height}");
        stream.Position = info.Dx10 ? 148 : 128;
        var red = new ushort[(long)width * height];
        var green = new ushort[(long)width * height];
        var row = new byte[width * 8];
        for (int y = 0; y < height; y++)
        {
            if (stream.ReadAtLeast(row, row.Length, throwOnEndOfStream: false) < row.Length)
                throw Failed($"cut short at row {y}");
            for (int x = 0; x < width; x++)
            {
                red[y * width + x] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(x * 8));
                green[y * width + x] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(x * 8 + 2));
            }
        }
        return new MapPixels(width, height, red, green);
    }
}
