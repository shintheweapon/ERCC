using System.Collections.Concurrent;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Writing;
using ERConventionChecker.Tests.Maps;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary>
/// Phase 5b part 3: the map fixes on the game's own normal maps (ERCC_PARTS, ERCC_CONVENTIONS and ERCC_TEXCONV), on
/// copies in a temporary folder, one map at a time; the game's files are only read.
/// <list type="bullet">
/// <item>Every unique map whose layout row has a fix (a wrong layout read strongly or weakly), fixed DDS-only at 32 bpp
/// with the confirms, reads DirectX afterwards.</item>
/// <item>A stated sample of maps that pass at High confidence (every 50th in sorted order), corrupted to green
/// inverted at 32 bpp and fixed, comes back equal to the original's 32 bpp decode, bit for bit.</item>
/// </list>
/// </summary>
public class MapFixRegressionTests(ITestOutputHelper log) : IDisposable
{
    static readonly DateTime Started = new(2026, 11, 20, 12, 0, 0);

    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapfixreg_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    [MapRegressionFact]
    public void TheGamesMapsAreFixedToDirectXAndACorruptedSampleComesBackExactly()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        var maps = Directory.EnumerateFiles(parts, "*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith("_n.dds", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .GroupBy(p => Path.GetFileName(p).ToLowerInvariant()).Select(g => g.First()).ToList();
        var texconv = new TexconvProcess(TexconvFactAttribute.Path);
        var layouts = new ConcurrentDictionary<string, CheckResult>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(maps, new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
        {
            var check = MapFiles.Check(path, texconv);
            Assert.True(check.ReadError == null, $"{path}: {check.ReadError}");
            layouts[path] = check.Results.Single(r => r.CheckId == LayoutCheck.Id);
        });
        var runner = new MapFixRunner(new DiskFileSystem(), texconv, Started);
        MapFixRequest Request(string path)
        {
            var check = MapFiles.Check(path, texconv);
            var choice = MapFixChoice.Choose(check.Results, "all", new[] { LayoutCheck.Id }, confirmLayout: true);
            return new MapFixRequest(path, check.ContentHash!, check.Results, choice.Chosen) { DdsOnly = true, ConfirmLayout = true, ConfirmNotNormal = true };
        }
        var problems = new List<string>();
        var lines = new List<string>();

        var fixable = maps.Where(p => MapFixChoice.IsFixable(layouts[p])).ToList();
        foreach (var map in fixable)
        {
            string copy = Path.Combine(folder, "fixable", Path.GetFileName(map));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(map, copy);
            var report = runner.FixFile(Request(copy), MapWriteOptions.Default).Single();
            string after = report.After?.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey ?? "-";
            lines.Add($"  {Path.GetFileName(map)}\t{layouts[map].Verdict} {layouts[map].DetailKey}\t{report.Status} {report.Kind}\tafter {after}");
            if (report.Status != FileFixStatus.Written || after != "layout.directx")
                problems.Add($"{Path.GetFileName(map)}: {report.Status} {report.Kind} {report.Message}, after {after}");
            File.Delete(copy);
        }

        var passing = maps.Where(p => layouts[p] is { Verdict: Verdict.Pass, Confidence: Confidence.High }).ToList();
        var sample = passing.Where((_, i) => i % 50 == 0).ToList();
        foreach (var map in sample)
        {
            var bytes = File.ReadAllBytes(map);
            var info = DdsHeader.Read(Path.GetFileName(map), bytes);
            string decodeFolder = Directory.CreateDirectory(Path.Combine(folder, "decode")).FullName;
            string input = Path.Combine(decodeFolder, "in.dds");
            File.WriteAllBytes(input, DdsHeader.AsUnorm(bytes, info));
            Assert.Equal(0, texconv.Decode(input, decodeFolder, false, info.Mips).ExitCode);
            var original = MapImage.ReadDecoded(Path.GetFileName(map), Path.Combine(decodeFolder, "in.dds"), info.Width, info.Height, info.Mips);
            Directory.Delete(decodeFolder, true);
            string copy = Path.Combine(folder, "sample", Path.GetFileName(map));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllBytes(copy, Dds32(MapTransform.InvertGreen(original)));
            var report = runner.FixFile(Request(copy), MapWriteOptions.Default).Single();
            bool exact = report.Status == FileFixStatus.Written && File.ReadAllBytes(copy).AsSpan().SequenceEqual(Dds32(original));
            lines.Add($"  sample {Path.GetFileName(map)}\t{report.Status} {report.Kind}\texact {exact}");
            if (!exact)
                problems.Add($"sample {Path.GetFileName(map)}: {report.Status} {report.Kind} {report.Message}, not the original's 32 bpp decode");
            File.Delete(copy);
        }

        string text = $"Map fix regression: {maps.Count} unique maps; {fixable.Count} with a layout fix; a sample of {sample.Count} of the {passing.Count} that pass at High.\n"
            + string.Join("\n", lines) + "\n";
        log.WriteLine(text);
        RegressionReport.Write(text);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // 5a's counts: 15 Fail Medium, 2 Fail Low and 22 Need User Review Low layout rows, each a wrong layout.
        Assert.Equal(39, fixable.Count);
        Assert.Equal(20, sample.Count);
    }
}
