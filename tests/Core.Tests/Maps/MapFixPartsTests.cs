using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b part 2: the map fix runner's parts, each on its own.</summary>
public sealed class MapFixPartsTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapparts_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static int Sample(int x, int y, int c) => (x * 7 + y * 3 + c * 50) % 256;

    // ImageChannels: every kind the hand-made images cover, and headers it can't read.

    [Theory]
    [InlineData("a.png", 3, 8, ImageLayout.Rgb)]
    [InlineData("a.png", 4, 8, ImageLayout.Rgba)]
    [InlineData("a.png", 3, 16, ImageLayout.Rgb)]
    [InlineData("a.png", 4, 16, ImageLayout.Rgba)]
    [InlineData("a.png", 1, 8, ImageLayout.Grey)]
    [InlineData("a.png", 2, 8, ImageLayout.GreyAlpha)]
    [InlineData("a.png", 1, 16, ImageLayout.Grey)]
    public void APngsChannelsComeFromItsHeader(string name, int channels, int bits, ImageLayout layout) =>
        Assert.Equal(new ImageChannelsInfo(layout, bits), ImageChannels.Read(name, ImageBytes.Png(5, 3, channels, bits, Sample)));

    [Fact]
    public void APalettePngIsPalette() =>
        Assert.Equal(new ImageChannelsInfo(ImageLayout.Palette, 8), ImageChannels.Read("a.png", ImageBytes.PalettePng(5, 3, (x, y) => (x, y))));

    [Theory]
    [InlineData(3, false, ImageLayout.Rgb)]
    [InlineData(4, false, ImageLayout.Rgba)]
    [InlineData(3, true, ImageLayout.Rgb)]
    public void ATgasChannelsComeFromItsHeader(int channels, bool rle, ImageLayout layout) =>
        Assert.Equal(new ImageChannelsInfo(layout, 8), ImageChannels.Read("a.TGA", ImageBytes.Tga(5, 3, channels, Sample, rle)));

    [Theory]
    [InlineData("a.tif", 3, ImageLayout.Rgb)]
    [InlineData("a.tiff", 4, ImageLayout.Rgba)]
    public void ATifsChannelsComeFromItsHeader(string name, int channels, ImageLayout layout) =>
        Assert.Equal(new ImageChannelsInfo(layout, 8), ImageChannels.Read(name, ImageBytes.Tif(5, 3, channels, Sample)));

    /// <summary>
    /// A TIF whose header stores its values as LONG: BitsPerSample's three or four values at an offset, Photometric's and
    /// SamplesPerPixel's one value in the entry (2026-11-23 review, bug 10). Before, BitsPerSample read as its offset.
    /// </summary>
    [Theory]
    [InlineData(3, ImageLayout.Rgb)]
    [InlineData(4, ImageLayout.Rgba)]
    public void ATifWithLongValuesReadsItsBitsNotTheirOffset(int channels, ImageLayout layout) =>
        Assert.Equal(new ImageChannelsInfo(layout, 8), ImageChannels.Read("a.tif", ImageBytes.Tif(5, 3, channels, Sample, longValues: true)));

    [Theory]
    [InlineData("a.png", 10)]
    [InlineData("a.tga", 5)]
    [InlineData("a.tif", 6)]
    [InlineData("a.dds", 200)]
    public void AHeaderCutShortOrUnknownGivesNull(string name, int length)
    {
        var bytes = name.EndsWith(".tga") ? ImageBytes.Tga(5, 3, 3, Sample) : name.EndsWith(".png") ? ImageBytes.Png(5, 3, 3, 8, Sample) : ImageBytes.Tif(5, 3, 3, Sample);
        Assert.Null(ImageChannels.Read(name, bytes[..Math.Min(length, bytes.Length)]));
    }

    // MapFixChoice.

    static CheckResult Row(string check, Verdict verdict, Confidence? confidence, string key) =>
        new("a_n.dds", 0, check, verdict, confidence, key, new Dictionary<string, double>());

    [Theory]
    [InlineData("layout.green_inverted", Verdict.Fail, true)]
    [InlineData("layout.swapped", Verdict.Review, true)]
    [InlineData("layout.swapped_inverted", Verdict.Fail, true)]
    [InlineData("dds_format.srgb", Verdict.Fail, true)]
    [InlineData("layout.directx", Verdict.Pass, false)]
    [InlineData("layout.tie", Verdict.Inconclusive, false)]
    [InlineData("layout.untestable", Verdict.Inconclusive, false)]
    [InlineData("dds_format.signed", Verdict.Inconclusive, false)]
    [InlineData("dds_format.dds", Verdict.Info, false)]
    [InlineData("normal_like.colour", Verdict.Review, false)]
    public void OnlyAWrongLayoutAndSrgbHaveAFix(string key, Verdict verdict, bool fixable) =>
        Assert.Equal(fixable, MapFixChoice.IsFixable(Row(key.Split('.')[0], verdict, Confidence.Medium, key)));

    [Fact]
    public void EveryLayoutFixAsksFirstAndSrgbDoesnt()
    {
        var rows = new[]
        {
            Row("layout", Verdict.Fail, Confidence.Medium, "layout.green_inverted"),
            Row("dds_format", Verdict.Fail, Confidence.Medium, "dds_format.srgb"),
        };
        var unconfirmed = MapFixChoice.Choose(rows, "failing", null, confirmLayout: false);
        Assert.Equal(new[] { "dds_format" }, unconfirmed.Chosen);
        Assert.Equal("layout", Assert.Single(unconfirmed.Unconfirmed).CheckId);
        var confirmed = MapFixChoice.Choose(rows, "failing", null, confirmLayout: true);
        Assert.Equal(new[] { "layout", "dds_format" }, confirmed.Chosen);
        Assert.Empty(confirmed.Unconfirmed);
    }

    [Fact]
    public void ALowLayoutRowAsksFirstLikeAMediumOne()
    {
        var low = new[] { Row("layout", Verdict.Review, Confidence.Low, "layout.swapped") };
        Assert.Empty(MapFixChoice.Choose(low, "all", null, confirmLayout: false).Chosen);
        Assert.Equal(new[] { "layout" }, MapFixChoice.Choose(low, "all", null, confirmLayout: true).Chosen);
    }

    [Fact]
    public void TheRuleAndChecksDecide()
    {
        var rows = new[]
        {
            Row("layout", Verdict.Review, Confidence.Low, "layout.swapped"),
            Row("dds_format", Verdict.Fail, Confidence.Medium, "dds_format.srgb"),
        };
        Assert.Equal(new[] { "dds_format" }, MapFixChoice.Choose(rows, "failing", null, true).Chosen);
        Assert.Equal(new[] { "layout", "dds_format" }, MapFixChoice.Choose(rows, "all", null, true).Chosen);
        Assert.Equal(new[] { "layout" }, MapFixChoice.Choose(rows, "all", new[] { "layout" }, true).Chosen);
        Assert.Empty(MapFixChoice.Choose(rows, "clear", null, true).Chosen);
    }

    [Fact]
    public void TwoRowsOfOneCheckGiveOneChoice()
    {
        var rows = new[]
        {
            Row("dds_format", Verdict.Fail, Confidence.Medium, "dds_format.srgb"),
            Row("dds_format", Verdict.Fail, Confidence.Medium, "dds_format.srgb"),
        };
        Assert.Equal(new[] { "dds_format" }, MapFixChoice.Split(rows, false).Chosen);
    }

    [Theory]
    [InlineData("layout.directx", "directx+")]
    [InlineData("layout.green_inverted", "directx-")]
    [InlineData("layout.swapped", "swapped+")]
    [InlineData("layout.swapped_inverted", "swapped-")]
    [InlineData("layout.tie", "tie")]
    [InlineData("layout.untestable", "untestable")]
    [InlineData("dds_format.srgb", null)]
    public void EachLayoutKeyHasItsOutcome(string key, string? outcome) => Assert.Equal(outcome, MapFixChoice.Outcome(key));

    // MapSourceCompare.

    [Fact]
    public void TwoThatAgreeHaveNoDifference() =>
        Assert.Empty(MapSourceCompare.Differences(Row("layout", Verdict.Fail, Confidence.Medium, "layout.green_inverted"),
            Row("layout", Verdict.Review, Confidence.Low, "layout.green_inverted"), (64, 32), (64, 32)));

    [Fact]
    public void EveryDifferenceIsNamed()
    {
        var both = MapSourceCompare.Differences(Row("layout", Verdict.Pass, Confidence.Medium, "layout.directx"),
            Row("layout", Verdict.Fail, Confidence.Medium, "layout.green_inverted"), (2048, 2048), (4096, 4096));
        Assert.Equal(new[]
        {
            "layout: the image reads as green inverted, the DDS as DirectX",
            "size: the image is 4,096 x 4,096, the DDS is 2,048 x 2,048",
        }, both);
    }

    [Fact]
    public void AReadingAgainstAnInconclusiveOneDiffers() =>
        Assert.Single(MapSourceCompare.Differences(Row("layout", Verdict.Inconclusive, null, "layout.tie"),
            Row("layout", Verdict.Fail, Confidence.Medium, "layout.swapped"), (8, 8), (8, 8)));

    [Fact]
    public void ASizeDifferenceInOneSideCounts() =>
        Assert.Equal(new[] { "size: the image is 64 x 64, the DDS is 64 x 32" },
            MapSourceCompare.Differences(null, null, (64, 32), (64, 64)));

    // MapVerify.

    string Decoded(MapImage image)
    {
        string path = Path.Combine(folder, $"d{Guid.NewGuid():N}.dds");
        File.WriteAllBytes(path, FakeCodec.R16(image));
        return path;
    }

    [Fact]
    public void ExactPassesTheSameValuesAndNamesTheFirstDifference()
    {
        var image = MapTransformTests.Image("directx+", 64, 32, 8);
        Assert.Null(MapVerify.Exact(image, Decoded(image), v => v));
        var changed = new MapImage(image.Levels.Select((l, i) => i == 2 ? l with { Blue = l.Blue.Select((v, p) => p == 3 ? (ushort)(v ^ 1) : v).ToArray() } : l).ToList());
        Assert.Contains("level 2", MapVerify.Exact(image, Decoded(changed), v => v));
    }

    [Fact]
    public void ExactRefusesTooFewLevelsOrAnotherSize()
    {
        var image = MapTransformTests.Image("directx+", 64, 32, 8);
        Assert.NotNull(MapVerify.Exact(image, Decoded(new MapImage(image.Levels.Take(2).ToList())), v => v));
        Assert.NotNull(MapVerify.Exact(image, Decoded(MapTransformTests.Image("directx+", 32, 32, 8)), v => v));
    }

    [Fact]
    public void Exact32BppComparesTheStoredBytes()
    {
        var sixteen = MapTransformTests.Image("directx+", 64, 32, 16);
        var stored = new MapImage(sixteen.Levels.Select(l => new MapLevel(l.Width, l.Height,
            Array.ConvertAll(l.Red, v => (ushort)(DdsWriter.To8(v) * 257)), Array.ConvertAll(l.Green, v => (ushort)(DdsWriter.To8(v) * 257)),
            Array.ConvertAll(l.Blue, v => (ushort)(DdsWriter.To8(v) * 257)), Array.ConvertAll(l.Alpha, v => (ushort)(DdsWriter.To8(v) * 257)))).ToList());
        Assert.Null(MapVerify.Exact(sixteen, Decoded(stored), v => (ushort)(DdsWriter.To8(v) * 257)));
        Assert.NotNull(MapVerify.Exact(sixteen, Decoded(stored), v => v));
    }

    /// <summary>A noise of n 8-bit steps on every other value gives a mean of n / 2 and a 99th percentile of n.</summary>
    static MapImage Noisy(MapImage image, Func<int, int> stepsAtLevel) =>
        new(image.Levels.Select((l, level) =>
        {
            ushort[] Add(ushort[] c) => c.Select((v, p) => (ushort)Math.Clamp(v + (p % 2 == 0 ? stepsAtLevel(level) * 257 : 0), 0, 65535)).ToArray();
            return new MapLevel(l.Width, l.Height, Add(l.Red), Add(l.Green), Add(l.Blue), Add(l.Alpha));
        }).ToList());

    static MapImage Mid(int width, int height, int levels) =>
        new(Enumerable.Range(0, levels).Select(level =>
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            ushort[] C() => Enumerable.Repeat((ushort)(128 * 257), w * h).ToArray();
            return new MapLevel(w, h, C(), C(), C(), C());
        }).ToList());

    [Theory]
    [InlineData(7, 0, true)]   // top mean 3.5, p99 7
    [InlineData(8, 0, false)]  // top mean 4 > 3.5
    [InlineData(0, 18, true)]  // smaller levels mean 9
    [InlineData(0, 19, false)] // smaller levels mean 9.5 > 9
    public void Bc7MeanLimits(int topSteps, int otherSteps, bool passes)
    {
        var image = Mid(64, 64, 3);
        var (why, top) = MapVerify.WithinBc7(image, Decoded(Noisy(image, level => level == 0 ? topSteps : otherSteps)));
        Assert.Equal(passes, why == null);
        if (passes)
            Assert.Equal(topSteps / 2.0, top!.Mean, 9);
    }

    /// <summary>The 99th percentile: 2% of the top level's values off by n steps, the rest exact.</summary>
    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void Bc7PercentileLimit(int steps, bool passes)
    {
        var image = Mid(100, 100, 1);
        var l = image.Levels[0];
        ushort[] Off(ushort[] c) => c.Select((v, p) => p % 50 == 0 ? (ushort)(v + steps * 257) : v).ToArray();
        var off = new MapImage(new[] { new MapLevel(l.Width, l.Height, Off(l.Red), Off(l.Green), Off(l.Blue), Off(l.Alpha)) });
        var (why, top) = MapVerify.WithinBc7(image, Decoded(off));
        Assert.Equal(passes, why == null);
        if (passes)
            Assert.Equal(steps, top!.P99);
    }

    [Theory]
    [InlineData("directx+", "directx-", true)]
    [InlineData("directx-", "directx-", false)]
    [InlineData("swapped+", "directx+", false)]
    public void TheNewTopLevelMustReadDirectX(string reads, string madeFrom, bool passes)
    {
        var image = MapTransformTests.Image(reads, 512, 256, 8, levels: 1);
        Assert.Equal(passes, MapVerify.Layout(Decoded(image), 512, 256, madeFrom) == null);
    }

    [Fact]
    public void TheSameInconclusiveReadingPasses()
    {
        var flat = Mid(512, 256, 1);
        Assert.Null(MapVerify.Layout(Decoded(flat), 512, 256, "untestable"));
        Assert.NotNull(MapVerify.Layout(Decoded(flat), 512, 256, "directx-"));
    }

    [Fact]
    public void ARelabelChangesOnlyTheFormatNumber()
    {
        var original = FakeCodec.Srgb32(MapTransformTests.Image("directx+", 8, 8, 8));
        var info = DdsHeader.Read("a.dds", original);
        var relabelled = DdsHeader.AsUnorm(original, info);
        Assert.Null(MapVerify.Relabelled(original, relabelled));
        var other = (byte[])relabelled.Clone();
        other[200] ^= 1;
        Assert.NotNull(MapVerify.Relabelled(original, other));
        Assert.NotNull(MapVerify.Relabelled(original, original));
    }
}
