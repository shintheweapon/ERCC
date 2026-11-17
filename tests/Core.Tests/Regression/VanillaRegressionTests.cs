using System.Text;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary>A test that runs only when ERCC_PARTS and ERCC_CONVENTIONS name folders on this machine.</summary>
public sealed class RegressionFactAttribute : FactAttribute
{
    public RegressionFactAttribute()
    {
        if (!Directory.Exists(Environment.GetEnvironmentVariable("ERCC_PARTS") ?? "")
            || !Directory.Exists(Environment.GetEnvironmentVariable("ERCC_CONVENTIONS") ?? ""))
            Skip = "set ERCC_PARTS (unpacked vanilla parts) and ERCC_CONVENTIONS (er_conventions' docs/er_conventions)";
    }
}

/// <summary>
/// The Core numbers on every vanilla part against er_conventions' CSVs, mesh for mesh, and a report of the verdicts.
/// Paths come from environment variables only, so none is in the repo. ERCC_REPORT, when set, names a file for the
/// report as well.
/// </summary>
public class VanillaRegressionTests(ITestOutputHelper log)
{
    [RegressionFact]
    public void CoreNumbersEqualTheCsvsAndTheVerdictsAreReported()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        string conventions = Environment.GetEnvironmentVariable("ERCC_CONVENTIONS")!;
        var winding = Csv.Read(Path.Combine(conventions, "winding.csv")).ToDictionary(r => (r["part"], int.Parse(r["mesh"])));
        var frames = Csv.Read(Path.Combine(conventions, "tangent_frames.csv")).ToDictionary(r => (r["part"], int.Parse(r["mesh"])));
        var mismatches = new List<string>();
        var results = new List<CheckResult>();
        int windingRows = 0, frameRows = 0;
        var files = FileDiscovery.FlverFiles(new[] { parts });
        foreach (var path in files)
        {
            var flver = FlverSource.Load(path);
            string part = Path.GetFileNameWithoutExtension(path);
            foreach (var mesh in flver.Meshes)
            {
                var key = (part, mesh.Index);
                if (winding.TryGetValue(key, out var w))
                {
                    windingRows++;
                    var (with, against, skipped) = WindingCheck.Count(mesh);
                    // to_csv leaves a kind the mesh lacks empty: no LOD0 face set without motion blur.
                    string core = mesh.FaceSets.Any(fs => fs.Kind.IsLod0) ? $"{with} {against} {skipped}" : "  ";
                    Expect(mismatches, key, "lod0", $"{w["lod0_with"]} {w["lod0_against"]} {w["lod0_skipped"]}", core);
                    Expect(mismatches, key, "normal_w", $"{w["normal_w_min"]} {w["normal_w_max"]} {w["normal_w_values"]}",
                        mesh.NormalW.Count == 0 ? "  " : $"{mesh.NormalW.Min()} {mesh.NormalW.Max()} {mesh.NormalW.Distinct().Count()}");
                }
                if (frames.TryGetValue(key, out var f))
                {
                    frameRows++;
                    var corners = FrameCorners.Of(mesh);
                    int heldMirrored = corners.Count(c => c.UvSign > 0 && c.WRule), mirrored = corners.Count(c => c.UvSign > 0);
                    int heldUnmirrored = corners.Count(c => c.UvSign < 0 && c.WRule), unmirrored = corners.Count(c => c.UvSign < 0);
                    Expect(mismatches, key, "frames",
                        $"{f["w_rule_held_mirrored"]} {f["corners_mirrored"]} {f["w_rule_held_unmirrored"]} {f["corners_unmirrored"]}",
                        $"{heldMirrored} {mirrored} {heldUnmirrored} {unmirrored}");
                    Expect(mismatches, key, "cloth_material_file", f["cloth_material_file"], mesh.IsCloth ? "yes" : "no");
                }
            }
            results.AddRange(CheckRegistry.Run(flver));
        }
        var report = Report(files.Count, results);
        log.WriteLine(report);
        if (Environment.GetEnvironmentVariable("ERCC_REPORT") is { Length: > 0 } reportPath)
            File.WriteAllText(reportPath, report, new UTF8Encoding(false));
        Assert.Equal(winding.Count, windingRows);
        Assert.Equal(frames.Count, frameRows);
        Assert.True(mismatches.Count == 0,
            $"{mismatches.Count} mismatches in {mismatches.Select(m => m.Split(' ')[0] + m.Split(' ')[2]).Distinct().Count()} meshes:\n"
            + string.Join("\n", mismatches.Take(20)));
    }

    static void Expect(List<string> mismatches, (string, int) key, string what, string expected, string actual)
    {
        if (expected != actual)
            mismatches.Add($"{key.Item1} mesh {key.Item2} {what}: csv '{expected}', core '{actual}'");
    }

    static string Report(int files, List<CheckResult> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"files {files}, results {results.Count}");
        foreach (var check in results.GroupBy(r => r.CheckId))
        {
            sb.Append($"{check.Key}: ");
            sb.Append(string.Join(", ", check.GroupBy(r => r.Verdict).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
            var confidences = check.Where(r => r.Confidence.HasValue).GroupBy(r => r.Confidence!.Value).OrderByDescending(g => g.Key);
            if (confidences.Any())
                sb.Append("; confidence " + string.Join(", ", confidences.Select(g => $"{g.Key} {g.Count()}")));
            sb.AppendLine();
        }
        foreach (var (title, verdict) in new[] { ("Fails:", Verdict.Fail), ("Need user review:", Verdict.Review) })
        {
            sb.AppendLine(title);
            foreach (var r in results.Where(r => r.Verdict == verdict).OrderBy(r => r.CheckId).ThenBy(r => r.File))
            {
                string numbers = string.Join(" ", r.Numbers.Select(n => $"{n.Key}={Math.Round(n.Value, 4)}"));
                sb.AppendLine($"  {r.CheckId}\t{r.File}\tmesh {r.Mesh}\t{r.Confidence}\t{numbers}");
            }
        }
        return sb.ToString();
    }
}

/// <summary>A small CSV reader for er_conventions' files: a header row, quoted fields with doubled quotes.</summary>
static class Csv
{
    public static List<Dictionary<string, string>> Read(string path)
    {
        var rows = File.ReadAllLines(path, Encoding.UTF8).Where(l => l.Length > 0).Select(Split).ToList();
        var header = rows[0];
        return rows.Skip(1).Select(r => header.Select((h, i) => (h, v: i < r.Count ? r[i] : "")).ToDictionary(x => x.h, x => x.v)).ToList();
    }

    static List<string> Split(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else current.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        fields.Add(current.ToString());
        return fields;
    }
}
