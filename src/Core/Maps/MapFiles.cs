using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Core.Maps;

/// <summary>Checks one normal map, for the command line now and the window in 5c.</summary>
public static class MapFiles
{
    /// <summary>The message of a map checked without texconv.</summary>
    public const string NotSet = "texconv is not set";

    /// <summary>
    /// Every map check's rows for one map, or why it can't be read; never throws for the file (the same guard as a
    /// FLVER file's). A null <paramref name="texconv"/> gives <see cref="Flver.ReadErrorKind.NoTexconv"/> with
    /// <paramref name="noTexconv"/> as the message.
    /// </summary>
    public static ResultsJson.FileOutcome Check(string path, ITexconv? texconv, string noTexconv = NotSet)
    {
        string name = Path.GetFileName(path);
        var outcome = Diagnostics.FileGuard.Guarded(name, null, () =>
        {
            if (texconv is null)
                throw new Flver.FlverReadException(name, Flver.ReadErrorKind.NoTexconv, noTexconv, null);
            var read = MapSource.Read(path, texconv);
            Diagnostics.Guard.ThrowIfFault(name);
            Diagnostics.Guard.Hook(name, "check");
            return new ResultsJson.FileOutcome(name, null, MapChecks.Run(read), null) { ContentHash = read.ContentHash };
        })!;
        return outcome with { Kind = ResultsJson.NormalMapKind };
    }
}
