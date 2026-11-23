using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The Normal maps tab's Save selected as DDS (5c part 4): the button, the ticks turned into images to save, the dialog's
/// parts and ticks through automation peers, "Don't show this again", the new DDS listed with its image as its source,
/// and the disk saver's Cancel and missing texconv. The window's saver is a fake that records what it is given. Expected
/// texts are written out here. Every window gets a recorded crash log and caught messages; the class fails on a crash.
/// </summary>
public sealed class SaveDdsWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly List<string> messages = new();
    readonly RecordingLog crashes = new();

    public void Dispose()
    {
        samples.Dispose();
        Assert.True(crashes.Entries.Count == 0, string.Join("\n", crashes.Entries.Select(e => $"{e.Action}: {e.Error}")));
    }

    string File(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(samples.Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    string SettingsPath => Path.Combine(samples.Folder, "settings.json");

    AppSettings Settings(string format = MapWriteOptions.Rgba32) =>
        new() { TexconvPath = File("tools/texconv.exe"), Language = AppSettings.EnglishLanguage, FixedMapFormat = format };

    MainWindow Window(IReadOnlyList<ResultsJson.FileOutcome> maps, MapFixWindowTests.FakeMapFixes fixes, AppSettings? settings = null, Func<string?>? pick = null)
    {
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), settings ?? Settings(), SettingsPath, English,
            () => new SystemLook(false, false))
        {
            MapSource = new FixedSource(maps),
            MapFixes = fixes,
            PickSourceFile = pick!,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        return window;
    }

    static ResultsJson.FileOutcome Map(string name, bool wrong = true, bool normal = true) => MapFixWindowTests.Map(name, wrong, normal);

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

    static void TickAll(MainWindow window) => Invoke(window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button);

    /// <summary>Clicks Save selected as DDS; <paramref name="act"/> answers the dialog (null: Cancel). A failed assertion inside closes it.</summary>
    static async Task SaveWith(MainWindow window, Action<SaveDdsDialog>? act)
    {
        Exception? failed = null;
        void Opened(SaveDdsDialog dialog)
        {
            window.SaveDdsDialogOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (act == null)
                        dialog.Close();
                    else
                        act(dialog);
                }
                catch (Exception e)
                {
                    failed = e;
                    dialog.Close();
                }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.SaveDdsDialogOpened += Opened;
        Assert.True(window.SaveDdsButton.IsEnabled, "Save selected as DDS isn't enabled");
        Invoke(window.SaveDdsButton);
        await window.LastSave!;
        if (failed != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }

    /// <summary>
    /// A Save dialog with every part, built from made-up rows (no files read): an image with a wrong layout to tick, one
    /// that may not be a normal map, one saved as it is, a ticked DDS and an image naming a DDS another one takes. Large
    /// sizes, so with BC7 the large-map note shows. Shared by the look, screenshot and real-mouse tests.
    /// </summary>
    internal static SaveDdsDialog EveryPart(AppSettings settings, CultureInfo culture)
    {
        static ToDdsRequest Request(string name, bool wrong = true, bool normal = true) =>
            new(Path.Combine("maps", name), "sample", Map(name, wrong, normal).Results);
        var size = ((int, int)?)(4096, 4096);
        var items = new[]
        {
            new SaveDdsItem(Request("BD_M_1310_src.tga"), Path.Combine("maps", "BD_M_1310_src.dds"), size),
            new SaveDdsItem(Request("HD_M_2010_src.png", wrong: false, normal: false), Path.Combine("maps", "HD_M_2010_src.dds"), size),
            new SaveDdsItem(Request("AM_M_2440_src.png", wrong: false), Path.Combine("maps", "AM_M_2440_src.dds"), size),
            // The reasons in the dialog's language, as the window gives them.
            new SaveDdsItem(Request("AM_F_1540_n.dds"), Path.Combine("maps", "AM_F_1540_n.dds"), null, Text.Get("gui.savedds.reason.dds", culture)),
            new SaveDdsItem(Request("AM_M_2440_src.tga"), Path.Combine("maps", "AM_M_2440_src.dds"), size,
                Text.Fill(Text.Get("gui.savedds.reason.same", culture), new Dictionary<string, object> { ["dds"] = "AM_M_2440_src.dds" })),
        };
        return new SaveDdsDialog(items, settings, new Dictionary<string, string>(), culture, new SystemLook(false, false));
    }

    // ---- The button ----

    [Fact]
    public void TheButtonFollowsTheTicksAndTexconv() => Sta.Run(async () =>
    {
        string a = File("a_n.png");
        var window = Window(new[] { Map("a_n.png") }, new MapFixWindowTests.FakeMapFixes());
        await window.CheckAsync(new[] { a });
        Assert.False(window.SaveDdsButton.IsEnabled);
        TickAll(window);
        Assert.True(window.SaveDdsButton.IsEnabled);
        Assert.Equal("Save selected as DDS", window.SaveDdsButton.Content);
        var noTexconv = Window(new[] { Map("a_n.png") }, new MapFixWindowTests.FakeMapFixes(), new AppSettings { Language = AppSettings.EnglishLanguage });
        await noTexconv.CheckAsync(new[] { a });
        TickAll(noTexconv);
        Assert.False(noTexconv.SaveDdsButton.IsEnabled);
    });

    // ---- The dialog ----

    [Fact]
    public void TheDialogAsksTheLayoutFixAndListsTheRest() => Sta.Run(async () =>
    {
        string wrong = File("w_n.png"), right = File("r_n.png"), dds = File("d_n.dds");
        var fixes = new MapFixWindowTests.FakeMapFixes();
        var window = Window(new[] { Map("w_n.png"), Map("r_n.png", wrong: false), Map("d_n.dds") }, fixes);
        await window.CheckAsync(new[] { wrong, right, dds });
        TickAll(window);
        await SaveWith(window, dialog =>
        {
            Assert.Equal("Each image is saved beside it as <image name>.dds, in the format set in Settings: 32 bpp R8G8B8A8_UNORM. A file of that name is copied to _backup\\<date and time>\\ first.",
                dialog.SettingsLine);
            Assert.Equal(new[] { "r_n.png  as r_n.dds" }, dialog.WillBeSavedLines);
            Assert.Equal(new[]
            {
                "Normal-map layout: fixed in the new DDS only if you tick it; the image itself is not changed (1 item(s))",
                "w_n.png  would fix: flipped the green channel back to DirectX",
            }, dialog.AskLines);
            Assert.Equal(new[] { "d_n.dds: already a DDS" }, dialog.WontBeSavedLines);
            Assert.Equal("Save 1 image(s)", dialog.SaveButtonControl.Content);
            Invoke(dialog.TickAllButton!);
            // In list order: one add of several files is sorted by path, so r_n.png comes first.
            Assert.Equal(new[] { "r_n.png  as r_n.dds", "w_n.png  as w_n.dds", "  Normal-map layout: flipped the green channel back to DirectX" }, dialog.WillBeSavedLines);
            Assert.Equal("Save 2 image(s)", dialog.SaveButtonControl.Content);
            Invoke(dialog.SaveButtonControl);
        });
        var saved = Assert.Single(fixes.Saved);
        Assert.Equal(new[] { (right, false), (wrong, true) }, saved.Select(r => (r.Path, r.ConfirmLayout)));
    });

    [Fact]
    public void AnImageThatMayNotBeANormalMapIsSavedOnlyWhenTicked() => Sta.Run(async () =>
    {
        string a = File("a_n.png");
        var fixes = new MapFixWindowTests.FakeMapFixes();
        var window = Window(new[] { Map("a_n.png", wrong: false, normal: false) }, fixes);
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await SaveWith(window, dialog =>
        {
            Assert.Equal("May not be a normal map: saved only if you tick it (1 item(s))", dialog.AskLines[0]);
            Assert.False(dialog.SaveButtonControl.IsEnabled);
            Toggle(Assert.Single(dialog.NotNormalBoxes));
            Invoke(dialog.SaveButtonControl);
        });
        Assert.True(Assert.Single(Assert.Single(fixes.Saved)).ConfirmNotNormal);
    });

    [Fact]
    public void TwoImagesNamingOneDdsSaveTheFirstInTheList() => Sta.Run(async () =>
    {
        string png = File("a_n.png"), tga = File("a_n.tga");
        var fixes = new MapFixWindowTests.FakeMapFixes();
        var window = Window(new[] { Map("a_n.png", wrong: false), Map("a_n.tga", wrong: false) }, fixes);
        await window.CheckAsync(new[] { png });
        await window.CheckAsync(new[] { tga });
        TickAll(window);
        await SaveWith(window, dialog =>
        {
            Assert.Equal(new[] { "a_n.tga: an image earlier in the list is saved as the same DDS (a_n.dds)" }, dialog.WontBeSavedLines);
            Invoke(dialog.SaveButtonControl);
        });
        Assert.Equal(new[] { png }, Assert.Single(fixes.Saved).Select(r => r.Path));
    });

    [Fact]
    public void AnImageUnderTwoDdsFilesAndListedOnItsOwnIsSavedOnce() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), image = File("shared.png");
        var fixes = new MapFixWindowTests.FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds"), Map("shared.png", wrong: false) }, fixes, pick: () => image);
        await window.CheckAsync(new[] { a, b, image });
        foreach (var dds in new[] { a, b })
        {
            window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == dds && r.SourceOf == null);
            Sta.Settle();
            Invoke(window.PickSourceButton);
            await window.LastPick!;
        }
        TickAll(window);
        await SaveWith(window, dialog => Invoke(dialog.SaveButtonControl));
        Assert.Equal(new[] { image }, Assert.Single(fixes.Saved).Select(r => r.Path));
    });

    [Fact]
    public void DontShowThisAgainForTheLargeMapNoteIsSavedOnSave() => Sta.Run(async () =>
    {
        string a = File("a_n.png");
        var fixes = new MapFixWindowTests.FakeMapFixes { Size = (4096, 4096) };
        var window = Window(new[] { Map("a_n.png", wrong: false) }, fixes, Settings(MapWriteOptions.Bc7));
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await SaveWith(window, dialog =>
        {
            Assert.True(dialog.LargeNoteShown, "no large-map note for a 4,096 image saved as BC7");
            Assert.StartsWith("Large-map warning: 1 map(s) over 2,048 pixels a side will be written as BC7.", dialog.LargeNoteText);
            Toggle(dialog.DontShowLargeBox);
            Invoke(dialog.SaveButtonControl);
        });
        Assert.False(AppSettings.Load(SettingsPath).WarnBeforeLargeBc7);
    });

    // ---- After saving ----

    [Fact]
    public void TheNewDdsIsListedWithTheImageAsItsSource() => Sta.Run(async () =>
    {
        string image = File("a_n.png");
        var window = Window(new[] { Map("a_n.png", wrong: false) }, new MapFixWindowTests.FakeMapFixes());
        await window.CheckAsync(new[] { image });
        TickAll(window);
        await SaveWith(window, dialog => Invoke(dialog.SaveButtonControl));
        string dds = Path.ChangeExtension(image, ".dds");
        Assert.Equal(new[] { image, dds }, window.ListedMaps);
        Assert.Contains(window.MapList.Rows.Entries, e => e.IsSourceLine && e.Group.Path == dds && e.SourceOf == image);
        Assert.Equal("1 image(s) saved as DDS, 0 not saved; files replaced are in _backup next to each", window.StatusText);
        Assert.Empty(messages);
    });

    [Fact]
    public void ADdsListedAlreadyHasItsRowUpdated() => Sta.Run(async () =>
    {
        string image = File("a_n.png"), dds = File("a_n.dds");
        var window = Window(new[] { Map("a_n.png", wrong: false), Map("a_n.dds") }, new MapFixWindowTests.FakeMapFixes());
        await window.CheckAsync(new[] { dds });
        await window.CheckAsync(new[] { image });
        MapTickWindowTests.TickMap(window.MapList, image);
        await SaveWith(window, dialog => Invoke(dialog.SaveButtonControl));
        Assert.Equal(new[] { dds, image }, window.ListedMaps);
        var layout = window.MapList.Rows.Items.First(r => r.Group.Path == dds && r.SourceOf == null && r.Row.Result?.CheckId == LayoutCheck.Id);
        Assert.Equal(Verdict.Pass, layout.Row.Result!.Verdict);
    });

    /// <summary>Found by commit C's hand run: Save's Cancel said "Fix cancelled".</summary>
    [Theory]
    [InlineData(AppSettings.EnglishLanguage, "Save cancelled; nothing was changed.")]
    [InlineData(AppSettings.ChineseLanguage, "已取消保存；未做任何更改。")]
    public void CancelLeavesEverythingAndSaysSaveWasCancelled(string language, string status) => Sta.Run(async () =>
    {
        string image = File("a_n.png");
        var fixes = new MapFixWindowTests.FakeMapFixes();
        var window = Window(new[] { Map("a_n.png", wrong: false) }, fixes, Settings() with { Language = language });
        await window.CheckAsync(new[] { image });
        TickAll(window);
        await SaveWith(window, null);
        Assert.Empty(fixes.Saved);
        Assert.Equal(new[] { image }, window.ListedMaps);
        Assert.Equal(status, window.StatusText);
    });

    [Fact]
    public void ImagesNotSavedAreListedInTheWindowsWords() => Sta.Run(async () =>
    {
        string a = File("a_n.png");
        var fixes = new MapFixWindowTests.FakeMapFixes { SaveReports = r => MapFixWindowTests.Report(r.Path, FileFixStatus.Refused, kind: FixKinds.ReadOnly) };
        var window = Window(new[] { Map("a_n.png", wrong: false) }, fixes);
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await SaveWith(window, dialog => Invoke(dialog.SaveButtonControl));
        Assert.Equal("These images weren't saved:\na_n.png: the file is read-only", Assert.Single(messages));
    });

    /// <summary>A DDS whose save set aside another program's version is named in a message (2026-11-23 review, bug N).</summary>
    [Fact]
    public void AVersionSetAsideDuringASaveIsNamed() => Sta.Run(async () =>
    {
        string a = File("a_n.png");
        var fixes = new MapFixWindowTests.FakeMapFixes
        {
            SaveReports = r =>
            {
                string dds = MapToDds.OutputOf(Path.GetFullPath(r.Path));
                return MapFixWindowTests.Report(dds, FileFixStatus.Written, MapWindowTests.MapOutcome("a_n.dds", Verdict.Pass)) with { SetAside = dds + ".1a2b3c4d.ercc-old" };
            },
        };
        var window = Window(new[] { Map("a_n.png", wrong: false) }, fixes);
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await SaveWith(window, dialog => Invoke(dialog.SaveButtonControl));
        Assert.Equal("Another program saved these files while they were being fixed. The fix went in, and the version that program saved was kept beside each file:\na_n.dds: a_n.dds.1a2b3c4d.ercc-old",
            Assert.Single(messages));
    });

    // ---- The disk saver ----

    sealed class AtTheCall(Action<int> act) : IProgress<int>
    {
        public void Report(int value) => act(value);
    }

    sealed class NoCallsTexconv : ITexconv
    {
        public string? Version() => "test";
        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels) => throw new InvalidOperationException("not expected");
        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) => throw new InvalidOperationException("not expected");
    }

    [Fact]
    public async Task CancelStopsTheDiskSaverBetweenImages()
    {
        var settings = Settings();
        var images = new[] { File("a_n.png"), File("b_n.png"), File("c_n.png") };
        // Each image's hash differs from its file's, so the saver refuses it as changed before any texconv call.
        var requests = images.Select(i => new ToDdsRequest(i, "not the hash", Array.Empty<CheckResult>())).ToList();
        var source = new DiskMapFixes(() => settings, (_, _) => new NoCallsTexconv());
        using var cancel = new CancellationTokenSource();
        var reports = await source.SaveAsync(requests, new AtTheCall(done => { if (done == 1) cancel.Cancel(); }), cancel.Token);
        Assert.Equal(new[] { images[0] }, reports.Select(r => r.Path));
        Assert.Equal(FixKinds.Changed, reports[0].Kind);
    }

    [Fact]
    public async Task WithoutTexconvEveryImageIsReportedNotSaved()
    {
        var settings = new AppSettings { TexconvPath = Path.Combine(samples.Folder, "missing", "texconv.exe") };
        var images = new[] { File("a_n.png"), File("b_n.png") };
        var requests = images.Select(i => new ToDdsRequest(i, "sample", Array.Empty<CheckResult>())).ToList();
        var reports = await new DiskMapFixes(() => settings).SaveAsync(requests, new AtTheCall(_ => { }), CancellationToken.None);
        Assert.Equal(images, reports.Select(r => r.Path));
        Assert.All(reports, r => Assert.Equal((FileFixStatus.Refused, DiskMapFixes.NoTexconv), (r.Status, r.Kind)));
    }
}
