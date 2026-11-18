using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Fixes;

/// <summary>
/// What a fix run chooses from a file's results, and the ticked Inconclusive results it skipped because they weren't
/// confirmed.
/// </summary>
public sealed record FixChoiceResult(IReadOnlyList<(int Mesh, string CheckId)> Chosen, IReadOnlyList<CheckResult> SkippedInconclusive);

/// <summary>
/// Chooses the items to fix with the select buttons' rules (<see cref="Selection.Rules"/>), for <c>ercc fix</c> and
/// the window alike. Only checks with a fix are chosen. A ticked Inconclusive result is fixed only when confirmed;
/// a Need User Review result is fixed like a Fail when a rule ticks it.
/// </summary>
public static class FixChoice
{
    /// <summary>The checks that have a fix, in the order the fixes run.</summary>
    public static IReadOnlyList<string> FixableChecks { get; } = FixRegistry.All.Select(f => f.CheckId).ToList();

    /// <summary>
    /// The rule id for a command-line name, which is the id written with hyphens (<c>failing-high</c> for
    /// <c>failing_high</c>); null for an unknown name, and for <c>clear</c>, which chooses nothing.
    /// </summary>
    public static string? RuleId(string name) =>
        Selection.Rules.FirstOrDefault(r => r.Id != "clear" && r.Id.Replace('_', '-') == name)?.Id;

    /// <summary>The items the rule ticks among <paramref name="results"/>, limited to <paramref name="checks"/> when given.</summary>
    public static FixChoiceResult Choose(IEnumerable<CheckResult> results, string ruleId, IReadOnlyCollection<string>? checks, bool confirmInconclusive)
    {
        var rule = Selection.Rules.Single(r => r.Id == ruleId);
        return Split(results.Where(r => rule.Ticks(r) && (checks == null || checks.Contains(r.CheckId))), confirmInconclusive);
    }

    /// <summary>
    /// The items to fix among results already ticked (by a rule, or by hand in the window): only checks with a fix,
    /// and the Inconclusive ones apart unless confirmed.
    /// </summary>
    public static FixChoiceResult Split(IEnumerable<CheckResult> ticked, bool confirmInconclusive)
    {
        var fixable = ticked.Where(r => FixRegistry.For(r.CheckId) != null).ToList();
        var skipped = confirmInconclusive ? new List<CheckResult>() : fixable.Where(r => r.Verdict == Verdict.Inconclusive).ToList();
        var chosen = fixable.Except(skipped).Select(r => (r.Mesh, r.CheckId)).Distinct().ToList();
        return new(chosen, skipped);
    }
}
