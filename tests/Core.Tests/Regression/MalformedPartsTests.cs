using System.Diagnostics;
using System.Globalization;
using System.Text;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Tests.Malformed;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary>
/// Phase 4c on every vanilla part (paths from ERCC_PARTS, none in the repo): three damaged copies of each, different
/// on each part, checked and previewed in memory, one at a time. ERCC_REPORT, when set, gets the report.
/// </summary>
public class MalformedPartsTests(ITestOutputHelper log)
{
    [RegressionFact]
    public void DamagedCopiesOfEveryPartGiveAnOutcome()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        var problems = new List<string>();
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var slowest = (Name: "", Ms: 0L);
        int cases = 0;
        var clock = Stopwatch.StartNew();
        var files = FileDiscovery.FlverFiles(new[] { parts });
        for (int i = 0; i < files.Count; i++)
        {
            var original = File.ReadAllBytes(files[i]);
            foreach (var c in Damage.Few(Path.GetFileNameWithoutExtension(files[i]), original, seed: i + 1))
            {
                var watch = Stopwatch.StartNew();
                var result = InMemory.Run(c.Name, c.Bytes);
                if (watch.ElapsedMilliseconds > slowest.Ms)
                    slowest = (c.Name, watch.ElapsedMilliseconds);
                cases++;
                problems.AddRange(result.Problems);
                kinds[result.Kind] = kinds.GetValueOrDefault(result.Kind) + 1;
            }
        }
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"Malformed parts: {files.Count} parts, {cases} damaged copies, {clock.Elapsed.TotalSeconds:0} s; slowest {slowest.Name} {slowest.Ms} ms.");
        foreach (var (kind, count) in kinds)
            report.AppendLine(CultureInfo.InvariantCulture, $"  {count,6}  {kind}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Problems: {problems.Count}");
        foreach (var p in problems.Take(30))
            report.AppendLine("  " + p);
        log.WriteLine(report.ToString());
        if (Environment.GetEnvironmentVariable("ERCC_REPORT") is { Length: > 0 } reportPath)
            File.AppendAllText(reportPath, report.ToString(), new UTF8Encoding(false));
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(30)));
    }
}
