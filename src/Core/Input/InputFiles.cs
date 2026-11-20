namespace ERConventionChecker.Core.Input;

/// <summary>Splits what was named on the command line into FLVER inputs and normal-map inputs.</summary>
public static class InputFiles
{
    /// <summary>
    /// A folder goes to both lists; a file named directly goes to the maps when its extension is one of
    /// <see cref="Maps.MapSource.Extensions"/>, and to the FLVER files otherwise (as before maps were checked).
    /// </summary>
    public static (List<string> Flver, List<string> Maps) Split(IEnumerable<string> inputs)
    {
        var flver = new List<string>();
        var maps = new List<string>();
        foreach (var input in inputs)
        {
            bool folder = Directory.Exists(input);
            bool map = !folder && Maps.MapSource.Extensions.Contains(Path.GetExtension(input).ToLowerInvariant());
            if (folder || !map)
                flver.Add(input);
            if (folder || map)
                maps.Add(input);
        }
        return (flver, maps);
    }
}
