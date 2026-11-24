using System.Globalization;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Core.Input;

/// <summary>
/// A folder named for a check or fix couldn't be searched: Windows refused to list it or a folder inside it, or one
/// went away during the search. Not a fault in the tool, so each front end says so plainly, with no crash log.
/// </summary>
public sealed class FolderSearchException(string folder, Exception inner)
    : Exception($"The folder {folder} could not be searched: {inner.Message}", inner)
{
    /// <summary>The folder as it was given (dropped or named).</summary>
    public string Folder { get; } = folder;

    /// <summary>The folder's own name, or the whole path for a drive root, which has no name.</summary>
    public string Name
    {
        get
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder));
            return name.Length > 0 ? name : Folder;
        }
    }

    /// <summary>The line a front end shows: the string <paramref name="key"/> filled with the folder's name and the system's message.</summary>
    public string Line(string key, CultureInfo culture) =>
        Text.Fill(Text.Get(key, culture), new Dictionary<string, object> { ["folder"] = Name, ["message"] = InnerException!.Message });
}
