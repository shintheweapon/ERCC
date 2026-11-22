using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: reading texconv's 16-bit output.</summary>
public sealed class MapPixelsTests : IDisposable
{
    readonly string path = Path.Combine(Path.GetTempPath(), $"ercc_pixels_{Guid.NewGuid():N}.dds");

    public void Dispose() => File.Delete(path);

    MapPixels Read(byte[] bytes, int width, int height)
    {
        File.WriteAllBytes(path, bytes);
        return MapPixels.ReadDecoded("a_n.dds", path, width, height);
    }

    [Fact]
    public void RedAndGreenAreReadRowByRowFromTheTop()
    {
        var pixels = Read(DdsBytes.R16(3, 2, (x, y) => ((ushort)(100 * x + y), (ushort)(65535 - x - 10 * y))), 3, 2);
        Assert.Equal(new ushort[] { 0, 100, 200, 1, 101, 201 }, pixels.Red);
        Assert.Equal(new ushort[] { 65535, 65534, 65533, 65525, 65524, 65523 }, pixels.Green);
    }

    [Fact]
    public void ADx10HeaderOfDxgi11IsReadToo()
    {
        var legacy = DdsBytes.R16(2, 2, (x, y) => ((ushort)x, (ushort)y));
        var dx10 = DdsBytes.Dx10(2, 2, dxgi: 11).Take(148).Concat(legacy.Skip(128)).ToArray();
        Assert.Equal(new ushort[] { 0, 1, 0, 1 }, Read(dx10, 2, 2).Red);
    }

    [Fact]
    public void OutputOfAnotherSizeOrFormatOrCutShortIsTexconvFailing()
    {
        var ok = DdsBytes.R16(4, 4, (_, _) => (0, 0));
        foreach (var (bytes, w, h) in new[]
        {
            (ok, 4, 8),
            (ok, 8, 4),
            (ok[..^1], 4, 4),
            (DdsBytes.LegacyMasks(4, 4, 0xFF, 0xFF00, 0xFF0000, 0xFF000000), 4, 4),
            (new byte[10], 4, 4),
        })
        {
            File.WriteAllBytes(path, bytes);
            Assert.Equal(ReadErrorKind.TexconvFailed,
                Assert.Throws<FlverReadException>(() => MapPixels.ReadDecoded("a_n.dds", path, w, h)).Kind);
        }
    }
}
