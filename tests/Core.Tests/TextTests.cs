using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.Json;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using Xunit;

namespace ERConventionChecker.Tests;

public class TextTests
{
    static Dictionary<string, string> Strings(CultureInfo culture)
    {
        var manager = new ResourceManager("ERConventionChecker.Core.Strings", typeof(Text).Assembly);
        var set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    [Fact]
    public void BothLanguagesHaveTheSameKeysAndNoEmptyString()
    {
        var english = Strings(CultureInfo.InvariantCulture);
        var chinese = Strings(Text.Chinese);
        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.OrderBy(k => k), chinese.Keys.OrderBy(k => k));
        Assert.All(english.Values.Concat(chinese.Values), v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void BothLanguagesUseTheSamePlaceholders()
    {
        var english = Strings(CultureInfo.InvariantCulture);
        var chinese = Strings(Text.Chinese);
        static string[] Holes(string s) => System.Text.RegularExpressions.Regex.Matches(s, @"\{[a-z_][a-z0-9_]*%?\}")
            .Select(m => m.Value).OrderBy(x => x).ToArray();
        Assert.All(english.Keys, k => Assert.Equal(Holes(english[k]), Holes(chinese[k])));
    }

    /// <summary>Every detail a fix gives (read from src/Core/Fixes), and the registry's own two.</summary>
    static readonly string[] FixDetails =
    {
        "winding.fix_reversed", "winding.fix_already", "winding.fix_strip",
        "tangent.fix_rebuilt", "tangent.fix_already", "tangent.fix_no_tangents", "tangent.fix_no_uvs", "tangent.fix_no_triangles",
        "w_rule.fix_set", "w_rule.fix_already", "w_rule.fix_cloth", "w_rule.fix_no_tangents", "w_rule.fix_no_triangles",
        "cloth_w.fix_set", "cloth_w.fix_already", "cloth_w.fix_not_cloth", "cloth_w.fix_no_tangents",
        "normal_w.fix_zeroed", "normal_w.fix_already", "normal_w.fix_unweighted",
    };

    [Fact]
    public void ChineseNamesTheTangentsAsSets()
    {
        // The user's terms: 第一组切线 and 第二组切线, never 第一切线 or 第二切线 alone.
        var chinese = Strings(Text.Chinese);
        Assert.All(chinese, e => Assert.DoesNotMatch("第[一二]切线", e.Value));
        Assert.Contains(chinese.Values, v => v.Contains("第二组切线"));
    }

    [Fact]
    public void EveryFixDetailAndKindHasText()
    {
        var english = Strings(CultureInfo.InvariantCulture);
        var keys = FixDetails
            .Concat(Core.Fixes.FixRegistry.All.Select(f => $"{f.CheckId}.fix_no_mesh"))
            .Concat(new[] { "culling.fix_none", "use_bone_weights.fix_none", Core.Fixes.FixRegistry.DataLeftOutKey })
            .Concat(typeof(Core.Writing.FixKinds).GetFields().Select(f => $"fix.kind.{f.GetValue(null)}"))
            .ToList();
        // The kinds: 16 for FLVER fixes, 12 for the normal-map fixes (phase 5b; same_output in part 3).
        Assert.Equal(20 + 5 + 3 + 16 + 12, keys.Count);
        Assert.All(keys, k => Assert.True(english.ContainsKey(k), k));
        // The fixes give no detail outside the list: each one run on a mesh it changes, and on one it can't fix.
        var flver = FixTests.ToFlver(SoulsFormats.FLVER.LayoutType.Float4, CheckTests.Quad(reverse: true, tangent: new System.Numerics.Vector4(1, 0, 0, -1), normalW: 5));
        var outcomes = Core.Fixes.FixRegistry.Apply(flver, Core.Fixes.FixRegistry.All.Select(f => (0, f.CheckId)).Append((7, "winding")).Append((0, "culling")));
        Assert.All(outcomes, o => Assert.Contains(o.DetailKey, keys));
    }

    /// <summary>Phase 5b: every detail a map fix gives (read from src/Core/Maps) has text, its placeholders in both languages.</summary>
    [Fact]
    public void EveryMapFixDetailHasText()
    {
        var english = Strings(CultureInfo.InvariantCulture);
        var details = new[]
        {
            "layout.fix_green_inverted", "layout.fix_swapped", "layout.fix_swapped_inverted", "layout.fix_from_source",
            "dds_format.fix_unorm", "dds_format.fix_bc7",
        };
        Assert.All(details, k => Assert.True(english.ContainsKey(k), k));
        Assert.Contains("{mean}", english["dds_format.fix_bc7"]);
        Assert.Contains("{p99}", english["dds_format.fix_bc7"]);
    }

    /// <summary>
    /// Every placeholder in every string is filled, in both languages. Found by part 3's hand run: "99th percentile
    /// {p99}" printed unfilled, since the placeholder pattern took no digits, and the parity test above used the same
    /// pattern.
    /// </summary>
    [Fact]
    public void EveryPlaceholderIsFilled()
    {
        foreach (var culture in new[] { CultureInfo.InvariantCulture, Text.Chinese })
            foreach (var (key, value) in Strings(culture))
            {
                var names = System.Text.RegularExpressions.Regex.Matches(value, @"\{([A-Za-z0-9_]+)(%|:X)?\}").Select(m => m.Groups[1].Value);
                string filled = Text.Fill(value, names.Distinct().ToDictionary(n => n, n => (object)1.0));
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(filled, @"\{[A-Za-z0-9_]+(%|:X)?\}"), $"{culture.Name} {key}: {filled}");
            }
        string bc7 = Text.Fill(Text.Get("dds_format.fix_bc7", Text.English), new Dictionary<string, object> { ["mean"] = 0.358, ["p99"] = 4.0 });
        Assert.Contains("top level mean error 0.358 and 99th percentile 4,", bc7);
    }

    /// <summary>
    /// No English count reads wrongly at 1 ("1 files"): the user's choice (2026-11-21) is "(s)" after every counted noun,
    /// "1 file(s)". Every placeholder is set to 1 here with this test's own pattern, and no 1 may be followed by a word
    /// ending in s, except words that aren't plural nouns or have no "(s)" form.
    /// </summary>
    [Fact]
    public void NoEnglishCountReadsWronglyAtOne()
    {
        // After a file name placeholder: "{file} is", "{file} has", "{name} was", "{dds} in this", "{fixed} saved as";
        // "{pass} pass" is a verb; "{bits} bits" is only ever 8 or 16; "vertices" has no "(s)" form.
        string[] allowed = { "is", "has", "was", "in this", "saved as", "pass", "bits", "vertices" };
        var wrong = new List<string>();
        foreach (var (key, value) in Strings(CultureInfo.InvariantCulture))
        {
            string ones = System.Text.RegularExpressions.Regex.Replace(value, @"\{[A-Za-z0-9_]+(%|:X)?\}", "1");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(ones, @"\b1 ((?:[A-Za-z]+ )?[A-Za-z]+s)\b"))
                if (!allowed.Contains(m.Groups[1].Value))
                    wrong.Add($"{key}: {m.Value}");
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} counts read wrongly at 1:\n{string.Join("\n", wrong.OrderBy(w => w))}");
    }

    [Fact]
    public void EveryCheckHasANameAndEveryDetailKeyHasText()
    {
        var english = Strings(CultureInfo.InvariantCulture);
        Assert.All(CheckRegistry.All, c => Assert.True(english.ContainsKey($"check.{c.Id}"), c.Id));
        var mesh = CheckTests.Quad();
        var results = CheckRegistry.Run(new Core.Flver.FlverView("t", 0, new[] { mesh, CheckTests.Quad(useBoneWeights: false) }));
        Assert.All(results, r => Assert.True(english.ContainsKey(r.DetailKey), r.DetailKey));
    }

    [Fact]
    public void EverySelectButtonSaysSelectAndTheConfidenceButtonsSayConfidence()
    {
        var english = Strings(CultureInfo.InvariantCulture);
        var chinese = Strings(Text.Chinese);
        string[] byConfidence = { "failing_high", "failing_high_medium", "low_or_inconclusive" };
        Assert.All(Selection.Rules, rule =>
        {
            string key = $"gui.select.{rule.Id}";
            Assert.Matches("Select|selection", english[key]);
            Assert.Contains("选", chinese[key]);
            if (byConfidence.Contains(rule.Id))
            {
                Assert.Contains("confidence", english[key]);
                Assert.Contains("可信度", chinese[key]);
            }
        });
    }

    [Theory]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("zh-TW", "zh-CN")]
    [InlineData("en-GB", "en")]
    [InlineData("de-DE", "en")]
    public void SystemLanguagePicksChineseForAnyZhCulture(string system, string expected) =>
        Assert.Equal(expected, Text.ForSystem(CultureInfo.GetCultureInfo(system)).Name);

    [Fact]
    public void FillFormatsCountsSharesAndText()
    {
        var values = new Dictionary<string, object> { ["held"] = 1234.0, ["share"] = 0.98765, ["median"] = 0.91234, ["message"] = "bad header" };
        Assert.Equal("1,234 at 98.8%, 0.912: bad header {missing}",
            Text.Fill("{held} at {share%}, {median}: {message} {missing}", values));
    }

    [Fact]
    public void DetailsReadInBothLanguages()
    {
        var result = Assert.Single(new WindingCheck().Run(new Core.Flver.FlverView("t", 0, new[] { CheckTests.Quad() })));
        Assert.Equal("2 of 2 counted triangle(s) against the normals (100.0%); 0 skipped", Text.Detail(result, Text.English));
        Assert.Equal("计数的 2 个三角形中有 2 个与法线相反（100.0%），跳过 0 个", Text.Detail(result, Text.Chinese));
        Assert.Equal("环绕顺序（正面）", Text.CheckName("winding", Text.Chinese));
        Assert.Equal("低", Text.ConfidenceName(Confidence.Low, Text.Chinese));
        Assert.Equal("", Text.ConfidenceName(null, Text.English));
    }

    [Fact]
    public void JsonHasEnglishKeysVerdictsAndConfidence()
    {
        var result = Assert.Single(new WindingCheck().Run(new Core.Flver.FlverView("t.flver", 0x2001A, new[] { CheckTests.Quad() })));
        var json = ResultsJson.Write(new[] { new ResultsJson.FileOutcome("t.flver", 0x2001A, new[] { result }, null) });
        using var doc = JsonDocument.Parse(json);
        var file = doc.RootElement.GetProperty("files")[0];
        Assert.Equal("0x2001A", file.GetProperty("version").GetString());
        var r = file.GetProperty("results")[0];
        Assert.Equal("winding", r.GetProperty("check").GetString());
        Assert.Equal("pass", r.GetProperty("verdict").GetString());
        Assert.Equal("low", r.GetProperty("confidence").GetString());
        Assert.Equal(2, r.GetProperty("numbers").GetProperty("counted").GetDouble());
    }

    [Fact]
    public void JsonNumbersReadBackBitForBit()
    {
        // Rules, numbers between programs: values with more digits than a short decimal, read back exactly.
        double[] values = { 0.1 + 0.2, (double)0.1f, (double)0.7314453125f, 1e-19, -0.95 };
        var numbers = values.Select((v, i) => ($"v{i}", v)).ToDictionary(x => x.Item1, x => x.v);
        var result = new CheckResult("t.flver", 0, "winding", Verdict.Pass, Confidence.High, "winding.share", numbers);
        var json = ResultsJson.Write(new[] { new ResultsJson.FileOutcome("t.flver", 0x2001A, new[] { result }, null) });
        using var doc = JsonDocument.Parse(json);
        var read = doc.RootElement.GetProperty("files")[0].GetProperty("results")[0].GetProperty("numbers");
        for (int i = 0; i < values.Length; i++)
            Assert.Equal(BitConverter.DoubleToInt64Bits(values[i]), BitConverter.DoubleToInt64Bits(read.GetProperty($"v{i}").GetDouble()));
    }
}
