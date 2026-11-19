using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Checks;

/// <summary>
/// FLVER version: a Need User Review row for the file (<see cref="FileRow"/>) when the version isn't one of the game's
/// own. Its checks still run; its fixes ask first (<see cref="Writing.FixRequest.ConfirmVersion"/>).
/// </summary>
public sealed class VersionCheck : ICheck
{
    /// <summary>The mesh index of a result about the whole file, not one mesh.</summary>
    public const int FileRow = -1;

    /// <summary>The versions in the game's own part files: 0x2001A (all but two) and 0x20014.</summary>
    public static IReadOnlySet<int> Seen { get; } = new HashSet<int> { 0x2001A, 0x20014 };

    /// <summary>Whether a version is one of the game's own; a file without one (it couldn't be read) counts as seen.</summary>
    public static bool IsSeen(int? version) => version is not { } v || Seen.Contains(v);

    public string Id => "version";

    public IEnumerable<CheckResult> Run(FlverView flver)
    {
        if (IsSeen(flver.Version))
            yield break;
        // High: the version is read exactly, so there is nothing to be unsure of.
        yield return new CheckResult(flver.FileName, FileRow, Id, Verdict.Review, Confidence.High, $"{Id}.unseen",
            new Dictionary<string, double> { ["version"] = flver.Version });
    }
}
