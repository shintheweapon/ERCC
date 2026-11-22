using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: the three rows of a normal map and their verdicts.</summary>
public class MapCheckTests
{
    /// <summary>A layout reading with <paramref name="agreeing"/> of <paramref name="tested"/> tiles reading as the map does.</summary>
    static LayoutResult Reading(string outcome, double directx, double swapped, int tested, int agreeing)
    {
        var tiles = LayoutTest.Outcomes.ToDictionary(o => o, _ => 0);
        tiles[LayoutTest.Skipped] = 0;
        if (outcome != LayoutTest.Untestable)
        {
            tiles[outcome] = agreeing;
            tiles[outcome == "directx+" ? "directx-" : "directx+"] = tested - agreeing;
        }
        return new LayoutResult(directx, swapped, outcome, tiles);
    }

    static CheckResult Layout(string outcome, double margin = 0.5, int tested = 20, int agreeing = 20) =>
        LayoutCheck.Run("a_n.dds", outcome.StartsWith("directx")
            ? Reading(outcome, outcome.EndsWith('+') ? 0.1 + margin : -(0.1 + margin), 0.1, tested, agreeing)
            : Reading(outcome, 0.1, outcome.EndsWith('+') ? 0.1 + margin : -(0.1 + margin), tested, agreeing));

    [Fact]
    public void DirectXIsPassWithItsNumbers()
    {
        var r = Layout("directx+", 0.5, 20, 19);
        Assert.Equal(("a_n.dds", 0, LayoutCheck.Id, Verdict.Pass, (Confidence?)Confidence.High, "layout.directx"),
            (r.File, r.Mesh, r.CheckId, r.Verdict, r.Confidence, r.DetailKey));
        Assert.Equal(0.6, r.Numbers["directx"], 12);
        Assert.Equal(0.1, r.Numbers["swapped"]);
        Assert.Equal(20, r.Numbers["tiles"]);
        Assert.Equal(0.95, r.Numbers["agree"]);
    }

    [Theory]
    [InlineData(1, Confidence.Low)]
    [InlineData(2, Confidence.Medium)]
    [InlineData(7, Confidence.Medium)]
    [InlineData(8, Confidence.High)]
    public void TilesTestedCapTheConfidence(int tested, Confidence expected) =>
        Assert.Equal(expected, Layout("directx+", 0.5, tested, tested).Confidence);

    [Theory]
    [InlineData(0.0499, Confidence.Low)]
    [InlineData(0.05, Confidence.Medium)]
    [InlineData(0.0999, Confidence.Medium)]
    [InlineData(0.1, Confidence.High)]
    public void TheMarginCapsTheConfidence(double margin, Confidence expected) =>
        Assert.Equal(expected, Layout("directx+", margin).Confidence);

    [Theory]
    [InlineData(14, Confidence.Low)]
    [InlineData(15, Confidence.Medium)]
    [InlineData(17, Confidence.Medium)]
    [InlineData(18, Confidence.High)]
    public void TilesAgreeingCapTheConfidence(int agreeing, Confidence expected) =>
        Assert.Equal(expected, Layout("directx+", 0.5, 20, agreeing).Confidence);

    [Theory]
    [InlineData("directx-", "layout.green_inverted")]
    [InlineData("swapped+", "layout.swapped")]
    [InlineData("swapped-", "layout.swapped_inverted")]
    public void AStrongWrongLayoutIsFailAtMostMedium(string outcome, string key)
    {
        var r = Layout(outcome, 0.1, 20, 18);
        Assert.Equal((Verdict.Fail, (Confidence?)Confidence.Medium, key), (r.Verdict, r.Confidence, r.DetailKey));
    }

    [Fact]
    public void AStrongFailKeepsALowerCap() => Assert.Equal(Confidence.Low, Layout("directx-", 0.5, 1, 1).Confidence);

    [Theory]
    [InlineData(0.0999, 20)]
    [InlineData(0.5, 17)]
    public void AWeakWrongLayoutIsNeedUserReviewLow(double margin, int agreeing)
    {
        var r = Layout("directx-", margin, 20, agreeing);
        Assert.Equal((Verdict.Review, (Confidence?)Confidence.Low, "layout.green_inverted"), (r.Verdict, r.Confidence, r.DetailKey));
    }

    [Fact]
    public void AnUntestableMapIsInconclusive()
    {
        var r = LayoutCheck.Run("a_n.dds", Reading(LayoutTest.Untestable, double.NaN, double.NaN, 0, 0));
        Assert.Equal((Verdict.Inconclusive, (Confidence?)null, "layout.untestable"), (r.Verdict, r.Confidence, r.DetailKey));
        Assert.DoesNotContain(r.Numbers.Values, double.IsNaN);
    }

    [Theory]
    [InlineData(-0.3, -0.3)]
    [InlineData(-0.09922928989503674, -0.09922928989503672)]
    [InlineData(0.5, -0.5000000000001)]
    public void PairingsThatTieAreInconclusive(double directx, double swapped)
    {
        var r = LayoutCheck.Run("a_n.dds", Reading("directx-", directx, swapped, 4, 4));
        Assert.Equal((Verdict.Inconclusive, (Confidence?)null, "layout.tie"), (r.Verdict, r.Confidence, r.DetailKey));
    }

    [Fact]
    public void JustOutsideATieIsRead() =>
        Assert.Equal("layout.green_inverted", LayoutCheck.Run("a_n.dds", Reading("directx-", -0.3, -0.29999999999, 4, 4)).DetailKey);

    /// <summary>A map whose red equals its green, as one game map's does, ties: not a reading of either layout.</summary>
    [Fact]
    public void AMapWithRedEqualToGreenIsATie()
    {
        var map = Synthetic.Map("directx+", 512, 512, 8);
        var same = new MapPixels(512, 512, map.Red, (ushort[])map.Red.Clone());
        Assert.Equal("layout.tie", LayoutCheck.Run("a_n.dds", LayoutTest.TestMap(same)).DetailKey);
    }

    static MapRead Dds(int dxgi, MapPixels? pixels = null) =>
        new("a_n.dds", false, DdsFormats.Dxgi[dxgi].Name, new DdsInfo(4, 4, 1, true, dxgi, DdsFormats.Dxgi[dxgi]), pixels, "H");

    [Fact]
    public void ADdsGivesInfoNamingItsFormat()
    {
        var r = DdsFormatCheck.Run(Dds(98));
        Assert.Equal((DdsFormatCheck.Id, Verdict.Info, (Confidence?)null, "dds_format.dds"), (r.CheckId, r.Verdict, r.Confidence, r.DetailKey));
        Assert.Equal("BC7_UNORM", r.Words["format"]);
        Assert.Contains("BC7_UNORM", Text.Detail(r, Text.English));
        Assert.Contains("BC7_UNORM", Text.Detail(r, Text.Chinese));
    }

    [Fact]
    public void AnSrgbDdsIsFailAtMostMedium()
    {
        var r = DdsFormatCheck.Run(Dds(99));
        Assert.Equal((Verdict.Fail, (Confidence?)Confidence.Medium, "dds_format.srgb", "BC7_UNORM_SRGB"), (r.Verdict, r.Confidence, r.DetailKey, r.Words["format"]));
    }

    [Fact]
    public void ASignedDdsIsInconclusiveAndAlone()
    {
        var read = Dds(84);
        var r = DdsFormatCheck.Run(read);
        Assert.Equal((Verdict.Inconclusive, (Confidence?)null, "dds_format.signed"), (r.Verdict, r.Confidence, r.DetailKey));
        Assert.Equal(new[] { DdsFormatCheck.Id }, MapChecks.Run(read).Select(c => c.CheckId));
    }

    [Theory]
    [InlineData("a_n.png", "B8G8R8A8_UNORM", "PNG", 8)]
    [InlineData("a_n.png", "R16G16B16A16_UNORM", "PNG", 16)]
    [InlineData("a_n.tga", "R8G8B8A8_UNORM", "TGA", 8)]
    [InlineData("a_n.tiff", "R16G16B16A16_UNORM", "TIFF", 16)]
    [InlineData("a_n.png", "R8_UNORM", "PNG", 8)]
    public void AnImageGivesInfoWithItsTypeAndBitDepth(string name, string format, string type, int bits)
    {
        var r = DdsFormatCheck.Run(new MapRead(name, true, format, null, null, "H"));
        Assert.Equal((Verdict.Info, "dds_format.image", type, format), (r.Verdict, r.DetailKey, r.Words["type"], r.Words["format"]));
        Assert.Equal(bits, r.Numbers["bits"]);
    }

    [Theory]
    [InlineData(0.6, 0.05, true)]
    [InlineData(0.5999, 0.05, false)]
    [InlineData(0.6, 0.0499, false)]
    [InlineData(double.NaN, 0.05, true)]
    [InlineData(double.NaN, 0.0499, false)]
    [InlineData(-0.9, 0.5, false)]
    public void RedAndGreenMovingTogetherInATiltedMapLooksLikeColour(double correlation, double tilt, bool flagged) =>
        Assert.Equal(flagged, NormalLikeCheck.LooksLikeColour(correlation, tilt));

    [Fact]
    public void TheMeasuresAreTheCorrelationAndTheMeanTilt()
    {
        var (correlation, tilt) = NormalLikeCheck.Measure(LayoutTestTests.Map8(2, 1, (x, _) => (x * 255, x * 255)));
        Assert.Equal(1.0, correlation, 12);
        Assert.Equal(Math.Sqrt(2), tilt, 12);
        var (flat, flatTilt) = NormalLikeCheck.Measure(LayoutTestTests.Map8(3, 3, (_, _) => (128, 128)));
        Assert.True(double.IsNaN(flat));
        Assert.True(flatTilt < 0.01);
    }

    [Fact]
    public void ANormalMapPassesAndAColourMapNeedsReview()
    {
        var normal = NormalLikeCheck.Run("a_n.dds", Synthetic.Map("directx+", 256, 256, 8));
        Assert.Equal((NormalLikeCheck.Id, Verdict.Pass, "normal_like.yes"), (normal.CheckId, normal.Verdict, normal.DetailKey));
        var colour = NormalLikeCheck.Run("a_n.dds", LayoutTestTests.Map8(64, 64, (x, y) => (x * 4, x * 4 + y / 16)));
        Assert.Equal((Verdict.Review, (Confidence?)Confidence.Low, "normal_like.colour"), (colour.Verdict, colour.Confidence, colour.DetailKey));
        Assert.True(colour.Numbers["correlation"] >= 0.6);
    }

    [Fact]
    public void AMapGivesItsThreeRowsInOrderAtMesh0()
    {
        var rows = MapChecks.Run(Dds(98, Synthetic.Map("directx+", 256, 256, 8)));
        Assert.Equal(new[] { LayoutCheck.Id, DdsFormatCheck.Id, NormalLikeCheck.Id }, rows.Select(r => r.CheckId));
        Assert.All(rows, r => Assert.Equal(("a_n.dds", 0), (r.File, r.Mesh)));
        Assert.Equal(Verdict.Pass, rows[0].Verdict);
    }

    [Fact]
    public void EveryMapDetailHasTextInBothLanguages()
    {
        foreach (var key in new[] { "layout.directx", "layout.green_inverted", "layout.swapped", "layout.swapped_inverted", "layout.untestable", "layout.tie",
                     "dds_format.dds", "dds_format.srgb", "dds_format.signed", "dds_format.image", "dds_format.image_format", "normal_like.yes", "normal_like.flat", "normal_like.colour", "normal_like.one_flat",
                     "check.layout", "check.dds_format", "check.normal_like" })
            foreach (var culture in new[] { Text.English, Text.Chinese })
                Assert.NotEqual(key, Text.Get(key, culture));
    }
}
