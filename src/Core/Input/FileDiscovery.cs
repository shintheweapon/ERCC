using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Core.Input;

/// <summary>Finds the files to check, and checks one file, for the command line and the GUI alike.</summary>
public static class FileDiscovery
{
    /// <summary>
    /// The .flver files named or found under the folders named (recursively), one per file name: sorted with case
    /// ignored, and of files with the same name, the first in that order (as er_conventions' survey.flver_paths).
    /// Inside a folder named, files under a <see cref="Backup.FolderName"/> folder are skipped; a file named directly
    /// is kept.
    /// </summary>
    public static List<string> FlverFiles(IEnumerable<string> inputs)
    {
        var found = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
                found.AddRange(Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
                    .Where(p => p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase) && !InBackup(input, p)));
            else
                found.Add(input);
        }
        return found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .GroupBy(p => Path.GetFileName(p).ToLowerInvariant()).Select(g => g.First())
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether a file found under a folder sits in a backup folder below that folder.</summary>
    static bool InBackup(string folder, string file) =>
        Path.GetRelativePath(folder, Path.GetDirectoryName(file)!)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.Equals(Backup.FolderName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Every check's results for one file, or the message when the file can't be read, with the hash of the bytes
    /// checked (null when they couldn't be read). It never throws for the file: an unexpected error becomes a
    /// <see cref="ReadErrorKind.Internal"/> outcome carrying the exception, for the caller to log.
    /// </summary>
    public static ResultsJson.FileOutcome Check(string path)
    {
        byte[] bytes;
        try
        {
            bytes = FlverSource.ReadBytes(path);
        }
        catch (FlverReadException e)
        {
            return Unread(e, null);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return Internal(Path.GetFileName(path), null, e);
        }
        return Check(Path.GetFileName(path), bytes);
    }

    /// <summary>Every check's results for a file's bytes already read, with their hash; never throws for the file.</summary>
    public static ResultsJson.FileOutcome Check(string fileName, byte[] bytes)
    {
        try
        {
            Guard.ThrowIfFault(fileName);
            var flver = FlverSource.FromBytes(fileName, bytes);
            return new(flver.FileName, flver.Version, CheckRegistry.Run(flver).ToList(), null) { ContentHash = ContentHash.Of(bytes) };
        }
        catch (FlverReadException e)
        {
            return Unread(e, bytes);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return Internal(fileName, bytes, e);
        }
    }

    static ResultsJson.FileOutcome Unread(FlverReadException e, byte[]? bytes) =>
        new(e.FileName, null, Array.Empty<CheckResult>(), e.ReaderMessage)
        {
            ReadErrorKind = e.Kind,
            ContentHash = bytes is null ? null : ContentHash.Of(bytes),
        };

    static ResultsJson.FileOutcome Internal(string fileName, byte[]? bytes, Exception e) =>
        new(fileName, null, Array.Empty<CheckResult>(), e.Message)
        {
            ReadErrorKind = ReadErrorKind.Internal,
            ContentHash = bytes is null ? null : ContentHash.Of(bytes),
            Error = e,
        };
}
