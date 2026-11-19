using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Gui;

/// <summary>
/// What the fix dialog shows, every file known by its full path: the preview's reports; the Inconclusive items it asks
/// about, each with its file's path; the files at a FLVER version the game's own files don't have, by path; and the
/// labels that name the files (<see cref="FileLabels"/>), so two files with one name show their folders.
/// </summary>
sealed record FixPreview(
    IReadOnlyList<FileFixReport> Reports,
    IReadOnlyList<(string Path, CheckResult Result)> Inconclusive,
    IReadOnlyDictionary<string, int> UnseenVersions,
    IReadOnlyDictionary<string, string> Labels)
{
    /// <summary>The label of a file's path (its name when the labels don't have it).</summary>
    public string LabelOf(string path) => FileLabels.Of(Labels, path);
}
