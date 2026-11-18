using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Writing;
using SoulsFormats;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary>
/// The write path on every vanilla part (paths from ERCC_PARTS, none in the repo): what the writer gives with no fix,
/// and each part fixed on disk, in a temp copy, through <see cref="FixRunner"/>.
/// </summary>
public class WriteRegressionTests(ITestOutputHelper log)
{
    static readonly string[] Ids = { "winding", "tangent", "w_rule", "cloth_w", "normal_w" };

    /// <summary>
    /// The bytes of GX lists that start inside another list's bytes, sharing its tail, in the game's file. The writer
    /// stores each list in full, so such a file grows by this much.
    /// </summary>
    static int SharedGxListBytes(byte[] bytes, FLVER2 flver)
    {
        // Material headers (0x20 bytes each) follow the header (0x80) and the dummies (0x40 each); the GX list offset
        // is at 0x14 in each, and lists are numbered in the order their offsets are first met.
        int start = 0x80 + flver.Dummies.Count * 0x40;
        var offsets = Enumerable.Range(0, flver.Materials.Count)
            .Select(i => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(start + i * 0x20 + 0x14)))
            .Where(o => o != 0).Distinct().ToList();
        var spans = offsets.Select((o, i) =>
            (Start: o, End: o + flver.GXLists[i].Sum(item => item.Data.Length + 0xC) + 0xC + flver.GXLists[i].TerminatorLength)).ToList();
        return spans.Where(s => spans.Any(t => t.Start < s.Start && s.Start < t.End)).Sum(s => s.End - s.Start);
    }

    [RegressionFact]
    public void WritingAndFixingEveryPartChangesOnlyWhatTheFixesChange()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_write_{Guid.NewGuid():N}")).FullName;
        var failures = new List<string>();
        int files = 0, identical = 0, sharedTail = 0, written = 0, nothing = 0;
        try
        {
            var runner = new FixRunner(new DiskFileSystem(), new DateTime(2026, 11, 18, 12, 0, 0));
            foreach (var path in FileDiscovery.FlverFiles(new[] { parts }))
            {
                files++;
                string part = Path.GetFileNameWithoutExtension(path);
                var bytes = File.ReadAllBytes(path);
                var flver = FLVER2.Read(bytes);

                // The writer with no fix: the original bytes, or the original grown by the shared GX list tails.
                var plain = FlverWriter.Write(flver);
                int shared = SharedGxListBytes(bytes, flver);
                if (plain.AsSpan().SequenceEqual(bytes))
                    identical++;
                else if (shared > 0 && plain.Length == bytes.Length + shared && FlverWriter.Write(FLVER2.Read(plain)).AsSpan().SequenceEqual(plain))
                    sharedTail++;
                else
                    failures.Add($"{part}: written with no fix, {plain.Length} bytes against {bytes.Length}, shared GX list tails {shared}");

                // Every check's fix on every mesh, on disk through the runner, against the same fixes in memory.
                var chosen = Enumerable.Range(0, flver.Meshes.Count).SelectMany(m => Ids.Select(id => (m, id))).ToList();
                var expected = FLVER2.Read(bytes);
                FixRegistry.Apply(expected, chosen);
                var expectedBytes = FlverWriter.Write(expected);
                string copy = Path.Combine(temp, Path.GetFileName(path));
                File.WriteAllBytes(copy, bytes);
                var report = runner.FixFile(new FixRequest(copy, ContentHash.Of(bytes), chosen), FixOptions.Default);
                switch (report.Status)
                {
                    case FileFixStatus.Written:
                        written++;
                        if (!File.ReadAllBytes(copy).AsSpan().SequenceEqual(expectedBytes))
                            failures.Add($"{part}: the file on disk differs from the fix in memory");
                        if (!File.ReadAllBytes(report.BackupPath!).AsSpan().SequenceEqual(bytes))
                            failures.Add($"{part}: the backup differs from the original");
                        break;
                    case FileFixStatus.NothingToChange:
                        nothing++;
                        if (!File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes))
                            failures.Add($"{part}: nothing to change, but the file changed");
                        break;
                    default:
                        failures.Add($"{part}: {report.Status} {report.Kind} {report.Message}");
                        break;
                }
                if (Directory.EnumerateFiles(temp, "*.ercc-*").Any())
                    failures.Add($"{part}: a temp or old file was left");
                File.Delete(copy);
                if (report.BackupPath != null)
                    File.Delete(report.BackupPath);
            }
        }
        finally
        {
            Directory.Delete(temp, true);
        }
        var report2 = new StringBuilder();
        report2.AppendLine(CultureInfo.InvariantCulture, $"Write regression: {files} parts.");
        report2.AppendLine(CultureInfo.InvariantCulture, $"Written with no fix: identical {identical}, grown by shared GX list tails only {sharedTail}.");
        report2.AppendLine(CultureInfo.InvariantCulture, $"Fixed on disk: written {written}, nothing to change {nothing}.");
        report2.AppendLine(CultureInfo.InvariantCulture, $"Failures: {failures.Count}");
        foreach (var f in failures.Take(30))
            report2.AppendLine("  " + f);
        log.WriteLine(report2.ToString());
        if (Environment.GetEnvironmentVariable("ERCC_REPORT") is { Length: > 0 } reportPath)
            File.AppendAllText(reportPath, report2.ToString(), new UTF8Encoding(false));
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(30)));
        Assert.Equal(files, identical + sharedTail);
    }
}
