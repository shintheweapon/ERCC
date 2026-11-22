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

    /// <summary>A case's request with yeses set on top of what it carries: the choice, the layout yes, the others.</summary>
    static IEnumerable<(string Name, MapFixRequest Request)> Variants(Case c)
    {
        foreach (var use in new[] { c.Request.Use, MapSourceChoice.Source, MapSourceChoice.Dds }.Distinct())
            foreach (bool layout in new[] { false, true })
                foreach (bool notNormal in new[] { false, true })
                    foreach (bool alpha in new[] { false, true })
                    {
                        var r = c.Request with { Use = use };
                        if (layout)
                            r = r with { ConfirmLayout = true, DdsOnly = true };
                        if (notNormal)
                            r = r with { ConfirmNotNormal = true };
                        if (alpha)
                            r = r with { AcceptAlpha = true };
                        yield return ($"{c.Name} [use {use}, layout {layout}, not normal {notNormal}, alpha {alpha}]", r);
                    }
    }

    /// <summary>The headers the forecast reads: an image named directly carries its own channels.</summary>
    static MapHeaders HeadersOf(Case c) => MapFixRunner.IsImage(c.Request.Path) ? c.Headers with { OwnChannels = c.Channels } : c.Headers;

    FileFixReport Runner(Case c, MapFixRequest request)
    {
        var runner = new MapFixRunner(new DiskFileSystem(), new FakeCodec(), Started) { Channels = (_, _) => c.Channels };
        return runner.Preview(request, Bc7).First(r => r.Path == request.Path);
    }

    [Fact]
    public void TheForecastMatchesTheRunnerUnderEverySetOfYeses()
    {
        var differences = new List<string>();
        int compared = 0;
        foreach (var c in Cases(new FakeCodec()).ToList())
            foreach (var (name, request) in Variants(c))
            {
                // A source whose size its header doesn't give is asked about before anything else (the plan's choice,
                // since the runner reads that size through texconv); ASourceWhoseSizeIsUnknownAsksForTheChoice holds it.
                if (request.Source != null && c.Headers.SourceSize == null && request.Use == MapSourceChoice.Ask)
                    continue;
                var forecast = MapFixForecast.Of(request, Bc7, HeadersOf(c));
                var report = Runner(c, request);
                compared++;
                if ((forecast.Status, forecast.Kind) != (report.Status, report.Kind))
                    differences.Add($"{name}: the forecast says {forecast.Status} {forecast.Kind}, the runner did {report.Status} {report.Kind}");
            }
        Assert.True(differences.Count == 0, $"{differences.Count} of {compared}:\n" + string.Join("\n", differences));
    }

    [Fact]
    public void GivingExactlyTheNeedsMakesTheRunnerWrite()
    {
        var differences = new List<string>();
        int asked = 0;
        foreach (var c in Cases(new FakeCodec()).ToList())
        {
            // No yes given, the fixes chosen as the window chooses them (its ticks), so every ask shows.
            var bare = c.Request with { Use = MapSourceChoice.Ask, ConfirmLayout = false, DdsOnly = false, ConfirmNotNormal = false, AcceptAlpha = false };
            var forecast = MapFixForecast.Of(bare, Bc7, HeadersOf(c));
            if (forecast.Needs.Count == 0)
                continue;
            asked++;
            var answered = MapFixForecast.WithYeses(bare, forecast.Needs);
            var report = Runner(c, answered);
            if (report.Status != FileFixStatus.WouldWrite)
                differences.Add($"{c.Name}: given {string.Join(", ", forecast.Needs)}, the runner did {report.Status} {report.Kind}");
            foreach (var need in forecast.Needs)
            {
                var without = MapFixForecast.WithYeses(bare, forecast.Needs.Where(n => n != need));
                if (Runner(c, without).Status == FileFixStatus.WouldWrite)
                    differences.Add($"{c.Name}: {need} is listed as needed, but the runner writes without it");
            }
        }
        Assert.True(asked >= 8, $"only {asked} cases asked for a yes: the cases don't reach the asks");
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    [Fact]
    public void ASourceWhoseSizeIsUnknownAsksForTheChoice()
    {
        var codec = new FakeCodec();
        var c = Cases(codec).Single(x => x.Name == "a pair that agrees, unreadable image header");
        var forecast = MapFixForecast.Of(c.Request with { Use = MapSourceChoice.Ask }, Bc7, c.Headers);
        Assert.Equal((FileFixStatus.Refused, FixKinds.SourceDiffers), (forecast.Status, forecast.Kind));
        Assert.True(forecast.Differences!.Size, "a size the header doesn't give should count as one that may differ");
        Assert.False(forecast.Differences.Layout);
    }

    [Fact]
    public void TheDifferencesAsValuesAgreeWithTheRunnersMessage()
    {
        CheckResult Row(string key) => new("a_n.dds", 0, LayoutCheck.Id, Verdict.Pass, Confidence.High, key, new Dictionary<string, double>());
        var both = MapSourceCompare.Of(Row("layout.directx"), Row("layout.swapped"), (64, 32), (64, 64));
        Assert.Equal(("layout.directx", "layout.swapped", true, true), (both.DdsLayout, both.ImageLayout, both.Layout, both.Size));
        Assert.Equal(2, MapSourceCompare.Differences(Row("layout.directx"), Row("layout.swapped"), (64, 32), (64, 64)).Count);
        var none = MapSourceCompare.Of(Row("layout.directx"), Row("layout.directx"), (64, 32), (64, 32));
        Assert.False(none.Any);
        Assert.Empty(MapSourceCompare.Differences(Row("layout.directx"), Row("layout.directx"), (64, 32), (64, 32)));
    }

    [Fact]
    public void ASavesNeedsMatchWhatTheSaverDoesUnderEverySetOfYeses()
    {
        var codec = new FakeCodec();
        string dir = Directory.CreateDirectory(Path.Combine(folder, "save")).FullName;
        var images = new List<(string Name, ToDdsRequest Request)>();
        foreach (var (name, image) in new[] { ("right", Directx(levels: 1)), ("wrong", Wrong(Directx(levels: 1))) })
        {
            string path = WriteIn(dir, $"{name}_n.png", FakeCodec.R16(image));
            var outcome = MapFiles.Check(path, codec);
            var request = new ToDdsRequest(path, outcome.ContentHash!, outcome.Results);
            images.Add((name, request));
            var rows = outcome.Results.Select(r => r.CheckId == NormalLikeCheck.Id
                ? r with { Verdict = Verdict.Review, Confidence = Confidence.Low, DetailKey = "normal_like.colour" } : r).ToList();
            images.Add(($"{name}, may not be a normal map", request with { Results = rows }));
        }
        var differences = new List<string>();
        foreach (var (name, bare) in images)
            foreach (bool layout in new[] { false, true })
                foreach (bool notNormal in new[] { false, true })
                {
                    var request = bare with { ConfirmLayout = layout, ConfirmNotNormal = notNormal };
                    var needs = MapToDds.Needs(request);
                    var report = new MapToDds(new DiskFileSystem(), new FakeCodec(), Started).Preview(request, Rgba32);
                    bool writes = report.Status == FileFixStatus.WouldWrite;
                    if (writes != (needs.Count == 0))
                        differences.Add($"{name} [layout {layout}, not normal {notNormal}]: needs {string.Join(", ", needs)}, the saver did {report.Status} {report.Kind}");
                    foreach (var need in needs)
                    {
                        var without = request with
                        {
                            ConfirmLayout = request.ConfirmLayout || needs.Contains(MapYes.Layout) && need != MapYes.Layout,
                            ConfirmNotNormal = request.ConfirmNotNormal || needs.Contains(MapYes.NotNormal) && need != MapYes.NotNormal,
                        };
                        if (new MapToDds(new DiskFileSystem(), new FakeCodec(), Started).Preview(without, Rgba32).Status == FileFixStatus.WouldWrite)
                            differences.Add($"{name}: {need} is listed as needed, but the saver writes without it");
                    }
                }
        Assert.True(differences.Count == 0, string.Join("\n", differences));
        Assert.Equal(new HashSet<MapYes> { MapYes.Layout, MapYes.NotNormal }, MapToDds.Needs(images[3].Request));
    }

    [Fact]
    public void TwoImagesNamingOneDdsLeaveTheLaterOneTaken()
    {
        string a = Path.Combine(folder, "d", "a_n.png"), b = Path.Combine(folder, "d", "A_N.tga"), c = Path.Combine(folder, "e", "a_n.png");
        var outputs = MapToDds.Outputs(new[] { a, b, c });
        Assert.Equal(new[] { (a, Path.Combine(folder, "d", "a_n.dds"), false), (b, Path.Combine(folder, "d", "A_N.dds"), true), (c, Path.Combine(folder, "e", "a_n.dds"), false) }, outputs);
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
