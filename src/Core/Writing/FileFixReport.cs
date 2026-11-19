using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Core.Writing;

/// <summary>What happened to one file asked to be fixed.</summary>
public enum FileFixStatus
{
    /// <summary>The fixed file replaced the original, which is in the backup folder.</summary>
    Written,

    /// <summary>No chosen fix changed anything, so nothing was backed up or written.</summary>
    NothingToChange,

    /// <summary>The file was left alone before anything was written (the kind says why).</summary>
    Refused,

    /// <summary>A step failed after the backup was made; the original stands (the kind says how).</summary>
    Failed,

    /// <summary>A preview (a dry run): the fixes would change the file; nothing was backed up or written.</summary>
    WouldWrite,
}

/// <summary>A file to fix: its path, the hash of the bytes its check saw, and the (mesh, check id) items chosen.</summary>
public sealed record FixRequest(string Path, string ContentHash, IReadOnlyList<(int Mesh, string CheckId)> Chosen)
{
    /// <summary>
    /// The user's yes to fixing a file whose FLVER version isn't one of the game's own (<see cref="Checks.VersionCheck"/>);
    /// without it such a file is refused (<see cref="FixKinds.UnseenVersion"/>).
    /// </summary>
    public bool ConfirmVersion { get; init; }
}

/// <summary>
/// One file's fix. <see cref="Kind"/> is a key for Refused and Failed (for example <c>changed</c>), as
/// <see cref="Flver.ReadErrorKind"/> is for reading, with the system's message in <see cref="Message"/>.
/// <see cref="Leftovers"/> are temp and old files of earlier runs found next to the file; they are never deleted.
/// </summary>
public sealed record FileFixReport(
    string Path,
    FileFixStatus Status,
    string? Kind,
    string? Message,
    IReadOnlyList<MeshFixOutcome> Outcomes,
    string? BackupPath,
    ResultsJson.FileOutcome? After,
    IReadOnlyList<string> Leftovers)
{
    /// <summary>
    /// The unexpected exception behind an <see cref="FixKinds.Internal"/> or <see cref="FixKinds.InternalAfterBackup"/>
    /// report, for the caller's crash log; null otherwise.
    /// </summary>
    public Exception? Error { get; init; }
}

/// <summary>The kinds of <see cref="FileFixReport.Kind"/>.</summary>
public static class FixKinds
{
    public const string Changed = "changed";
    public const string Missing = "missing";
    public const string ReadOnly = "read_only";
    public const string Unreadable = "unreadable";
    public const string BackupBlocked = "backup_blocked";
    public const string BackupFailed = "backup_failed";
    public const string WriteFailed = "write_failed";
    public const string ReplaceFailed = "replace_failed";
    public const string RestoredFromBackup = "restored_from_backup";
    public const string RestoreFailed = "restore_failed";
    /// <summary>Something unexpected went wrong before the backup was made; the file is unchanged.</summary>
    public const string Internal = "internal";
    /// <summary>Something unexpected went wrong after the backup was made; the original is in the backup folder.</summary>
    public const string InternalAfterBackup = "internal_after_backup";
    /// <summary>The file's FLVER version isn't one of the game's own, and the fix wasn't confirmed.</summary>
    public const string UnseenVersion = "unseen_version";
    /// <summary>The file is larger than <see cref="Flver.FlverSource.MaxFileBytes"/>, so it wasn't read.</summary>
    public const string TooLarge = "too_large";
    /// <summary>The fixed bytes didn't read back as the fixed FLVER (<see cref="FlverWriter.ReadsBack"/>); nothing was written.</summary>
    public const string VerifyFailed = "verify_failed";
    /// <summary>Reading or fixing the file needed more memory than the memory limit allows; the file is unchanged.</summary>
    public const string OutOfMemory = "out_of_memory";
}
