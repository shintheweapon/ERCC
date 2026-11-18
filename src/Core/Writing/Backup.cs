namespace ERConventionChecker.Core.Writing;

/// <summary>Where the originals go before a fix: a <c>_backup</c> folder next to each file.</summary>
public static class Backup
{
    /// <summary>The backup folder's name, next to each fixed file. Folder searches skip it.</summary>
    public const string FolderName = "_backup";
}
