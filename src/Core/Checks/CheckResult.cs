using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Checks;

/// <summary>What a check found for one mesh.</summary>
public enum Verdict
{
    /// <summary>The mesh follows the convention.</summary>
    Pass,
    /// <summary>
    /// Between the Pass limit and the Fail limit: unusual, but seen in the game's own files, so the user looks at it
    /// ("Need User Review").
    /// </summary>
    Review,
    /// <summary>The mesh goes against the convention.</summary>
    Fail,
    /// <summary>Nothing could be counted, so there is no verdict.</summary>
    Inconclusive,
    /// <summary>A value worth listing, with no right or wrong.</summary>
    Info,
}

/// <summary>How sure a Pass or Fail is.</summary>
public enum Confidence
{
    Low,
    Medium,
    High,
}

/// <summary>
/// One check's result for one mesh. <see cref="Confidence"/> is null for Info and Inconclusive. The detail is a key
/// into the string resources plus the numbers it shows, so the text can be given in any language.
/// </summary>
public sealed record CheckResult(
    string File,
    int Mesh,
    string CheckId,
    Verdict Verdict,
    Confidence? Confidence,
    string DetailKey,
    IReadOnlyDictionary<string, double> Numbers)
{
    /// <summary>The mesh's material name, shown next to the mesh index in the window; empty when unknown.</summary>
    public string Material { get; init; } = "";

    /// <summary>Text values the detail shows besides its numbers (for example a format name); none by default.</summary>
    public IReadOnlyDictionary<string, string> Words { get; init; } = NoWords;

    static readonly IReadOnlyDictionary<string, string> NoWords = new Dictionary<string, string>();
}

/// <summary>A check that looks at every mesh of a FLVER and gives zero or more results per mesh.</summary>
public interface ICheck
{
    /// <summary>The check's id, also its string-resource key (for example "winding").</summary>
    string Id { get; }

    /// <summary>The results for one file.</summary>
    IEnumerable<CheckResult> Run(FlverView flver);
}
