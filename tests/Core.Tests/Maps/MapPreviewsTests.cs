using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5c part 5: a map read for the lit preview. The maps are commit A's raised bump, written as DDS files the fake
/// texconv decodes exactly; expected pictures come from the bump itself (a fixed map lights as the bump does) or from
/// geometry (a green-inverted bump is dark on its top left), not from the code under test.
/// </summary>
public sealed class MapPreviewsTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_preview_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>The bump as a DDS, its green inverted when asked (as an OpenGL map is).</summary>
    static byte[] BumpDds(int side, bool greenInverted)
    {
        var bump = MapShading.Bump(side);
        return DdsBytes.R16(side, side, (x, y) =>
        {
            ushort g = bump.Green[y * side + x];
            return (bump.Red[y * side + x], greenInverted ? (ushort)(65535 - g) : g);
        });
    }

    static double Mean(byte[] lit, int side, int x0, int y0, int x1, int y1)
    {
        double sum = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                sum += lit[y * side + x];
        return sum / ((x1 - x0) * (y1 - y0));
    }

    [Fact]
    public void AGreenInvertedMapGivesItsPictureAndThePictureAfterItsFix()
    {
        const int side = 64;
        var bytes = BumpDds(side, greenInverted: true);
        var preview = MapPreviews.Make(Write("a_n.dds", bytes), new FakeCodec(), "directx-");
        Assert.Null(preview.Unread);
        Assert.Equal((side, side), (preview.Width, preview.Height));
        Assert.Equal(ContentHash.Of(bytes), preview.ContentHash);
        // After the fix, the map is the bump again, so it lights as the bump does.
        Assert.Equal(MapShading.Light(MapShading.Bump(side)), preview.AsFixed);
        // As it is, the green-inverted bump faces away from the light on its top half: darker top left than bottom left.
        var asIs = preview.AsIs!;
        double topLeft = Mean(asIs, side, 8, 8, 24, 24), bottomLeft = Mean(asIs, side, 8, 40, 24, 56);
        Assert.True(bottomLeft > topLeft + 20, $"top left {topLeft:F1}, bottom left {bottomLeft:F1}");
    }

    [Fact]
    public void WithNoFixAskedThereIsOnePicture()
    {
        const int side = 64;
        var preview = MapPreviews.Make(Write("a_n.dds", BumpDds(side, greenInverted: false)), new FakeCodec(), null);
        Assert.Equal(MapShading.Light(MapShading.Bump(side)), preview.AsIs);
        Assert.Null(preview.AsFixed);
        Assert.Null(preview.SignedFormat);
    }

    [Fact]
    public void AMapLongerThan2048IsShrunkBeforeItIsLit()
    {
        // The zoom (commit 2) keeps detail up to 2048 on the longer side: 4096 x 16 averages in blocks of 2, 2048 x 8.
        var preview = MapPreviews.Make(Write("a_n.dds", DdsBytes.R16(4096, 16, (_, _) => (32768, 32768))), new FakeCodec(), "directx-");
        Assert.Equal((2048, 8), (preview.Width, preview.Height));
        Assert.Equal(2048 * 8, preview.AsIs!.Length);
        Assert.Equal(2048 * 8, preview.AsFixed!.Length);
        // A flat map lights to 163 (commit A's tests), fixed or not.
        Assert.All(preview.AsIs, b => Assert.Equal(163, b));
    }

    [Fact]
    public void AMapOf2048KeepsItsSize()
    {
        // The longest the game's maps run, but for one 4096 x 128 strip.
        var preview = MapPreviews.Make(Write("a_n.dds", DdsBytes.R16(2048, 4, (_, _) => (32768, 32768))), new FakeCodec(), null);
        Assert.Equal((2048, 4), (preview.Width, preview.Height));
    }

    [Fact]
    public void ASignedDdsIsNotDecodedAndSaysItsFormat()
    {
        var texconv = new FakeTexconv();
        var preview = MapPreviews.Make(Write("a_n.dds", DdsBytes.Dx10(4, 4, dxgi: 84)), texconv, null);
        Assert.Empty(texconv.Calls);
        Assert.Equal("BC5_SNORM", preview.SignedFormat);
        Assert.Null(preview.AsIs);
        Assert.Null(preview.Unread);
        Assert.NotNull(preview.ContentHash);
    }

    [Fact]
    public void WithoutTexconvItSaysWhy()
    {
        var preview = MapPreviews.Make(Write("a_n.dds", BumpDds(8, false)), null, null, "set texconv");
        Assert.Equal((ReadErrorKind?)ReadErrorKind.NoTexconv, preview.Unread?.ReadErrorKind);
        Assert.Equal("set texconv", preview.Unread!.ReadError);
        Assert.Null(preview.AsIs);
        Assert.Null(preview.ContentHash);
    }

    [Fact]
    public void AMissingFileAndAFailedDecodeSayWhyAndThrowNothing()
    {
        var missing = MapPreviews.Make(Path.Combine(folder, "gone_n.dds"), new FakeCodec(), null);
        Assert.Equal((ReadErrorKind?)ReadErrorKind.NotFound, missing.Unread?.ReadErrorKind);
        var codec = new FakeCodec { Interfere = (call, _) => call == "decode" ? new TexconvResult(1, "reading x FAILED (88982F50: x)", false) : null };
        var failed = MapPreviews.Make(Write("b_n.dds", BumpDds(8, false)), codec, null);
        Assert.Equal((ReadErrorKind?)ReadErrorKind.NotImage, failed.Unread?.ReadErrorKind);
    }

    [Fact]
    public void AnOutcomeNoFixUndoesIsRefused() =>
        Assert.Throws<ArgumentException>(() => MapPreviews.Make(Write("a_n.dds", BumpDds(8, false)), new FakeCodec(), "directx+"));
}
