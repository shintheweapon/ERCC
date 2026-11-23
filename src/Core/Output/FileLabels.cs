using System.Globalization;

namespace ERConventionChecker.Core.Output;

/// <summary>
/// The text that names each file of a run: its file name, or, when another file of the run has the same name (case
/// ignored), its name with its folder ("part.flver (folder)", string <c>files.in_folder</c>), so files from different
/// folders can be told apart. The folder is the path's own, as given. The window and <c>ercc</c> both name files this
/// way; both know files by their paths, and a label only shows them.
/// </summary>
public static class FileLabels
{
    /// <summary>Each path's label, keyed by the path (case ignored).</summary>
    public static IReadOnlyDictionary<string, string> For(IEnumerable<string> paths, CultureInfo culture)
    {
        var list = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var shared = list.GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list.ToDictionary(p => p, p => shared.Contains(p)
            ? Text.Fill(Text.Get("files.in_folder", culture), new Dictionary<string, object>
            {
                ["name"] = Path.GetFileName(p),
                ["folder"] = Path.GetDirectoryName(p) ?? "",
            })
            : Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A path's label from <paramref name="labels"/>, or its file name when it has none.</summary>
    public static string Of(IReadOnlyDictionary<string, string> labels, string path) =>
        labels.TryGetValue(path, out var label) ? label : Path.GetFileName(path);
}
