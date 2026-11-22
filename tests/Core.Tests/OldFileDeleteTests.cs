using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4c: the original kept as <c>.ercc-old</c> while a fixed file replaces it is deleted afterwards, even when
/// another program (a virus scan or the search indexer, most likely) holds it for a moment. A real Windows lock: the
/// file is opened without delete sharing just before the delete.
/// </summary>
public sealed class OldFileDeleteTests : IDisposable
{
    static readonly DateTime Started = new(2026, 11, 19, 12, 0, 0);

    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_old_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>The small FLVER2 with its winding reversed, so the winding fix changes it.</summary>
    string WriteFlver()
    {
        string path = Path.Combine(folder, "X.flver");
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        return path;
    }

    static FixRequest Request(string path) => new(path, FileDiscovery.Check(path).ContentHash!, new[] { (0, "winding") });

    /// <summary>A file system that opens the <c>.ercc-old</c> file without delete sharing just before its first delete.</summary>
    static FailingFileSystem Locking(List<FileStream> held) => new()
    {
        Before = (call, _, path) =>
        {
            if (call == nameof(IFileSystem.Delete) && path.EndsWith(".ercc-old", StringComparison.Ordinal) && held.Count == 0)
                held.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        },
    };

    [Fact]
    public void AnOldFileHeldForAMomentIsStillDeleted()
    {
        var path = WriteFlver();
        var held = new List<FileStream>();
        var files = Locking(held);
        // Let go of it just before the second try, as a scan holding it for a moment would. Released here, not by a
        // timer: a timer's release waited for a busy thread pool in full runs and came after the last try (reproduced
        // 8 of 8 with the pool kept busy, 2026-11-20).
        int deletes = 0;
        files.Before += (call, _, p) =>
        {
            if (call == nameof(IFileSystem.Delete) && p.EndsWith(".ercc-old", StringComparison.Ordinal) && ++deletes == 2)
                held[0].Dispose();
        };
        var report = new FixRunner(files, Started).FixFile(Request(path), FixOptions.Default);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Single(held);
        // The first try met the lock; the second deleted it.
        Assert.Equal(2, deletes);
        Assert.DoesNotContain(Directory.EnumerateFiles(folder), p => p.EndsWith(".ercc-old", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOldFileHeldForGoodIsLeftAndReportedNextTime()
    {
        var path = WriteFlver();
        var held = new List<FileStream>();
        var report = new FixRunner(Locking(held), Started).FixFile(Request(path), FixOptions.Default);
        try
        {
            Assert.Equal(FileFixStatus.Written, report.Status);
            Assert.Single(Directory.EnumerateFiles(folder), p => p.EndsWith(".ercc-old", StringComparison.Ordinal));
        }
        finally
        {
            held.ForEach(s => s.Dispose());
        }
        // The next run reports it and leaves it alone.
        var next = new FixRunner(new DiskFileSystem(), Started.AddMinutes(1)).Preview(Request(path), FixOptions.Default);
        var leftover = Assert.Single(next.Leftovers);
        Assert.EndsWith(".ercc-old", leftover, StringComparison.Ordinal);
        Assert.True(File.Exists(leftover));
    }
}
