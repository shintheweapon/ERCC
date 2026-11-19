using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>What a fix run chooses from a file's results: the select buttons' rules, narrowed by check, with Inconclusive skipped unless confirmed.</summary>
public class FixChoiceTests
{
    static CheckResult R(int mesh, string check, Verdict verdict, Confidence? confidence = null) =>
        new("t.flver", mesh, check, verdict, confidence, $"{check}.x", new Dictionary<string, double>());

    static readonly CheckResult[] Results =
    {
        R(0, "winding", Verdict.Pass, Confidence.High),
        R(0, "tangent", Verdict.Fail, Confidence.High),
        R(0, "w_rule", Verdict.Fail, Confidence.Medium),
        R(0, "cloth_w", Verdict.Fail, Confidence.Low),
        R(1, "tangent", Verdict.Review, Confidence.High),
        R(1, "w_rule", Verdict.Inconclusive),
        R(1, "culling", Verdict.Info),
        R(1, "use_bone_weights", Verdict.Info),
        R(1, "normal_w", Verdict.Fail, Confidence.High),
    };

    static string[] Chosen(FixChoiceResult choice) => choice.Chosen.Select(c => $"{c.Mesh}:{c.CheckId}").ToArray();

    [Theory]
    [InlineData("all", new[] { "0:winding", "0:tangent", "0:w_rule", "0:cloth_w", "1:tangent", "1:normal_w" })]
    [InlineData("failing", new[] { "0:tangent", "0:w_rule", "0:cloth_w", "1:normal_w" })]
    [InlineData("failing_high", new[] { "0:tangent", "1:normal_w" })]
    [InlineData("failing_high_medium", new[] { "0:tangent", "0:w_rule", "1:normal_w" })]
    [InlineData("low_or_inconclusive", new[] { "0:cloth_w" })]
    public void EachRuleChoosesWhatItsButtonTicks(string rule, string[] expected)
    {
        var choice = FixChoice.Choose(Results, rule, null, confirmInconclusive: false);
        Assert.Equal(expected, Chosen(choice));
        // The button's own rule ticks the same results, apart from Inconclusive ones, which wait for a confirmation.
        var ticked = Results.Where(Selection.Rules.Single(r => r.Id == rule).Ticks).Where(r => r.Verdict != Verdict.Inconclusive);
        Assert.Equal(ticked.Select(r => $"{r.Mesh}:{r.CheckId}"), Chosen(choice));
    }

    [Fact]
    public void InconclusiveIsSkippedUnlessConfirmed()
    {
        var skipped = FixChoice.Choose(Results, "low_or_inconclusive", null, confirmInconclusive: false);
        var s = Assert.Single(skipped.SkippedInconclusive);
        Assert.Equal((1, "w_rule"), (s.Mesh, s.CheckId));
        Assert.DoesNotContain(skipped.Chosen, c => c.Mesh == 1);
        var confirmed = FixChoice.Choose(Results, "low_or_inconclusive", null, confirmInconclusive: true);
        Assert.Equal(new[] { "0:cloth_w", "1:w_rule" }, Chosen(confirmed));
        Assert.Empty(confirmed.SkippedInconclusive);
        // "all" ticks Inconclusive results too, so they are skipped there as well.
        Assert.Single(FixChoice.Choose(Results, "all", null, false).SkippedInconclusive);
    }

    [Fact]
    public void ChecksNarrowTheChoice()
    {
        var choice = FixChoice.Choose(Results, "all", new[] { "tangent", "w_rule" }, confirmInconclusive: false);
        Assert.Equal(new[] { "0:tangent", "0:w_rule", "1:tangent" }, Chosen(choice));
        Assert.Single(choice.SkippedInconclusive);
    }

    [Fact]
    public void SplitTakesTickedResultsAsTheWindowGivesThem()
    {
        // The window's ticks, not a rule: every fixable result as ticked, Inconclusive ones apart.
        var ticked = Results.Where(r => r.Verdict != Verdict.Info).ToList();
        var split = FixChoice.Split(ticked, confirmInconclusive: false);
        Assert.Equal(new[] { "0:winding", "0:tangent", "0:w_rule", "0:cloth_w", "1:tangent", "1:normal_w" }, Chosen(split));
        Assert.Equal((1, "w_rule"), Assert.Single(split.SkippedInconclusive) is var s ? (s.Mesh, s.CheckId) : default);
        Assert.Contains("1:w_rule", Chosen(FixChoice.Split(ticked, confirmInconclusive: true)));
        // A rule's choice is Split over what the rule ticks.
        var rule = Selection.Rules.Single(r => r.Id == "failing");
        Assert.Equal(Chosen(FixChoice.Split(Results.Where(rule.Ticks), false)), Chosen(FixChoice.Choose(Results, "failing", null, false)));
    }

    [Fact]
    public void ACheckWithoutAFixIsNeverChosen()
    {
        // Results of the listed-only checks, even if a rule ticked them, have no fix.
        var listed = new[] { R(0, "culling", Verdict.Fail, Confidence.High), R(0, "use_bone_weights", Verdict.Fail, Confidence.High) };
        Assert.Empty(FixChoice.Choose(listed, "all", null, true).Chosen);
    }

    [Theory]
    [InlineData("all", "all")]
    [InlineData("failing", "failing")]
    [InlineData("failing-high", "failing_high")]
    [InlineData("failing-high-medium", "failing_high_medium")]
    [InlineData("low-or-inconclusive", "low_or_inconclusive")]
    [InlineData("clear", null)]
    [InlineData("failing_high", null)]
    [InlineData("nope", null)]
    public void RuleNamesUseHyphens(string name, string? rule) => Assert.Equal(rule, FixChoice.RuleId(name));

    [Fact]
    public void TheFixableChecksAreTheFixes() =>
        Assert.Equal(new[] { "winding", "tangent", "w_rule", "cloth_w", "normal_w" }, FixChoice.FixableChecks);

    [Theory]
    [InlineData("always", SecondTangent.AlwaysCopy)]
    [InlineData("copy-where-matched", SecondTangent.CopyWhereMatched)]
    [InlineData("leave", SecondTangent.Leave)]
    public void SecondTangentNamesRoundTrip(string name, SecondTangent value)
    {
        Assert.Equal(value, FixOptions.FromName(name)!.SecondTangent);
        Assert.Equal(name, FixOptions.Name(value));
    }

    [Fact]
    public void AnUnknownSecondTangentNameIsNull()
    {
        Assert.Null(FixOptions.FromName("sideways"));
        // The name before 3d, never released.
        Assert.Null(FixOptions.FromName("copy-where-copy"));
    }
}
