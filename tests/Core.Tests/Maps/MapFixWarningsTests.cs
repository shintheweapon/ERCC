using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5b part 3: the warnings' rule (<see cref="MapFixWarnings"/>) against what the runner does, on every route and
/// every refusal known before texconv, so the command line's text and the window's dialogs never warn about a map the
/// runner then refuses, or miss one it re-encodes.
/// </summary>
public sealed class MapFixWarningsTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapwarn_{Guid.NewGuid():N}")).FullName;
    static readonly DateTime Started = new(2026, 11, 20, 12, 0, 0);
    static readonly MapWriteOptions Rgba32 = MapWriteOptions.Default, Bc7 = new(MapWriteOptions.Bc7, MapWriteOptions.Cpu);

    public void Dispose() => Directory.Delete(folder, true);

    static MapImage Directx(int w = 512, int h = 256, int levels = 10) => MapTransformTests.Image("directx+", w, h, 8, levels);

    static MapImage Wrong(MapImage image) => MapTransform.InvertGreen(image);

    static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    /// <summary>
    /// One case: its name, the request, the image channels the runner is told, the headers the rule reads, and the
    /// runner's report for the requested file it is built to reach (so each case is known to test what it is named for).
    /// </summary>
    sealed record Case(string Name, MapFixRequest Request, ImageChannelsInfo? Channels, MapHeaders Headers, FileFixStatus Status, string? Kind = null);

    MapFixRequest Request(string path, ITexconv codec, bool confirm)
    {
        var outcome = MapFiles.Check(path, codec);
        Assert.Null(outcome.ReadError);
        var choice = MapFixChoice.Choose(outcome.Results, "all", null, confirm);
        return new MapFixRequest(path, outcome.ContentHash!, outcome.Results, choice.Chosen) { ConfirmLayout = confirm };
    }

    MapFixSource Source(string path, ITexconv codec, bool confirm)
    {
        var r = Request(path, codec, confirm);
        return new MapFixSource(r.Path, r.ContentHash, r.Results, r.Chosen);
    }

    IEnumerable<Case> Cases(FakeCodec codec)
    {
        int n = 0;
        string Dir() => Directory.CreateDirectory(Path.Combine(folder, $"c{++n:D2}")).FullName;
        string Dds(MapImage image, Func<MapImage, byte[]>? as_ = null) => WriteIn(Dir(), "a_n.dds", (as_ ?? Dds32)(image));
        (string Dds, string Image) Pair(MapImage dds, MapImage image)
        {
            string dir = Dir();
            return (WriteIn(dir, "a_n.dds", Dds32(dds)), WriteIn(dir, "a_n.png", FakeCodec.R16(image)));
        }
        var rgb8 = new ImageChannelsInfo(ImageLayout.Rgb, 8);
        var dds512 = new MapHeaders((512, 256));
        MapHeaders WithSource(int w = 512, int h = 256, ImageChannelsInfo? channels = null) => new((512, 256), channels ?? rgb8, (w, h));

        var wrong = Dds(Wrong(Directx()));
        yield return new("DDS-only, wrong layout", Request(wrong, codec, true) with { DdsOnly = true }, rgb8, dds512, FileFixStatus.WouldWrite);
        yield return new("no source, no DDS-only", Request(wrong, codec, true), rgb8, dds512, FileFixStatus.Refused, FixKinds.NeedsSource);
        yield return new("layout not confirmed", Request(wrong, codec, false) with { DdsOnly = true }, rgb8, dds512, FileFixStatus.NothingToChange);
        var notNormal = Request(wrong, codec, true) with { DdsOnly = true };
        var rows = notNormal.Results.Select(r => r.CheckId == NormalLikeCheck.Id
            ? r with { Verdict = Verdict.Review, Confidence = Confidence.Low, DetailKey = "normal_like.colour" } : r).ToList();
        yield return new("may not be a normal map", notNormal with { Results = rows }, rgb8, dds512, FileFixStatus.Refused, FixKinds.NotNormal);
        yield return new("may not be a normal map, confirmed", notNormal with { Results = rows, ConfirmNotNormal = true }, rgb8, dds512, FileFixStatus.WouldWrite);
        var srgb = Dds(Directx(), FakeCodec.Srgb32);
        yield return new("sRGB only", Request(srgb, codec, true), rgb8, dds512, FileFixStatus.WouldWrite);
        var srgbWrong = Dds(Wrong(Directx()), FakeCodec.Srgb32);
        yield return new("sRGB and a wrong layout, DDS-only", Request(srgbWrong, codec, true) with { DdsOnly = true }, rgb8, dds512, FileFixStatus.WouldWrite);

        var agree = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)));
        yield return new("a pair that agrees", Request(agree.Dds, codec, true) with { Source = Source(agree.Image, codec, true) }, rgb8, WithSource(), FileFixStatus.WouldWrite);
        yield return new("a pair that agrees, not confirmed",
            Request(agree.Dds, codec, false) with { Source = Source(agree.Image, codec, false) }, rgb8, WithSource(), FileFixStatus.Refused, FixKinds.LayoutUnconfirmed);
        yield return new("a pair that agrees, 16-bit RGB", Request(agree.Dds, codec, true) with { Source = Source(agree.Image, codec, true) },
            new(ImageLayout.Rgb, 16), WithSource(channels: new(ImageLayout.Rgb, 16)), FileFixStatus.Refused, FixKinds.AlphaAdded);
        yield return new("a pair that agrees, 16-bit RGB accepted",
            Request(agree.Dds, codec, true) with { Source = Source(agree.Image, codec, true), AcceptAlpha = true },
            new(ImageLayout.Rgb, 16), WithSource(channels: new(ImageLayout.Rgb, 16)), FileFixStatus.WouldWrite);
        foreach (var layout in new[] { ImageLayout.Grey, ImageLayout.GreyAlpha, ImageLayout.Palette, ImageLayout.Other })
            yield return new($"a pair that agrees, {layout} image", Request(agree.Dds, codec, true) with { Source = Source(agree.Image, codec, true) },
                new(layout, 8), WithSource(channels: new(layout, 8)), FileFixStatus.Refused, layout switch { ImageLayout.Grey or ImageLayout.GreyAlpha => FixKinds.GreyWrite, ImageLayout.Palette => FixKinds.PaletteWrite, _ => FixKinds.ImageKind });
        yield return new("a pair that agrees, unreadable image header", Request(agree.Dds, codec, true) with { Source = Source(agree.Image, codec, true) },
            null, new MapHeaders((512, 256)), FileFixStatus.Refused, FixKinds.ImageKind);

        var fine = Pair(Directx(), Directx(levels: 1));
        var fineSrgbDir = Dir();
        string fineSrgb = WriteIn(fineSrgbDir, "a_n.dds", FakeCodec.Srgb32(Directx()));
        string fineSrgbImage = WriteIn(fineSrgbDir, "a_n.png", FakeCodec.R16(Directx(levels: 1)));
        yield return new("a pair, both right", Request(fine.Dds, codec, true) with { Source = Source(fine.Image, codec, true) }, rgb8, WithSource(), FileFixStatus.NothingToChange);
        yield return new("a pair, both right, the DDS sRGB",
            Request(fineSrgb, codec, true) with { Source = Source(fineSrgbImage, codec, true) }, rgb8, WithSource(), FileFixStatus.WouldWrite);

        var differ = Pair(Wrong(Directx()), Directx(levels: 1));
        var differRequest = Request(differ.Dds, codec, true) with { Source = Source(differ.Image, codec, true) };
        yield return new("a pair that differs, not chosen", differRequest, rgb8, WithSource(), FileFixStatus.Refused, FixKinds.SourceDiffers);
        yield return new("a pair that differs, the source chosen", differRequest with { Use = MapSourceChoice.Source }, rgb8, WithSource(), FileFixStatus.WouldWrite);
        yield return new("a pair that differs, the DDS chosen", differRequest with { Use = MapSourceChoice.Dds }, rgb8, WithSource(), FileFixStatus.WouldWrite);
        var sizes = Pair(Wrong(Directx()), Wrong(Directx(1024, 512, 1)));
        yield return new("a pair of two sizes, not chosen",
            Request(sizes.Dds, codec, true) with { Source = Source(sizes.Image, codec, true) }, rgb8, WithSource(1024, 512), FileFixStatus.Refused, FixKinds.SourceDiffers);
        yield return new("a pair of two sizes, the source chosen",
            Request(sizes.Dds, codec, true) with { Source = Source(sizes.Image, codec, true), Use = MapSourceChoice.Source }, rgb8, WithSource(1024, 512), FileFixStatus.WouldWrite);
        yield return new("a source that is the DDS itself",
            Request(wrong, codec, true) with { Source = Source(wrong, codec, true) }, rgb8, WithSource(), FileFixStatus.Refused, FixKinds.BadSource);

        string image = WriteIn(Dir(), "a_n.png", FakeCodec.R16(Wrong(Directx(levels: 1))));
        yield return new("an image named directly", Request(image, codec, true), rgb8, new MapHeaders((512, 256)), FileFixStatus.WouldWrite);
    }

    static string WriteIn(string dir, string name, byte[] bytes)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void TheRuleMatchesWhatTheRunnerDoesOnEveryRouteAndRefusal()
    {
        var setup = new FakeCodec();
        var differences = new List<string>();
        foreach (var c in Cases(setup).ToList())
        {
            var codec = new FakeCodec();
            var runner = new MapFixRunner(new DiskFileSystem(), codec, Started) { Channels = (_, _) => c.Channels };
            var reports = runner.Preview(c.Request, Bc7);
            var dds = reports.FirstOrDefault(r => r.Path == c.Request.Path);
            if ((dds?.Status, dds?.Kind) != (c.Status, c.Kind))
                differences.Add($"{c.Name}: the runner gave {dds?.Status} {dds?.Kind}, not {c.Status} {c.Kind}, so the case doesn't test what it is named for");
            bool encodes = codec.Calls.Any(call => call.Call == "encode" && call.Target!.Format == "BC7_UNORM");
            bool chainMade = codec.Calls.Any(call => call.Call == "encode" && call.Target!.Levels == 0);
            // The DDS-only route: a DDS (not an image named directly) written with its own layout fix and no chain made.
            bool ddsAlone = c.Request.Path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
                && dds is { Status: FileFixStatus.WouldWrite } && !chainMade
                && dds.Outcomes.Any(o => o.CheckId == LayoutCheck.Id);
            var predicted = MapFixWarnings.Route(c.Request, c.Headers);
            if (predicted != (ddsAlone, encodes))
                differences.Add($"{c.Name}: the rule says {predicted}, the runner did {(ddsAlone, encodes)} ({dds?.Status} {dds?.Kind})");
            var warnings = MapFixWarnings.Of(c.Request, Bc7, c.Headers);
            if (warnings.DdsOnly != ddsAlone)
                differences.Add($"{c.Name}: the DDS warning {warnings.DdsOnly}, the DDS-only route {ddsAlone}");
        }
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    [Fact]
    public void TheLargeMapWarningIsForBc7OverTheLargeSideOnly()
    {
        var codec = new FakeCodec();
        string path = WriteIn(folder, "a_n.dds", Dds32(Wrong(Directx())));
        var request = Request(path, codec, true) with { DdsOnly = true };
        Assert.False(MapFixWarnings.Of(request, Bc7, new MapHeaders((2048, 2048))).LargeBc7);
        Assert.True(MapFixWarnings.Of(request, Bc7, new MapHeaders((2049, 16))).LargeBc7);
        Assert.True(MapFixWarnings.Of(request, Bc7, new MapHeaders((16, 4096))).LargeBc7);
        Assert.False(MapFixWarnings.Of(request, Rgba32, new MapHeaders((4096, 4096))).LargeBc7);
        Assert.True(MapFixWarnings.Of(request, Rgba32, new MapHeaders((4096, 4096))).DdsOnly);
    }

    [Fact]
    public void ToDdsWarnsForALargeBc7SaveThatWillRun()
    {
        var codec = new FakeCodec();
        string passing = WriteIn(folder, "a_n.png", FakeCodec.R16(Directx(levels: 1)));
        string wrong = WriteIn(folder, "b_n.png", FakeCodec.R16(Wrong(Directx(levels: 1))));
        ToDdsRequest ToDds(string path, bool confirm)
        {
            var outcome = MapFiles.Check(path, codec);
            return new ToDdsRequest(path, outcome.ContentHash!, outcome.Results) { ConfirmLayout = confirm };
        }
        Assert.True(MapFixWarnings.LargeBc7ToDds(ToDds(passing, false), Bc7, (4096, 4096)));
        Assert.False(MapFixWarnings.LargeBc7ToDds(ToDds(passing, false), Bc7, (2048, 2048)));
        Assert.False(MapFixWarnings.LargeBc7ToDds(ToDds(passing, false), Rgba32, (4096, 4096)));
        Assert.True(MapFixWarnings.LargeBc7ToDds(ToDds(wrong, true), Bc7, (4096, 4096)));
        Assert.False(MapFixWarnings.LargeBc7ToDds(ToDds(wrong, false), Bc7, (4096, 4096)));
        var notNormal = ToDds(passing, true);
        var rows = notNormal.Results.Select(r => r.CheckId == NormalLikeCheck.Id
            ? r with { Verdict = Verdict.Review, Confidence = Confidence.Low, DetailKey = "normal_like.colour" } : r).ToList();
        Assert.False(MapFixWarnings.LargeBc7ToDds(notNormal with { Results = rows }, Bc7, (4096, 4096)));
        Assert.True(MapFixWarnings.LargeBc7ToDds(notNormal with { Results = rows, ConfirmNotNormal = true }, Bc7, (4096, 4096)));
    }
}
