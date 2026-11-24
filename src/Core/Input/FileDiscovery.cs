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
    /// The .flver files named or found under the folders named (recursively), every one whatever its name, sorted by
    /// path with case ignored (<see cref="Find"/>). Inside a folder named, files under a <see cref="Backup.FolderName"/>
    /// folder are skipped; a file named directly is kept.
    /// </summary>
    public static List<string> FlverFiles(IEnumerable<string> inputs) =>
        Find(inputs, p => p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The normal maps named or found under the folders named, by the same rules as <see cref="FlverFiles"/>: in a
    /// folder, every <c>*_n.dds</c> (as er_conventions' <c>normal_maps</c>); a file named directly is kept.
    /// </summary>
    public static List<string> NormalMapFiles(IEnumerable<string> inputs) =>
        Find(inputs, p => p.EndsWith("_n.dds", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The images <c>ercc to-dds</c> takes: the files named directly, and <c>*_n.png</c>, <c>*_n.tga</c>, <c>*_n.tif</c>
    /// and <c>*_n.tiff</c> under the folders named, by the same rules as <see cref="NormalMapFiles"/>.
    /// </summary>
    public static List<string> NormalMapImages(IEnumerable<string> inputs) =>
        Find(inputs, p => new[] { "_n.png", "_n.tga", "_n.tif", "_n.tiff" }.Any(end => p.EndsWith(end, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The files named directly and found under the folders named (recursively, skipping backup folders) that
    /// <paramref name="wanted"/> takes, sorted by path with case ignored. Files with the same name in different folders
    /// are all kept. The same file reached twice (named on its own and found in its folder, in another case, or through
    /// <c>..</c>) is kept once, by its full path with case ignored, as it was first given.
    /// </summary>
    static List<string> Find(IEnumerable<string> inputs, Func<string, bool> wanted)
    {
        var found = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
            {
                // The list is made here, inside the try: the search is lazy, and a folder it can't open throws on the way.
                try
                {
                    found.AddRange(Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
                        .Where(p => wanted(p) && !InBackup(input, p)).ToList());
                }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException)
                {
                    throw new FolderSearchException(input, e);
                }
            }
            else
                found.Add(input);
        }
        return found.DistinctBy(Path.GetFullPath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether a file found under a folder sits in a backup folder below that folder.</summary>
    static bool InBackup(string folder, string file) =>
        Path.GetRelativePath(folder, Path.GetDirectoryName(file)!)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.Equals(Backup.FolderName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Every check's results for one file, or the message when the file can't be read, with the hash of the bytes
    /// checked (null when they couldn't be read). It never throws for the file (<see cref="FileGuard.Guarded"/>).
    /// </summary>
    public static ResultsJson.FileOutcome Check(string path)
    {
        byte[]? bytes = null;
        var read = FileGuard.Guarded(Path.GetFileName(path), null, () =>
        {
            bytes = FlverSource.ReadBytes(path);
            return null;
        });
        return read ?? Check(Path.GetFileName(path), bytes!);
    }

    /// <summary>Every check's results for a file's bytes already read, with their hash; never throws for the file.</summary>
    public static ResultsJson.FileOutcome Check(string fileName, byte[] bytes) => FileGuard.Guarded(fileName, bytes, () =>
    {
        Guard.ThrowIfFault(fileName);
        Guard.Hook(fileName, "check");
        var flver = FlverSource.FromBytes(fileName, bytes);
        return new(flver.FileName, flver.Version, CheckRegistry.Run(flver).ToList(), null) { ContentHash = ContentHash.Of(bytes) };
    })!;
}
