using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4d5: two files with the same name from different folders, each checked in its own run, are both listed, each
/// named with its folder, and Fix selected, its dialog and its ticks know them apart by path. Before 4d5, ticking the
/// second file's rows fixed the first file.
/// </summary>
public sealed class SameNameWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly List<string> messages = new();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(samples.Folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        samples.Dispose();
    }

    string Folder(string name) => Directory.CreateDirectory(Path.Combine(samples.Folder, name)).FullName;

    string Logs => Path.Combine(samples.Folder, "logs");

    /// <summary>A shown window (so the list builds its rows) with its own crash log folder and messages caught.</summary>
    MainWindow Shown(IResultSource source, IFixSource? fixes = null)
    {
        var window = new MainWindow(source, new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            CrashLog = new Core.Diagnostics.CrashLog(Logs),
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        if (fixes != null)
            window.FixSource = fixes;
        window.ShowMessage = messages.Add;
        window.Show();
        Sta.Settle();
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

    /// <summary>Ticks every tickable row of one file through the tick boxes in its rows, as a user clicks them.</summary>
    static void TickFile(MainWindow window, FileGroup group)
    {
        foreach (var entry in window.Rows.View.Cast<RowView>().Where(e => !e.IsHeader && e.Group == group && e.CanTick).ToList())
            Toggle(RealMouse.Find<CheckBox>(RealInputTests.Container(window, entry))!);
    }

    /// <summary>Answers the next fix dialog: <paramref name="act"/> runs on it once it shows.</summary>
    static void Answer(MainWindow window, Action<FixDialog> act)
    {
        void Opened(FixDialog dialog)
        {
            window.FixDialogOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() => act(dialog), DispatcherPriority.ApplicationIdle);
        }
        window.FixDialogOpened += Opened;
    }

    static string[] Headers(MainWindow window) => window.Rows.Groups.Select(g => g.Label).ToArray();

    [Fact]
    public void FixSelectedFixesTheTickedFileNotAnotherWithItsName() => Sta.Run(async () =>
    {
        string a = Folder("a"), b = Folder("b"), more = Folder("more");
        FixWindowTests.WriteFlver(Path.Combine(a, "part.flver"));
        FixWindowTests.WriteFlver(Path.Combine(b, "part.flver"));
        // More files, so the list scrolls.
        for (int i = 0; i < 20; i++)
            FixWindowTests.WriteFlver(Path.Combine(more, $"other{i:D2}.flver"));
        var aBefore = File.ReadAllBytes(Path.Combine(a, "part.flver"));
        var bBefore = File.ReadAllBytes(Path.Combine(b, "part.flver"));
        var window = Shown(new FlverResultSource(), new FlverFixSource());
        await window.CheckAsync(new[] { a });
        await window.CheckAsync(new[] { more });
        await window.CheckAsync(new[] { b });
        Assert.Equal(22, window.Rows.Groups.Count);
        var bGroup = window.Rows.Groups.Single(g => g.Path == Path.Combine(b, "part.flver"));
        TickFile(window, bGroup);
        Assert.True(window.Rows.TickedCount > 0);
        List<string>? will = null;
        Answer(window, dialog =>
        {
            will = dialog.WillBeFixedLines.ToList();
            Invoke(dialog.FixButtonControl);
        });
        Invoke(window.FixButton);
        for (int i = 0; i < 200 && window.IsChecking; i++)
            await Task.Delay(50);
        Sta.Settle();
        Assert.Contains($"part.flver ({b})", will!);
        Assert.DoesNotContain(will!, l => l.Contains(a));
        Assert.NotEqual(bBefore, File.ReadAllBytes(Path.Combine(b, "part.flver")));
        Assert.True(Directory.Exists(Path.Combine(b, "_backup")), "b is backed up");
        Assert.Equal(aBefore, File.ReadAllBytes(Path.Combine(a, "part.flver")));
        Assert.False(Directory.Exists(Path.Combine(a, "_backup")), "a is left alone");
        Assert.Empty(messages);
        Assert.False(Directory.Exists(Logs));
        window.Close();
    });

    [Fact]
    public void SameNamesShowTheirFoldersInBothLanguagesAndInTheFileFilter() => Sta.Run(async () =>
    {
        string a = Folder("a"), b = Folder("b");
        FixWindowTests.WriteFlver(Path.Combine(a, "part.flver"));
        FixWindowTests.WriteFlver(Path.Combine(b, "part.flver"));
        FixWindowTests.WriteFlver(Path.Combine(a, "single.flver"));
        // Two unreadable files with one name.
        File.WriteAllText(Path.Combine(a, "broken.flver"), "not a FLVER");
        File.WriteAllText(Path.Combine(b, "broken.flver"), "not a FLVER");
        var window = Shown(new FlverResultSource());
        await window.CheckAsync(new[] { a });
        await window.CheckAsync(new[] { b });
        Assert.Equal(new[] { $"broken.flver ({a})", $"part.flver ({a})", "single.flver", $"broken.flver ({b})", $"part.flver ({b})" }, Headers(window));
        // The header shows the label.
        var header = RealInputTests.Container(window, window.Rows.View.Cast<RowView>().First(e => e.IsHeader && e.Group.Path == Path.Combine(b, "part.flver")));
        Assert.Contains(RealMouse.FindAll<TextBlock>(header), t => t.Text == $"part.flver ({b})");
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Sta.Settle();
        Assert.Equal(new[] { $"broken.flver（{a}）", $"part.flver（{a}）", "single.flver", $"broken.flver（{b}）", $"part.flver（{b}）" }, Headers(window));
        window.ApplySettings(new AppSettings());
        window.Rows.Filter.SetText(TextColumn.File, b);
        Assert.Equal(new[] { Path.Combine(b, "broken.flver"), Path.Combine(b, "part.flver") },
            window.Rows.Groups.Where(g => g.HasMatch).Select(g => g.Path).ToArray());
        window.Close();
    });

    /// <summary>One drop of a folder holding two same-named files lists both (2026-11-23 review, finding 2).</summary>
    [Fact]
    public void OneDropWithTwoSameNamedFilesListsBothWithTheirFolders() => Sta.Run(async () =>
    {
        string top = Folder("top"), a = Folder(@"top\a"), b = Folder(@"top\b");
        FixWindowTests.WriteFlver(Path.Combine(a, "part.flver"));
        FixWindowTests.WriteFlver(Path.Combine(b, "part.flver"), reverse: false);
        var window = Shown(new FlverResultSource());
        await window.CheckAsync(new[] { top });
        Assert.Equal(new[] { $"part.flver ({a})", $"part.flver ({b})" }, Headers(window));
        Assert.Empty(messages);
        window.Close();
    });

    /// <summary>
    /// A file's name in its header row has its full path as its tooltip, so two same-named files can be told apart in
    /// full (added by the user, 2026-11-23, with finding 2's fix).
    /// </summary>
    [Fact]
    public void AHeaderNameHasItsFullPathAsItsTooltip() => Sta.Run(async () =>
    {
        string top = Folder("hover"), a = Folder(@"hover\a"), b = Folder(@"hover\b");
        FixWindowTests.WriteFlver(Path.Combine(a, "part.flver"));
        FixWindowTests.WriteFlver(Path.Combine(b, "part.flver"));
        var window = Shown(new FlverResultSource());
        await window.CheckAsync(new[] { top });
        var tips = window.Rows.Groups.Select(group =>
        {
            var header = RealInputTests.Container(window, window.Rows.View.Cast<RowView>().Single(e => e.IsHeader && e.Group == group));
            return RealMouse.FindAll<TextBlock>(header).Single(t => t.Text == group.Label).ToolTip;
        }).ToArray();
        Assert.Equal(new object[] { Path.Combine(a, "part.flver"), Path.Combine(b, "part.flver") }, tips);
        window.Close();
    });

    /// <summary>A capture of a window into ERCC_SCREENSHOTS, once its picture holds still.</summary>
    internal static void SavePicture(IntPtr handle, string name)
    {
        var image = ScreenshotTests.SteadyCapture(handle);
        Assert.False(ScreenshotTests.IsBlank(image), $"{name}: the picture is blank");
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS")!, name + ".png"));
        encoder.Save(file);
    }

    /// <summary>The real pointer resting on the second file's name opens a tooltip with that file's full path.</summary>
    [ScreenshotFact]
    public void ThePointerOnAHeaderNameShowsItsFullPath() => Sta.Run(async () =>
    {
        string top = Folder("hover"), a = Folder(@"hover\a"), b = Folder(@"hover\b");
        FixWindowTests.WriteFlver(Path.Combine(a, "part.flver"));
        FixWindowTests.WriteFlver(Path.Combine(b, "part.flver"));
        var window = Shown(new FlverResultSource());
        await window.CheckAsync(new[] { top });
        var group = window.Rows.Groups.Single(g => g.Path == Path.Combine(b, "part.flver"));
        var header = RealInputTests.Container(window, window.Rows.View.Cast<RowView>().Single(e => e.IsHeader && e.Group == group));
        var name = RealMouse.FindAll<TextBlock>(header).Single(t => t.Text == $"part.flver ({b})");
        var (tip, popup) = await RealMouse.OpenToolTip(name);
        Assert.Equal(Path.Combine(b, "part.flver"), tip.Content);
        SavePicture(popup.Handle, "tooltip_header_tip");
        SavePicture(new System.Windows.Interop.WindowInteropHelper(window).Handle, "tooltip_header_window");
        Assert.Empty(messages);
        window.Close();
    });

    [Fact]
    public void AnUnseenVersionTickedForOneFileFixesThatFileOnly() => Sta.Run(async () =>
    {
        string a = Folder("a"), b = Folder("b");
        FixWindowTests.WriteFlver(Path.Combine(a, "part.flver"), version: 0x20010);
        FixWindowTests.WriteFlver(Path.Combine(b, "part.flver"), version: 0x20010);
        var aBefore = File.ReadAllBytes(Path.Combine(a, "part.flver"));
        var window = Shown(new FlverResultSource(), new FlverFixSource());
        await window.CheckAsync(new[] { a });
        await window.CheckAsync(new[] { b });
        Invoke(window.SelectButtons.Single(s => s.Rule.Id == "all").Button);
        List<string>? boxes = null;
        Answer(window, dialog =>
        {
            boxes = dialog.VersionBoxes.Select(FixDialog.Label).ToList();
            Toggle(dialog.VersionBoxes.Single(v => FixDialog.Label(v).Contains(b)));
            Invoke(dialog.FixButtonControl);
        });
        Invoke(window.FixButton);
        for (int i = 0; i < 200 && window.IsChecking; i++)
            await Task.Delay(50);
        Sta.Settle();
        Assert.Equal(new[] { $"part.flver ({a})  0x20010", $"part.flver ({b})  0x20010" }, boxes);
        Assert.True(Directory.Exists(Path.Combine(b, "_backup")), "b is fixed");
        Assert.Equal(aBefore, File.ReadAllBytes(Path.Combine(a, "part.flver")));
        Assert.Empty(messages);
        window.Close();
    });

    [Fact]
    public void AnInconclusiveItemTickedForOneFileGoesWithThatFileOnly() => Sta.Run(async () =>
    {
        string a = Folder("a"), b = Folder("b");
        File.WriteAllBytes(Path.Combine(a, "part.flver"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(b, "part.flver"), Array.Empty<byte>());
        var outcome = new ResultsJson.FileOutcome("part.flver", 0x2001A, new[]
        {
            new CheckResult("part.flver", 0, "winding", Verdict.Inconclusive, null, "winding.none", new Dictionary<string, double>()),
        }, null) { ContentHash = "hash" };
        var fixes = new RecordingFixSource();
        var window = Shown(new FixedSource(new[] { outcome }), fixes);
        await window.CheckAsync(new[] { a });
        await window.CheckAsync(new[] { b });
        Invoke(window.SelectButtons.Single(s => s.Rule.Id == "all").Button);
        List<string>? boxes = null;
        Answer(window, dialog =>
        {
            boxes = dialog.InconclusiveBoxes.Select(FixDialog.Label).ToList();
            Toggle(dialog.InconclusiveBoxes.Single(v => FixDialog.Label(v).Contains(b)));
            Invoke(dialog.FixButtonControl);
        });
        Invoke(window.FixButton);
        for (int i = 0; i < 200 && window.IsChecking; i++)
            await Task.Delay(50);
        Sta.Settle();
        Assert.Equal(2, boxes!.Count);
        Assert.All(boxes, l => Assert.StartsWith("part.flver (", l));
        var request = Assert.Single(Assert.Single(fixes.Fixes));
        Assert.Equal(Path.Combine(b, "part.flver"), request.Path);
        Assert.Equal(new[] { (0, "winding") }, request.Chosen);
        window.Close();
    });

    [Fact]
    public void TheSamePathInOtherCaseAndAChangedFileStayOneEntry() => Sta.Run(async () =>
    {
        string a = Folder("a");
        string path = Path.Combine(a, "part.flver");
        FixWindowTests.WriteFlver(path);
        var window = Shown(new FlverResultSource());
        await window.CheckAsync(new[] { path });
        await window.CheckAsync(new[] { path.ToUpperInvariant() });
        // One entry; it shows the name as given last.
        Assert.Equal("part.flver", Assert.Single(Headers(window)), StringComparer.OrdinalIgnoreCase);
        // Changed on disk (now passing), checked again: still one entry, with the new results.
        FixWindowTests.WriteFlver(path, reverse: false);
        await window.CheckAsync(new[] { path });
        var group = Assert.Single(window.Rows.Groups);
        Assert.Equal("part.flver", group.Label, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(window.Rows.Items.Where(r => r.Group == group), r => r.Row.Result?.Verdict == Verdict.Fail);
        window.Close();
    });

    [Fact]
    public void OneFileByTwoPathsIsFixedOnceAndTheOtherIsRefusedAsChanged() => Sta.Run(async () =>
    {
        // A directory junction is a second path to the same file that the full path doesn't resolve. (A short 8.3 name
        // isn't one: Path.GetFullPath expands it, so the list keeps one entry.)
        string a = Folder("a");
        string path = Path.Combine(a, "part.flver");
        FixWindowTests.WriteFlver(path);
        string link = Path.Combine(samples.Folder, "link");
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{a}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            mklink.WaitForExit();
        Assert.True(Directory.Exists(link), "the junction was made");
        var window = Shown(new FlverResultSource(), new FlverFixSource());
        await window.CheckAsync(new[] { path });
        await window.CheckAsync(new[] { Path.Combine(link, "part.flver") });
        Assert.Equal(2, window.Rows.Groups.Count);
        Invoke(window.SelectButtons.Single(s => s.Rule.Id == "all").Button);
        Answer(window, dialog => Invoke(dialog.FixButtonControl));
        Invoke(window.FixButton);
        for (int i = 0; i < 200 && window.IsChecking; i++)
            await Task.Delay(50);
        Sta.Settle();
        Assert.Equal("1 file(s) fixed, 1 not fixed; originals in _backup next to each file", window.StatusText);
        Assert.Contains("the file changed since it was checked", Assert.Single(messages));
        Assert.Single(Directory.GetDirectories(Path.Combine(a, "_backup")));
        window.Close();
        // The junction itself, not what it points to.
        Directory.Delete(link);
    });

    [Theory]
    [InlineData(new[] { @"x\a.flver", @"y\b.flver" }, new[] { "a.flver", "b.flver" })]
    [InlineData(new[] { @"x\part.flver", @"y\PART.flver" }, new[] { "part.flver (x)", "PART.flver (y)" })]
    [InlineData(new[] { @"x\p.flver", @"y\p.flver", @"z\p.flver", @"z\q.flver" },
        new[] { "p.flver (x)", "p.flver (y)", "p.flver (z)", "q.flver" })]
    public void LabelsAddTheFolderOnlyWhereANameIsShared(string[] paths, string[] labels)
    {
        var made = FileLabels.For(paths, Core.Output.Text.English);
        Assert.Equal(labels, paths.Select(p => made[p]));
    }
}
