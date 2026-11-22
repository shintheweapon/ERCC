using ERConventionChecker.Core.Diagnostics;

namespace ERConventionChecker.Core.Writing;

/// <summary>Temp and old files of earlier runs next to a file, for the FLVER and map fix runners alike.</summary>
internal static class Leftovers
{
    /// <summary>The leftovers next to <paramref name="path"/>; reported, never deleted.</summary>
    public static IReadOnlyList<string> Find(IFileSystem files, string path)
    {
        try
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (!files.DirectoryExists(folder))
                return Array.Empty<string>();
            string name = Path.GetFileName(path);
            return files.EnumerateFiles(folder, name + ".*.ercc-tmp").Concat(files.EnumerateFiles(folder, name + ".*.ercc-old")).ToList();
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return Array.Empty<string>();
        }
    }
}
