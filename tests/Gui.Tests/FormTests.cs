using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Settings;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

public sealed class FormTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    // Shown off the screen: a button's PerformClick does nothing on a window that isn't shown.
    MainForm Form(IResultSource source, AppSettings? settings = null)
    {
        var form = new MainForm(source, settings ?? new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-4000, -4000),
            ShowInTaskbar = false,
        };
        form.Show();
        return form;
    }

    async Task<MainForm> Filled()
    {
        var outcomes = Samples.Outcomes();
        var form = Form(new FixedSource(outcomes));
        await form.CheckAsync(samples.Files(outcomes));
        return form;
    }

    [Fact]
    public void TheListShowsEveryResultAndInfoRowsCantBeTicked() => Sta.Run(async () =>
    {
        using var form = await Filled();
        var rows = form.Results.Shown;
        Assert.Equal(Samples.Outcomes().Sum(o => Math.Max(1, o.Results.Count)), rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            bool info = rows[i].Result is null || rows[i].Result!.Verdict == Verdict.Info;
            Assert.Equal(!info, form.Results.CanTick(i));
            Assert.Equal(!info, form.Results.SetTicked(i, true));
            Assert.Equal(!info, form.Results.IsTicked(i));
        }
    });

    [Fact]
    public void EachSelectButtonTicksTheRowsItsRuleTicks() => Sta.Run(async () =>
    {
        using var form = await Filled();
        var rows = form.Results.Shown;
        Assert.Equal(Selection.Rules.Select(r => r.Id), form.SelectButtons.Select(b => b.Rule.Id));
        foreach (var (rule, button) in form.SelectButtons)
        {
            button.PerformClick();
            for (int i = 0; i < rows.Count; i++)
                Assert.Equal(rows[i].Result is { } r && r.Verdict != Verdict.Info && rule.Ticks(r), form.Results.IsTicked(i));
        }
    });

    [Fact]
    public void FixSelectedIsDisabled() => Sta.Run(async () =>
    {
        using var form = await Filled();
        form.SelectButtons.First(b => b.Rule.Id == "all").Button.PerformClick();
        Assert.False(form.FixButton.Enabled);
    });

    [Fact]
    public void TheStatusLineSumsUpTheRun() => Sta.Run(async () =>
    {
        using var form = await Filled();
        Assert.Equal("3 files: 4 pass, 4 fail, 1 inconclusive, 1 not read", form.StatusText);
    });

    [Fact]
    public void ALanguageChangeSetsEveryTextAtOnce() => Sta.Run(async () =>
    {
        using var form = await Filled();
        form.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal("zh-CN", form.Culture.Name);
        Assert.Equal("修复所选", form.FixButton.Text);
        Assert.Equal("文件", form.Results.Columns[1].HeaderText);
        Assert.Equal("环绕顺序（正面）", form.Results.Rows[0].Cells[3].Value);
        Assert.StartsWith("3 个文件", form.StatusText);
        form.ApplySettings(new AppSettings { Language = "en" });
        Assert.Equal("Fix selected", form.FixButton.Text);
        Assert.Equal("Winding order (front face)", form.Results.Rows[0].Cells[3].Value);
    });

    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    public void EveryTextHasAString(string language) => Sta.Run(async () =>
    {
        // A missing key comes back as the key itself, so no text may start with "gui.".
        using var form = await Filled();
        form.ApplySettings(new AppSettings { Language = language });
        using var settings = new SettingsForm(new AppSettings { Language = language }, form.Culture, English);
        var texts = AllTexts(form).Concat(AllTexts(settings)).ToList();
        Assert.Contains(form.FixButton.Text, texts);
        Assert.All(texts, t => Assert.False(t.StartsWith("gui.", StringComparison.Ordinal), t));
        Assert.All(form.Results.Columns.Cast<DataGridViewColumn>(), c => Assert.False(c.HeaderText.StartsWith("gui.", StringComparison.Ordinal)));
    });

    [Fact]
    public void CancelStopsARunAndKeepsTheList() => Sta.Run(async () =>
    {
        var source = new WaitingSource(reportDone: 1);
        using var form = Form(source);
        var run = form.CheckAsync(samples.Files(Samples.Outcomes()));
        await source.Started.Task;
        Assert.True(form.IsChecking);
        form.CancelCheck();
        await run;
        Assert.False(form.IsChecking);
        Assert.Empty(form.Results.Shown);
        Assert.Equal("Check cancelled; the list is unchanged.", form.StatusText);
    });

    [Fact]
    public void OtherFilesAreLeftOut() => Sta.Run(async () =>
    {
        using var form = Form(new FixedSource(Samples.Outcomes()));
        string dds = Path.Combine(samples.Folder, "a_n.dds");
        File.WriteAllBytes(dds, Array.Empty<byte>());
        await form.CheckAsync(new[] { dds });
        Assert.Empty(form.Results.Shown);
        Assert.Equal(Strings.Get("cli.no_files", Strings.English), form.StatusText);
    });

    [Fact]
    public void TheNormalMapsTabShowsTheTexconvBandUntilAPathIsSet() => Sta.Run(() =>
    {
        using var form = Form(new FixedSource(Samples.Outcomes()));
        Assert.True(form.TexconvBandShown);
        string texconv = Path.Combine(samples.Folder, "texconv.exe");
        File.WriteAllBytes(texconv, Array.Empty<byte>());
        form.ApplySettings(new AppSettings { TexconvPath = texconv });
        Assert.False(form.TexconvBandShown);
    });

    [Fact]
    public void TheSettingsDialogSwitchesItsLanguageAtOnceAndGivesTheChoices() => Sta.Run(() =>
    {
        using var dialog = new SettingsForm(new AppSettings(), Strings.English, English);
        Assert.Equal("Settings", dialog.Text);
        dialog.LanguageBox.SelectedIndex = 2;
        Assert.Equal("设置", dialog.Text);
        Assert.Equal(new AppSettings { Language = "zh-CN" }, dialog.Result);
    });

    static IEnumerable<string> AllTexts(Control control)
    {
        yield return control.Text;
        if (control is ToolStrip strip)
            foreach (ToolStripItem item in strip.Items)
                yield return item.Text ?? "";
        if (control is ComboBox box)
            foreach (var item in box.Items)
                yield return item.ToString() ?? "";
        foreach (Control child in control.Controls)
            foreach (var text in AllTexts(child))
                yield return text;
    }
}
