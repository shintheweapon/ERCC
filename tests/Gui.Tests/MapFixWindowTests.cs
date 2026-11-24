using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The Normal maps tab's Fix selected (5c part 4): the button, the ticks turned into requests (pairs, an image under
/// two pairs, one name in two folders), the dialog's parts and answers through automation peers, "Don't show this
/// again", the fix and the rows after it, and Cancel between maps. The window's fix source is a fake that records what
/// it is given; the dialog's forecasts are Core's. Expected texts are written out here, not read through the app's
/// string table. Rows are ticked through the select buttons, or by setting a row's tick where a test needs one file's
/// rows only.
/// </summary>
public sealed class MapFixWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose()
    {
        samples.Dispose();
        // Nothing in these tests is meant to crash: an unexpected error would otherwise show only as a missing dialog.
        Assert.True(crashes.Entries.Count == 0, string.Join("\n", crashes.Entries.Select(e => $"{e.Action}: {e.Error}")));
    }

    /// <summary>A fix source that gives every map the same headers, records the requests, and reports what the test says.</summary>
    internal sealed class FakeMapFixes : IMapFixSource
    {
        public List<IReadOnlyList<ToDdsRequest>> Saved { get; } = new();
        public Func<ToDdsRequest, FileFixReport> SaveReports { get; set; } = r => Report(MapToDds.OutputOf(Path.GetFullPath(r.Path)), FileFixStatus.Written,
            MapWindowTests.MapOutcome(Path.GetFileName(MapToDds.OutputOf(r.Path)), Verdict.Pass));
        public (int Width, int Height)? Size { get; set; } = (512, 256);

        public Task<IReadOnlyList<(int Width, int Height)?>> SizesAsync(IReadOnlyList<string> images) =>
            Task.FromResult<IReadOnlyList<(int Width, int Height)?>>(images.Select(_ => Size).ToList());

        public Task<IReadOnlyList<FileFixReport>> SaveAsync(IReadOnlyList<ToDdsRequest> requests, IProgress<int> progress, CancellationToken token)
        {
            Saved.Add(requests);
            return Task.FromResult<IReadOnlyList<FileFixReport>>(requests.Select(SaveReports).ToList());
        }

        public List<IReadOnlyList<MapFixRequest>> Fixed { get; } = new();
        public Func<MapFixRequest, IReadOnlyList<FileFixReport>> Reports { get; set; } = r => new[] { Report(r.Path, FileFixStatus.Written) };
        public MapHeaders Headers { get; set; } = new((512, 256), new ImageChannelsInfo(ImageLayout.Rgb, 8), (512, 256));

        public Task<IReadOnlyList<MapHeaders?>> HeadersAsync(IReadOnlyList<MapFixRequest> requests) =>
            Task.FromResult<IReadOnlyList<MapHeaders?>>(requests.Select(_ => (MapHeaders?)Headers).ToList());

        public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<MapFixRequest> requests, IProgress<int> progress, CancellationToken token)
        {
            Fixed.Add(requests);
            return Task.FromResult<IReadOnlyList<FileFixReport>>(requests.SelectMany(Reports).ToList());
        }
    }

    internal static FileFixReport Report(string path, FileFixStatus status, ResultsJson.FileOutcome? after = null, string? kind = null) =>
        new(path, status, kind, null, Array.Empty<MeshFixOutcome>(), null, after, Array.Empty<string>());

    /// <summary>A map's rows: its layout (Fail green inverted, or Pass DirectX), its format, and "looks like a normal map".</summary>
    internal static ResultsJson.FileOutcome Map(string name, bool wrong = true, bool normal = true)
    {
        var outcome = MapWindowTests.MapOutcome(name, wrong ? Verdict.Fail : Verdict.Pass);
        if (normal)
            return outcome;
        var rows = outcome.Results.Select(r => r.CheckId == NormalLikeCheck.Id
            ? r with { Verdict = Verdict.Review, Confidence = Confidence.Low, DetailKey = "normal_like.colour" } : r).ToList();
        return outcome with { Results = rows };
    }

    string File(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(samples.Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    string SettingsPath => Path.Combine(samples.Folder, "settings.json");

    AppSettings WithTexconv() => new() { TexconvPath = File("tools/texconv.exe"), Language = AppSettings.EnglishLanguage };

    /// <summary>The messages the windows showed (caught, so none opens a message box), and their crash logs (kept here, not on disk).</summary>
    readonly List<string> messages = new();
    readonly RecordingLog crashes = new();

    MainWindow Window(IReadOnlyList<ResultsJson.FileOutcome> maps, FakeMapFixes fixes, AppSettings? settings = null, Func<string?>? pick = null)
    {
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), settings ?? WithTexconv(), SettingsPath, English,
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

    static void Choose(RadioButton radio)
    {
        ((ISelectionItemProvider)new RadioButtonAutomationPeer(radio).GetPattern(PatternInterface.SelectionItem)!).Select();
        Sta.Settle();
    }

    static void TickAll(MainWindow window) => Invoke(window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button);

    /// <summary>Ticks one map as a user does: its header box (review round 3: one box per map).</summary>
    static void TickRowsOf(MainWindow window, string path) => MapTickWindowTests.TickMap(window.MapList, path);

    /// <summary>
    /// Clicks Fix selected; <paramref name="act"/> answers the dialog once it shows (null: Cancel). An assertion that
    /// fails inside the dialog closes it, and is thrown here once the click is over (a modal dialog left open would hold
    /// the test until its time limit).
    /// </summary>
    static async Task FixWith(MainWindow window, Action<MapFixDialog>? act)
    {
        Exception? failed = null;
        void Opened(MapFixDialog dialog)
        {
            window.MapFixDialogOpened -= Opened;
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
        window.MapFixDialogOpened += Opened;
        Assert.True(window.MapFixButton.IsEnabled, "Fix selected isn't enabled");
        Invoke(window.MapFixButton);
        await window.LastMapFix!;
        if (failed != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }

    static async Task Pick(MainWindow window, string dds)
    {
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => string.Equals(r.Group.Path, dds, StringComparison.OrdinalIgnoreCase) && r.SourceOf == null);
        Sta.Settle();
        Invoke(window.PickSourceButton);
        await window.LastPick!;
    }

    /// <summary>
    /// A dialog with every part, built from made-up rows (no files read): a DDS by itself to tick, a map that may not be a
    /// normal map, a pair that differs, a pair whose 16-bit RGB image needs the alpha yes, one with nothing to change, and
    /// one waiting for another pair's image. Shared by the look and screenshot tests.
    /// </summary>
    internal static MapFixDialog EveryPart(AppSettings settings, CultureInfo culture)
    {
        static MapFixRequest Request(string name, bool wrong = true, bool normal = true) =>
            new(Path.Combine("maps", name), "sample", Map(name, wrong, normal).Results, wrong ? new[] { LayoutCheck.Id } : Array.Empty<string>());
        static MapFixSource Source(string name, bool wrong) =>
            new(Path.Combine("maps", name), "sample", Map(name, wrong).Results, Array.Empty<string>());
        var rgb8 = new MapHeaders((4096, 4096), new ImageChannelsInfo(ImageLayout.Rgb, 8), (4096, 4096));
        var rgb16 = rgb8 with { SourceChannels = new ImageChannelsInfo(ImageLayout.Rgb, 16) };
        var items = new[]
        {
            new MapFixItem(Request("AM_M_2440_n.dds"), rgb8),
            new MapFixItem(Request("HD_M_2010_n.dds", normal: false), rgb8),
            new MapFixItem(Request("BD_M_1310_n.dds") with { Source = Source("BD_M_1310_src.png", wrong: false) }, rgb8),
            new MapFixItem(Request("BD_F_1756_n.dds") with { Source = Source("BD_F_1756_src.tif", wrong: true) }, rgb16),
            new MapFixItem(Request("AM_F_1540_n.dds", wrong: false), rgb8),
            new MapFixItem(Request("WP_A_0200_n.dds") with { Source = Source("WP_A_shared.png", wrong: true) }, null,
                "its source image is fixed with WP_A_0201_n.dds in this click; fix it again after"),
        };
        return new MapFixDialog(items, settings, new Dictionary<string, string>(), culture, new SystemLook(false, false));
    }

    // ---- The button ----

    [Fact]
    public void TheButtonIsThereWhenAMapIsTickedNothingRunsAndTexconvIsSet() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var window = Window(new[] { Map("a_n.dds") }, new FakeMapFixes());
        await window.CheckAsync(new[] { a });
        Assert.False(window.MapFixButton.IsEnabled, "enabled with nothing ticked");
        TickAll(window);
        Assert.True(window.MapFixButton.IsEnabled, "not enabled with a map ticked");
        Assert.Equal("Fix selected", window.MapFixButton.Content);

        var noTexconv = Window(new[] { Map("a_n.dds") }, new FakeMapFixes(), new AppSettings { Language = AppSettings.EnglishLanguage });
        await noTexconv.CheckAsync(new[] { a });
        TickAll(noTexconv);
        Assert.False(noTexconv.MapFixButton.IsEnabled, "enabled while texconv isn't set");
    });

    // ---- The dialog ----

    [Fact]
    public void TheDialogAsksEachLayoutFixAndFollowsTheTicks() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), c = File("c_n.dds");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds"), Map("c_n.dds", wrong: false) }, fixes);
        await window.CheckAsync(new[] { a, c });
        TickAll(window);
        bool answered = false;
        await FixWith(window, dialog =>
        {
            Assert.Equal("Fixed maps are written as 32 bpp R8G8B8A8_UNORM, as set in Settings. Originals are copied to _backup\\<date and time>\\ next to each file.",
                dialog.SettingsLine);
            Assert.Equal(new[]
            {
                "Normal-map layout: fixed only if you tick it (1 item(s))",
                "a_n.dds  Normal-map layout: would fix: flipped the green channel back to DirectX",
            }, dialog.AskLines);
            Assert.Equal("the DDS by itself: no source image is picked",
                ((TextBlock)((StackPanel)dialog.LayoutBoxes[0].Content).Children[1]).Text);
            Assert.Empty(dialog.WillBeFixedLines);
            Assert.Equal(new[] { "c_n.dds: nothing to change" }, dialog.WontBeFixedLines);
            Assert.Equal("Fix 0 file(s)", dialog.FixButtonControl.Content);
            Assert.False(dialog.FixButtonControl.IsEnabled);
            Assert.False(dialog.DdsNoteShown);

            Toggle(dialog.LayoutBoxes[0]);
            Assert.Equal(new[] { "a_n.dds", "  Normal-map layout: flipped the green channel back to DirectX" }, dialog.WillBeFixedLines);
            Assert.Equal("Fix 1 file(s)", dialog.FixButtonControl.Content);
            Assert.True(dialog.DdsNoteShown, "the DDS warning doesn't show for a DDS fixed by itself");
            Assert.StartsWith("DDS warning: 1 DDS file(s) will be fixed by themselves, decoded and written again as 32 bpp R8G8B8A8_UNORM.", dialog.DdsNoteText);
            answered = true;
            Invoke(dialog.FixButtonControl);
        });
        Assert.True(answered);
        var request = Assert.Single(Assert.Single(fixes.Fixed));
        Assert.Equal(a, request.Path);
        Assert.True(request.DdsOnly && request.ConfirmLayout, "the tick isn't the yes to the DDS-only fix");
        Assert.Contains(LayoutCheck.Id, request.Chosen);
    });

    /// <summary>
    /// Review round 3: one map's header box brings what Select all brought for that map: a request for that map only,
    /// with its layout fix asked in the dialog and chosen when ticked there.
    /// </summary>
    [Fact]
    public void AMapsBoxBringsThatMapsFixesOnly() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds") }, fixes);
        await window.CheckAsync(new[] { a, b });
        TickRowsOf(window, a);
        await FixWith(window, dialog =>
        {
            Assert.Equal(new[]
            {
                "Normal-map layout: fixed only if you tick it (1 item(s))",
                "a_n.dds  Normal-map layout: would fix: flipped the green channel back to DirectX",
            }, dialog.AskLines);
            Toggle(dialog.LayoutBoxes[0]);
            Invoke(dialog.FixButtonControl);
        });
        var request = Assert.Single(Assert.Single(fixes.Fixed));
        Assert.Equal(a, request.Path);
        Assert.True(request.DdsOnly && request.ConfirmLayout);
        Assert.Equal(new[] { LayoutCheck.Id }, request.Chosen);
    });

    [Fact]
    public void TickAllTicksEveryLayoutFix() => Sta.Run(async () =>
    {
        var paths = new[] { File("a_n.dds"), File("b_n.dds"), File("c_n.dds") };
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds"), Map("c_n.dds") }, fixes);
        await window.CheckAsync(paths);
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Assert.Equal(3, dialog.LayoutBoxes.Count);
            Assert.All(dialog.LayoutBoxes, b => Assert.False(b.IsChecked));
            Invoke(dialog.TickAllButton!);
            Assert.All(dialog.LayoutBoxes, b => Assert.True(b.IsChecked));
            Assert.Equal("Fix 3 file(s)", dialog.FixButtonControl.Content);
            Invoke(dialog.FixButtonControl);
        });
        Assert.Equal(paths, Assert.Single(fixes.Fixed).Select(r => r.Path));
    });

    [Fact]
    public void APairThatDiffersStartsOnSkipAndFollowsTheChoice() => Sta.Run(async () =>
    {
        string dds = File("b_n.dds"), image = File("b_src.png");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("b_n.dds"), Map("b_src.png", wrong: false) }, fixes, pick: () => image);
        await window.CheckAsync(new[] { dds });
        await Pick(window, dds);
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Assert.Equal(new[]
            {
                "The DDS and its source image differ: choose which to use (1 pair(s))",
                "b_n.dds and b_src.png",
                "Layout: the image reads as DirectX, the DDS as green inverted",
                "Use the source image: fix it, and rebuild the DDS from it",
                "Use the DDS: fix the DDS by itself; the image is left as it is",
                "Skip: change neither",
            }, dialog.AskLines);
            var (path, useSource, useDds, skip) = Assert.Single(dialog.Choices);
            Assert.Equal(dds, path);
            Assert.True(skip.IsChecked);
            Assert.Equal("Fix 0 file(s)", dialog.FixButtonControl.Content);

            Choose(useDds);
            Assert.Equal(new[] { "b_n.dds", "  Normal-map layout: flipped the green channel back to DirectX" }, dialog.WillBeFixedLines);
            Assert.True(dialog.DdsNoteShown);

            Choose(useSource);
            Assert.Equal(new[] { "b_n.dds", "  Normal-map layout: rebuilt from the fixed source image" }, dialog.WillBeFixedLines);
            Assert.False(dialog.DdsNoteShown);
            Assert.Equal("Fix 1 file(s)", dialog.FixButtonControl.Content);
            Invoke(dialog.FixButtonControl);
        });
        var request = Assert.Single(Assert.Single(fixes.Fixed));
        Assert.Equal((dds, image, MapSourceChoice.Source), (request.Path, request.Source?.Path, request.Use));
    });

    [Fact]
    public void AMapThatMayNotBeANormalMapIsFixedOnlyWhenTicked() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds", normal: false) }, fixes);
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await FixWith(window, dialog =>
        {
            var box = Assert.Single(dialog.NotNormalBoxes);
            Assert.StartsWith("a_n.dds  Looks like a normal map: ", MapFixDialog.Label(box));
            Toggle(dialog.LayoutBoxes[0]);
            Assert.Empty(dialog.WillBeFixedLines);
            Toggle(box);
            Assert.Equal("Fix 1 file(s)", dialog.FixButtonControl.Content);
            Invoke(dialog.FixButtonControl);
        });
        Assert.True(Assert.Single(Assert.Single(fixes.Fixed)).ConfirmNotNormal);
    });

    // ---- From ticks to requests ----

    [Fact]
    public void ATickOnTheSourceImageListedOnItsOwnBringsThePairIn() => Sta.Run(async () =>
    {
        string dds = File("b_n.dds"), image = File("b_src.png");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("b_n.dds"), Map("b_src.png") }, fixes, pick: () => image);
        await window.CheckAsync(new[] { dds, image });
        await Pick(window, dds);
        TickRowsOf(window, image);
        await FixWith(window, dialog =>
        {
            Assert.Contains("b_src.png  Normal-map layout: would fix: flipped the green channel back to DirectX", dialog.AskLines);
            Toggle(dialog.LayoutBoxes[0]);
            Assert.Equal(new[]
            {
                "b_n.dds",
                "  b_src.png  Normal-map layout: flipped the green channel back to DirectX",
                "  Normal-map layout: rebuilt from the fixed source image",
            }, dialog.WillBeFixedLines);
            Assert.Equal("Fix 2 file(s)", dialog.FixButtonControl.Content);
            Invoke(dialog.FixButtonControl);
        });
        var request = Assert.Single(Assert.Single(fixes.Fixed));
        Assert.Equal((dds, image), (request.Path, request.Source?.Path));
    });

    [Fact]
    public void OneImageUnderTwoTickedPairsGoesWithTheFirstAndTheSecondWaits() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), image = File("shared.png");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds"), Map("shared.png") }, fixes, pick: () => image);
        await window.CheckAsync(new[] { a, b });
        await Pick(window, a);
        await Pick(window, b);
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Assert.Equal(new[] { "b_n.dds: its source image is fixed with a_n.dds in this click; fix it again after" }, dialog.WontBeFixedLines);
            Invoke(dialog.TickAllButton!);
            Invoke(dialog.FixButtonControl);
        });
        Assert.Equal(new[] { a }, Assert.Single(fixes.Fixed).Select(r => r.Path));
    });

    [Fact]
    public void TwoMapsWithOneNameInTwoFoldersAreTwoRequests() => Sta.Run(async () =>
    {
        string x = File("x/part_n.dds"), y = File("y/part_n.dds");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("part_n.dds") }, fixes);
        // One drop keeps one file per name (FileDiscovery, on purpose); two adds list both, each by its full path.
        await window.CheckAsync(new[] { x });
        await window.CheckAsync(new[] { y });
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Assert.True(dialog.LayoutBoxes.Count == 2, $"listed {string.Join(", ", window.ListedMaps)}; asks: {string.Join(" | ", dialog.AskLines)}; won't: {string.Join(" | ", dialog.WontBeFixedLines)}");
            Assert.All(dialog.LayoutBoxes, box => Assert.Contains("part_n.dds (", MapFixDialog.Label(box)));
            Invoke(dialog.TickAllButton!);
            Invoke(dialog.FixButtonControl);
        });
        Assert.Equal(new[] { x, y }, Assert.Single(fixes.Fixed).Select(r => r.Path));
    });

    // ---- Don't show this again ----

    [Fact]
    public void DontShowThisAgainIsSavedOnFixAndNotOnCancel() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var fixes = new FakeMapFixes();
        var window = Window(new[] { Map("a_n.dds") }, fixes);
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Toggle(dialog.LayoutBoxes[0]);
            Toggle(dialog.DontShowDdsBox);
            dialog.Close();
        });
        Assert.False(System.IO.File.Exists(SettingsPath), "Cancel saved the settings");
        Assert.Empty(fixes.Fixed);
        Assert.Equal("Fix cancelled; nothing was changed.", window.StatusText);

        TickAll(window);
        await FixWith(window, dialog =>
        {
            Assert.Equal("Don't show this again (Settings > Normal maps > Warnings turns it back on)", MapFixDialog.Label(dialog.DontShowDdsBox));
            Toggle(dialog.LayoutBoxes[0]);
            Toggle(dialog.DontShowDdsBox);
            Invoke(dialog.FixButtonControl);
        });
        Assert.False(AppSettings.Load(SettingsPath).WarnBeforeDdsReencode, "Fix didn't save the warning off");

        TickAll(window);
        await FixWith(window, dialog =>
        {
            Toggle(dialog.LayoutBoxes[0]);
            Assert.False(dialog.DdsNoteShown, "the warning shows after Don't show this again");
            dialog.Close();
        });
    });

    [Fact]
    public void ASettingsFileThatCantBeSavedIsSaid() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        Directory.CreateDirectory(SettingsPath);

        var window = Window(new[] { Map("a_n.dds") }, new FakeMapFixes());
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Toggle(dialog.LayoutBoxes[0]);
            Toggle(dialog.DontShowDdsBox);
            Invoke(dialog.FixButtonControl);
        });
        Assert.Contains(messages, m => m.StartsWith("The settings could not be saved: ", StringComparison.Ordinal));
    });

    // ---- After the fix ----

    [Fact]
    public void AFixedImageShowsItsNewCheckWhereverItIsListed() => Sta.Run(async () =>
    {
        string dds = File("b_n.dds"), image = File("b_src.png");
        var fixes = new FakeMapFixes
        {
            Reports = r => new[]
            {
                Report(r.Source!.Path, FileFixStatus.Written, Map("b_src.png", wrong: false)),
                Report(r.Path, FileFixStatus.Written, Map("b_n.dds", wrong: false)),
            },
        };
        var window = Window(new[] { Map("b_n.dds"), Map("b_src.png") }, fixes, pick: () => image);
        await window.CheckAsync(new[] { dds, image });
        await Pick(window, dds);
        TickRowsOf(window, image);
        await FixWith(window, dialog =>
        {
            Toggle(dialog.LayoutBoxes[0]);
            Invoke(dialog.FixButtonControl);
        });
        var layoutRows = window.MapList.Rows.Items.Where(r => r.Row.Result?.CheckId == LayoutCheck.Id).ToList();
        Assert.Equal(3, layoutRows.Count);
        Assert.All(layoutRows, r => Assert.Equal(Verdict.Pass, r.Row.Result!.Verdict));
        Assert.Equal("2 file(s) fixed, 0 not fixed; originals in _backup next to each file", window.StatusText);
    });

    [Fact]
    public void MapsNotFixedAreListedInTheWindowsWords() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");

        var fixes = new FakeMapFixes { Reports = r => new[] { Report(r.Path, FileFixStatus.Refused, kind: DiskMapFixes.NoTexconv) } };
        var window = Window(new[] { Map("a_n.dds") }, fixes);
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Toggle(dialog.LayoutBoxes[0]);
            Invoke(dialog.FixButtonControl);
        });
        Assert.Equal("These files weren't fixed:\na_n.dds: texconv is not set, or not found where Settings says; nothing was changed", Assert.Single(messages));
    });

    /// <summary>A map whose fix set aside another program's version is named in a message (2026-11-23 review, bug N).</summary>
    [Fact]
    public void AVersionSetAsideDuringAMapFixIsNamed() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var fixes = new FakeMapFixes { Reports = r => new[] { Report(r.Path, FileFixStatus.Written) with { SetAside = r.Path + ".1a2b3c4d.ercc-old" } } };
        var window = Window(new[] { Map("a_n.dds") }, fixes);
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { a });
        TickAll(window);
        await FixWith(window, dialog =>
        {
            Toggle(dialog.LayoutBoxes[0]);
            Invoke(dialog.FixButtonControl);
        });
        Assert.Equal("Another program saved these files while they were being fixed. The fix went in, and the version that program saved was kept beside each file:\na_n.dds: a_n.dds.1a2b3c4d.ercc-old",
            Assert.Single(messages));
    });

    // ---- The disk fix source ----

    sealed class NoCallsTexconv : ITexconv
    {
        public string? Version() => "test";
        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels) => throw new InvalidOperationException("not expected");
        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) => throw new InvalidOperationException("not expected");
    }

    /// <summary>A progress that runs its action on the caller's thread, at the call.</summary>
    sealed class AtTheCall(Action<int> act) : IProgress<int>
    {
        public void Report(int value) => act(value);
    }

    [Fact]
    public async Task CancelStopsTheDiskFixesBetweenMaps()
    {
        var settings = WithTexconv();
        var maps = new[] { File("a_n.dds"), File("b_n.dds"), File("c_n.dds") };
        // Each map's hash differs from its file's, so the runner refuses it as changed before any texconv call.
        var requests = maps.Select(m => new MapFixRequest(m, "not the hash", Array.Empty<CheckResult>(), Array.Empty<string>())).ToList();
        var source = new DiskMapFixes(() => settings, (_, _) => new NoCallsTexconv());
        using var cancel = new CancellationTokenSource();
        var reports = await source.FixAsync(requests, new AtTheCall(done => { if (done == 1) cancel.Cancel(); }), cancel.Token);
        Assert.Equal(new[] { maps[0] }, reports.Select(r => r.Path));
        Assert.Equal(FixKinds.Changed, reports[0].Kind);
    }

    /// <summary>
    /// The window's fix source reports a DDS whose source image changed since its check, as well as the image, so the
    /// not-fixed message lists both (2026-11-23 review, bug 8). Before, only the image was reported.
    /// </summary>
    [Fact]
    public async Task ADdsWhoseSourceChangedIsReportedWithIt()
    {
        var settings = WithTexconv();
        string dds = File("a_n.dds"), image = File("a.png");
        var request = new MapFixRequest(dds, Core.Input.ContentHash.Of(Array.Empty<byte>()), Array.Empty<CheckResult>(), Array.Empty<string>())
        {
            Source = new MapFixSource(image, "not the hash", Array.Empty<CheckResult>(), Array.Empty<string>()),
        };
        var source = new DiskMapFixes(() => settings, (_, _) => new NoCallsTexconv());
        var reports = await source.FixAsync(new[] { request }, new AtTheCall(_ => { }), CancellationToken.None);
        Assert.Equal(new[] { (image, FileFixStatus.Refused, FixKinds.Changed), (dds, FileFixStatus.Refused, "source_unusable") },
            reports.Select(r => (r.Path, r.Status, r.Kind!)));
    }

    [Fact]
    public async Task WithoutTexconvEveryMapIsReportedNotFixed()
    {
        var settings = new AppSettings { TexconvPath = Path.Combine(samples.Folder, "missing", "texconv.exe") };
        var maps = new[] { File("a_n.dds"), File("b_n.dds") };
        var requests = maps.Select(m => new MapFixRequest(m, "sample", Array.Empty<CheckResult>(), Array.Empty<string>())).ToList();
        var reports = await new DiskMapFixes(() => settings).FixAsync(requests, new AtTheCall(_ => { }), CancellationToken.None);
        Assert.Equal(maps, reports.Select(r => r.Path));
        Assert.All(reports, r => Assert.Equal((FileFixStatus.Refused, DiskMapFixes.NoTexconv), (r.Status, r.Kind)));
    }
}
