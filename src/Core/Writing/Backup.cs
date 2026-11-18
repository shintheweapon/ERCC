using System.Globalization;

namespace ERConventionChecker.Core.Writing;

/// <summary>Where the originals go before a fix: a <c>_backup</c> folder next to each file.</summary>
public static class Backup
{
    /// <summary>The backup folder's name, next to each fixed file. Folder searches skip it.</summary>
    public const string FolderName = "_backup";
}

/// <summary>A backup step that failed; <see cref="Kind"/> is a <see cref="FixKinds"/> key.</summary>
sealed class BackupException(string kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Kind { get; } = kind;
}

/// <summary>
/// The backups of one run: <c>&lt;file's folder&gt;\_backup\&lt;yyyyMMdd-HHmmss&gt;\</c>, with the run's start time. A
/// folder that existed before the run gets <c>-2</c>, <c>-3</c> and so on; the files of one run in one folder share
/// the folder made for them. A backup never overwrites anything and is compared byte for byte with the original.
/// </summary>
sealed class BackupRun(IFileSystem files, DateTime started)
{
    readonly Dictionary<string, string> made = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Copies the original into this run's backup folder and returns the copy's path.</summary>
    /// <exception cref="BackupException">
    /// <see cref="FixKinds.BackupBlocked"/> when <c>_backup</c> is a file (nothing was written), otherwise
    /// <see cref="FixKinds.BackupFailed"/>.
    /// </exception>
    public string Save(string original, byte[] originalBytes)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(original))!;
        string root = Path.Combine(folder, Backup.FolderName);
        string copy;
        try
        {
            if (files.FileExists(root))
                throw new BackupException(FixKinds.BackupBlocked, $"{Backup.FolderName} is a file, not a folder");
            if (!made.TryGetValue(folder, out var dated))
            {
                string stamp = started.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                dated = Path.Combine(root, stamp);
                for (int n = 2; files.DirectoryExists(dated) || files.FileExists(dated); n++)
                    dated = Path.Combine(root, $"{stamp}-{n}");
                files.CreateDirectory(dated);
                made[folder] = dated;
            }
            copy = Path.Combine(dated, Path.GetFileName(original));
            // Copy never overwrites: a file put there meanwhile makes it throw, and that file is left alone.
            files.Copy(original, copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new BackupException(FixKinds.BackupFailed, e.Message, e);
        }
        bool same;
        try
        {
            same = files.ReadAllBytes(copy).AsSpan().SequenceEqual(originalBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new BackupException(FixKinds.BackupFailed, e.Message, e);
        }
        if (!same)
        {
            // The copy is this run's own; a wrong one is removed so that nobody restores from it.
            SafeReplace.TryDelete(files, copy);
            throw new BackupException(FixKinds.BackupFailed, "the backup copy differs from the original");
        }
        return copy;
    }
}
