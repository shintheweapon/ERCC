using System.Globalization;
using System.Text.RegularExpressions;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Settings;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests.Malformed;

/// <summary>
/// Phase 4c: damaged copies of small FLVER files, in memory and on disk through <c>ercc check</c> and <c>ercc fix</c>.
/// Nothing escapes, no file meets an unexpected error, every file is reported, and a fix either leaves a file as it
/// was or backs up its original exactly; no file is left open and no temp file is left.
/// </summary>
public sealed class MalformedFileTests : IDisposable
{
    readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_malformed_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(root, true);

    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>The small FLVER2 with W = +1 on its _cloth mesh, so its _cloth W fix changes it (as SizeAndVerifyTests' Fixable).</summary>
    static FLVER2 Fixable()
    {
        var flver = ReadingTests.SmallFlver();
        foreach (var v in flver.Meshes[0].Vertices)
            v.Tangents[0] = v.Tangents[0] with { W = 1 };
        return flver;
    }

    /// <summary>The fixable FLVER2 at the game's version, at a version the game's files don't have, and with no meshes.</summary>
    static IEnumerable<(string Stem, Func<FLVER2> Make)> Sources()
    {
        yield return ("small", Fixable);
        yield return ("odd_version", () =>
        {
            var flver = Fixable();
            flver.Header.Version = 0x20010;
            return flver;
        });
        yield return ("no_meshes", () =>
        {
            var flver = Fixable();
            flver.Meshes.Clear();
            return flver;
        });
    }

    [Fact]
    public void EveryDamagedCopyGivesAnOutcomeInMemory()
    {
        var problems = new List<string>();
        var kinds = new Dictionary<string, int>();
        foreach (var (stem, make) in Sources())
        {
            var original = make().Write();
            var cases = Damage.All(stem, original);
            if (make().Meshes.Count > 0)
                cases = cases.Concat(Damage.Edits(stem, make));
            foreach (var c in cases)
            {
                var result = InMemory.Run(c.Name, c.Bytes);
                problems.AddRange(result.Problems);
                kinds[result.Kind] = kinds.GetValueOrDefault(result.Kind) + 1;
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(30)));
        // Every kind of outcome is met, so the set tests what it should.
        Assert.Contains(kinds.Keys, k => k == "not_flver2");
        Assert.Contains(kinds.Keys, k => k == "unreadable");
        Assert.Contains(kinds.Keys, k => k.StartsWith("result, data left out", StringComparison.Ordinal));
        Assert.Contains(kinds.Keys, k => k.StartsWith("result;", StringComparison.Ordinal));
    }

    /// <summary>The sample of damaged copies, the probe's edits and an undamaged copy of each source, in one folder.</summary>
    string WriteFolder()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "files")).FullName;
        foreach (var (stem, make) in Sources())
        {
            var original = make().Write();
            File.WriteAllBytes(Path.Combine(folder, stem + ".flver"), original);
            foreach (var c in Damage.Sample(stem, original))
                File.WriteAllBytes(Path.Combine(folder, c.Name), c.Bytes);
            if (make().Meshes.Count > 0)
                foreach (var c in Damage.Edits(stem, make))
                    File.WriteAllBytes(Path.Combine(folder, c.Name), c.Bytes);
        }
        return folder;
    }

    static (int Code, string[] Lines, string Error) Ercc(AppSettings settings, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, English, settings);
        return (code, output.ToString().Split(Environment.NewLine), error.ToString());
    }

    /// <summary>The numbers of the summary line that matches <paramref name="pattern"/>, thousands separators removed.</summary>
    static int[] Summary(string[] lines, string pattern)
    {
        var match = lines.Select(l => Regex.Match(l, pattern)).Single(m => m.Success);
        return match.Groups.Cast<Group>().Skip(1).Select(g => int.Parse(g.Value.Replace(",", ""), CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>Each file's length and last write time, for "nothing changed".</summary>
    static Dictionary<string, (long, DateTime)> Stamps(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => (new FileInfo(p).Length, File.GetLastWriteTimeUtc(p)));

    /// <summary>No file the tool opened is still open: each one opens at once with no sharing.</summary>
    static void AssertNothingOpen(string folder)
    {
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    /// <summary>The temp folder's own files that a FLVER tool could leave, for "no temp file left".</summary>
    static HashSet<string> TempFiles() => Directory.EnumerateFiles(Path.GetTempPath())
        .Where(p => p.Contains("ercc", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase))
        .ToHashSet();

    [Fact]
    public void DamagedFilesGoThroughErccCheckAndFix()
    {
        string folder = WriteFolder();
        string logs = Path.Combine(root, "logs");
        var settings = new AppSettings { CrashLogFolder = logs };
        var tempBefore = TempFiles();
        var files = FileDiscovery.FlverFiles(new[] { folder });
        var original = files.ToDictionary(p => p, File.ReadAllBytes);
        int unread = files.Count(p => FileDiscovery.Check(p).ReadError != null);
        Assert.InRange(unread, 1, files.Count - 1);

        // ercc check: every file once, the counts add up, and exit code 2 only because some files can't be read.
        var check = Ercc(settings, "check", folder);
        Assert.Equal("", check.Error);
        Assert.Equal(files.Select(Path.GetFileName), check.Lines.Where(l => l.EndsWith(".flver", StringComparison.Ordinal) && !l.StartsWith(' ')));
        Assert.DoesNotContain(check.Lines, l => l.Contains("something went wrong", StringComparison.Ordinal));
        var counts = Summary(check.Lines, @"^([\d,]+) file\(s\): [\d,]+ pass, [\d,]+ need user review, [\d,]+ fail, [\d,]+ inconclusive, ([\d,]+) not read$");
        Assert.Equal(new[] { files.Count, unread }, counts);
        Assert.Equal(CliApp.Error, check.Code);

        // A dry run changes nothing.
        var before = Stamps(folder);
        var dry = Ercc(settings, "fix", folder, "--select", "all", "--confirm-inconclusive", "--confirm-version", "--dry-run");
        Assert.Equal("", dry.Error);
        var dryCounts = Summary(dry.Lines, @"^([\d,]+) file\(s\): ([\d,]+) would be fixed, ([\d,]+) with nothing to change, ([\d,]+) would not be fixed$");
        Assert.Equal(files.Count, dryCounts[1] + dryCounts[2] + dryCounts[3]);
        Assert.Equal(files.Count, dryCounts[0]);
        Assert.True(dryCounts[1] > 0, "some damaged files can be fixed");
        Assert.Equal(before, Stamps(folder));

        // The real fix: each file unchanged with no backup, or fixed with its original in the backup folder.
        var fix = Ercc(settings, "fix", folder, "--select", "all", "--confirm-inconclusive", "--confirm-version");
        Assert.Equal("", fix.Error);
        var fixCounts = Summary(fix.Lines, @"^([\d,]+) file\(s\): ([\d,]+) fixed, ([\d,]+) with nothing to change, ([\d,]+) not fixed$");
        Assert.Equal(new[] { files.Count, dryCounts[1], dryCounts[2], dryCounts[3] }, fixCounts);
        var backups = Directory.Exists(Path.Combine(folder, "_backup"))
            ? Directory.EnumerateFiles(Path.Combine(folder, "_backup"), "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetFileName(p)!, File.ReadAllBytes)
            : new Dictionary<string, byte[]>();
        int changed = 0;
        foreach (var (path, bytes) in original)
        {
            string name = Path.GetFileName(path);
            if (File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                Assert.False(backups.ContainsKey(name), $"{name}: unchanged, but backed up");
                continue;
            }
            changed++;
            Assert.True(backups.TryGetValue(name, out var backup) && backup.AsSpan().SequenceEqual(bytes), $"{name}: changed without its original backed up");
            Assert.NotEqual(ReadErrorKind.Internal, FileDiscovery.Check(path).ReadErrorKind);
        }
        Assert.Equal(fixCounts[1], changed);
        Assert.Equal(backups.Count, changed);

        // Nothing left behind: no temp or old file, no crash log, nothing open, no temp file.
        Assert.DoesNotContain(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories), p => p.Contains(".ercc-", StringComparison.Ordinal));
        Assert.False(Directory.Exists(logs) && Directory.EnumerateFileSystemEntries(logs).Any(), "a crash log was written");
        AssertNothingOpen(folder);
        Assert.Empty(TempFiles().Except(tempBefore));
    }
}
