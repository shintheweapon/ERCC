using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Writing;
using ERConventionChecker.Tests.Regression;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5b part 2, opt-in: the map fix runner with the real texconv (ERCC_TEXCONV), on real files of every kind, and
/// the BC7 limits on game maps (ERCC_PARTS as well). Each fixed map must read DirectX afterwards and pass verify.
/// </summary>
public sealed class RealMapFixTests(ITestOutputHelper log) : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_realfix_{Guid.NewGuid():N}")).FullName;
    static readonly DateTime Started = new(2026, 11, 20, 12, 0, 0);

    public void Dispose() => Directory.Delete(folder, true);

    static TexconvProcess Texconv => new(TexconvFactAttribute.Path);

    static MapImage Directx(int w = 512, int h = 256, int levels = 10, int bits = 8) => MapTransformTests.Image("directx+", w, h, bits, levels);

    static MapImage Wrong(MapImage image) => MapTransform.InvertGreen(image);

    string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    static MapFixRequest Request(string path, bool ddsOnly = false)
    {
        var outcome = MapFiles.Check(path, Texconv);
        Assert.True(outcome.ReadError == null, outcome.ReadError);
        var choice = MapFixChoice.Choose(outcome.Results, "all", null, confirmLayout: true);
        return new MapFixRequest(path, outcome.ContentHash!, outcome.Results, choice.Chosen) { ConfirmLayout = true, DdsOnly = ddsOnly };
    }

    static string LayoutAfter(FileFixReport report) => report.After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey;

    static void Written(FileFixReport report) =>
        Assert.True(report.Status == FileFixStatus.Written, $"{Path.GetFileName(report.Path)}: {report.Status} {report.Kind} {report.Message}");

    [TexconvFact]
    public void A32BppDdsIsFixedExactly()
    {
        string path = Write("a_n.dds", Dds32(Wrong(Directx())));
        var report = Assert.Single(new MapFixRunner(new DiskFileSystem(), Texconv, Started).FixFile(Request(path, ddsOnly: true), MapWriteOptions.Default));
        Written(report);
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(path));
        Assert.Equal("layout.directx", LayoutAfter(report));
    }

    [TexconvFact]
    public void ADdsIsFixedToBc7WithEitherEncoder()
    {
        foreach (string encoder in MapWriteOptions.Encoders)
        {
            string path = Write($"{encoder}_n.dds", Dds32(Wrong(Directx())));
            var report = Assert.Single(new MapFixRunner(new DiskFileSystem(), Texconv, Started).FixFile(Request(path, ddsOnly: true),
                new MapWriteOptions(MapWriteOptions.Bc7, encoder)));
            Written(report);
            var info = DdsHeader.Read(path, File.ReadAllBytes(path));
            Assert.Equal(("BC7_UNORM", 10), (info.Format.Name, info.Mips));
            Assert.Equal("layout.directx", LayoutAfter(report));
            var bc7 = Assert.Single(report.Outcomes, o => o.DetailKey == "dds_format.fix_bc7");
            log.WriteLine($"{encoder}: top level mean {bc7.Numbers["mean"]}, p99 {bc7.Numbers["p99"]}");
        }
    }

    /// <summary>
    /// BC1, BC3 and BC5, as modders export them, made by texconv from a wrong map, are fixed at 32 bpp. The map's blue
    /// and alpha are solid, as a normal map's are: the test pattern in the other tests' blue made BC1 read as "may
    /// not be a normal map" (red-green correlation 0.778), likely because BC1 shares one colour line across red,
    /// green and blue in each block.
    /// </summary>
    [TexconvFact]
    public void BlockCompressedInputsAreFixed()
    {
        var solid = new MapImage(Wrong(Directx()).Levels.Select(l => l with
        {
            Blue = Enumerable.Repeat((ushort)65535, l.Width * l.Height).ToArray(),
            Alpha = Enumerable.Repeat((ushort)65535, l.Width * l.Height).ToArray(),
        }).ToList());
        foreach (string format in new[] { "BC1_UNORM", "BC3_UNORM", "BC5_UNORM" })
        {
            string r16 = Write("wrong.dds", FakeCodec.R16(solid));
            string output = Directory.CreateDirectory(Path.Combine(folder, format)).FullName;
            var made = ProcessRun.Run(TexconvFactAttribute.Path, new[] { "-nologo", "-m", "10", "-f", format, "-ft", "dds", "-y", "-o", output, r16 },
                TexconvLimits.DefaultEncode, 1L << 30);
            Assert.Equal(0, made.ExitCode);
            string path = Path.Combine(output, "wrong.dds");
            var request = Request(path, ddsOnly: true);
            var normalLike = request.Results.Single(r => r.CheckId == NormalLikeCheck.Id);
            var layout = request.Results.Single(r => r.CheckId == LayoutCheck.Id);
            log.WriteLine($"{format}: {layout.Verdict} {layout.DetailKey}; {normalLike.Verdict} {normalLike.DetailKey} " +
                string.Join(", ", normalLike.Numbers.Select(n => $"{n.Key} {n.Value:0.###}")));
            var report = Assert.Single(new MapFixRunner(new DiskFileSystem(), Texconv, Started).FixFile(request, MapWriteOptions.Default));
            Written(report);
            Assert.Equal("layout.directx", LayoutAfter(report));
        }
    }

    static ImageBytes.Sample Sample(MapImage image, int bits) => (x, y, c) =>
    {
        var l = image.Levels[0];
        ushort v = c switch { 0 => l.Red[y * l.Width + x], 1 => l.Green[y * l.Width + x], 2 => l.Blue[y * l.Width + x], _ => l.Alpha[y * l.Width + x] };
        return bits == 8 ? v / 257 : v;
    };

    /// <summary>Every image kind with a wrong layout is fixed in place and keeps its channels (RGB stays RGB).</summary>
    [TexconvFact]
    public void EveryImageKindIsFixedAndKeepsItsChannels()
    {
        var eight = Wrong(Directx(levels: 1));
        var sixteen = Wrong(Directx(levels: 1, bits: 16));
        var kinds = new (string Name, byte[] Bytes, bool AcceptAlpha, ImageLayout After)[]
        {
            ("rgb8_n.png", ImageBytes.Png(512, 256, 3, 8, Sample(eight, 8)), false, ImageLayout.Rgb),
            ("rgba8_n.png", ImageBytes.Png(512, 256, 4, 8, Sample(eight, 8)), false, ImageLayout.Rgba),
            ("rgba16_n.png", ImageBytes.Png(512, 256, 4, 16, Sample(sixteen, 16)), false, ImageLayout.Rgba),
            ("rgb16_n.png", ImageBytes.Png(512, 256, 3, 16, Sample(sixteen, 16)), true, ImageLayout.Rgba),
            ("srgb8_n.png", ImageBytes.Png(512, 256, 3, 8, Sample(eight, 8), srgb: true), false, ImageLayout.Rgb),
            ("rgb8_n.tga", ImageBytes.Tga(512, 256, 3, Sample(eight, 8)), false, ImageLayout.Rgb),
            ("rgba8_n.tga", ImageBytes.Tga(512, 256, 4, Sample(eight, 8)), false, ImageLayout.Rgba),
            ("rle8_n.tga", ImageBytes.Tga(512, 256, 3, Sample(eight, 8), rle: true), false, ImageLayout.Rgb),
            ("rgb8_n.tif", ImageBytes.Tif(512, 256, 3, Sample(eight, 8)), false, ImageLayout.Rgb),
            ("rgba8_n.tiff", ImageBytes.Tif(512, 256, 4, Sample(eight, 8)), false, ImageLayout.Rgba),
        };
        var failures = new List<string>();
        foreach (var (name, bytes, acceptAlpha, after) in kinds)
        {
            string path = Write(name, bytes);
            var report = Assert.Single(new MapFixRunner(new DiskFileSystem(), Texconv, Started).FixFile(Request(path) with { AcceptAlpha = acceptAlpha }, MapWriteOptions.Default));
            var channels = ImageChannels.Read(name, File.ReadAllBytes(path));
            string line = $"{name}: {report.Status} {report.Kind} {report.Message}; after {channels}; layout {(report.After != null ? LayoutAfter(report) : "-")}";
            log.WriteLine(line);
            if (report.Status != FileFixStatus.Written || channels?.Layout != after || LayoutAfter(report) != "layout.directx")
                failures.Add(line);
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>A 1,024 x 512 RGB source and its 512 x 256 DDS, both green inverted: the DDS is rebuilt from the fixed source at its own size.</summary>
    [TexconvFact]
    public void ASourceOfAnotherSizeIsScaledToItsDds()
    {
        string image = Write("a_n.png", ImageBytes.Png(1024, 512, 3, 8, Sample(Wrong(Directx(1024, 512, 1)), 8)));
        string dds = Write("a_n.dds", Dds32(Wrong(Directx())));
        var source = Request(image);
        var request = Request(dds) with { Source = new MapFixSource(image, source.ContentHash, source.Results, source.Chosen), Use = MapSourceChoice.Source };
        var reports = new MapFixRunner(new DiskFileSystem(), Texconv, Started).FixFile(request, MapWriteOptions.Default);
        Assert.Equal(2, reports.Count);
        Assert.All(reports, Written);
        var info = DdsHeader.Read(dds, File.ReadAllBytes(dds));
        Assert.Equal((512, 256, 10), (info.Width, info.Height, info.Mips));
        Assert.Equal("layout.directx", LayoutAfter(reports[1]));
        Assert.Equal(ImageLayout.Rgb, ImageChannels.Read(image, File.ReadAllBytes(image))!.Layout);
    }

    /// <summary>
    /// Your BC7 limits on game maps: three of them (the first 512 x 512 ones that read DirectX, by path), green
    /// inverted at 32 bpp, then fixed DDS-only to BC7 with the CPU encoder; verify must accept each.
    /// </summary>
    [MapRegressionFact]
    public void TheBc7LimitsHoldOnGameMaps()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        var maps = Directory.EnumerateFiles(parts, "*_n.dds", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
        int fixedCount = 0;
        var failures = new List<string>();
        foreach (string map in maps)
        {
            var bytes = File.ReadAllBytes(map);
            var info = DdsHeader.Read(map, bytes);
            if (info.Width != 512 || info.Height != 512)
                continue;
            var check = MapFiles.Check(map, Texconv);
            if (check.Results.FirstOrDefault(r => r.CheckId == LayoutCheck.Id)?.DetailKey != "layout.directx")
                continue;
            string output = Directory.CreateDirectory(Path.Combine(folder, $"g{fixedCount}")).FullName;
            File.WriteAllBytes(Path.Combine(output, "input.dds"), bytes);
            Assert.Equal(0, Texconv.Decode(Path.Combine(output, "input.dds"), output, false, info.Mips).ExitCode);
            var image = MapImage.ReadDecoded(Path.GetFileName(map), Path.Combine(output, "input.dds"), 512, 512, info.Mips);
            string path = Write($"game{fixedCount}_n.dds", Dds32(Wrong(image)));
            var report = Assert.Single(new MapFixRunner(new DiskFileSystem(), Texconv, Started).FixFile(Request(path, ddsOnly: true),
                new MapWriteOptions(MapWriteOptions.Bc7, MapWriteOptions.Cpu)));
            var bc7 = report.Outcomes.FirstOrDefault(o => o.DetailKey == "dds_format.fix_bc7");
            log.WriteLine($"{Path.GetFileName(map)}: {report.Status} {report.Kind} {report.Message} mean {bc7?.Numbers["mean"]} p99 {bc7?.Numbers["p99"]}");
            if (report.Status != FileFixStatus.Written)
                failures.Add($"{Path.GetFileName(map)}: {report.Kind} {report.Message}");
            if (++fixedCount == 3)
                break;
        }
        Assert.Equal(3, fixedCount);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}

/// <summary>
/// Phase 5b part 2, opt-in: memory, in a process of its own (the memory side task, 2026-11-22). The test used to fix the
/// map in the test process under a limit it raised to what the process held plus 2 GB, which lifted the run's own cap
/// while it ran; now <c>ercc</c> fixes it, started fresh with a 4 GB limit. A fresh <c>ercc</c> checks and fixes the map
/// in one process, which needs more than the default 2 GB (it runs out and leaves the map unchanged; measured
/// 2026-11-22), so the test claims the 4 GB choice, the user's choice; the README says so. Alone, since the map it
/// writes takes much memory for a moment.
/// </summary>
[Collection(Alone.Name)]
public sealed class RealMapFixMemoryTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_realfixmem_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>
    /// The built ercc's run on a file, as its own process under a memory limit, its settings and logs in this test's
    /// folder; the settings set English, so its messages read the same on every machine.
    /// </summary>
    internal static Task<(int Code, string Output, string Error)> Ercc(string folder, string limit, params string[] args)
    {
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"language\": \"en\" }");
        return ErccProcess.Run(args, new Dictionary<string, string> { ["DOTNET_GCHeapHardLimit"] = limit, ["ERCC_SETTINGS_DIR"] = folder },
            TimeSpan.FromMinutes(5));
    }

    /// <summary>
    /// An 8,192 map with a full chain, green inverted, written as a 32 bpp DDS. The memory its image took is given back
    /// before ercc runs, so the test process holds no more than it did.
    /// </summary>
    internal static string WriteBigMap(string folder)
    {
        const int side = 8192;
        string path = Path.Combine(folder, "big_n.dds");
        using (var stream = File.Create(path))
            DdsWriter.WriteRgba32(stream, MapTransform.InvertGreen(MapTransformTests.Image("directx+", side, side, 8, MapImage.FullChain(side, side))));
        MemoryLimit.Reclaim();
        return path;
    }

    /// <summary>
    /// The 8,192 map fixed DDS-only at 32 bpp by ercc, started fresh with a 4 GB limit, then checked by ercc the same
    /// way: both exit 0, so the fix was written and the map reads DirectX.
    /// </summary>
    [TexconvFact]
    public async Task An8192MapIsFixedByErccUnderFourGigabytes()
    {
        const string fourGb = "0x100000000";
        string path = WriteBigMap(folder);
        var (code, output, error) = await Ercc(folder, fourGb, "fix", path, "--select", "all", "--confirm-layout", "--dds-only", "--texconv", TexconvFactAttribute.Path);
        Assert.True(code == 0, $"ercc fix exited {code}\n{output}\n{error}");
        (code, output, error) = await Ercc(folder, fourGb, "check", path, "--texconv", TexconvFactAttribute.Path);
        Assert.True(code == 0, $"ercc check exited {code}\n{output}\n{error}");
    }
}
