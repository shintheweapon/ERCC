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

    /// <summary>
    /// The old file (<c>&lt;name&gt;.&lt;random&gt;.ercc-old</c>) holding a version another program saved in the instant
    /// between the check just before the swap and the swap, which the fix then replaced; null otherwise (2026-11-23
    /// review, bug N). The fix stands; that version is kept there, never deleted.
    /// </summary>
    public string? SetAside { get; init; }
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
    /// <summary>The file was moved or deleted after its backup copy, so the swap failed; nothing was written.</summary>
    public const string GoneDuringFix = "gone_during_fix";
    /// <summary>Another program changed the file after its backup copy and the swap failed; it was left as it is.</summary>
    public const string ChangedDuringFix = "changed_during_fix";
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

    // The normal-map fixes' kinds (phase 5b).

    /// <summary>The source image named for a DDS is the DDS itself, or isn't a PNG, TGA or TIF.</summary>
    public const string BadSource = "bad_source";
    /// <summary>
    /// A DDS whose source image was refused (missing, changed, too large, or read-only where it would be written); the
    /// message names the image, whose own report gives the reason (2026-11-23 review, bug 8).
    /// </summary>
    public const string SourceUnusable = "source_unusable";
    /// <summary>A layout fix of a DDS with no source image named, and the DDS-only fix not asked for.</summary>
    public const string NeedsSource = "needs_source";
    /// <summary>The map doesn't look like a normal map, and the fix wasn't confirmed.</summary>
    public const string NotNormal = "not_normal";
    /// <summary>The DDS and its source image differ (in layout reading or size), and no choice was made.</summary>
    public const string SourceDiffers = "source_differs";
    /// <summary>The trusted image's layout fix wasn't confirmed, so nothing is written for the pair.</summary>
    public const string LayoutUnconfirmed = "layout_unconfirmed";
    /// <summary>A 16-bit RGB image would be written back as RGBA, and that wasn't accepted.</summary>
    public const string AlphaAdded = "alpha_added";
    /// <summary>A grey image (with or without alpha) would be written, which texconv can't do unchanged.</summary>
    public const string GreyWrite = "grey_write";
    /// <summary>A palette image would be written, which texconv can only write as RGB.</summary>
    public const string PaletteWrite = "palette_write";
    /// <summary>An image whose channels the fixes don't write (CMYK, 16-bit TGA and the like), or whose header can't be read.</summary>
    public const string ImageKind = "image_kind";
    /// <summary>A texconv call was stopped at its time limit.</summary>
    public const string TimedOut = "timed_out";
    /// <summary>A texconv call failed, or wrote no file.</summary>
    public const string TexconvFailed = "texconv_failed";
    /// <summary>Another image in the run is saved as the same DDS (<c>a_n.png</c> and <c>a_n.tga</c>); this one isn't.</summary>
    public const string SameOutput = "same_output";
}
