using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b: every level and channel of texconv's R16 output, for the fixes.</summary>
public sealed class MapImageTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapimage_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static (ushort, ushort, ushort, ushort) Pixel(int level, int x, int y) =>
        ((ushort)(level * 1000 + x), (ushort)(65535 - y * 7 - level), (ushort)(x * 31 + y), (ushort)(level * 3 + 1));

    string Write(byte[] bytes)
    {
        string path = Path.Combine(folder, "out.dds");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Theory]
    [InlineData(8, 4, 4)]
    [InlineData(5, 3, 3)]
    [InlineData(16, 16, 1)]
    [InlineData(16, 16, 2)]
    public void EveryLevelAndChannelIsRead(int width, int height, int mips)
    {
        var image = MapImage.ReadDecoded("a_n.dds", Write(DdsBytes.R16Levels(width, height, mips, Pixel)), width, height, mips);
        Assert.Equal(mips, image.Levels.Count);
        for (int level = 0; level < mips; level++)
        {
            var l = image.Levels[level];
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            Assert.Equal((w, h), (l.Width, l.Height));
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    Assert.Equal(Pixel(level, x, y), (l.Red[y * w + x], l.Green[y * w + x], l.Blue[y * w + x], l.Alpha[y * w + x]));
        }
    }

    [Fact]
    public void AFileCutShortIsTexconvFailed()
    {
        var e = Assert.Throws<FlverReadException>(() =>
            MapImage.ReadDecoded("a_n.dds", Write(DdsBytes.R16Levels(8, 8, 4, Pixel, shortBy: 1)), 8, 8, 4));
        Assert.Equal(ReadErrorKind.TexconvFailed, e.Kind);
    }

    [Theory]
    [InlineData(8, 8, 3)]
    [InlineData(8, 4, 4)]
    [InlineData(4, 8, 4)]
    public void AnotherSizeOrLevelCountIsTexconvFailed(int width, int height, int mips)
    {
        var e = Assert.Throws<FlverReadException>(() =>
            MapImage.ReadDecoded("a_n.dds", Write(DdsBytes.R16Levels(8, 8, 4, Pixel)), width, height, mips));
        Assert.Equal(ReadErrorKind.TexconvFailed, e.Kind);
    }

    [Fact]
    public void AnotherFormatIsTexconvFailed()
    {
        var e = Assert.Throws<FlverReadException>(() =>
            MapImage.ReadDecoded("a_n.dds", Write(DdsBytes.Rgba32WithMips(8, 8, (_, _, _) => (1, 2, 3, 4))), 8, 8, 4));
        Assert.Equal(ReadErrorKind.TexconvFailed, e.Kind);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2048, 2048, 12)]
    [InlineData(64, 32, 7)]
    [InlineData(5, 3, 3)]
    public void AFullChainCountsEveryHalving(int width, int height, int levels) =>
        Assert.Equal(levels, MapImage.FullChain(width, height));
}
