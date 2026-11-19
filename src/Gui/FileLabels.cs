using System.Globalization;
using System.IO;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The text that names each listed file: its file name, or, when another listed file has the same name (case
/// ignored), its name with its folder ("part.flver (folder)"), so files from different folders can be told apart. The
/// window knows files by their full paths; a name only shows them.
/// </summary>
static class FileLabels
{
    /// <summary>Each path's label, keyed by the path (case ignored).</summary>
    public static IReadOnlyDictionary<string, string> For(IEnumerable<string> paths, CultureInfo culture)
    {
        var list = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var shared = list.GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list.ToDictionary(p => p, p => shared.Contains(p)
            ? Strings.Fill(Strings.Get("gui.file_in_folder", culture), new Dictionary<string, object>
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
