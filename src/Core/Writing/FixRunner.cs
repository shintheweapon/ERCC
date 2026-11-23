using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using SoulsFormats;

namespace ERConventionChecker.Core.Writing;

/// <summary>
/// Fixes files on disk, one at a time, so that the original or the fixed file is always complete:
/// <list type="number">
/// <item>refuse a missing, read-only or too large file, or one whose bytes no longer match its check's hash, and a FLVER version
/// that isn't the game's own unless the request confirms it;</item>
/// <item>parse and apply the chosen fixes; when none changed anything, stop with no backup and no write; check that the
/// new bytes read back as the fixed FLVER (<see cref="FlverWriter.ReadsBack"/>), or stop;</item>
/// <item>back up the original (<see cref="BackupRun"/>), write the new bytes (<see cref="FlverWriter"/>), and replace
/// the file (<see cref="SafeReplace"/>);</item>
/// <item>check the file again.</item>
/// </list>
/// <see cref="Preview"/> runs the first two steps only, so a dry run refuses exactly what a fix refuses. A runner is
/// one run: its backups share the run's start time. It never throws for a file; the report says what happened.
/// </summary>
public sealed class FixRunner(IFileSystem files, DateTime started)
{
    readonly BackupRun backups = new(files, started);

    /// <summary>
    /// What writes the fixed FLVER to bytes: <see cref="FlverWriter.Write"/>. Tests give one whose bytes don't read back,
    /// which no real data gives.
    /// </summary>
    internal Func<FLVER2, byte[]> Write { get; init; } = FlverWriter.Write;

    /// <summary>The first two steps' result: a report to stop with, or the bytes to write.</summary>
    sealed record Prepared(FileFixReport? Stop, byte[] Original, byte[] Fixed, IReadOnlyList<MeshFixOutcome> Outcomes);

    /// <summary>
    /// Fixes one file, for <c>ercc fix</c>. An unexpected error is Refused (<see cref="FixKinds.Internal"/>) before the
    /// backup is made and Failed (<see cref="FixKinds.InternalAfterBackup"/>) after it, with the exception on the report.
    /// Running out of memory before the backup is Refused (<see cref="FixKinds.OutOfMemory"/>); after it, it is Failed
    /// like an unexpected error.
    /// </summary>
    public FileFixReport FixFile(FixRequest request, FixOptions options)
    {
        var leftovers = Leftovers(request.Path);
        var prepared = Prepare(request, options, leftovers);
        if (prepared.Stop != null)
            return prepared.Stop;
        string path = request.Path;
        string? backup = null;
        try
        {
            try
            {
                backup = backups.Save(path, prepared.Original);
            }
            catch (BackupException e)
            {
                var status = e.Kind == FixKinds.BackupBlocked ? FileFixStatus.Refused : FileFixStatus.Failed;
                return new(path, status, e.Kind, e.Message, prepared.Outcomes, null, null, leftovers);
            }
            var result = SafeReplace.Run(files, path, prepared.Fixed, prepared.Original, backup);
            return result.Written
                ? new(path, FileFixStatus.Written, null, null, prepared.Outcomes, backup, CheckAgain(path), leftovers) { SetAside = result.SetAside }
                : new(path, FileFixStatus.Failed, result.Kind, result.Message, prepared.Outcomes, backup, CheckAgain(path), leftovers);
        }
        catch (Exception e) when (Guard.IsUnexpected(e) || e is OutOfMemoryException)
        {
            return backup == null
                ? new(path, FileFixStatus.Refused, FixKinds.Internal, e.Message, prepared.Outcomes, null, null, leftovers) { Error = e }
                : new(path, FileFixStatus.Failed, FixKinds.InternalAfterBackup, e.Message, prepared.Outcomes, backup, CheckAgain(path), leftovers) { Error = e };
        }
    }

    /// <summary>
    /// A dry run of <see cref="FixFile"/>: the same refusals and the same fixes, in memory only. A file the fixes
    /// would change is <see cref="FileFixStatus.WouldWrite"/>; nothing is backed up or written.
    /// </summary>
    public FileFixReport Preview(FixRequest request, FixOptions options)
    {
        var leftovers = Leftovers(request.Path);
        var prepared = Prepare(request, options, leftovers);
        return prepared.Stop ?? new(request.Path, FileFixStatus.WouldWrite, null, null, prepared.Outcomes, null, null, leftovers);
    }

    /// <summary>The checks before anything is written, then the fixes in memory.</summary>
    Prepared Prepare(FixRequest request, FixOptions options, IReadOnlyList<string> leftovers)
    {
        string path = request.Path;
        Prepared Stop(FileFixStatus status, string? kind, string? message, IReadOnlyList<MeshFixOutcome>? outcomes = null) =>
            new(new(path, status, kind, message, outcomes ?? Array.Empty<MeshFixOutcome>(), null, null, leftovers),
                Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<MeshFixOutcome>());
        try
        {
            if (!files.FileExists(path))
                return Stop(FileFixStatus.Refused, FixKinds.Missing, "file not found");
            if ((files.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                return Stop(FileFixStatus.Refused, FixKinds.ReadOnly, "the file is read-only");
            // A file grown past the limit since its check: refused before it is read.
            long length = files.Length(path);
            if (length > FlverSource.MaxFileBytes)
                return Stop(FileFixStatus.Refused, FixKinds.TooLarge, FlverSource.TooLargeMessage(length));
            var original = files.ReadAllBytes(path);
            if (ContentHash.Of(original) != request.ContentHash)
                return Stop(FileFixStatus.Refused, FixKinds.Changed, "the file changed since it was checked");
            FLVER2 flver;
            try
            {
                flver = FLVER2.Read(original);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return Stop(FileFixStatus.Refused, FixKinds.Unreadable, e.Message);
            }
            if (!VersionCheck.IsSeen(flver.Header.Version) && !request.ConfirmVersion)
                return Stop(FileFixStatus.Refused, FixKinds.UnseenVersion, $"version 0x{flver.Header.Version:X}");
            var outcomes = FixRegistry.Apply(flver, request.Chosen, options);
            Guard.ThrowIfFault(path);
            Guard.Hook(path, "fix");
            if (outcomes.All(o => o.Status != FixStatus.Changed))
                return Stop(FileFixStatus.NothingToChange, null, null, outcomes);
            var written = Write(flver);
            // Verify before replace: the bytes must read back as the fixed FLVER, or nothing is written.
            if (FlverWriter.ReadsBack(flver, written) is { } why)
                return Stop(FileFixStatus.Refused, FixKinds.VerifyFailed, why, outcomes);
            return new(null, original, written, outcomes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Stop(FileFixStatus.Refused, FixKinds.Unreadable, e.Message);
        }
        catch (OutOfMemoryException e)
        {
            // Nothing has been written yet; what the file held is garbage now, reclaimed so the next file gets it back.
            MemoryLimit.Reclaim();
            return Stop(FileFixStatus.Refused, FixKinds.OutOfMemory, e.Message);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            // Nothing has been written yet: a fix or the writer met data it doesn't guard against.
            var stop = Stop(FileFixStatus.Refused, FixKinds.Internal, e.Message);
            return stop with { Stop = stop.Stop! with { Error = e } };
        }
    }

    /// <summary>
    /// Fixes the files in order, for the window. <paramref name="progress"/> gets the number of files done; a
    /// cancelled run stops between files, never inside one, and returns the reports so far.
    /// </summary>
    public IReadOnlyList<FileFixReport> FixAll(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int>? progress, CancellationToken token)
    {
        var reports = new List<FileFixReport>(requests.Count);
        foreach (var request in requests)
        {
            if (token.IsCancellationRequested)
                break;
            reports.Add(FixFile(request, options));
            progress?.Report(reports.Count);
        }
        return reports;
    }

    /// <summary>
    /// The file's check after the fix. When the file can't be read, the outcome says why, as a check's own read failure
    /// does (2026-11-23 review, bug 5): <see cref="ReadErrorKind.NotFound"/> when it is gone, and for an IO or access
    /// error the kind a check gives (<see cref="FlverSource.OpenErrorKind"/>, bug 4: can't be opened);
    /// <see cref="ReadErrorKind.Internal"/> for anything else unexpected. Before, it was null, and the front ends showed
    /// the results from before the fix.
    /// </summary>
    ResultsJson.FileOutcome CheckAgain(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            return FileDiscovery.Check(name, files.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var kind = FlverSource.OpenErrorKind(e) is var open && open != ReadErrorKind.NotFound && Exists(path) ? open : ReadErrorKind.NotFound;
            return FileGuard.Failed(name, null, kind, kind == ReadErrorKind.NotFound ? "file not found" : e.Message);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return FileGuard.Failed(name, null, ReadErrorKind.Internal, e.Message);
        }
    }

    /// <summary>Whether the file exists; false when even that can't be asked.</summary>
    bool Exists(string path)
    {
        try
        {
            return files.FileExists(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    IReadOnlyList<string> Leftovers(string path) => Writing.Leftovers.Find(files, path);
}
