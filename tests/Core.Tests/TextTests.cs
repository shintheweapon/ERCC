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
        static string[] Holes(string s) => System.Text.RegularExpressions.Regex.Matches(s, @"\{[a-z_]+%?\}")
            .Select(m => m.Value).OrderBy(x => x).ToArray();
        Assert.All(english.Keys, k => Assert.Equal(Holes(english[k]), Holes(chinese[k])));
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
        Assert.Equal("2 of 2 counted triangles against the normals (100.0%); 0 skipped", Text.Detail(result, Text.English));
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
