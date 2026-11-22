namespace ERConventionChecker.Core.Input;

/// <summary>What was named, split by kind (<see cref="InputFiles.Split"/>).</summary>
/// <param name="Flver">The folders, and the .flver files named directly.</param>
/// <param name="Maps">The folders, and the normal maps named directly.</param>
/// <param name="Unsupported">The files named directly whose type the tool doesn't check (<see cref="InputFiles.IsChecked"/>).</param>
public sealed record InputKinds(List<string> Flver, List<string> Maps, List<string> Unsupported);

/// <summary>Splits what was named on the command line into FLVER inputs and normal-map inputs.</summary>
public static class InputFiles
{
    /// <summary>
    /// A folder goes to both lists. A file named directly goes to the maps when its extension is one of
    /// <see cref="Maps.MapSource.Extensions"/>, to the FLVER files when it is <c>.flver</c>, and to
    /// <see cref="InputKinds.Unsupported"/> otherwise (<see cref="IsChecked"/>).
    /// </summary>
    public static InputKinds Split(IEnumerable<string> inputs)
    {
        var flver = new List<string>();
        var maps = new List<string>();
        var unsupported = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
            {
                flver.Add(input);
                maps.Add(input);
            }
            else if (!IsChecked(input))
                unsupported.Add(input);
            else if (IsMap(input))
                maps.Add(input);
            else
                flver.Add(input);
        }
        return new InputKinds(flver, maps, unsupported);
    }

    /// <summary>
    /// Whether the tool checks a file of this type, by its extension (case ignored): <c>.flver</c>, or a normal map
    /// (<see cref="Maps.MapSource.Extensions"/>).
    /// </summary>
    public static bool IsChecked(string path) => IsMap(path) || Path.GetExtension(path).Equals(".flver", StringComparison.OrdinalIgnoreCase);

    static bool IsMap(string path) => Maps.MapSource.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
}
