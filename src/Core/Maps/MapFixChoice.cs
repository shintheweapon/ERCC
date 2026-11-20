using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// What a map fix run chooses from a file's rows: the check ids to fix, and the layout rows put apart because the
/// layout fixes weren't confirmed.
/// </summary>
public sealed record MapFixChoiceResult(IReadOnlyList<string> Chosen, IReadOnlyList<CheckResult> Unconfirmed);

/// <summary>
/// Chooses the map fixes with the select buttons' rules (<see cref="Selection.Rules"/>), as <c>FixChoice</c> does for
/// FLVER files. Only a layout row that reads as a wrong layout and an sRGB format row have a fix. Every layout fix asks
/// first, whatever its confidence (the user's decision: the layout test can't tell a misread from a wrong layout);
/// without <c>confirmLayout</c> a layout row is put apart as unconfirmed.
/// </summary>
public static class MapFixChoice
{
    /// <summary>The detail keys of the rows a fix undoes.</summary>
    public static readonly IReadOnlyList<string> FixableKeys = new[]
    {
        "layout.green_inverted", "layout.swapped", "layout.swapped_inverted", "dds_format.srgb",
    };

    /// <summary>Whether a row has a fix: a fixable detail key on a Fail or Need User Review row.</summary>
    public static bool IsFixable(CheckResult row) =>
        row.Verdict is Verdict.Fail or Verdict.Review && FixableKeys.Contains(row.DetailKey);

    /// <summary>The fixes the rule ticks among <paramref name="results"/>, limited to <paramref name="checks"/> when given.</summary>
    public static MapFixChoiceResult Choose(IEnumerable<CheckResult> results, string ruleId, IReadOnlyCollection<string>? checks, bool confirmLayout)
    {
        var rule = Selection.Rules.Single(r => r.Id == ruleId);
        return Split(results.Where(r => rule.Ticks(r) && (checks == null || checks.Contains(r.CheckId))), confirmLayout);
    }

    /// <summary>The fixes among rows already ticked: only fixable rows, and layout rows apart unless confirmed.</summary>
    public static MapFixChoiceResult Split(IEnumerable<CheckResult> ticked, bool confirmLayout)
    {
        var fixable = ticked.Where(IsFixable).ToList();
        var unconfirmed = confirmLayout ? new List<CheckResult>() : fixable.Where(r => r.CheckId == LayoutCheck.Id).ToList();
        return new(fixable.Except(unconfirmed).Select(r => r.CheckId).Distinct().ToList(), unconfirmed);
    }

    /// <summary>
    /// The detail key of the fix a wrong layout outcome gets (<c>layout.fix_green_inverted</c> and so on), as the fix's
    /// outcome words it; null for an outcome no fix undoes.
    /// </summary>
    public static string? FixDetailKey(string? outcome) => outcome switch
    {
        "directx-" => "layout.fix_green_inverted",
        "swapped+" => "layout.fix_swapped",
        "swapped-" => "layout.fix_swapped_inverted",
        _ => null,
    };

    /// <summary>
    /// The layout test outcome a layout row's detail key stands for (<c>directx+</c>, <c>directx-</c>, <c>swapped+</c>,
    /// <c>swapped-</c>, <c>tie</c> or <c>untestable</c>), or null for another key.
    /// </summary>
    public static string? Outcome(string detailKey) => detailKey switch
    {
        "layout.directx" => "directx+",
        "layout.green_inverted" => "directx-",
        "layout.swapped" => "swapped+",
        "layout.swapped_inverted" => "swapped-",
        "layout.tie" => "tie",
        "layout.untestable" => "untestable",
        _ => null,
    };
}
