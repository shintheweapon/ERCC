using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4b in the window: a FLVER version other than the game's own shows as a file row that can't be ticked, and Fix
/// selected fixes such a file only when its tick in the dialog's version part is on. Driven through automation peers.
/// </summary>
public sealed class VersionWindowTests : IDisposable
{
    const int Unseen = 0x20010;
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    static readonly SystemLook LightWindows = new(Dark: false, HighContrast: false);
    readonly Samples samples = new();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(samples.Folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        samples.Dispose();
    }

    MainWindow Window(IResultSource source, IFixSource? fixes = null)
    {
        var window = new MainWindow(source, new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English, () => LightWindows);
        if (fixes != null)
            window.FixSource = fixes;
        return window;
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static void Toggle(CheckBox box)
    {
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!).Toggle();
        Sta.Settle();
    }

    static void Answer(MainWindow window, Action<FixDialog> act)
    {
        void Opened(FixDialog dialog)
        {
            window.FixDialogOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() => act(dialog), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.FixDialogOpened += Opened;
    }

    [Fact]
    public void TheTitleShowsTheAppVersionInEitherLanguage() => Sta.Run(() =>
    {
        // The names are written out here (the user's choice of the Chinese name, 2026-11-23), not read from the strings.
        var window = Window(new FixedSource(Samples.Outcomes()));
        Assert.Equal($"ER Convention Checker {Core.Diagnostics.AppVersion.Short}", window.Title);
        Assert.NotEqual("", Core.Diagnostics.AppVersion.Short);
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal($"法环约定检查器（ERCC） {Core.Diagnostics.AppVersion.Short}", window.Title);
    });

    [Fact]
    public void AnUnseenVersionShowsAFileRowWithoutATickAndAFileWithNoMeshesKeepsItsNote() => Sta.Run(async () =>
    {
        var outcomes = Samples.Hashed(Samples.WithUnseenVersions());
        var window = Window(new FixedSource(outcomes));
        await window.CheckAsync(samples.Files(outcomes));
        var capeRows = window.Rows.Items.Where(r => r.Row.File == "sample_cape.flver").ToList();
        var version = capeRows[0];
        Assert.Equal("version", version.Row.Result!.CheckId);
        Assert.Equal("", version.Mesh);
        Assert.False(version.CanTick);
        Assert.Equal("Need User Review", version.VerdictText);
        Assert.StartsWith("0x20010: not a version seen", version.Detail);
        var empty = window.Rows.Items.Where(r => r.Row.File == "sample_odd_empty.flver").ToList();
        Assert.Equal(2, empty.Count);
        Assert.Equal("version", empty[0].Row.Result!.CheckId);
        Assert.Equal("no meshes, nothing to check", empty[1].Detail);
        // Select all ticks every tickable row; the file rows stay unticked.
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        Assert.All(window.Rows.Items.Where(r => r.Row.Result?.CheckId == "version"), r => Assert.False(r.IsTicked));
    });

    [Fact]
    public void TheDialogAsksForEachUnseenVersionFileWithItsTickOff() => Sta.Run(() =>
    {
        static MeshFixOutcome Changed(string check, int mesh) =>
            new(check, mesh, FixStatus.Changed, $"{check}.fix_reversed", new Dictionary<string, double> { ["face_sets"] = 1, ["triangles"] = 4 });
        var body = new FileFixReport(@"samples\body.flver", FileFixStatus.WouldWrite, null, null, new[] { Changed("winding", 0) }, null, null, Array.Empty<string>());
        var cape = new FileFixReport(@"samples\cape.flver", FileFixStatus.WouldWrite, null, null, new[] { Changed("winding", 2) }, null, null, Array.Empty<string>());
        var dialog = new FixDialog(FixWindowTests.Preview(new[] { body, cape }, Array.Empty<CheckResult>(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [@"samples\cape.flver"] = Unseen }), new AppSettings(), Strings.English, LightWindows);
        dialog.Show();
        Sta.Settle();
        Assert.Equal(new[] { "body.flver", "  mesh 0  Winding order (front face): reversed the winding order (face sets: 1, triangles: 4)" }, dialog.WillBeFixedLines);
        var box = Assert.Single(dialog.VersionBoxes);
        Assert.Equal("cape.flver  0x20010", FixDialog.Label(box));
        Assert.False(box.IsChecked);
        Assert.Equal(new[] { "cape.flver  0x20010", "  mesh 2  Winding order (front face): reversed the winding order (face sets: 1, triangles: 4)" }, dialog.VersionLines);
        Assert.Equal("Fix 1 file(s)", dialog.FixButtonControl.Content);
        Toggle(box);
        Assert.Equal("Fix 2 file(s)", dialog.FixButtonControl.Content);
        Assert.Equal(new[] { @"samples\cape.flver" }, dialog.ConfirmedVersionFiles);
        dialog.Close();
    });

    [Fact]
    public void FixSelectedFixesAnUnseenVersionFileOnlyWhenItsTickIsOn() => Sta.Run(async () =>
    {
        string usual = Path.Combine(samples.Folder, "usual.flver"), odd = Path.Combine(samples.Folder, "odd.flver");
        FixWindowTests.WriteFlver(usual);
        FixWindowTests.WriteFlver(odd, version: Unseen);
        var oddBefore = File.ReadAllBytes(odd);
        var window = Window(new FlverResultSource());
        await window.CheckAsync(new[] { usual, odd });
        Assert.Contains(window.Rows.Items, r => r.Row.File == "odd.flver" && r.Row.Result?.CheckId == "version");
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Answer(window, dialog =>
        {
            Assert.Equal(new[] { "odd.flver  0x20010" }, dialog.VersionBoxes.Select(FixDialog.Label));
            Invoke(dialog.FixButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.Equal(oddBefore, File.ReadAllBytes(odd));
        Assert.Single(Directory.GetFiles(Path.Combine(samples.Folder, "_backup"), "*.flver", SearchOption.AllDirectories));
        Assert.Equal("1 file(s) fixed, 0 not fixed; originals in _backup next to each file", window.StatusText);

        // Again with the tick on: the odd file is fixed too.
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Answer(window, dialog =>
        {
            Toggle(Assert.Single(dialog.VersionBoxes));
            Invoke(dialog.FixButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.NotEqual(oddBefore, File.ReadAllBytes(odd));
        Assert.Equal(Verdict.Pass, window.Rows.Items.Single(r => r.Row.File == "odd.flver" && r.Row.Result?.CheckId == "winding").Row.Result!.Verdict);
    });

    [Fact]
    public void ThePreviewAsksAboutUnseenVersionsAndTheFixGoesOnlyWhereTicked() => Sta.Run(async () =>
    {
        var outcomes = Samples.Hashed(Samples.WithUnseenVersions());
        var fixes = new RecordingFixSource();
        var window = Window(new FixedSource(outcomes), fixes);
        await window.CheckAsync(samples.Files(outcomes));
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Answer(window, dialog => Invoke(dialog.FixButtonControl));
        await window.FixSelectedAsync();
        var previewed = Assert.Single(fixes.Previews);
        Assert.True(previewed.Single(r => Path.GetFileName(r.Path) == "sample_cape.flver").ConfirmVersion);
        Assert.False(previewed.Single(r => Path.GetFileName(r.Path) == "sample_body.flver").ConfirmVersion);
        Assert.Equal(new[] { "sample_body.flver" }, Assert.Single(fixes.Fixes).Select(r => Path.GetFileName(r.Path)));
    });
}
