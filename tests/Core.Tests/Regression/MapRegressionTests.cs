using System.Collections.Concurrent;
using System.Text;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Tests.Maps;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary>A test that runs only when ERCC_PARTS, ERCC_CONVENTIONS and ERCC_TEXCONV are all set.</summary>
public sealed class MapRegressionFactAttribute : FactAttribute
{
    public MapRegressionFactAttribute()
    {
        if (!Directory.Exists(Environment.GetEnvironmentVariable("ERCC_PARTS") ?? "")
            || !Directory.Exists(Environment.GetEnvironmentVariable("ERCC_CONVENTIONS") ?? "")
            || !File.Exists(TexconvFactAttribute.Path))
            Skip = "set ERCC_PARTS, ERCC_CONVENTIONS and ERCC_TEXCONV";
    }
}

/// <summary>
/// Phase 5a: the map checks on every unique vanilla <c>_n.dds</c> (one per file name, as er_conventions'
/// <c>normal_maps</c>), against er_conventions' <c>layout_maps.csv</c>, and a report of the verdicts. Paths come from
/// environment variables only.
/// </summary>
public class MapRegressionTests(ITestOutputHelper log)
{
    /// <summary>The game's normal maps that red-green correlation flags (the 5a probe's table; the user's threshold).</summary>
    static readonly string[] NotNormalLike =
        { "HD_M_2010_n.dds", "HD_M_1790_n.dds", "LG_M_1790_n.dds", "BD_M_1790_n.dds", "BD_M_1610_Tear_n.dds", "FG_A_6005_n.dds", "HD_F_1630_hair_n.dds" };

    [MapRegressionFact]
    public void TheLayoutTestMatchesTheCsvAndTheVerdictsAreReported()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        string conventions = Environment.GetEnvironmentVariable("ERCC_CONVENTIONS")!;
        var csv = Csv.Read(Path.Combine(conventions, "layout_maps.csv")).ToDictionary(r => r["file"].ToLowerInvariant());
        var maps = Directory.EnumerateFiles(parts, "*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith("_n.dds", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .GroupBy(p => Path.GetFileName(p).ToLowerInvariant()).Select(g => g.First()).ToList();
        var texconv = new TexconvProcess(TexconvFactAttribute.Path);
        var mismatches = new ConcurrentBag<string>();
        var boundaries = new ConcurrentBag<string>();
        var ties = new ConcurrentBag<string>();
        var rows = new ConcurrentBag<CheckResult>();
        Parallel.ForEach(maps, new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
        {
            var read = MapSource.Read(path, texconv);
            var reading = LayoutTest.TestMap(read.Pixels!);
            // The rows as MapChecks gives them, without running the layout test twice.
            rows.Add(LayoutCheck.Run(read.FileName, reading));
            rows.Add(DdsFormatCheck.Run(read));
            rows.Add(NormalLikeCheck.Run(read.FileName, read.Pixels!));
            if (!csv.TryGetValue(read.FileName.ToLowerInvariant(), out var row))
            {
                mismatches.Add($"{read.FileName}: not in the CSV");
                return;
            }
            void Expect(string what, string expected, string actual)
            {
                if (expected != actual)
                    mismatches.Add($"{read.FileName} {what}: csv '{expected}', core '{actual}'");
            }
            Expect("size", $"{row["width"]} {row["height"]}", $"{read.Pixels!.Width} {read.Pixels.Height}");
            // A tie (red and green alike) is decided by rounding in either program; the tool calls it a tie (user, 2026-11-20).
            if (reading.Outcome != LayoutTest.Untestable && Math.Abs(Math.Abs(reading.DirectX) - Math.Abs(reading.Swapped)) < Thresholds.LayoutTie)
                ties.Add($"{read.FileName}: csv {row["outcome"]}, core {reading.Outcome}, {reading.DirectX:R} and {reading.Swapped:R}");
            else
                Expect("outcome", row["outcome"], reading.Outcome);
            Expect("tiles", $"{row["tiles_directx_plus"]} {row["tiles_directx_minus"]} {row["tiles_swapped_plus"]} {row["tiles_swapped_minus"]} {row["tiles_skipped"]}",
                $"{reading.Tiles["directx+"]} {reading.Tiles["directx-"]} {reading.Tiles["swapped+"]} {reading.Tiles["swapped-"]} {reading.Tiles["skipped"]}");
            foreach (var (column, value) in new[] { ("directx_correlation", reading.DirectX), ("swapped_correlation", reading.Swapped) })
            {
                string cell = row[column];
                if (cell.Length == 0 || double.IsNaN(value))
                {
                    Expect(column, cell, double.IsNaN(value) ? "" : value.ToString("R"));
                    continue;
                }
                // The CSV holds round(x, 4): within half a unit of the 4th decimal, and a value on that edge is reported.
                double diff = Math.Abs(value - double.Parse(cell, System.Globalization.CultureInfo.InvariantCulture));
                if (Math.Abs(diff - 0.00005) < 1e-9)
                    boundaries.Add($"{read.FileName} {column}: csv {cell}, core {value:R}");
                else if (diff > 0.00005)
                    mismatches.Add($"{read.FileName} {column}: csv {cell}, core {value:R}");
            }
        });
        var results = rows.ToList();
        var report = Report(maps.Count, results, boundaries.ToList()) + $"Ties ({ties.Count}):\n" + string.Join("\n", ties.OrderBy(t => t)) + "\n";
        log.WriteLine(report);
        RegressionReport.Write(report);
        Assert.True(mismatches.IsEmpty, $"{mismatches.Count} mismatches:\n" + string.Join("\n", mismatches.OrderBy(m => m).Take(30)));
        Assert.Equal(csv.Count, maps.Count);
        string Counts(string check) => string.Join(", ", results.Where(r => r.CheckId == check).GroupBy(r => (r.Verdict, r.Confidence))
            .OrderBy(g => g.Key.Verdict).ThenByDescending(g => g.Key.Confidence).Select(g => $"{g.Key.Verdict} {g.Key.Confidence} {g.Count()}"));
        Assert.Equal("Pass High 984, Pass Medium 270, Pass Low 93, Review Low 22, Fail Medium 15, Fail Low 2, Inconclusive  51", Counts(LayoutCheck.Id));
        Assert.Equal($"Info  {maps.Count}", Counts(DdsFormatCheck.Id));
        Assert.All(results.Where(r => r.CheckId == DdsFormatCheck.Id), r => Assert.Equal("BC7_UNORM", r.Words["format"]));
        Assert.Equal(new[] { "HD_F_1630_hair_n.dds" }, ties.Select(t => t.Split(':')[0]));
        Assert.Equal(NotNormalLike.OrderBy(n => n), results.Where(r => r.CheckId == NormalLikeCheck.Id && r.Verdict == Verdict.Review)
            .Select(r => r.File).OrderBy(n => n));
    }

    static string Report(int maps, List<CheckResult> results, List<string> boundaries)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Vanilla map regression: {maps} unique _n.dds.");
        foreach (var check in results.GroupBy(r => r.CheckId).OrderBy(g => g.Key))
            sb.AppendLine($"{check.Key}: " + string.Join(", ", check.GroupBy(r => (r.Verdict, r.Confidence)).OrderBy(g => g.Key.Verdict)
                .ThenByDescending(g => g.Key.Confidence).Select(g => $"{g.Key.Verdict} {g.Key.Confidence} {g.Count()}")));
        foreach (var (title, verdict) in new[] { ("Fails:", Verdict.Fail), ("Need user review:", Verdict.Review) })
        {
            sb.AppendLine(title);
            foreach (var r in results.Where(r => r.Verdict == verdict).OrderBy(r => r.CheckId).ThenBy(r => r.File))
                sb.AppendLine($"  {r.CheckId}\t{r.File}\t{r.Confidence}\t" + string.Join(" ", r.Numbers.Select(n => $"{n.Key}={Math.Round(n.Value, 4)}")));
        }
        sb.AppendLine($"Values on a rounding edge of the CSV ({boundaries.Count}):");
        foreach (var b in boundaries.OrderBy(b => b))
            sb.AppendLine("  " + b);
        return sb.ToString();
    }
}
