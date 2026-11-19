namespace ERConventionChecker.Core.Checks;

/// <summary>One select button: its id (also its string key, "gui.select.&lt;id&gt;") and the results it ticks.</summary>
public sealed record SelectionRule(string Id, Func<CheckResult, bool> Ticks);

/// <summary>
/// The rules behind the select buttons. A button replaces the selection with the results it ticks. Info results and
/// file rows can't be ticked, so no rule ticks them.
/// </summary>
public static class Selection
{
    /// <summary>Whether a result can be ticked at all: every mesh's result but Info. A file row has no fix to tick.</summary>
    public static bool CanTick(CheckResult result) => result.Verdict != Verdict.Info && result.Mesh != VersionCheck.FileRow;

    static bool Failing(CheckResult r) => r.Verdict == Verdict.Fail;

    /// <summary>The buttons, in the order they are shown.</summary>
    public static IReadOnlyList<SelectionRule> Rules { get; } = new SelectionRule[]
    {
        new("all", CanTick),
        new("failing", Failing),
        new("failing_high", r => Failing(r) && r.Confidence == Confidence.High),
        new("failing_high_medium", r => Failing(r) && r.Confidence is Confidence.High or Confidence.Medium),
        new("low_or_inconclusive", r => (Failing(r) && r.Confidence == Confidence.Low) || r.Verdict == Verdict.Inconclusive),
        new("clear", _ => false),
    };
}
