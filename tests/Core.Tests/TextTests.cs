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
        // Every form: {name}, {name%}, {name:X}, {name:acos}, {name:asin} (the :X form was once left out here).
        static string[] Holes(string s) => System.Text.RegularExpressions.Regex.Matches(s, @"\{[a-z_][a-z0-9_]*(%|:X|:acos|:asin)?\}")
            .Select(m => m.Value).OrderBy(x => x).ToArray();
        Assert.All(english.Keys, k => Assert.Equal(Holes(english[k]), Holes(chinese[k])));
    }

    /// <summary>Every detail a fix gives (read from src/Core/Fixes), and the registry's own two.</summary>
    static readonly string[] FixDetails =
    {
        "winding.fix_reversed", "winding.fix_already", "winding.fix_strip", "winding.fix_undecided",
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
        // The kinds: 16 for FLVER fixes, 13 for the normal-map fixes (phase 5b; same_output in part 3; source_unusable,
        // 2026-11-23 review, bug 8), 2 for a file moved, deleted or changed during its fix (2026-11-23 review, finding
        // 3). The fix details: 21 since the winding fix's "undecided" (2026-11-23 review, bug 6).
        Assert.Equal(21 + 5 + 3 + 16 + 13 + 2, keys.Count);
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
                var names = System.Text.RegularExpressions.Regex.Matches(value, @"\{([A-Za-z0-9_]+)(%|:[A-Za-z]+)?\}").Select(m => m.Groups[1].Value);
                string filled = Text.Fill(value, names.Distinct().ToDictionary(n => n, n => (object)1.0));
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(filled, @"\{[A-Za-z0-9_]+(%|:[A-Za-z]+)?\}"), $"{culture.Name} {key}: {filled}");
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
            string ones = System.Text.RegularExpressions.Regex.Replace(value, @"\{[A-Za-z0-9_]+(%|:[A-Za-z]+)?\}", "1");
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
        var noNormalW = mesh with { NormalW = Array.Empty<int>() };
        var results = CheckRegistry.Run(new Core.Flver.FlverView("t", 0, new[] { mesh, CheckTests.Quad(useBoneWeights: false), noNormalW }));
        Assert.All(results, r => Assert.True(english.ContainsKey(r.DetailKey), r.DetailKey));
    }

    /// <summary>The reason given for a DDS whose source image can't be used, in both languages (2026-11-23 review, bug 8).</summary>
    [Fact]
    public void SourceUnusableReadsInBothLanguages()
    {
        Assert.Equal("its source image can't be used", Text.Get("fix.kind.source_unusable", Text.English));
        Assert.Equal("其源图像无法使用", Text.Get("fix.kind.source_unusable", Text.Chinese));
    }

    /// <summary>The winding fix's text for a mesh it can't decide, written out in both languages (2026-11-23 review, bug 6).</summary>
    [Fact]
    public void WindingUndecidedReadsInBothLanguages()
    {
        Assert.Equal("nothing reversed: as many counted triangles point each way, or none could be counted",
            Text.Get("winding.fix_undecided", Text.English));
        Assert.Equal("未反转：计数的三角形两个方向一样多，或没有可计数的三角形", Text.Get("winding.fix_undecided", Text.Chinese));
    }

    /// <summary>The NormalW row of a mesh that stores no NormalW, written out in both languages (2026-11-23 review, bug 11).</summary>
    [Fact]
    public void NormalWNotStoredReadsInBothLanguages()
    {
        Assert.Equal("NormalW is not stored: the vertex layout has no fourth value for the normal, so there is nothing to check",
            Text.Get("normal_w.not_stored", Text.English));
        Assert.Equal("未存储 NormalW：顶点布局中法线没有第四个分量，无可检查的值", Text.Get("normal_w.not_stored", Text.Chinese));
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

    /// <summary>
    /// The degree forms: {name:acos} is the angle whose cosine the value is, {name:asin} the angle whose sine it is, in
    /// degrees with one decimal. The expected angles are the known ones, not the code's formula; a cosine rounded just
    /// past 1 still gives 0.0.
    /// </summary>
    [Theory]
    [InlineData("{v:acos}", 1.0, "0.0")]
    [InlineData("{v:acos}", 0.5, "60.0")]
    [InlineData("{v:acos}", 0.0, "90.0")]
    [InlineData("{v:acos}", -1.0, "180.0")]
    [InlineData("{v:acos}", 1.0000001, "0.0")]
    [InlineData("{v:asin}", 0.0, "0.0")]
    [InlineData("{v:asin}", 0.5, "30.0")]
    [InlineData("{v:asin}", 1.0, "90.0")]
    public void DegreeFormsWriteTheAngle(string template, double value, string expected) =>
        Assert.Equal(expected, Text.Fill(template, new Dictionary<string, object> { ["v"] = value }));

    /// <summary>
    /// Every detail reworded for modders (the user's review, 2026-11-23), filled with fixed numbers and written out in
    /// full in both languages. Where only the English changed, the Chinese is null.
    /// </summary>
    public static TheoryData<string, string, string, string?> ChangedDetails => new()
    {
        { "tangent.median", "median=0.9 counted=12",
            "median angle between the tangent and the texture's down direction (+V): 25.8° (cosine 0.9), over 12 triangle corner(s)",
            "12 个三角形角点上，切线与贴图向下方向（+V）夹角的中位数为 25.8°（余弦 0.9）" },
        { "w_rule.share", "held=9 counted=10 share=0.9",
            "the tangent's W (the sign that sets the bitangent's direction) follows the game's W rule on 9 of 10 triangle corner(s) (90.0%)",
            "10 个三角形角点中有 9 个的切线 W 值符合游戏的 W 规则（90.0%）；W 值是决定副切线方向的正负号" },
        { "w_rule.not_unit", "not_unit=2 counted=10",
            "the tangent's W is not +1 or -1 on 2 of 10 triangle corner(s); the game's meshes use only +1 and -1",
            "10 个三角形角点中有 2 个的切线 W 值不是 +1 或 -1；游戏自带网格只用 +1 和 -1" },
        { "cloth_w.share", "held=9 counted=10 share=0.9",
            "the tangent's W is -1, as on the game's _cloth meshes, on 9 of 10 triangle corner(s) (90.0%)",
            "10 个三角形角点中有 9 个的切线 W 值为 -1，与游戏自带 _cloth 网格一致（90.0%）" },
        { "winding.share", "held=9 counted=10 share=0.9 skipped=1",
            "9 of 10 counted triangle(s) are wound as on the game's own meshes (90.0%); 1 skipped",
            "计数的 10 个三角形中有 9 个的环绕顺序与游戏自带网格一致（90.0%），跳过 1 个" },
        { "normal_w.zero", "held=9 counted=10 share=0.9",
            "NormalW (the normal's fourth value) is 0 on 9 of 10 vertices (90.0%), as on the game's meshes with bone weights",
            "10 个顶点中有 9 个的 NormalW（法线的第四个分量）为 0（90.0%），与游戏自带的带骨骼权重网格一致" },
        { "normal_w.unweighted", "min=0 max=3 values=4",
            "no bone weights (UseBoneWeights off): NormalW runs from 0 to 3, 4 different value(s)",
            "无骨骼权重（UseBoneWeights 关闭）：NormalW 在 0 至 3 之间，共有 4 个不同的值" },
        { "data_left_out.counts", "face_sets=1 triangles=2 vertices=3",
            "left out of the checks: 1 face set(s) with an index past the vertex list; 2 triangle(s) in them or on one of 3 vertices with a broken value (NaN or infinity); fixes skip this mesh",
            null },
        { "layout.directx", "directx=0.81 swapped=0.12 agree=0.95 tiles=20",
            "reads as DirectX, the game's layout (green along +V): DirectX fit 0.81, red-green swapped fit 0.12 (correlations from -1 to 1; the stronger one gives the layout, and a minus sign on it means green is inverted); 95.0% of 20 tile(s) agree",
            "判定为 DirectX 格式（游戏所用，绿色沿 +V）：DirectX 配对 0.81，红绿互换配对 0.12（相关系数，-1 至 1；绝对值较大的一个决定格式，若它为负则表示绿色翻转）；20 个分块中 95.0% 一致" },
        { "layout.green_inverted", "directx=-0.81 swapped=0.12 agree=0.95 tiles=20",
            "reads as green inverted (as OpenGL maps are): DirectX fit -0.81, red-green swapped fit 0.12 (correlations from -1 to 1; the stronger one gives the layout, and a minus sign on it means green is inverted); 95.0% of 20 tile(s) agree; some of the game's own maps read this way too",
            "判定为绿色反转（OpenGL 贴图即如此）：DirectX 配对 -0.81，红绿互换配对 0.12（相关系数，-1 至 1；绝对值较大的一个决定格式，若它为负则表示绿色翻转）；20 个分块中 95.0% 一致；游戏自带的部分贴图也会这样判定" },
        { "layout.swapped", "directx=0.12 swapped=0.81 agree=0.95 tiles=20",
            "reads as red and green swapped: DirectX fit 0.12, red-green swapped fit 0.81 (correlations from -1 to 1; the stronger one gives the layout, and a minus sign on it means green is inverted); 95.0% of 20 tile(s) agree; some of the game's own maps read this way too",
            "判定为红绿互换：DirectX 配对 0.12，红绿互换配对 0.81（相关系数，-1 至 1；绝对值较大的一个决定格式，若它为负则表示绿色翻转）；20 个分块中 95.0% 一致；游戏自带的部分贴图也会这样判定" },
        { "layout.swapped_inverted", "directx=0.12 swapped=-0.81 agree=0.95 tiles=20",
            "reads as red and green swapped, and inverted: DirectX fit 0.12, red-green swapped fit -0.81 (correlations from -1 to 1; the stronger one gives the layout, and a minus sign on it means green is inverted); 95.0% of 20 tile(s) agree; some of the game's own maps read this way too",
            "判定为红绿互换且反转：DirectX 配对 0.12，红绿互换配对 -0.81（相关系数，-1 至 1；绝对值较大的一个决定格式，若它为负则表示绿色翻转）；20 个分块中 95.0% 一致；游戏自带的部分贴图也会这样判定" },
        { "layout.tie", "directx=0.5",
            "red and green change together, so the layout can't be told (both pairings give 0.5); not tested",
            null },
        { "normal_like.yes", "correlation=0.2 tilt=0.05",
            "red-green correlation 0.2 (near 1 when red and green change together, as in a colour map); the surface leans about 2.9° on average (tilt 0.05)",
            "红绿相关系数 0.2（接近 1 表示红色与绿色同向变化，像颜色贴图）；表面平均倾斜约 2.9°（倾斜值 0.05）" },
        { "normal_like.flat", "tilt=0.02",
            "flat: the surface leans about 1.1° on average (tilt 0.02)",
            "平坦：表面平均倾斜约 1.1°（倾斜值 0.02）" },
        { "normal_like.colour", "correlation=0.8 tilt=0.1",
            "may not be a normal map: red and green change together (correlation 0.8), as in a colour or mask texture; the surface leans about 5.7° on average (tilt 0.1)",
            "可能不是法线贴图：红色与绿色同向变化（相关系数 0.8），像颜色或遮罩纹理；表面平均倾斜约 5.7°（倾斜值 0.1）" },
        { "normal_like.one_flat", "tilt=0.1",
            "may not be a normal map: red or green doesn't change, as in a mask texture; the surface leans about 5.7° on average (tilt 0.1)",
            "可能不是法线贴图：红色或绿色没有变化，像遮罩纹理；表面平均倾斜约 5.7°（倾斜值 0.1）" },
    };

    [Theory]
    [MemberData(nameof(ChangedDetails))]
    public void EveryChangedDetailReadsInBothLanguages(string key, string numbers, string english, string? chinese)
    {
        var values = numbers.Split(' ').Select(p => p.Split('='))
            .ToDictionary(p => p[0], p => (object)double.Parse(p[1], CultureInfo.InvariantCulture));
        Assert.Equal(english, Text.Fill(Text.Get(key, Text.English), values));
        if (chinese != null)
            Assert.Equal(chinese, Text.Fill(Text.Get(key, Text.Chinese), values));
    }

    [Fact]
    public void DetailsReadInBothLanguages()
    {
        var result = Assert.Single(new WindingCheck().Run(new Core.Flver.FlverView("t", 0, new[] { CheckTests.Quad() })));
        Assert.Equal("2 of 2 counted triangle(s) are wound as on the game's own meshes (100.0%); 0 skipped", Text.Detail(result, Text.English));
        Assert.Equal("计数的 2 个三角形中有 2 个的环绕顺序与游戏自带网格一致（100.0%），跳过 0 个", Text.Detail(result, Text.Chinese));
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
