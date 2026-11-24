using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Writing;
using SoulsFormats;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests;

/// <summary>
/// The safe write path on real temp folders: the happy path, every refusal, backup naming, and a failure at every
/// step. After any of them the original or the fixed file is complete, never neither, and a backup equals the original;
/// the one exception is a file that something else moved, deleted or changed during the fix, which is left as found.
/// </summary>
public sealed class FixRunnerTests(ITestOutputHelper log) : IDisposable
{
    static readonly DateTime Started = new(2026, 11, 18, 12, 0, 0);
    const string Stamp = "20261118-120000";

    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_fix_{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    /// <summary>A small FLVER2 on disk; reversed, its winding fails, so the winding fix has work to do.</summary>
    string WriteFlver(string name = "X.flver", bool reverse = true, string? into = null)
    {
        var path = Path.Combine(into ?? folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var flver = ReadingTests.SmallFlver();
        if (reverse)
            flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        return path;
    }

    static FixRequest Request(string path, params (int, string)[] chosen) =>
        new(path, FileDiscovery.Check(path).ContentHash!, chosen.Length > 0 ? chosen : new[] { (0, "winding") });

    /// <summary>The bytes the fix should write: the same fixes in memory, through the writer.</summary>
    static byte[] Expected(byte[] original, FixRequest request)
    {
        var flver = FLVER2.Read(original);
        FixRegistry.Apply(flver, request.Chosen);
        return FlverWriter.Write(flver);
    }

    static FileFixReport Fix(FixRequest request, IFileSystem? files = null) =>
        new FixRunner(files ?? new DiskFileSystem(), Started).FixFile(request, FixOptions.Default);

    /// <summary>Every file under the folder with its bytes, to show a refusal left everything as it was.</summary>
    Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).ToDictionary(
            p => Path.GetRelativePath(folder, p),
            p => File.Exists(p) ? Convert.ToHexString(File.ReadAllBytes(p)) : "<folder>");

    string[] Leftovers() => Directory.EnumerateFiles(folder, "*.ercc-*", SearchOption.AllDirectories).ToArray();

    /// <summary>The promise after any outcome: the original or the fixed file is complete, and a backup is the original.</summary>
    static void OriginalOrFixed(string path, byte[] original, byte[] fixedBytes, FileFixReport report)
    {
        Assert.True(File.Exists(path), $"{report.Status} {report.Kind}: the file is gone");
        var now = File.ReadAllBytes(path);
        Assert.True(now.AsSpan().SequenceEqual(original) || now.AsSpan().SequenceEqual(fixedBytes),
            $"{report.Status} {report.Kind}: the file is neither the original nor the fixed file");
        if (report.Status == FileFixStatus.Written)
            Assert.Equal(fixedBytes, now);
        if (report.BackupPath != null && File.Exists(report.BackupPath))
            Assert.Equal(original, File.ReadAllBytes(report.BackupPath));
    }

    // ---- The happy path ----

    [Fact]
    public void AFixedFileReplacesTheOriginalWhichIsBackedUp()
    {
        var path = WriteFlver();
        var created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetCreationTimeUtc(path, created);
        var original = File.ReadAllBytes(path);
        var request = Request(path);
        var report = Fix(request);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(Expected(original, request), File.ReadAllBytes(path));
        Assert.Equal(Path.Combine(folder, "_backup", Stamp, "X.flver"), report.BackupPath);
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
        Assert.Empty(Leftovers());
        Assert.Equal(FixStatus.Changed, Assert.Single(report.Outcomes).Status);
        Assert.Equal(Verdict.Pass, Assert.Single(report.After!.Results, r => r.CheckId == "winding").Verdict);
        Assert.Equal(ContentHash.Of(File.ReadAllBytes(path)), report.After.ContentHash);
        // ReplaceFile keeps the replaced file's creation time.
        Assert.Equal(created, File.GetCreationTimeUtc(path));
    }

    // ---- Refusals: each leaves the folder byte for byte as it was ----

    [Fact]
    public void NothingToChangeWritesNothing()
    {
        var path = WriteFlver(reverse: false);
        var before = Snapshot();
        var report = Fix(Request(path));
        Assert.Equal(FileFixStatus.NothingToChange, report.Status);
        Assert.Null(report.BackupPath);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AFileChangedSinceItsCheckIsRefused()
    {
        var path = WriteFlver();
        var request = Request(path);
        WriteFlver(reverse: false);
        var before = Snapshot();
        var report = Fix(request);
        Assert.Equal((FileFixStatus.Refused, FixKinds.Changed), (report.Status, report.Kind));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AMissingFileIsRefused()
    {
        var path = WriteFlver();
        var request = Request(path);
        File.Delete(path);
        var report = Fix(request);
        Assert.Equal((FileFixStatus.Refused, FixKinds.Missing), (report.Status, report.Kind));
        Assert.Empty(Snapshot());
    }

    [Fact]
    public void AReadOnlyFileIsRefused()
    {
        var path = WriteFlver();
        var request = Request(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var before = Snapshot();
        var report = Fix(request);
        Assert.Equal((FileFixStatus.Refused, FixKinds.ReadOnly), (report.Status, report.Kind));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AnUnreadableFileIsRefused()
    {
        var path = Path.Combine(folder, "bad.flver");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        var before = Snapshot();
        var report = Fix(new FixRequest(path, ContentHash.Of(new byte[] { 1, 2, 3, 4 }), new[] { (0, "winding") }));
        Assert.Equal((FileFixStatus.Refused, FixKinds.Unreadable), (report.Status, report.Kind));
        Assert.False(string.IsNullOrEmpty(report.Message));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void ABackupNameTakenByAFileStopsThatFile()
    {
        var path = WriteFlver();
        File.WriteAllText(Path.Combine(folder, "_backup"), "not a folder");
        var before = Snapshot();
        var report = Fix(Request(path));
        Assert.Equal((FileFixStatus.Refused, FixKinds.BackupBlocked), (report.Status, report.Kind));
        Assert.Equal(before, Snapshot());
    }

    // ---- Backup naming ----

    [Fact]
    public void ATakenBackupFolderGetsTheNextNumberAndIsLeftAlone()
    {
        var path = WriteFlver();
        var taken = Directory.CreateDirectory(Path.Combine(folder, "_backup", Stamp)).FullName;
        File.WriteAllText(Path.Combine(taken, "X.flver"), "an earlier backup");
        var report = Fix(Request(path));
        Assert.Equal(Path.Combine(folder, "_backup", Stamp + "-2", "X.flver"), report.BackupPath);
        Assert.Equal("an earlier backup", File.ReadAllText(Path.Combine(taken, "X.flver")));
    }

    [Fact]
    public void FilesOfOneRunInOneFolderShareItsBackupFolder()
    {
        var x = WriteFlver("X.flver");
        var y = WriteFlver("Y.flver");
        var runner = new FixRunner(new DiskFileSystem(), Started);
        var reports = runner.FixAll(new[] { Request(x), Request(y) }, FixOptions.Default, null, CancellationToken.None);
        Assert.Equal(new[] { "X.flver", "Y.flver" }.Select(n => Path.Combine(folder, "_backup", Stamp, n)), reports.Select(r => r.BackupPath));
    }

    [Fact]
    public void ACancelledRunStopsBetweenFiles()
    {
        var x = WriteFlver("X.flver");
        var y = WriteFlver("Y.flver");
        using var cancel = new CancellationTokenSource();
        // Cancel once the first file is written: the second is left alone.
        var reports = new FixRunner(new DiskFileSystem(), Started).FixAll(new[] { Request(x), Request(y) }, FixOptions.Default,
            new SyncProgress(_ => cancel.Cancel()), cancel.Token);
        Assert.Equal(FileFixStatus.Written, Assert.Single(reports).Status);
        Assert.Equal(Path.Combine(folder, "_backup", Stamp, "X.flver"), reports[0].BackupPath);
        Assert.False(File.Exists(Path.Combine(folder, "_backup", Stamp, "Y.flver")));
    }

    sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Fact]
    public void ACopyRaceThrowsAndOverwritesNothing()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var request = Request(path);
        var backup = Path.Combine(folder, "_backup", Stamp, "X.flver");
        // Another program puts a file at the backup's name between the folder's creation and the copy.
        var files = new FailingFileSystem
        {
            Before = (call, _, _) =>
            {
                if (call == nameof(IFileSystem.Copy))
                    File.WriteAllText(backup, "someone else's");
            },
        };
        var report = Fix(request, files);
        Assert.Equal((FileFixStatus.Failed, FixKinds.BackupFailed), (report.Status, report.Kind));
        Assert.Equal("someone else's", File.ReadAllText(backup));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void LeftoversOfAnEarlierRunAreReportedAndKept()
    {
        var path = WriteFlver();
        var tmp = Path.Combine(folder, "X.flver.0a1b2c3d.ercc-tmp");
        var old = Path.Combine(folder, "X.flver.0a1b2c3d.ercc-old");
        File.WriteAllText(tmp, "tmp");
        File.WriteAllText(old, "old");
        var report = Fix(Request(path));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal(new[] { old, tmp }, report.Leftovers.OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal("tmp", File.ReadAllText(tmp));
        Assert.Equal("old", File.ReadAllText(old));
    }

    // ---- The preview (a dry run) ----

    [Fact]
    public void APreviewGivesTheFixesOutcomesAndWritesNothing()
    {
        var path = WriteFlver();
        var request = Request(path);
        var before = Snapshot();
        var preview = new FixRunner(new DiskFileSystem(), Started).Preview(request, FixOptions.Default);
        Assert.Equal(FileFixStatus.WouldWrite, preview.Status);
        Assert.Null(preview.BackupPath);
        Assert.Equal(before, Snapshot());
        var written = Fix(request);
        // The outcomes' numbers are dictionaries, so they are compared by content.
        static IEnumerable<string> Text(FileFixReport r) => r.Outcomes.Select(o =>
            $"{o.Mesh} {o.CheckId} {o.Status} {o.DetailKey} {string.Join(",", o.Numbers.OrderBy(n => n.Key).Select(n => $"{n.Key}={n.Value}"))}");
        Assert.Equal(Text(written), Text(preview));
        Assert.NotEmpty(preview.Outcomes);
    }

    [Fact]
    public void APreviewRefusesWhatAFixRefuses()
    {
        var unchanged = WriteFlver("Same.flver", reverse: false);
        Assert.Equal(FileFixStatus.NothingToChange, new FixRunner(new DiskFileSystem(), Started).Preview(Request(unchanged), FixOptions.Default).Status);

        var changed = WriteFlver("Changed.flver");
        var changedRequest = Request(changed);
        WriteFlver("Changed.flver", reverse: false);

        var readOnly = WriteFlver("ReadOnly.flver");
        var readOnlyRequest = Request(readOnly);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);

        var missing = WriteFlver("Missing.flver");
        var missingRequest = Request(missing);
        File.Delete(missing);

        var bad = Path.Combine(folder, "bad.flver");
        File.WriteAllBytes(bad, new byte[] { 1, 2, 3, 4 });
        var badRequest = new FixRequest(bad, ContentHash.Of(new byte[] { 1, 2, 3, 4 }), new[] { (0, "winding") });

        var before = Snapshot();
        foreach (var (request, kind) in new[] { (changedRequest, FixKinds.Changed), (readOnlyRequest, FixKinds.ReadOnly),
                                                (missingRequest, FixKinds.Missing), (badRequest, FixKinds.Unreadable) })
        {
            var preview = new FixRunner(new DiskFileSystem(), Started).Preview(request, FixOptions.Default);
            Assert.Equal((FileFixStatus.Refused, kind), (preview.Status, preview.Kind));
            Assert.Equal((FileFixStatus.Refused, kind), (Fix(request).Status, Fix(request).Kind));
        }
        Assert.Equal(before, Snapshot());
    }

    // ---- Failure injection ----

    [Fact]
    public void EveryCallFailingInTurnLeavesTheOriginalOrTheFixedFile()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var request = Request(path);
        var fixedBytes = Expected(original, request);
        // Count the calls of a run that succeeds, on a copy.
        var counting = new FailingFileSystem();
        var copy = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "count")).FullName, "X.flver");
        File.WriteAllBytes(copy, original);
        Assert.Equal(FileFixStatus.Written, Fix(Request(copy), counting).Status);
        int calls = counting.Calls.Count;
        Directory.Delete(Path.Combine(folder, "count"), true);
        for (int n = 1; n <= calls; n++)
        {
            File.WriteAllBytes(path, original);
            if (Directory.Exists(Path.Combine(folder, "_backup")))
                Directory.Delete(Path.Combine(folder, "_backup"), true);
            foreach (var leftover in Leftovers())
                File.Delete(leftover);
            int failAt = n;
            string failed = "";
            var files = new FailingFileSystem
            {
                Before = (call, number, _) =>
                {
                    if (number == failAt)
                    {
                        failed = call;
                        throw new IOException($"injected: {call}");
                    }
                },
            };
            var report = Fix(request, files);
            log.WriteLine($"call {n} ({failed}): {report.Status} {report.Kind}");
            OriginalOrFixed(path, original, fixedBytes, report);
        }
    }

    [Fact]
    public void ACorruptBackupStopsTheFix()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var report = Fix(Request(path), new FailingFileSystem { CorruptCopy = b => b[..^1] });
        Assert.Equal((FileFixStatus.Failed, FixKinds.BackupFailed), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void ACorruptTempFileStopsTheFixAndIsDeleted()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var report = Fix(Request(path), new FailingFileSystem { CorruptWrite = b => b[..^1] });
        Assert.Equal((FileFixStatus.Failed, FixKinds.WriteFailed), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Leftovers());
    }

    public static TheoryData<string> ReplaceFailures => new() { "1175", "1176", "access_denied", "other" };

    [Theory]
    [MemberData(nameof(ReplaceFailures))]
    public void AReplaceThatLeavesBothFilesKeepsTheOriginal(string failure)
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var files = new FailingFileSystem
        {
            // Microsoft's ReplaceFileW page: after 1175, 1176 (with a backup name) or any other error, both files
            // keep their names.
            ReplaceInstead = (_, _, _) => throw (failure switch
            {
                "1175" => new IOException("unable to remove replaced", unchecked((int)0x80070497)),
                "1176" => new IOException("unable to move replacement", unchecked((int)0x80070498)),
                "access_denied" => new UnauthorizedAccessException("access denied"),
                _ => (Exception)new IOException("the device is not ready", unchecked((int)0x80070015)),
            }),
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, FixKinds.ReplaceFailed), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void After1177TheOriginalIsMovedBack()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        // 1177: the original is under the old name, the replacement keeps its own.
        var files = new FailingFileSystem
        {
            ReplaceInstead = (_, target, old) =>
            {
                File.Move(target, old);
                throw new IOException("unable to move replacement 2", unchecked((int)0x80070499));
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, FixKinds.ReplaceFailed), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void When1177sMoveBackFailsTheBackupIsCopiedBack()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var files = new FailingFileSystem
        {
            ReplaceInstead = (_, target, old) =>
            {
                File.Move(target, old);
                throw new IOException("unable to move replacement 2", unchecked((int)0x80070499));
            },
            Before = (call, _, _) =>
            {
                if (call == nameof(IFileSystem.Move))
                    throw new IOException("injected: Move");
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, FixKinds.RestoredFromBackup), (report.Status, report.Kind));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    // ---- Another program saves the file after its backup copy (2026-11-23 review, bug N) ----
    // The file is read again just before the swap: before, a new version saved in the gap was set aside by the swap.

    /// <summary>A file system that runs <paramref name="act"/> on the file when the temp file is written, after the backup.</summary>
    static FailingFileSystem AtTheTempWrite(Action act) => new()
    {
        Before = (call, _, _) =>
        {
            if (call == nameof(IFileSystem.WriteNew))
                act();
        },
    };

    [Fact]
    public void ANewVersionSavedAfterTheBackupIsLeftAsItIs()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var other = new byte[] { 1, 2, 3, 4 };
        var report = Fix(Request(path), AtTheTempWrite(() => File.WriteAllBytes(path, other)));
        Assert.Equal((FileFixStatus.Failed, "changed_during_fix"), (report.Status, report.Kind));
        Assert.Equal(other, File.ReadAllBytes(path));
        Assert.Empty(Leftovers());
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
    }

    /// <summary>
    /// Another program makes a file under the temp name between the check that it is free and the write: the write
    /// fails, and that file is left as it is. Before, the clean-up deleted it as if it were the run's own.
    /// </summary>
    [Fact]
    public void AnotherProgramsFileAtTheTempNameIsLeftAsItIs()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var other = new byte[] { 9, 9 };
        string? taken = null;
        var files = new FailingFileSystem
        {
            Before = (call, _, p) =>
            {
                if (call == nameof(IFileSystem.WriteNew) && p.EndsWith(".ercc-tmp", StringComparison.Ordinal))
                    File.WriteAllBytes(taken = p, other);
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, FixKinds.WriteFailed), (report.Status, report.Kind));
        Assert.Equal(other, File.ReadAllBytes(taken!));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void AFileDeletedAfterTheBackupIsLeftGone()
    {
        var path = WriteFlver();
        var report = Fix(Request(path), AtTheTempWrite(() => File.Delete(path)));
        Assert.Equal((FileFixStatus.Failed, "gone_during_fix"), (report.Status, report.Kind));
        Assert.False(File.Exists(path), "the deleted file came back");
        Assert.Empty(Leftovers());
    }

    [Fact]
    public void ANewVersionSavedAfterTheCheckIsSetAsideAndNamed()
    {
        var path = WriteFlver();
        var other = new byte[] { 1, 2, 3, 4 };
        var files = new FailingFileSystem
        {
            // The save lands in the instant after the check: the real swap replaces it and keeps it as the old file.
            ReplaceInstead = (replacement, target, old) =>
            {
                File.WriteAllBytes(target, other);
                new DiskFileSystem().Replace(replacement, target, old);
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.NotNull(report.SetAside);
        Assert.EndsWith(".ercc-old", report.SetAside);
        Assert.Equal(Path.GetDirectoryName(path), Path.GetDirectoryName(report.SetAside));
        Assert.Equal(other, File.ReadAllBytes(report.SetAside!));
    }

    // ---- The check after the fix can't read the file (2026-11-23 review, bug 5) ----
    // The report says why instead of carrying no check: before, ercc printed the results from before the fix.

    /// <summary>A file system whose reads of the target, from the n-th one after the swap on, run <paramref name="then"/> first.</summary>
    static FailingFileSystem RecheckFails(string path, Action then)
    {
        bool swapped = false;
        int reads = 0;
        return new FailingFileSystem
        {
            // The swap's own read-back is the first read after it; the check after the fix is the next one.
            ReplaceInstead = (replacement, target, old) =>
            {
                new DiskFileSystem().Replace(replacement, target, old);
                swapped = true;
            },
            Before = (call, _, at) =>
            {
                if (swapped && call == nameof(IFileSystem.ReadAllBytes) && string.Equals(at, path, StringComparison.OrdinalIgnoreCase) && ++reads >= 2)
                    then();
            },
        };
    }

    [Fact]
    public void ARecheckThatCantReadTheFileSaysWhy()
    {
        var path = WriteFlver();
        var report = Fix(Request(path), RecheckFails(path, () => throw new IOException("the fixed file is held by another program")));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.NotNull(report.After);
        // A file still there that can't be read again is one that can't be opened, as in a check (bug 4).
        Assert.Equal((Core.Flver.ReadErrorKind?)Core.Flver.ReadErrorKind.CantOpen, report.After!.ReadErrorKind);
        Assert.Equal("the fixed file is held by another program", report.After.ReadError);
        Assert.Empty(report.After.Results);
    }

    [Fact]
    public void ARecheckOfAFileGoneAfterItsFixSaysItIsNotFound()
    {
        var path = WriteFlver();
        var report = Fix(Request(path), RecheckFails(path, () => File.Delete(path)));
        Assert.Equal(FileFixStatus.Written, report.Status);
        Assert.Equal((Core.Flver.ReadErrorKind?)Core.Flver.ReadErrorKind.NotFound, report.After?.ReadErrorKind);
    }

    // ---- Moved, deleted or changed by something else between the backup and the swap (2026-11-23 review, finding 3) ----
    // The file is left as it was found: before, the last resort copied the original back from the backup.

    [Fact]
    public void AFileDeletedBeforeTheSwapIsLeftGone()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var files = new FailingFileSystem
        {
            ReplaceInstead = (replacement, target, old) =>
            {
                File.Delete(target);
                // The real swap, which fails: its target is missing.
                new DiskFileSystem().Replace(replacement, target, old);
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, "gone_during_fix"), (report.Status, report.Kind));
        Assert.False(File.Exists(path), "the deleted file came back");
        Assert.Empty(Leftovers());
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
    }

    [Fact]
    public void AFileMovedBeforeTheSwapIsLeftWhereItWasMoved()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        string moved = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "elsewhere")).FullName, "X.flver");
        var files = new FailingFileSystem
        {
            ReplaceInstead = (replacement, target, old) =>
            {
                File.Move(target, moved);
                new DiskFileSystem().Replace(replacement, target, old);
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, "gone_during_fix"), (report.Status, report.Kind));
        Assert.False(File.Exists(path), "the moved file came back");
        Assert.Equal(original, File.ReadAllBytes(moved));
        Assert.Empty(Leftovers());
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
    }

    [Fact]
    public void AFileAnotherProgramChangedIsLeftAsItIs()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var other = new byte[] { 1, 2, 3, 4 };
        var files = new FailingFileSystem
        {
            ReplaceInstead = (replacement, target, old) =>
            {
                // Another program saves a new version and still holds it (sharing reading and writing, not deleting),
                // so the real swap fails with a sharing violation (seen in a probe, 2026-11-23); then it lets go.
                File.WriteAllBytes(target, other);
                IOException? failure = null;
                using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    try
                    {
                        new DiskFileSystem().Replace(replacement, target, old);
                    }
                    catch (IOException e)
                    {
                        failure = e;
                    }
                }
                throw failure ?? (Exception)new InvalidOperationException("the swap went through a file held without delete sharing");
            },
        };
        var report = Fix(Request(path), files);
        Assert.Equal((FileFixStatus.Failed, "changed_during_fix"), (report.Status, report.Kind));
        Assert.Equal(other, File.ReadAllBytes(path));
        Assert.Empty(Leftovers());
        Assert.Equal(original, File.ReadAllBytes(report.BackupPath!));
    }

    [Fact]
    public void ALongPathIsWrittenOrLeftIntact()
    {
        var deep = folder;
        while (deep.Length < 270)
            deep = Path.Combine(deep, "a_long_folder_name");
        Directory.CreateDirectory(deep);
        var path = WriteFlver(into: deep);
        var original = File.ReadAllBytes(path);
        var request = Request(path);
        var report = Fix(request);
        log.WriteLine($"path of {path.Length} characters: {report.Status} {report.Kind} {report.Message}");
        OriginalOrFixed(path, original, Expected(original, request), report);
    }
}
