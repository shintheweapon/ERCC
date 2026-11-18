using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using SoulsFormats;

namespace ERConventionChecker.Core.Writing;

/// <summary>
/// Fixes files on disk, one at a time, so that the original or the fixed file is always complete:
/// <list type="number">
/// <item>refuse a missing or read-only file, or one whose bytes no longer match its check's hash;</item>
/// <item>parse and apply the chosen fixes; when none changed anything, stop with no backup and no write;</item>
/// <item>back up the original (<see cref="BackupRun"/>), write the new bytes (<see cref="FlverWriter"/>), and replace
/// the file (<see cref="SafeReplace"/>);</item>
/// <item>check the file again.</item>
/// </list>
/// A runner is one run: its backups share the run's start time. It never throws for a file; the report says what
/// happened.
/// </summary>
public sealed class FixRunner(IFileSystem files, DateTime started)
{
    readonly BackupRun backups = new(files, started);

    /// <summary>Fixes one file, for <c>ercc fix</c>.</summary>
    public FileFixReport FixFile(FixRequest request, FixOptions options)
    {
        string path = request.Path;
        var leftovers = Leftovers(path);
        FileFixReport Report(FileFixStatus status, string? kind = null, string? message = null,
            IReadOnlyList<MeshFixOutcome>? outcomes = null, string? backup = null, ResultsJson.FileOutcome? after = null) =>
            new(path, status, kind, message, outcomes ?? Array.Empty<MeshFixOutcome>(), backup, after, leftovers);

        byte[] original, fixedBytes;
        IReadOnlyList<MeshFixOutcome> outcomes;
        try
        {
            if (!files.FileExists(path))
                return Report(FileFixStatus.Refused, FixKinds.Missing, "file not found");
            if ((files.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                return Report(FileFixStatus.Refused, FixKinds.ReadOnly, "the file is read-only");
            original = files.ReadAllBytes(path);
            if (ContentHash.Of(original) != request.ContentHash)
                return Report(FileFixStatus.Refused, FixKinds.Changed, "the file changed since it was checked");
            FLVER2 flver;
            try
            {
                flver = FLVER2.Read(original);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return Report(FileFixStatus.Refused, FixKinds.Unreadable, e.Message);
            }
            outcomes = FixRegistry.Apply(flver, request.Chosen, options);
            if (outcomes.All(o => o.Status != FixStatus.Changed))
                return Report(FileFixStatus.NothingToChange, outcomes: outcomes);
            fixedBytes = FlverWriter.Write(flver);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Report(FileFixStatus.Refused, FixKinds.Unreadable, e.Message);
        }

        string backup;
        try
        {
            backup = backups.Save(path, original);
        }
        catch (BackupException e)
        {
            var status = e.Kind == FixKinds.BackupBlocked ? FileFixStatus.Refused : FileFixStatus.Failed;
            return Report(status, e.Kind, e.Message, outcomes);
        }

        var result = SafeReplace.Run(files, path, fixedBytes, original, backup);
        return result.Written
            ? Report(FileFixStatus.Written, outcomes: outcomes, backup: backup, after: CheckAgain(path))
            : Report(FileFixStatus.Failed, result.Kind, result.Message, outcomes, backup, CheckAgain(path));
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

    /// <summary>The file's check after the fix, or null when it can't be read.</summary>
    ResultsJson.FileOutcome? CheckAgain(string path)
    {
        try
        {
            return FileDiscovery.Check(Path.GetFileName(path), files.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Temp and old files of earlier runs next to the file; reported, never deleted.</summary>
    IReadOnlyList<string> Leftovers(string path)
    {
        try
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (!files.DirectoryExists(folder))
                return Array.Empty<string>();
            string name = Path.GetFileName(path);
            return files.EnumerateFiles(folder, name + ".*.ercc-tmp").Concat(files.EnumerateFiles(folder, name + ".*.ercc-old")).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
