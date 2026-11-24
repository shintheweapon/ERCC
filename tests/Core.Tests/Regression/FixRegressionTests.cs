using System.Globalization;
using System.Numerics;
using System.Text;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using SoulsFormats;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary>
/// The fixes on every vanilla part, in memory only. Paths come from ERCC_PARTS, so none is in the repo; ERCC_REPORT,
/// when set, names the run's report file, which gets this report too (<see cref="RegressionReport"/>).
/// </summary>
public class FixRegressionTests(ITestOutputHelper log)
{
    static readonly string[] Ids = { "winding", "tangent", "w_rule", "cloth_w", "normal_w" };

    /// <summary>A fresh copy of a part from its bytes, so each fix starts from the file as it is.</summary>
    static FLVER2 Copy(byte[] bytes) => FLVER2.Read(bytes);

    static Dictionary<(int Mesh, string Id), CheckResult> Results(FLVER2 flver) =>
        CheckRegistry.Run(FlverSource.FromFlver("part.flver", flver)).ToDictionary(r => (r.Mesh, r.CheckId));

    /// <summary>
    /// Every vanilla part: break each convention and fix it (every check that passed before passes again); then each
    /// fix on the parts as they are, measured (what changed, how far rebuilt tangents are from the stored ones) and
    /// run twice (the second run changes nothing). The second tangent, under the default option, follows the first.
    /// </summary>
    [RegressionFact]
    public void FixesRestoreBrokenPartsAndChangeLittleOnVanilla()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        var failures = new List<string>();
        var tangentCosMeshMin = new List<double>();
        // Every changed vertex's cosine, as a histogram of 0.0001-wide bins over [-1, 1]: a list of them all (about
        // 13.5 million) ran out of memory.
        var tangentCosBins = new long[20001];
        long tangentCosCount = 0;
        var reversedFaceSets = new List<string>();
        long secondTangentVertices = 0, mixedVertices = 0, wRuleVertices = 0, clothWVertices = 0, tangentWVertices = 0;
        int files = 0, meshes = 0, wRuleBetter = 0, wRuleOffAfter = 0;
        int secondMeshes = 0, copyMeshes = 0, overwrittenMeshes = 0;
        long secondChanged = 0;
        foreach (var path in FileDiscovery.FlverFiles(new[] { parts }))
        {
            files++;
            string part = Path.GetFileNameWithoutExtension(path);
            var bytes = File.ReadAllBytes(path);
            var original = Copy(bytes);
            var before = Results(original);
            meshes += original.Meshes.Count;
            var all = Enumerable.Range(0, original.Meshes.Count).SelectMany(m => Ids.Select(id => (m, id))).ToList();

            // Counts on the part as it is.
            var keepsCopy = original.Meshes.Select(SecondTangents.KeepsCopy).ToList();
            for (int m = 0; m < original.Meshes.Count; m++)
            {
                if (SecondTangents.Has(original.Meshes[m])) secondMeshes++;
                if (keepsCopy[m]) copyMeshes++;
                secondTangentVertices += original.Meshes[m].Vertices.Count(v => v.Tangents.Count > 1);
                var frames = VertexFrames.Of(FlverSource.MeshOf(original, m));
                mixedVertices += Enumerable.Range(0, frames.Used.Length).Count(v => frames.Used[v] && Math.Abs(frames.RuleSum[v]) < frames.TotalAngle[v]);
            }

            // Break every convention on every mesh, then fix them all: what passed before passes again.
            // Where a mesh keeps a copy in its second tangent, the break turns that too, as a modder's file would have it.
            var broken = Copy(bytes);
            for (int m = 0; m < broken.Meshes.Count; m++)
            {
                var mesh = broken.Meshes[m];
                foreach (var faceSet in mesh.FaceSets.Where(f => !f.TriangleStrip))
                    for (int i = 0; i + 2 < faceSet.Indices.Count; i += 3)
                        (faceSet.Indices[i + 1], faceSet.Indices[i + 2]) = (faceSet.Indices[i + 2], faceSet.Indices[i + 1]);
                foreach (var v in mesh.Vertices)
                {
                    if (v.Tangents.Count > 0 && v.Normals.Count > 0)
                    {
                        // T turned a quarter turn about N (from along +V to across it), and W negated.
                        var t = v.Tangents[0];
                        var turned = Vector3.Cross(v.Normals[0], new Vector3(t.X, t.Y, t.Z));
                        v.Tangents[0] = new Vector4(turned, -t.W);
                        if (keepsCopy[m] && v.Tangents.Count > 1)
                            v.Tangents[1] = v.Tangents[0];
                    }
                    if (mesh.UseBoneWeights && v.NormalWs.Count > 0)
                        v.NormalWs[0] = 1;
                }
            }
            var brokenFirst = broken.Meshes.Select(mesh => mesh.Vertices.Select(v => v.Tangents.Count > 0 ? v.Tangents[0] : Vector4.Zero).ToList()).ToList();
            FixRegistry.Apply(broken, all);
            var restored = Results(broken);
            // The break reversed every face set; the winding fix, one decision per mesh, gives every one back exactly
            // (2026-11-23 review, bug 6: deciding set by set left the game's few lower sets that point with the normals).
            for (int m = 0; m < broken.Meshes.Count; m++)
                for (int f = 0; f < broken.Meshes[m].FaceSets.Count; f++)
                    if (!broken.Meshes[m].FaceSets[f].Indices.SequenceEqual(original.Meshes[m].FaceSets[f].Indices))
                        failures.Add($"{part} mesh {m} face set {f}: indices differ from the original after break and fix");
            // With the default, a rebuilt first tangent is copied into the second; on a mesh that kept a copy, every
            // vertex's second tangent equals its first.
            for (int m = 0; m < broken.Meshes.Count; m++)
            {
                var vertices = broken.Meshes[m].Vertices;
                for (int v = 0; v < vertices.Count; v++)
                {
                    if (vertices[v].Tangents.Count < 2)
                        continue;
                    var (was, first) = (brokenFirst[m][v], vertices[v].Tangents[0]);
                    bool rebuilt = new Vector3(was.X, was.Y, was.Z) != new Vector3(first.X, first.Y, first.Z);
                    if ((rebuilt || keepsCopy[m]) && vertices[v].Tangents[1] != first)
                    {
                        failures.Add($"{part} mesh {m} second tangent: differs from the first after break and fix");
                        break;
                    }
                }
            }
            foreach (var (key, result) in before.Where(b => b.Value.Verdict == Verdict.Pass && Ids.Contains(b.Key.Id)))
            {
                if (!restored.TryGetValue(key, out var now) || now.Verdict != Verdict.Pass)
                    failures.Add($"{part} mesh {key.Mesh} {key.Id}: passed, then {now?.Verdict.ToString() ?? "no result"} after break and fix");
            }

            // Each fix on the part as it is, measured, then run again.
            foreach (var id in Ids)
            {
                var copy = Copy(bytes);
                var stored = copy.Meshes.Select(mesh => mesh.Vertices.Select(v => v.Tangents.Count > 0 ? v.Tangents[0] : Vector4.Zero).ToList()).ToList();
                var outcomes = FixRegistry.Apply(copy, Enumerable.Range(0, copy.Meshes.Count).Select(m => (m, id)));
                var after = Results(copy);
                foreach (var outcome in outcomes)
                {
                    int m = outcome.Mesh;
                    before.TryGetValue((m, id), out var was);
                    after.TryGetValue((m, id), out var now);
                    switch (id)
                    {
                        case "winding" when outcome.Status == FixStatus.Changed:
                            // Every game mesh is wound the game's way by the check's count, so the fix reverses none.
                            reversedFaceSets.Add($"{part} mesh {m}: {outcome.Numbers["face_sets"]} face set(s)");
                            failures.Add($"{part} mesh {m}: the winding fix reversed a game mesh");
                            break;
                        case "normal_w" when was?.Verdict == Verdict.Pass && outcome.Status != FixStatus.Unchanged:
                            failures.Add($"{part} mesh {m}: NormalW passed but the fix changed it");
                            break;
                        case "w_rule" or "cloth_w" when outcome.Status == FixStatus.Changed:
                            if (id == "w_rule") wRuleVertices += (long)outcome.Numbers["vertices"]; else clothWVertices += (long)outcome.Numbers["vertices"];
                            if (was != null && now != null && Share(now) < Share(was))
                                failures.Add($"{part} mesh {m} {id}: share fell from {Share(was)} to {Share(now)}");
                            if (id == "w_rule" && was != null && now != null && Share(now) > Share(was)) wRuleBetter++;
                            if (id == "w_rule" && now != null) wRuleOffAfter += (int)(now.Numbers.GetValueOrDefault("counted") - now.Numbers.GetValueOrDefault("held"));
                            break;
                        case "tangent" when outcome.Status == FixStatus.Changed:
                            secondChanged += (long)outcome.Numbers["second"];
                            if (outcome.Numbers["second"] > 0 && !keepsCopy[m]) overwrittenMeshes++;
                            var cosines = new List<double>();
                            var vertices = copy.Meshes[m].Vertices;
                            for (int v = 0; v < vertices.Count; v++)
                            {
                                var a = stored[m][v];
                                var b = vertices[v].Tangents[0];
                                var sa = new Vector3(a.X, a.Y, a.Z);
                                var sb = new Vector3(b.X, b.Y, b.Z);
                                if (sa.Length() > 1e-6 && sb.Length() > 1e-6 && a != b)
                                    cosines.Add(Vector3.Dot(Vector3.Normalize(sa), Vector3.Normalize(sb)));
                                if (a.W != b.W) tangentWVertices++;
                            }
                            if (cosines.Count > 0)
                            {
                                tangentCosMeshMin.Add(cosines.Min());
                                foreach (double c in cosines)
                                    tangentCosBins[(int)Math.Round((Math.Clamp(c, -1, 1) + 1) * 10000)]++;
                                tangentCosCount += cosines.Count;
                            }
                            if (was?.Verdict == Verdict.Pass && now?.Verdict != Verdict.Pass)
                                failures.Add($"{part} mesh {m}: tangent passed, then {now?.Verdict} after the fix");
                            break;
                    }
                }
                // Run twice: the second run changes nothing.
                foreach (var again in FixRegistry.Apply(copy, Enumerable.Range(0, copy.Meshes.Count).Select(m => (m, id))))
                {
                    if (again.Status == FixStatus.Changed)
                        failures.Add($"{part} mesh {again.Mesh} {id}: a second run changed it again");
                }
            }
        }

        tangentCosMeshMin.Sort();
        double Pct(List<double> sorted, double p) => sorted.Count == 0 ? double.NaN : sorted[(int)Math.Floor(p * (sorted.Count - 1))];
        // The bin centre holding the p-th share of the changed vertices.
        double BinPct(double p)
        {
            long target = (long)Math.Floor(p * (tangentCosCount - 1)), seen = 0;
            for (int i = 0; i < tangentCosBins.Length; i++)
            {
                seen += tangentCosBins[i];
                if (seen > target)
                    return i / 10000.0 - 1;
            }
            return double.NaN;
        }
        long below09 = 0;
        for (int i = 0; i < 19000; i++)
            below09 += tangentCosBins[i];
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"Fix regression: {files} parts, {meshes} meshes.");
        report.AppendLine(CultureInfo.InvariantCulture, $"Winding: face sets the fix would reverse on vanilla: {reversedFaceSets.Count}");
        foreach (var r in reversedFaceSets.Take(20))
            report.AppendLine("  " + r);
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Tangent: rebuilt vs stored T, cosine over {tangentCosCount} changed vertices (to 0.0001): min {BinPct(0):F4}, 0.1% {BinPct(0.001):F4}, 1% {BinPct(0.01):F4}, 5% {BinPct(0.05):F4}, median {BinPct(0.5):F4}; under 0.9: {below09}");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Tangent: per mesh, the lowest cosine: min {Pct(tangentCosMeshMin, 0):F4}, 1% {Pct(tangentCosMeshMin, 0.01):F4}, median {Pct(tangentCosMeshMin, 0.5):F4} over {tangentCosMeshMin.Count} meshes; W changed on {tangentWVertices} vertices");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"W rule fix: {wRuleVertices} vertices changed, {wRuleBetter} meshes' shares rose; off-rule corners left after it: {wRuleOffAfter}");
        report.AppendLine(CultureInfo.InvariantCulture, $"_cloth W fix: {clothWVertices} vertices changed");
        report.AppendLine(CultureInfo.InvariantCulture, $"Vertices with a second tangent: {secondTangentVertices}");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Second tangent: {secondMeshes} meshes store one, {copyMeshes} keep a copy (median cosine >= {SecondTangents.CopyCosine}), {secondMeshes - copyMeshes} differ; the tangent fix with the default changes it on {secondChanged} vertices and overwrites a differing one on {overwrittenMeshes} meshes");
        report.AppendLine(CultureInfo.InvariantCulture, $"Vertices on an unsplit mirror seam (W rule mixed across their corners): {mixedVertices}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Failures: {failures.Count}");
        foreach (var kind in failures.GroupBy(f => System.Text.RegularExpressions.Regex.Replace(f.Split(':')[0], @"^\S+ mesh \d+ ?", "") + ": "
            + System.Text.RegularExpressions.Regex.Replace(string.Join(":", f.Split(':').Skip(1)), @"[0-9.]+", "#").Trim()).OrderByDescending(g => g.Count()))
            report.AppendLine(CultureInfo.InvariantCulture, $"  {kind.Count()} x {kind.Key}");
        log.WriteLine(report.ToString());
        RegressionReport.Write(report.ToString());
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(30)));
        // The bound from the first full run (2026-11-17), accepted by the user: rebuilt T is strictly along +V, and
        // vanilla's stored T is close to it in the middle (median cosine 0.9933) but more than about 25° off on
        // 10.76% of changed vertices (likely smoothed differently by the original tool; not proven). These guard
        // against a later change making the rebuild worse.
        Assert.True(BinPct(0.5) >= 0.99, $"median cosine {BinPct(0.5)} fell below 0.99");
        Assert.True(below09 <= 0.11 * tangentCosCount, $"{below09} of {tangentCosCount} vertices under 0.9, more than 11%");
    }

    static double Share(CheckResult r) => r.Numbers.GetValueOrDefault("share", double.NaN);
}
