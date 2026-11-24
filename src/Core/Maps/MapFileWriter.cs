using System.Security.Cryptography;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// The file steps the map runners share (<see cref="MapFixRunner"/>, <see cref="MapToDds"/>): reading a target with
/// its refusals, backing an original up and replacing it, creating a new file, and checking a written map again.
/// One writer is one run: its backups share the run's start time.
/// </summary>
internal sealed class MapFileWriter(IFileSystem files, ITexconv texconv, DateTime started)
{
    readonly BackupRun backups = new(files, started);

    /// <summary>Why the last <see cref="Read"/> gave null: a <see cref="FixKinds"/> key, and the system's message.</summary>
    public string? ReadKind { get; private set; }

    /// <inheritdoc cref="ReadKind"/>
    public string? ReadMessage { get; private set; }

    /// <summary>A report for a file, with the leftovers of earlier runs found next to it.</summary>
    public FileFixReport Report(string path, FileFixStatus status, string? kind = null, string? message = null,
        IReadOnlyList<MeshFixOutcome>? outcomes = null, string? backup = null, ResultsJson.FileOutcome? after = null) =>
        new(path, status, kind, message, outcomes ?? Array.Empty<MeshFixOutcome>(), backup, after, Leftovers.Find(files, path));

    /// <summary>
    /// A file's bytes, or null with <see cref="ReadKind"/> set: missing, read-only (when it is to be written), too large
    /// or, when <paramref name="hash"/> is given, changed since its check.
    /// </summary>
    public byte[]? Read(string path, string? hash, bool toWrite = true)
    {
        (ReadKind, ReadMessage) = (null, null);
        if (!files.FileExists(path))
            (ReadKind, ReadMessage) = (FixKinds.Missing, "file not found");
        else if (toWrite && IsReadOnly(path))
            (ReadKind, ReadMessage) = ReadOnlyRefusal;
        else if (files.Length(path) is var length && length > FlverSource.MaxFileBytes)
            (ReadKind, ReadMessage) = (FixKinds.TooLarge, FlverSource.TooLargeMessage(length));
        else
        {
            var bytes = files.ReadAllBytes(path);
            if (hash == null || Input.ContentHash.Of(bytes) == hash)
                return bytes;
            (ReadKind, ReadMessage) = (FixKinds.Changed, "the file changed since it was checked");
        }
        return null;
    }

    /// <summary>
    /// Whether the file is read-only, so a fix can't write it. <see cref="Read"/> asks it of a file to be written; the
    /// map fix asks it of a source image only once it knows the image will be written (2026-11-23 review, bug 1).
    /// </summary>
    public bool IsReadOnly(string path) => (files.GetAttributes(path) & FileAttributes.ReadOnly) != 0;

    /// <summary>The refusal for a read-only file: its <see cref="FixKinds"/> key and message.</summary>
    public static (string Kind, string Message) ReadOnlyRefusal => (FixKinds.ReadOnly, "the file is read-only");

    /// <summary>Backs the original up, replaces it, and checks it again; never throws.</summary>
    public FileFixReport Write(PreparedFile file)
    {
        string path = file.Target;
        string? backup = null;
        try
        {
            var newBytes = File.ReadAllBytes(file.TempPath);
            try
            {
                backup = backups.Save(path, file.Original);
            }
            catch (BackupException e)
            {
                var status = e.Kind == FixKinds.BackupBlocked ? FileFixStatus.Refused : FileFixStatus.Failed;
                return Report(path, status, e.Kind, e.Message, file.Outcomes);
            }
            var result = SafeReplace.Run(files, path, newBytes, file.Original, backup);
            return result.Written
                ? Report(path, FileFixStatus.Written, outcomes: file.Outcomes, backup: backup, after: CheckAgain(path)) with { SetAside = result.SetAside }
                : Report(path, FileFixStatus.Failed, result.Kind, result.Message, file.Outcomes, backup, CheckAgain(path));
        }
        catch (Exception e) when (Guard.IsUnexpected(e) || e is OutOfMemoryException)
        {
            return backup == null
                ? Report(path, FileFixStatus.Refused, FixKinds.Internal, e.Message, file.Outcomes) with { Error = e }
                : Report(path, FileFixStatus.Failed, FixKinds.InternalAfterBackup, e.Message, file.Outcomes, backup, CheckAgain(path)) with { Error = e };
        }
    }

    /// <summary>
    /// Creates a file that doesn't exist yet: the new bytes go to <c>&lt;name&gt;.&lt;random&gt;.ercc-tmp</c> beside it
    /// (named as <see cref="SafeReplace"/> names its temp files, so a leftover is found), are read back, and the temp file
    /// is moved to the target, which fails when the target appeared meanwhile. On a failure the temp file this run wrote
    /// is deleted (a file another program made under its name in the meantime is left alone) and nothing is left at the
    /// target. Then the new file is checked; never throws.
    /// </summary>
    public FileFixReport Create(PreparedFile file)
    {
        string path = file.Target;
        string temp = "";
        bool moved = false;
        try
        {
            var newBytes = File.ReadAllBytes(file.TempPath);
            string name;
            do
                name = $"{path}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}.ercc-tmp";
            while (files.FileExists(name));
            files.WriteNew(name, newBytes);
            // Only now is the file this run's to clean up: a write that threw left nothing of its own.
            temp = name;
            if (!files.ReadAllBytes(temp).AsSpan().SequenceEqual(newBytes))
                throw new IOException("the temp file read back differs from what was written");
            files.Move(temp, path);
            moved = true;
            if (!files.ReadAllBytes(path).AsSpan().SequenceEqual(newBytes))
                throw new IOException("the new file read back differs from what was written");
            return Report(path, FileFixStatus.Written, outcomes: file.Outcomes, after: CheckAgain(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(moved ? path : temp);
            return Report(path, FileFixStatus.Failed, FixKinds.WriteFailed, e.Message, file.Outcomes);
        }
        catch (Exception e) when (Guard.IsUnexpected(e) || e is OutOfMemoryException)
        {
            DeleteQuietly(moved ? path : temp);
            return Report(path, FileFixStatus.Refused, FixKinds.Internal, e.Message, file.Outcomes) with { Error = e };
        }
    }

    void DeleteQuietly(string path)
    {
        try
        {
            if (path.Length > 0 && files.FileExists(path))
                files.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left for the user; the next run reports it as a leftover.
        }
    }

    /// <summary>The map's check after the fix, or null when it can't be done.</summary>
    public ResultsJson.FileOutcome? CheckAgain(string path)
    {
        try
        {
            return MapFiles.Check(path, texconv);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return null;
        }
    }
}
