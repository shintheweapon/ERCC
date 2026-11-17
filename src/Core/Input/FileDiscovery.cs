using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Core.Input;

/// <summary>Finds the files to check, and checks one file, for the command line and the GUI alike.</summary>
public static class FileDiscovery
{
    /// <summary>
    /// The .flver files named or found under the folders named (recursively), one per file name: sorted with case
    /// ignored, and of files with the same name, the first in that order (as er_conventions' survey.flver_paths).
    /// </summary>
    public static List<string> FlverFiles(IEnumerable<string> inputs)
    {
        var found = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
                found.AddRange(Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
                    .Where(p => p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase)));
            else
                found.Add(input);
        }
        return found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .GroupBy(p => Path.GetFileName(p).ToLowerInvariant()).Select(g => g.First())
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Every check's results for one file, or the message when the file can't be read.</summary>
    public static ResultsJson.FileOutcome Check(string path)
    {
        try
        {
            var flver = FlverSource.Load(path);
            return new(flver.FileName, flver.Version, CheckRegistry.Run(flver).ToList(), null);
        }
        catch (FlverReadException e)
        {
            return new(e.FileName, null, Array.Empty<CheckResult>(), e.ReaderMessage) { ReadErrorKind = e.Kind };
        }
    }
}
