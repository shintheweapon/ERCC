using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5b part 3: saving an image as a DDS (<see cref="MapToDds"/>) with the fake codec, creating a new file, an
/// image's size from its header, and the images <c>ercc to-dds</c> finds. Requests are built from a real check of
/// each image, as the command builds them.
/// </summary>
public sealed class MapToDdsTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_todds_{Guid.NewGuid():N}")).FullName;
    static readonly DateTime Started = new(2026, 11, 20, 12, 0, 0);
    static readonly MapWriteOptions Rgba32 = MapWriteOptions.Default, Bc7 = new(MapWriteOptions.Bc7, MapWriteOptions.Cpu);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    string Write(string name, byte[] bytes, string? sub = null)
    {
        string dir = sub == null ? folder : Directory.CreateDirectory(Path.Combine(folder, sub)).FullName;
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static MapImage Directx(int w = 256, int h = 128, int bits = 8) => MapTransformTests.Image("directx+", w, h, bits, 1);

    static MapImage Wrong(string outcome, MapImage image) => outcome switch
    {
        "directx-" => MapTransform.InvertGreen(image),
        "swapped+" => MapTransform.Swap(image),
        _ => MapTransform.InvertGreen(MapTransform.Swap(image)),
    };

    static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    /// <summary>The DDS the fake codec's chain of <paramref name="top"/> gives at 32 bpp.</summary>
    static byte[] Expected32(MapImage top) => Dds32(FakeCodec.Chain(top.Levels[0], top.Width, top.Height));

    static ToDdsRequest Request(string path, ITexconv codec, bool confirm = true)
    {
        var outcome = MapFiles.Check(path, codec);
        Assert.Null(outcome.ReadError);
        return new ToDdsRequest(path, outcome.ContentHash!, outcome.Results) { ConfirmLayout = confirm };
    }

    static MapToDds Saver(ITexconv codec, IFileSystem? files = null) => new(files ?? new DiskFileSystem(), codec, Started);

    static void TempGone(FakeCodec codec)
    {
        foreach (var call in codec.Calls)
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(call.Input)!);
            while (dir != null && !dir.Name.StartsWith(MapFixRunner.TempPrefix, StringComparison.Ordinal))
                dir = dir.Parent;
            if (dir != null)
                Assert.False(dir.Exists, $"{dir.FullName} is left");
        }
    }

    void NoTempFileLeft() => Assert.Empty(Directory.EnumerateFiles(folder, "*.ercc-*", SearchOption.AllDirectories));

    // Saving.

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void APassingImageIsSavedAsANewDdsWithAFullChain(int bits)
    {
        var codec = new FakeCodec();
        var image = Directx(bits: bits);
        var original = FakeCodec.R16(image);
        string path = Write("a_n.png", original);
        var report = Saver(codec).Save(Request(path, codec), Rgba32);
        string dds = Path.Combine(folder, "a_n.dds");
        Assert.Equal((dds, FileFixStatus.Written, (string?)null), (report.Path, report.Status, report.BackupPath));
        Assert.Equal(Expected32(image), File.ReadAllBytes(dds));
        Assert.Equal(MapImage.FullChain(256, 128), DdsHeader.Read("a_n.dds", File.ReadAllBytes(dds)).Mips);
        Assert.Empty(report.Outcomes);
        Assert.Equal("layout.directx", report.After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
        Assert.Equal(original, File.ReadAllBytes(path));
        TempGone(codec);
        NoTempFileLeft();
    }

    [Theory]
    [InlineData("directx-", "layout.fix_green_inverted")]
    [InlineData("swapped+", "layout.fix_swapped")]
    [InlineData("swapped-", "layout.fix_swapped_inverted")]
    public void AWrongLayoutIsFixedInTheNewDdsAndTheImageIsLeftAlone(string outcome, string detail)
    {
        var codec = new FakeCodec();
        var original = FakeCodec.R16(Wrong(outcome, Directx()));
        string path = Write("a_n.png", original);
        var report = Saver(codec).Save(Request(path, codec), Rgba32);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Expected32(Directx()), File.ReadAllBytes(Path.Combine(folder, "a_n.dds")));
        Assert.Equal(new[] { detail }, report.Outcomes.Select(o => o.DetailKey));
        Assert.Equal(original, File.ReadAllBytes(path));
        TempGone(codec);
    }

    [Fact]
    public void AWrongLayoutWithoutTheConfirmIsRefusedAndNothingIsWritten()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Wrong("directx-", Directx())));
        var report = Saver(codec).Save(Request(path, codec, confirm: false), Rgba32);
        Assert.Equal((path, FileFixStatus.Refused, FixKinds.LayoutUnconfirmed), (report.Path, report.Status, report.Kind));
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
    }

    [Fact]
    public void AnImageThatMayNotBeANormalMapAsksFirst()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var request = Request(path, codec);
        var rows = request.Results.Select(r => r.CheckId == NormalLikeCheck.Id
            ? r with { Verdict = Verdict.Review, Confidence = Confidence.Low, DetailKey = "normal_like.colour" } : r).ToList();
        var refused = Saver(codec).Save(request with { Results = rows }, Rgba32);
        Assert.Equal((FileFixStatus.Refused, FixKinds.NotNormal), (refused.Status, refused.Kind));
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
        Assert.Equal(FileFixStatus.Written, Saver(codec).Save(request with { Results = rows, ConfirmNotNormal = true }, Rgba32).Status);
    }

    [Fact]
    public void AnInconclusiveImageIsConverted()
    {
        var codec = new FakeCodec();
        int n = 64 * 64;
        var flat = new MapImage(new[] { new MapLevel(64, 64, Same(n), Same(n), Same(n), Same(n)) });
        string path = Write("a_n.png", FakeCodec.R16(flat));
        var report = Saver(codec).Save(Request(path, codec), Rgba32);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Verdict.Inconclusive, report.After!.Results.Single(r => r.CheckId == LayoutCheck.Id).Verdict);
    }

    static ushort[] Same(int n) => Enumerable.Repeat((ushort)(128 * 257), n).ToArray();

    [Fact]
    public void Bc7IsEncodedWithTheFullChainAndItsErrorReported()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var report = Saver(codec).Save(Request(path, codec), Bc7);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Contains(codec.Calls, c => c.Target == TexconvTarget.Bc7(MapImage.FullChain(256, 128), useGpu: false));
        Assert.Contains(report.Outcomes, o => o.DetailKey == "dds_format.fix_bc7");
        Assert.Equal("BC7_UNORM", DdsHeader.Read("a_n.dds", File.ReadAllBytes(Path.Combine(folder, "a_n.dds"))).Format.Name);
    }

    [Fact]
    public void AnExistingDdsIsBackedUpAndReplaced()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var old = Dds32(Wrong("directx-", Directx()));
        string dds = Write("a_n.dds", old);
        var report = Saver(codec).Save(Request(path, codec), Rgba32);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Path.Combine(folder, Backup.FolderName, Started.ToString("yyyyMMdd-HHmmss"), "a_n.dds"), report.BackupPath);
        Assert.Equal(old, File.ReadAllBytes(report.BackupPath!));
        Assert.Equal(Expected32(Directx()), File.ReadAllBytes(dds));
        NoTempFileLeft();
    }

    [Fact]
    public void AReadOnlyExistingDdsIsRefusedAndAReadOnlyImageIsStillSaved()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var old = Dds32(Directx());
        string dds = Write("a_n.dds", old);
        File.SetAttributes(dds, FileAttributes.ReadOnly);
        var refused = Saver(codec).Save(Request(path, codec), Rgba32);
        Assert.Equal((dds, FileFixStatus.Refused, FixKinds.ReadOnly), (refused.Path, refused.Status, refused.Kind));
        Assert.Equal(old, File.ReadAllBytes(dds));
        File.SetAttributes(dds, FileAttributes.Normal);
        File.Delete(dds);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Equal(FileFixStatus.Written, Saver(codec).Save(Request(path, codec), Rgba32).Status);
    }

    [Fact]
    public void AnImageChangedOrGoneSinceItsCheckIsRefused()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var request = Request(path, codec);
        File.WriteAllBytes(path, FakeCodec.R16(Wrong("directx-", Directx())));
        var changed = Saver(codec).Save(request, Rgba32);
        Assert.Equal((path, FileFixStatus.Refused, FixKinds.Changed), (changed.Path, changed.Status, changed.Kind));
        File.Delete(path);
        Assert.Equal(FixKinds.Missing, Saver(codec).Save(request, Rgba32).Kind);
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
    }

    [Fact]
    public void APreviewWritesNothing()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Wrong("directx-", Directx())));
        var report = Saver(codec).Preview(Request(path, codec), Rgba32);
        Assert.Equal(FileFixStatus.WouldWrite, report.Status);
        Assert.Contains(report.Outcomes, o => o.DetailKey == "layout.fix_green_inverted");
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
        Assert.Equal(FixKinds.LayoutUnconfirmed, Saver(codec).Preview(Request(path, codec, confirm: false), Rgba32).Kind);
        TempGone(codec);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AChainWhoseTopLevelDiffersFromTheImageIsVerifyFailed(int channel)
    {
        var codec = new FakeCodec
        {
            AlterChainTop = top =>
            {
                var channels = new[] { top.Red, top.Green, top.Blue, top.Alpha }.Select(c => (ushort[])c.Clone()).ToArray();
                channels[channel][5] ^= 1;
                return top with { Red = channels[0], Green = channels[1], Blue = channels[2], Alpha = channels[3] };
            },
        };
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var report = Saver(codec).Save(Request(path, codec), Rgba32);
        Assert.Equal((FileFixStatus.Refused, FixKinds.VerifyFailed), (report.Status, report.Kind));
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
        TempGone(codec);
    }

    [Fact]
    public void ATimedOutEncodeIsRefusedAndLeavesNothing()
    {
        var codec = new FakeCodec { Interfere = (call, _) => call == "encode" ? new TexconvResult(1, "", true) : null };
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var report = Saver(codec).Save(Request(path, codec), Rgba32);
        Assert.Equal((FileFixStatus.Refused, FixKinds.TimedOut), (report.Status, report.Kind));
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
        TempGone(codec);
    }

    // Creating a new file (MapFileWriter.Create).

    [Fact]
    public void ATargetThatAppearsBeforeTheMoveIsLeftAsItIs()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        string dds = Path.Combine(folder, "a_n.dds");
        var other = new byte[] { 1, 2, 3 };
        var files = new FailingFileSystem { Before = (call, _, _) => { if (call == "Move" && !File.Exists(dds)) File.WriteAllBytes(dds, other); } };
        var report = Saver(codec, files).Save(Request(path, codec), Rgba32);
        Assert.Equal((FileFixStatus.Failed, FixKinds.WriteFailed), (report.Status, report.Kind));
        Assert.Equal(other, File.ReadAllBytes(dds));
        NoTempFileLeft();
    }

    /// <summary>
    /// Another program makes a file under the new DDS's temp name between the check that it is free and the write: the
    /// save fails and that file is left as it is. Before, the clean-up deleted it as if it were the run's own.
    /// </summary>
    [Fact]
    public void AnotherProgramsFileAtTheTempNameOfANewDdsIsLeftAsItIs()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        var other = new byte[] { 9, 9 };
        string? taken = null;
        var files = new FailingFileSystem
        {
            Before = (call, _, p) =>
            {
                if (call == nameof(IFileSystem.WriteNew) && p.EndsWith(".ercc-tmp", StringComparison.Ordinal))
                    File.WriteAllBytes(taken = p, other);
            },
        };
        var report = Saver(codec, files).Save(Request(path, codec), Rgba32);
        Assert.Equal((FileFixStatus.Failed, FixKinds.WriteFailed), (report.Status, report.Kind));
        Assert.Equal(other, File.ReadAllBytes(taken!));
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
    }

    [Fact]
    public void ANewFileThatCantBeWrittenOrReadsBackWrongLeavesNothing()
    {
        var codec = new FakeCodec();
        string path = Write("a_n.png", FakeCodec.R16(Directx()));
        string dds = Path.Combine(folder, "a_n.dds");
        var failing = new FailingFileSystem { Before = (call, _, _) => { if (call == "WriteNew") throw new IOException("disk full"); } };
        Assert.Equal(FixKinds.WriteFailed, Saver(codec, failing).Save(Request(path, codec), Rgba32).Kind);
        var corrupt = new FailingFileSystem { CorruptWrite = b => b.Take(b.Length - 1).ToArray() };
        Assert.Equal(FixKinds.WriteFailed, Saver(codec, corrupt).Save(Request(path, codec), Rgba32).Kind);
        bool moved = false;
        var afterMove = new FailingFileSystem
        {
            Before = (call, _, p) =>
            {
                if (call == "Move")
                    moved = true;
                else if (moved && call == "ReadAllBytes" && p == dds)
                    File.WriteAllBytes(dds, new byte[] { 9 });
            },
        };
        Assert.Equal(FixKinds.WriteFailed, Saver(codec, afterMove).Save(Request(path, codec), Rgba32).Kind);
        Assert.False(File.Exists(dds));
        NoTempFileLeft();
    }

    // An image's size from its header.

    static int Sample(int x, int y, int c) => (x * 7 + y * 3 + c * 50) % 256;

    [Theory]
    [InlineData(1, 8)]
    [InlineData(2, 8)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(1, 16)]
    [InlineData(3, 16)]
    [InlineData(4, 16)]
    public void APngsSizeComesFromItsHeader(int channels, int bits) =>
        Assert.Equal((7, 3), ImageChannels.Size("a.png", ImageBytes.Png(7, 3, channels, bits, Sample)));

    [Fact]
    public void APalettePngsSizeComesFromItsHeader() =>
        Assert.Equal((7, 3), ImageChannels.Size("a.png", ImageBytes.PalettePng(7, 3, (x, y) => (x, y))));

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void ATgasSizeComesFromItsHeader(int channels, bool rle) =>
        Assert.Equal((7, 3), ImageChannels.Size("a.tga", ImageBytes.Tga(7, 3, channels, Sample, rle)));

    [Theory]
    [InlineData("a.tif", 3)]
    [InlineData("a.TIFF", 4)]
    public void ATifsSizeComesFromItsHeader(string name, int channels) =>
        Assert.Equal((7, 3), ImageChannels.Size(name, ImageBytes.Tif(7, 3, channels, Sample)));

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.tga")]
    [InlineData("a.tif")]
    public void AHeaderCutShortOrAnotherFileHasNoSize(string name)
    {
        var whole = name.EndsWith(".png") ? ImageBytes.Png(7, 3, 3, 8, Sample) : name.EndsWith(".tga") ? ImageBytes.Tga(7, 3, 3, Sample) : ImageBytes.Tif(7, 3, 3, Sample);
        Assert.Null(ImageChannels.Size(name, whole[..10]));
        Assert.Null(ImageChannels.Size("a.bmp", whole));
    }

    // The images to-dds finds.

    string Touch(string relative)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[] { 1 });
        return path;
    }

    [Fact]
    public void AFolderGivesItsNormalMapImagesOnly()
    {
        string[] wanted = { Touch(@"p\A_n.png"), Touch(@"p\B_N.TGA"), Touch(@"p\sub\C_n.tif"), Touch(@"p\D_n.tiff") };
        Touch(@"p\A_n.dds");
        Touch(@"p\A_a.png");
        Touch(@"p\E.png");
        Touch(@"p\_backup\20261120-120000\F_n.png");
        Assert.Equal(wanted.OrderBy(p => p, StringComparer.OrdinalIgnoreCase),
            FileDiscovery.NormalMapImages(new[] { Path.Combine(folder, "p") }));
    }

    [Fact]
    public void AnImageNamedDirectlyIsKeptAndOneNameInTwoFoldersGivesBoth()
    {
        // Since the 2026-11-23 review (finding 2): every file, whatever its name; before, only the first.
        string named = Touch(@"q\anything.png");
        string first = Touch(@"r\a\X_n.png");
        string second = Touch(@"r\b\X_n.png");
        Assert.Equal(new[] { named }, FileDiscovery.NormalMapImages(new[] { named }));
        Assert.Equal(new[] { first, second }, FileDiscovery.NormalMapImages(new[] { Path.Combine(folder, "r") }));
    }
}
