using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5b part 2: the map fix runner with the fake codec. Requests are built from a real check of each file
/// (<see cref="MapFiles.Check"/>), so their rows, confidences and hashes are what the checks give.
/// </summary>
public sealed class MapFixRunnerTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapfixtest_{Guid.NewGuid():N}")).FullName;
    static readonly DateTime Started = new(2026, 11, 20, 12, 0, 0);
    static readonly MapWriteOptions Rgba32 = MapWriteOptions.Default, Bc7 = new(MapWriteOptions.Bc7, MapWriteOptions.Cpu);

    public void Dispose()
    {
        Guard.FaultFile.Value = null;
        Guard.TestHook.Value = null;
        Directory.Delete(folder, true);
    }

    string Write(string name, byte[] bytes, string? sub = null)
    {
        string dir = sub == null ? folder : Directory.CreateDirectory(Path.Combine(folder, sub)).FullName;
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static MapImage Directx(int w = 512, int h = 256, int levels = 10, int bits = 8) => MapTransformTests.Image("directx+", w, h, bits, levels);

    static MapImage Wrong(string outcome, MapImage image) => outcome switch
    {
        "directx-" => MapTransform.InvertGreen(image),
        "swapped+" => MapTransform.Swap(image),
        _ => MapTransform.InvertGreen(MapTransform.Swap(image)),
    };

    static MapImage Flat(int w, int h) =>
        new(new[] { new MapLevel(w, h, Same(w * h), Same(w * h), Same(w * h), Same(w * h)) });

    static ushort[] Same(int n) => Enumerable.Repeat((ushort)(128 * 257), n).ToArray();

    static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    static MapFixRequest Request(string path, ITexconv codec, bool confirm = true, string rule = "all")
    {
        var outcome = MapFiles.Check(path, codec);
        Assert.Null(outcome.ReadError);
        var choice = MapFixChoice.Choose(outcome.Results, rule, null, confirm);
        return new MapFixRequest(path, outcome.ContentHash!, outcome.Results, choice.Chosen) { ConfirmLayout = confirm };
    }

    static MapFixSource Source(string path, ITexconv codec, bool confirm = true, string rule = "all")
    {
        var r = Request(path, codec, confirm, rule);
        return new MapFixSource(r.Path, r.ContentHash, r.Results, r.Chosen);
    }

    static MapFixRunner Runner(ITexconv codec, IFileSystem? files = null, ImageChannelsInfo? channels = null) =>
        new(files ?? new DiskFileSystem(), codec, Started) { Channels = (_, _) => channels ?? new ImageChannelsInfo(ImageLayout.Rgb, 8) };

    /// <summary>Every temporary folder a fix made is gone.</summary>
    static void TempGone(FakeCodec codec)
    {
        foreach (var call in codec.Calls)
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(call.Input)!);
            while (dir != null && !dir.Name.StartsWith("ercc_mapfix_", StringComparison.Ordinal))
                dir = dir.Parent;
            if (dir != null)
                Assert.False(dir.Exists, $"{dir.FullName} is left");
        }
    }

    static string BackupOf(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, Backup.FolderName, Started.ToString("yyyyMMdd-HHmmss"), Path.GetFileName(path));

    // DDS-only.

    [Theory]
    [InlineData("directx-")]
    [InlineData("swapped+")]
    [InlineData("swapped-")]
    public void EachWrongLayoutIsFixedDdsOnlyAt32Bpp(string outcome)
    {
        var codec = new FakeCodec();
        var original = Dds32(Wrong(outcome, Directx()));
        string path = Write("a_n.dds", original);
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(path));
        Assert.Equal(original, File.ReadAllBytes(BackupOf(path)));
        Assert.Equal(new[] { "layout" }, report.Outcomes.Select(o => o.CheckId));
        Assert.Equal("Pass", report.After!.Results.Single(r => r.CheckId == LayoutCheck.Id).Verdict.ToString());
        TempGone(codec);
    }

    [Fact]
    public void ADdsOnlyFixKeepsTheLevelsInBc7()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", FakeCodec.FakeBc7(Wrong("directx-", Directx())));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec) with { DdsOnly = true }, Bc7));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(FakeCodec.FakeBc7(Directx()), File.ReadAllBytes(path));
        var encode = codec.Calls.Single(c => c.Call == "encode");
        Assert.Equal(TexconvTarget.Bc7(10, useGpu: false), encode.Target);
        var bc7 = Assert.Single(report.Outcomes, o => o.DetailKey == "dds_format.fix_bc7");
        Assert.Equal((0.0, 0.0), (bc7.Numbers["mean"], bc7.Numbers["p99"]));
        TempGone(codec);
    }

    [Theory]
    [InlineData(512, 256, 1)]
    [InlineData(512, 256, 4)]
    [InlineData(301, 257, 9)]
    public void OneLevelAPartialChainAndAnOddSizeKeepTheirLevels(int w, int h, int levels)
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx(w, h, levels))));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Dds32(Directx(w, h, levels)), File.ReadAllBytes(path));
        Assert.Equal(levels, codec.Calls.First(c => c.Call == "decode" && c.Input.Contains("ercc_mapfix_")).Levels);
    }

    [Fact]
    public void A16BitMapAt32BppIsWrittenByTheRoundingRule()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", FakeCodec.FakeBc7(Wrong("directx-", Directx(bits: 16))));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Dds32(Directx(bits: 16)), File.ReadAllBytes(path));
    }

    // sRGB.

    [Fact]
    public void AnSrgbDdsIsRelabelledWithoutTexconv()
    {
        var codec = new FakeCodec();
        var original = FakeCodec.Srgb32(Directx());
        string path = Write("a_n.dds", original);
        var request = Request(path, codec);
        Assert.Equal(new[] { "dds_format" }, request.Chosen);
        int checkCalls = codec.Calls.Count;
        var report = Assert.Single(Runner(codec).FixFile(request, Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(DdsHeader.AsUnorm(original, DdsHeader.Read("a_n.dds", original)), File.ReadAllBytes(path));
        Assert.Equal(checkCalls + 1, codec.Calls.Count); // only the check after the fix
        Assert.Equal("dds_format.fix_unorm", Assert.Single(report.Outcomes).DetailKey);
    }

    [Fact]
    public void AnSrgbDdsWithAWrongLayoutIsFixedAndWrittenAsUnorm()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", FakeCodec.Srgb32(Wrong("swapped+", Directx())));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(path));
        Assert.Equal(new[] { "layout.fix_swapped", "dds_format.fix_unorm" }, report.Outcomes.Select(o => o.DetailKey));
    }

    // Refusals before anything changes.

    [Fact]
    public void ALayoutFixOfADdsNeedsASourceOrDdsOnly()
    {
        var codec = new FakeCodec();
        var original = Dds32(Wrong("directx-", Directx()));
        string path = Write("a_n.dds", original);
        var request = Request(path, codec);
        int calls = codec.Calls.Count;
        var report = Assert.Single(Runner(codec).FixFile(request, Rgba32));
        Assert.Equal((FileFixStatus.Refused, FixKinds.NeedsSource), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(calls, codec.Calls.Count);
    }

    [Fact]
    public void NothingChosenChangesNothing()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Directx()));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec), Rgba32));
        Assert.Equal(FileFixStatus.NothingToChange, report.Status);
    }

    [Fact]
    public void AMapThatDoesntLookLikeANormalMapAsksFirst()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        var request = Request(path, codec) with { DdsOnly = true };
        var rows = request.Results.Select(r => r.CheckId == NormalLikeCheck.Id
            ? r with { Verdict = Core.Checks.Verdict.Review, Confidence = Core.Checks.Confidence.Low, DetailKey = "normal_like.colour" } : r).ToList();
        var refused = Assert.Single(Runner(codec).FixFile(request with { Results = rows }, Rgba32));
        Assert.Equal((FileFixStatus.Refused, FixKinds.NotNormal), (refused.Status, refused.Kind));
        var fixedReport = Assert.Single(Runner(codec).FixFile(request with { Results = rows, ConfirmNotNormal = true }, Rgba32));
        Assert.Equal(FileFixStatus.Written, fixedReport.Status);
    }

    [Fact]
    public void AMissingReadOnlyTooLargeOrChangedFileIsRefused()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        var request = Request(path, codec) with { DdsOnly = true };
        Assert.Equal(FixKinds.Missing, Runner(codec).FixFile(request with { Path = Path.Combine(folder, "gone_n.dds") }, Rgba32)[0].Kind);
        Assert.Equal(FixKinds.Changed, Runner(codec).FixFile(request with { ContentHash = "0" }, Rgba32)[0].Kind);
        var large = new FailingFileSystem { LengthInstead = _ => long.MaxValue };
        Assert.Equal(FixKinds.TooLarge, Runner(codec, large).FixFile(request, Rgba32)[0].Kind);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Equal(FixKinds.ReadOnly, Runner(codec).FixFile(request, Rgba32)[0].Kind);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    public void ASourceThatIsTheDdsOrNotAnImageIsRefused()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        var request = Request(path, codec);
        var self = new MapFixSource(path.ToUpperInvariant(), request.ContentHash, request.Results, request.Chosen);
        Assert.Equal(FixKinds.BadSource, Runner(codec).FixFile(request with { Source = self }, Rgba32)[0].Kind);
        string other = Write("b_n.dds", Dds32(Wrong("directx-", Directx())));
        var dds = Source(other, codec);
        Assert.Equal(FixKinds.BadSource, Runner(codec).FixFile(request with { Source = dds }, Rgba32)[0].Kind);
    }

    // An image named directly.

    [Fact]
    public void AnRgbImageIsFixedInPlaceAndStaysRgb()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Wrong("directx-", Directx(levels: 1))));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec), Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(FakeCodec.R16(Directx(levels: 1)), File.ReadAllBytes(path));
        Assert.Equal(TexconvTarget.Image("png", "B8G8R8X8_UNORM"), codec.Calls.Single(c => c.Call == "encode").Target);
        TempGone(codec);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void AnRgbaImageKeepsTheFormatItIsReadAs(int bits)
    {
        var codec = new FakeCodec { ImageFormat = "B8G8R8A8_UNORM" };
        string path = Write("a_n.tif", FakeCodec.R16(Wrong("swapped-", Directx(levels: 1))));
        var report = Assert.Single(Runner(codec, channels: new(ImageLayout.Rgba, bits)).FixFile(Request(path, codec), Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(TexconvTarget.Image("tif", "B8G8R8A8_UNORM"), codec.Calls.Single(c => c.Call == "encode").Target);
    }

    [Fact]
    public void ATiffComesBackFromTexconvAsTifAndReplacesTheTiff()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.tiff", FakeCodec.R16(Wrong("directx-", Directx(levels: 1))));
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec), Rgba32));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(FakeCodec.R16(Directx(levels: 1)), File.ReadAllBytes(path));
    }

    [Fact]
    public void A16BitRgbImageAsksBeforeItGainsAnAlpha()
    {
        var codec = new FakeCodec { ImageFormat = "R16G16B16A16_UNORM" };
        var original = FakeCodec.R16(Wrong("directx-", Directx(levels: 1, bits: 16)));
        string path = Write("a_n.png", original);
        var runner = Runner(codec, channels: new(ImageLayout.Rgb, 16));
        var refused = Assert.Single(runner.FixFile(Request(path, codec), Rgba32));
        Assert.Equal((FileFixStatus.Refused, FixKinds.AlphaAdded), (refused.Status, refused.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        var written = Assert.Single(runner.FixFile(Request(path, codec) with { AcceptAlpha = true }, Rgba32));
        Assert.Equal(FileFixStatus.Written, written.Status);
        Assert.Equal(TexconvTarget.Image("png", "R16G16B16A16_UNORM"), codec.Calls.Single(c => c.Call == "encode").Target);
    }

    [Theory]
    [InlineData(ImageLayout.Grey, FixKinds.GreyWrite)]
    [InlineData(ImageLayout.GreyAlpha, FixKinds.GreyWrite)]
    [InlineData(ImageLayout.Palette, FixKinds.PaletteWrite)]
    [InlineData(ImageLayout.Other, FixKinds.ImageKind)]
    public void AnImageThatCantBeWrittenBackAsItWasIsRefused(ImageLayout layout, string kind)
    {
        var codec = new FakeCodec();
        var original = FakeCodec.R16(Wrong("directx-", Directx(levels: 1)));
        string path = Write("a_n.png", original);
        var report = Assert.Single(Runner(codec, channels: new(layout, 8)).FixFile(Request(path, codec), Rgba32));
        Assert.Equal((FileFixStatus.Refused, kind), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        TempGone(codec);
    }

    [Fact]
    public void AnImageWhoseHeaderCantBeReadIsRefused()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Wrong("directx-", Directx(levels: 1))));
        var runner = new MapFixRunner(new DiskFileSystem(), codec, Started) { Channels = (_, _) => null };
        Assert.Equal(FixKinds.ImageKind, Assert.Single(runner.FixFile(Request(path, codec), Rgba32)).Kind);
    }

    // A DDS with its source image.

    (string Dds, string Image) Pair(MapImage ddsImage, MapImage sourceImage, string? sub = null) =>
        (Write("a_n.dds", Dds32(ddsImage), sub), Write("a_n.png", FakeCodec.R16(sourceImage), sub));

    [Fact]
    public void ADdsAndASourceThatAgreeAreBothFixed()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(levels: 1)));
        var reports = Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec) }, Rgba32);
        Assert.Equal(new[] { image, dds }, reports.Select(r => r.Path));
        Assert.All(reports, r => Assert.Equal(FileFixStatus.Written, r.Status));
        Assert.Equal(FakeCodec.R16(Directx(levels: 1)), File.ReadAllBytes(image));
        var info = DdsHeader.Read("a_n.dds", File.ReadAllBytes(dds));
        Assert.Equal(("R8G8B8A8_UNORM", 512, 256, 10), (info.Format.Name, info.Width, info.Height, info.Mips));
        Assert.Equal("layout.directx", reports[1].After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
        Assert.True(File.Exists(BackupOf(image)) && File.Exists(BackupOf(dds)));
        TempGone(codec);
    }

    [Theory]
    [InlineData(false, true, "layout:")]
    [InlineData(true, false, "size:")]
    [InlineData(true, true, "layout:")]
    public void ADdsAndASourceThatDifferAreFlaggedAndLeftAlone(bool sizeDiffers, bool layoutDiffers, string named)
    {
        var codec = new FakeCodec();
        var source = layoutDiffers ? Directx(sizeDiffers ? 1024 : 512, sizeDiffers ? 512 : 256, 1) : Wrong("directx-", Directx(sizeDiffers ? 1024 : 512, sizeDiffers ? 512 : 256, 1));
        var (dds, image) = Pair(Wrong("directx-", Directx()), source);
        var (ddsBefore, imageBefore) = (File.ReadAllBytes(dds), File.ReadAllBytes(image));
        var report = Assert.Single(Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec) }, Rgba32));
        Assert.Equal((FileFixStatus.Refused, FixKinds.SourceDiffers), (report.Status, report.Kind));
        Assert.Contains(named, report.Message);
        if (sizeDiffers && layoutDiffers)
            Assert.Contains("size:", report.Message);
        Assert.Equal(ddsBefore, File.ReadAllBytes(dds));
        Assert.Equal(imageBefore, File.ReadAllBytes(image));
        TempGone(codec);
    }

    [Fact]
    public void UsingTheDdsFixesItAloneAndLeavesTheImage()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Directx(levels: 1));
        var imageBytes = File.ReadAllBytes(image);
        var report = Assert.Single(Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec), Use = MapSourceChoice.Dds }, Rgba32));
        Assert.Equal((FileFixStatus.Written, dds), (report.Status, report.Path));
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(dds));
        Assert.Equal(imageBytes, File.ReadAllBytes(image));
    }

    // A read-only source image (2026-11-23 review, bug 1): it refuses only a fix that would write it.

    /// <summary>Runs <paramref name="act"/> with <paramref name="path"/> read-only, and makes it writable again after.</summary>
    static void ReadOnly(string path, Action act)
    {
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            act();
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    public void UsingTheDdsFixesItEvenWhenTheSourceIsReadOnly()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Directx(levels: 1));
        var imageBytes = File.ReadAllBytes(image);
        var request = Request(dds, codec) with { Source = Source(image, codec), Use = MapSourceChoice.Dds };
        ReadOnly(image, () =>
        {
            var report = Assert.Single(Runner(codec).FixFile(request, Rgba32));
            Assert.Equal((FileFixStatus.Written, dds, (string?)null), (report.Status, report.Path, report.Kind));
        });
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(dds));
        Assert.Equal(imageBytes, File.ReadAllBytes(image));
    }

    [Fact]
    public void ADdsIsRelabelledWhenItsRightSourceIsReadOnly()
    {
        var codec = new FakeCodec();
        string dds = Write("a_n.dds", FakeCodec.Srgb32(Directx()));
        string image = Write("a_n.png", FakeCodec.R16(Directx(levels: 1)));
        var imageBytes = File.ReadAllBytes(image);
        var request = Request(dds, codec) with { Source = Source(image, codec) };
        ReadOnly(image, () =>
        {
            // The image needs nothing: it gets its "nothing to change" report, and the DDS is relabelled.
            var reports = Runner(codec).FixFile(request, Rgba32);
            Assert.Equal(new[] { (image, FileFixStatus.NothingToChange), (dds, FileFixStatus.Written) }, reports.Select(r => (r.Path, r.Status)));
            Assert.Equal("dds_format.fix_unorm", Assert.Single(reports[1].Outcomes).DetailKey);
        });
        Assert.Equal(imageBytes, File.ReadAllBytes(image));
    }

    /// <summary>A control: a read-only source that needs its own fix is still refused, and nothing is written.</summary>
    [Fact]
    public void AReadOnlySourceThatNeedsFixingIsRefused()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(levels: 1)));
        var (ddsBytes, imageBytes) = (File.ReadAllBytes(dds), File.ReadAllBytes(image));
        var request = Request(dds, codec) with { Source = Source(image, codec) };
        ReadOnly(image, () =>
        {
            var reports = Runner(codec).FixFile(request, Rgba32);
            Assert.Equal((image, FileFixStatus.Refused, FixKinds.ReadOnly), (reports[0].Path, reports[0].Status, reports[0].Kind));
        });
        Assert.Equal(ddsBytes, File.ReadAllBytes(dds));
        Assert.Equal(imageBytes, File.ReadAllBytes(image));
    }

    /// <summary>
    /// When the source image can't be used, the DDS gets its own report too, naming the image, so it is counted as
    /// not fixed (2026-11-23 review, bug 8). Before, only the image was reported.
    /// </summary>
    [Theory]
    [InlineData("missing", "missing")]
    [InlineData("changed", "changed")]
    [InlineData("too_large", "too_large")]
    [InlineData("read_only", "read_only")]
    public void ADdsWhoseSourceCantBeUsedIsReportedToo(string how, string kind)
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(levels: 1)));
        var ddsBytes = File.ReadAllBytes(dds);
        var source = Source(image, codec);
        var request = Request(dds, codec) with { Source = how == "changed" ? source with { ContentHash = "0" } : source };
        var files = new FailingFileSystem { LengthInstead = p => how == "too_large" && p == image ? long.MaxValue : new FileInfo(p).Length };
        IReadOnlyList<FileFixReport> reports = Array.Empty<FileFixReport>();
        if (how == "missing")
            File.Delete(image);
        if (how == "read_only")
            ReadOnly(image, () => reports = Runner(codec, files).FixFile(request, Rgba32));
        else
            reports = Runner(codec, files).FixFile(request, Rgba32);
        Assert.Equal(new[] { (image, FileFixStatus.Refused, kind, (string?)null), (dds, FileFixStatus.Refused, "source_unusable", "a_n.png") },
            reports.Select(r => (r.Path, r.Status, r.Kind!, r.Kind == "source_unusable" ? r.Message : null)));
        Assert.Equal(ddsBytes, File.ReadAllBytes(dds));
    }

    [Fact]
    public void UsingTheSourceRebuildsTheDdsFromIt()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Directx(), Wrong("swapped+", Directx(levels: 1)));
        var reports = Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec), Use = MapSourceChoice.Source }, Rgba32);
        Assert.All(reports, r => Assert.Equal(FileFixStatus.Written, r.Status));
        Assert.Equal(FakeCodec.R16(Directx(levels: 1)), File.ReadAllBytes(image));
        Assert.Equal("layout.fix_from_source", Assert.Single(reports[1].Outcomes).DetailKey);
    }

    [Fact]
    public void ASourceOfAnotherSizeIsScaledToTheDdsSize()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(1024, 512, 1)));
        var reports = Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec), Use = MapSourceChoice.Source }, Rgba32);
        Assert.All(reports, r => Assert.Equal(FileFixStatus.Written, r.Status));
        var info = DdsHeader.Read("a_n.dds", File.ReadAllBytes(dds));
        Assert.Equal((512, 256, 10), (info.Width, info.Height, info.Mips));
        Assert.Contains(codec.Calls, c => c.Target is { Width: 512, Height: 256 });
        Assert.Equal("layout.directx", reports[1].After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
    }

    [Fact]
    public void AnInconclusiveSourceIsTrustedAsItReads()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Flat(512, 256));
        var imageBytes = File.ReadAllBytes(image);
        var reports = Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec), Use = MapSourceChoice.Source }, Rgba32);
        Assert.Equal(new[] { FileFixStatus.NothingToChange, FileFixStatus.Written }, reports.Select(r => r.Status));
        Assert.Equal(imageBytes, File.ReadAllBytes(image));
        Assert.Equal("layout.untestable", reports[1].After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
    }

    /// <summary>
    /// A source whose red equals its green reads as a tie (Inconclusive, the user's rule of 2026-11-20), and the DDS
    /// rebuilt from it reads the same tie. Before the fix, verify read the raw layout test, which picks a pairing by
    /// rounding, so the rebuilt DDS was refused as "swapped+" (found by part 3's opt-in grey image test).
    /// </summary>
    [Fact]
    public void ASourceThatReadsAsATieIsTrustedAsItReads()
    {
        var codec = new FakeCodec();
        // At this size the raw test's rounding picks "swapped+" (a probe of four sizes; 512 x 256 picks DirectX).
        var directx = Directx(256, 256, levels: 1).Levels[0];
        var tie = new MapImage(new[] { directx with { Green = directx.Red } });
        Assert.Equal("swapped+", LayoutTest.TestMap(new MapPixels(256, 256, directx.Red, directx.Red)).Outcome);
        var (dds, image) = Pair(Wrong("directx-", Directx(256, 256, levels: 9)), tie);
        var source = Source(image, codec);
        Assert.Equal("layout.tie", source.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
        // Red and green moving together also reads as "may not be a normal map", which asks first.
        var request = Request(dds, codec) with { Source = source, Use = MapSourceChoice.Source, ConfirmNotNormal = true };
        var reports = Runner(codec).FixFile(request, Rgba32);
        Assert.True(reports.All(r => r.Kind == null), string.Join("; ", reports.Select(r => $"{r.Status} {r.Kind} {r.Message}")));
        Assert.Equal(new[] { FileFixStatus.NothingToChange, FileFixStatus.Written }, reports.Select(r => r.Status));
        Assert.Equal("layout.tie", reports[1].After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
    }

    [Fact]
    public void ATrustedImagesLayoutFixAsksFirst()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Directx(), Wrong("directx-", Directx(levels: 1)));
        var request = Request(dds, codec, confirm: false) with { Source = Source(image, codec, confirm: false), Use = MapSourceChoice.Source };
        var report = Assert.Single(Runner(codec).FixFile(request, Rgba32));
        Assert.Equal((FileFixStatus.Refused, FixKinds.LayoutUnconfirmed), (report.Status, report.Kind));
    }

    [Fact]
    public void ATrustedImagesLayoutRowIsChosenEvenWhenTheRuleDoesntTickIt()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(levels: 1)));
        var source = Source(image, codec, rule: "clear");
        Assert.Empty(source.Chosen);
        var reports = Runner(codec).FixFile(Request(dds, codec) with { Source = source }, Rgba32);
        Assert.All(reports, r => Assert.Equal(FileFixStatus.Written, r.Status));
        Assert.Equal(FakeCodec.R16(Directx(levels: 1)), File.ReadAllBytes(image));
    }

    // texconv failures and verify.

    [Theory]
    [InlineData("decode", true, FixKinds.TimedOut)]
    [InlineData("encode", true, FixKinds.TimedOut)]
    [InlineData("decode", false, FixKinds.TexconvFailed)]
    [InlineData("encode", false, FixKinds.TexconvFailed)]
    public void ATexconvFailureIsRefusedAndLeavesNothing(string call, bool timesOut, string kind)
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", FakeCodec.FakeBc7(Wrong("directx-", Directx())));
        var request = Request(path, codec) with { DdsOnly = true };
        var original = File.ReadAllBytes(path);
        var failing = new FakeCodec
        {
            Interfere = (c, input) => c == call && !input.StartsWith("a_n", StringComparison.Ordinal)
                ? timesOut ? new TexconvResult(-1, "", true) : new TexconvResult(1, "x FAILED (80004005: x)", false)
                : null,
        };
        var report = Assert.Single(Runner(failing).FixFile(request, Bc7));
        Assert.Equal((FileFixStatus.Refused, kind), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        TempGone(failing);
    }

    [Fact]
    public void ACallThatWritesNoFileIsTexconvFailed()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        var request = Request(path, codec) with { DdsOnly = true };
        var silent = new FakeCodec { Interfere = (c, _) => c == "decode" ? new TexconvResult(0, "", false) : null };
        Assert.Equal(FixKinds.TexconvFailed, Assert.Single(Runner(silent).FixFile(request, Rgba32)).Kind);
    }

    /// <summary>The fake's noise is on every value: 3 steps is a mean of 3 (within 3.5), 5 steps over it.</summary>
    [Theory]
    [InlineData(3, FileFixStatus.Written)]
    [InlineData(5, FileFixStatus.Refused)]
    public void Bc7ErrorOverTheLimitsIsVerifyFailed(int steps, FileFixStatus status)
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", FakeCodec.FakeBc7(Wrong("directx-", Directx())));
        var request = Request(path, codec) with { DdsOnly = true };
        // Noise only on the new file's decode: the original's decode stays exact.
        var noisy = new FakeCodec { Bc7Noise = (level, _) => level == 0 ? steps : 0 };
        var original = File.ReadAllBytes(path);
        var withNoise = new NoisyNewFile(noisy);
        var report = Assert.Single(Runner(withNoise).FixFile(request, Bc7));
        Assert.Equal(status, report.Status);
        if (status == FileFixStatus.Refused)
        {
            Assert.Equal(FixKinds.VerifyFailed, report.Kind);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
    }

    /// <summary>A codec that decodes the original exactly and the new file with its noise.</summary>
    sealed class NoisyNewFile(FakeCodec noisy) : ITexconv
    {
        readonly FakeCodec exact = new();

        public string? Version() => "fake";

        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels) =>
            Path.GetFileName(input).StartsWith("input", StringComparison.Ordinal) ? exact.Decode(input, outputFolder, isImage, levels) : noisy.Decode(input, outputFolder, isImage, levels);

        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) => exact.Encode(input, outputFolder, target);
    }

    // Writing.

    /// <summary>A new version of a map saved after its backup copy is left as it is (2026-11-23 review, bug N).</summary>
    [Fact]
    public void ANewVersionOfAMapSavedAfterTheBackupIsLeftAsItIs()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        var other = new byte[] { 1, 2, 3, 4 };
        var files = new FailingFileSystem
        {
            Before = (call, _, _) =>
            {
                if (call == nameof(IFileSystem.WriteNew))
                    File.WriteAllBytes(path, other);
            },
        };
        var report = Assert.Single(Runner(codec, files).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal((FileFixStatus.Failed, "changed_during_fix"), (report.Status, report.Kind));
        Assert.Equal(other, File.ReadAllBytes(path));
        Assert.Empty(Directory.EnumerateFiles(folder, "*.ercc-*", SearchOption.AllDirectories));
        TempGone(codec);
    }

    /// <summary>A map deleted between its backup and the swap is left gone (2026-11-23 review, finding 3).</summary>
    [Fact]
    public void AMapDeletedBeforeTheSwapIsLeftGone()
    {
        var codec = new FakeCodec();
        var original = Dds32(Wrong("directx-", Directx()));
        string path = Write("a_n.dds", original);
        var files = new FailingFileSystem
        {
            ReplaceInstead = (replacement, target, old) =>
            {
                File.Delete(target);
                new DiskFileSystem().Replace(replacement, target, old);
            },
        };
        var report = Assert.Single(Runner(codec, files).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal((FileFixStatus.Failed, "gone_during_fix"), (report.Status, report.Kind));
        Assert.False(File.Exists(path), "the deleted map came back");
        Assert.Empty(Directory.EnumerateFiles(folder, "*.ercc-*", SearchOption.AllDirectories));
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
        TempGone(codec);
    }

    [Fact]
    public void AFailedReplaceLeavesTheOriginal()
    {
        var codec = new FakeCodec();
        var original = Dds32(Wrong("directx-", Directx()));
        string path = Write("a_n.dds", original);
        var files = new FailingFileSystem { ReplaceInstead = (_, _, _) => throw new IOException("locked") };
        var report = Assert.Single(Runner(codec, files).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal((FileFixStatus.Failed, FixKinds.ReplaceFailed), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        TempGone(codec);
    }

    [Fact]
    public void ABlockedBackupIsRefused()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        File.WriteAllBytes(Path.Combine(folder, Backup.FolderName), new byte[] { 1 });
        var report = Assert.Single(Runner(codec).FixFile(Request(path, codec) with { DdsOnly = true }, Rgba32));
        Assert.Equal((FileFixStatus.Refused, FixKinds.BackupBlocked), (report.Status, report.Kind));
    }

    [Fact]
    public void WhenTheDdsFailsAfterItsImageTheImageStaysFixed()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(levels: 1)));
        var ddsBytes = File.ReadAllBytes(dds);
        var files = new FailingFileSystem { ReplaceInstead = (from, target, old) =>
        {
            if (target.EndsWith(".dds", StringComparison.Ordinal))
                throw new IOException("locked");
            new DiskFileSystem().Replace(from, target, old);
        } };
        var reports = Runner(codec, files).FixFile(Request(dds, codec) with { Source = Source(image, codec) }, Rgba32);
        Assert.Equal(new[] { FileFixStatus.Written, FileFixStatus.Failed }, reports.Select(r => r.Status));
        Assert.Equal(FakeCodec.R16(Directx(levels: 1)), File.ReadAllBytes(image));
        Assert.Equal(ddsBytes, File.ReadAllBytes(dds));
    }

    // Preview.

    [Fact]
    public void APreviewRefusesWhatAFixRefusesAndWritesNothing()
    {
        var codec = new FakeCodec();
        var original = Dds32(Wrong("directx-", Directx()));
        string path = Write("a_n.dds", original);
        var request = Request(path, codec);
        Assert.Equal(FixKinds.NeedsSource, Assert.Single(Runner(codec).Preview(request, Rgba32)).Kind);
        var would = Assert.Single(Runner(codec).Preview(request with { DdsOnly = true }, Rgba32));
        Assert.Equal(FileFixStatus.WouldWrite, would.Status);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(folder, Backup.FolderName)));
        TempGone(codec);
    }

    // Guards.

    [Fact]
    public void AFaultIsInternalAndTheFileUnchanged()
    {
        var codec = new FakeCodec();
        var original = Dds32(Wrong("directx-", Directx()));
        string path = Write("a_n.dds", original);
        var request = Request(path, codec) with { DdsOnly = true };
        Guard.FaultFile.Value = "a_n.dds";
        var report = Assert.Single(Runner(codec).FixFile(request, Rgba32));
        Guard.FaultFile.Value = null;
        Assert.Equal((FileFixStatus.Refused, FixKinds.Internal), (report.Status, report.Kind));
        Assert.NotNull(report.Error);
        Assert.Equal(original, File.ReadAllBytes(path));
        TempGone(codec);
    }

    [Fact]
    public void RunningOutOfMemoryBeforeTheBackupIsRefusedAndTheNextMapIsFixed()
    {
        var codec = new FakeCodec();
        string big = Write("big_n.dds", Dds32(Wrong("directx-", Directx())));
        string next = Write("next_n.dds", Dds32(Wrong("directx-", Directx())));
        var (bigRequest, nextRequest) = (Request(big, codec) with { DdsOnly = true }, Request(next, codec) with { DdsOnly = true });
        Guard.TestHook.Value = (file, stage) =>
        {
            if (file == "big_n.dds" && stage == "fix")
                throw new OutOfMemoryException("test");
        };
        var runner = Runner(codec);
        var first = Assert.Single(runner.FixFile(bigRequest, Rgba32));
        var second = Assert.Single(runner.FixFile(nextRequest, Rgba32));
        Guard.TestHook.Value = null;
        Assert.Equal((FileFixStatus.Refused, FixKinds.OutOfMemory), (first.Status, first.Kind));
        Assert.Equal(FileFixStatus.Written, second.Status);
        TempGone(codec);
    }

    // Duplicates.

    [Fact]
    public void OneNameInTwoFoldersIsBackedUpInEachFolder()
    {
        var codec = new FakeCodec();
        string a = Write("a_n.dds", Dds32(Wrong("directx-", Directx())), "one");
        string b = Write("a_n.dds", Dds32(Wrong("swapped+", Directx())), "two");
        var runner = Runner(codec);
        Assert.Equal(FileFixStatus.Written, Assert.Single(runner.FixFile(Request(a, codec) with { DdsOnly = true }, Rgba32)).Status);
        Assert.Equal(FileFixStatus.Written, Assert.Single(runner.FixFile(Request(b, codec) with { DdsOnly = true }, Rgba32)).Status);
        Assert.Equal(Dds32(Wrong("directx-", Directx())), File.ReadAllBytes(BackupOf(a)));
        Assert.Equal(Dds32(Wrong("swapped+", Directx())), File.ReadAllBytes(BackupOf(b)));
    }

    [Fact]
    public void AnImageAndItsDdsInOneFolderAreBackedUpSideBySide()
    {
        var codec = new FakeCodec();
        var (dds, image) = Pair(Wrong("directx-", Directx()), Wrong("directx-", Directx(levels: 1)));
        Runner(codec).FixFile(Request(dds, codec) with { Source = Source(image, codec) }, Rgba32);
        Assert.Equal(Path.GetDirectoryName(BackupOf(dds)), Path.GetDirectoryName(BackupOf(image)));
        Assert.True(File.Exists(BackupOf(dds)) && File.Exists(BackupOf(image)));
    }

    [Fact]
    public void TheSameMapAskedForTwiceIsRefusedTheSecondTime()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.dds", Dds32(Wrong("directx-", Directx())));
        var request = Request(path, codec) with { DdsOnly = true };
        var runner = Runner(codec);
        Assert.Equal(FileFixStatus.Written, runner.FixFile(request, Rgba32)[0].Status);
        Assert.Equal(FixKinds.Changed, runner.FixFile(request, Rgba32)[0].Kind);
    }
}
