using System.Globalization;

namespace ERConventionChecker.Gui;

/// <summary>
/// The text that names each listed file, by the rule <c>ercc</c> uses too (<see cref="Core.Output.FileLabels"/>): its
/// file name, or its name with its folder when another listed file has the same name. The window knows files by their
/// full paths; a name only shows them.
/// </summary>
static class FileLabels
{
    /// <summary>Each path's label, keyed by the path (case ignored).</summary>
    public static IReadOnlyDictionary<string, string> For(IEnumerable<string> paths, CultureInfo culture) =>
        Core.Output.FileLabels.For(paths, culture);

    /// <summary>A path's label from <paramref name="labels"/>, or its file name when it has none.</summary>
    public static string Of(IReadOnlyDictionary<string, string> labels, string path) =>
        Core.Output.FileLabels.Of(labels, path);
}
