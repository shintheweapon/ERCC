using System.Diagnostics;
using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Tests.Malformed;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4d4: repeated runs give back what they take. ercc runs 20 rounds of check, fix dry run and a real fix on
/// fresh copies of sound and damaged files; after one warm-up round, the heap and the process's handles stay within
/// set limits, and nothing is left beside the files or in the crash log folder. In <see cref="Alone"/>, so other
/// tests' memory and handles don't count.
/// </summary>
[Collection(Alone.Name)]
public sealed class LeakTests(ITestOutputHelper log) : IDisposable
{
    /// <summary>The growth allowed over 20 rounds after the warm-up (probed first; see the commit).</summary>
    const long HeapGrowth = 20L << 20;
    const int HandleGrowth = 20;

    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_leak_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    string Logs => Path.Combine(folder, "logs");

    /// <summary>The source files: the small FLVER with its winding reversed (fixable) and its damaged copies.</summary>
    Dictionary<string, byte[]> Sources()
    {
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        var original = flver.Write();
        var files = new Dictionary<string, byte[]> { ["small.flver"] = original };
        foreach (var c in Damage.Sample("small", original))
            files[c.Name] = c.Bytes;
        return files;
    }

    /// <summary>One round in a fresh folder: check, fix dry run, then a real fix.</summary>
    void Round(Dictionary<string, byte[]> sources, int round)
    {
        string files = Directory.CreateDirectory(Path.Combine(folder, $"round{round:D2}")).FullName;
        foreach (var (name, bytes) in sources)
            File.WriteAllBytes(Path.Combine(files, name), bytes);
        var settings = new AppSettings { CrashLogFolder = Logs };
        foreach (var args in new[] { new[] { "check", files }, new[] { "fix", "--select", "all", "--dry-run", files }, new[] { "fix", "--select", "all", files } })
            CliApp.Run(args, TextWriter.Null, TextWriter.Null, CultureInfo.GetCultureInfo("en-GB"), settings);
        // What a round may leave: the files and their backups; never a temp or old file.
        var left = Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(files, p))
            .Where(p => !sources.ContainsKey(p) && !p.StartsWith("_backup" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToList();
        Assert.True(left.Count == 0, string.Join("\n", left));
        Directory.Delete(files, true);
    }

    static (long Heap, int Handles) Measure()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return (GC.GetTotalMemory(true), process.HandleCount);
    }

    [Fact]
    public void TwentyRoundsOfErccGiveBackTheirMemoryAndHandles()
    {
        var sources = Sources();
        Round(sources, 0);
        var before = Measure();
        for (int round = 1; round <= 20; round++)
            Round(sources, round);
        var after = Measure();
        log.WriteLine($"{sources.Count} files a round; heap {before.Heap >> 10} KiB to {after.Heap >> 10} KiB, handles {before.Handles} to {after.Handles}");
        Assert.True(after.Heap - before.Heap <= HeapGrowth, $"the heap grew from {before.Heap} to {after.Heap} bytes");
        Assert.True(after.Handles - before.Handles <= HandleGrowth, $"handles grew from {before.Handles} to {after.Handles}");
        Assert.False(Directory.Exists(Logs) && Directory.EnumerateFiles(Logs).Any(), "a crash log was written");
    }
}
