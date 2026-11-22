using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Settings;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

/// <summary>A test that runs only when ERCC_TEXCONV names texconv.exe on this machine (the path is never in the repo).</summary>
public sealed class TexconvFactAttribute : FactAttribute
{
    public TexconvFactAttribute()
    {
        if (!File.Exists(Path))
            Skip = "set ERCC_TEXCONV (the path to texconv.exe)";
    }

    public static string Path => Environment.GetEnvironmentVariable("ERCC_TEXCONV") ?? "";
}

/// <summary>
/// Phase 5c part 2: Settings in three tabs, the normal-map controls, and texconv's version under its path, driven
/// through the controls' automation peers. The expected choices and defaults are the user's recorded decisions
/// (read 1, 2, 5, 10 or 30 minutes or none, 5 by default; write 5, 10, 20, 30 or 60 minutes or none, 20 by default;
/// 32 bpp or BC7; the CPU encoder by default), written out here, not read from the code's lists.
/// </summary>
public sealed class SettingsTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    static readonly SystemLook LightWindows = new(Dark: false, HighContrast: false);
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    string SettingsFile => Path.Combine(samples.Folder, "settings.json");

    /// <summary>A texconv path that exists: an empty file, which only the seam ever "runs".</summary>
    string FakeTexconv()
    {
        string path = Path.Combine(samples.Folder, "texconv.exe");
        File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    static SettingsWindow Dialog(AppSettings settings, Func<string, string?>? version = null, CultureInfo? culture = null)
    {
        var dialog = new SettingsWindow(settings, culture ?? Strings.English, English, () => LightWindows)
        {
            TexconvVersion = version ?? (_ => throw new InvalidOperationException("this test runs no texconv")),
        };
        dialog.Show();
        Sta.Settle();
        return dialog;
    }

    /// <summary>
    /// Selects a radio button, or a tab through its tab control's peer (a tab item's own element peer has no selection
    /// pattern; the control's children do, one per tab, in order).
    /// </summary>
    static void Select(UIElement item)
    {
        AutomationPeer peer = item is TabItem { Parent: TabControl tabs } tab
            ? UIElementAutomationPeer.CreatePeerForElement(tabs).GetChildren()[tabs.Items.IndexOf(tab)]
            : UIElementAutomationPeer.CreatePeerForElement(item);
        ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!).Select();
        Sta.Settle();
    }

    static void Toggle(CheckBox box)
    {
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!).Toggle();
        Sta.Settle();
    }

    static void Slide(Slider slider, int stop)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(slider);
        ((IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)!).SetValue(stop);
        Sta.Settle();
    }

    static void Type(TextBox box, string text)
    {
        ((IValueProvider)new TextBoxAutomationPeer(box).GetPattern(PatternInterface.Value)!).SetValue(text);
        Sta.Settle();
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    /// <summary>Leaves the texconv path box the way a user does, by moving focus to another control.</summary>
    static void LeavePathBox(SettingsWindow dialog)
    {
        dialog.TexconvPathBox.Focus();
        dialog.OkButton.Focus();
        Sta.Settle();
    }

    static bool Holds(DependencyObject page, DependencyObject control)
    {
        for (DependencyObject? node = control; node != null; node = LogicalTreeHelper.GetParent(node))
            if (node == page)
                return true;
        return false;
    }

    // ---- The tabs ----

    [Theory]
    [InlineData("en", "General", "FLVER fixes", "Normal maps")]
    [InlineData("zh-CN", "常规", "FLVER 修复", "法线贴图")]
    public void ThreeTabsInOrderWithGeneralFirst(string language, string general, string flver, string maps) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings { Language = language }, culture: Strings.ForSetting(language, English));
        Assert.Equal(new object[] { general, flver, maps }, dialog.TabItems.Select(t => t.Header));
        Assert.True(dialog.TabItems[0].IsSelected);
        dialog.Close();
    });

    [Fact]
    public void EachControlIsOnItsTab() => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        var (general, flver, maps) = (dialog.Pages[0], dialog.Pages[1], dialog.Pages[2]);
        Assert.True(Holds(general, dialog.LanguageChoice));
        Assert.True(Holds(general, dialog.ThemeChoice));
        Assert.True(Holds(general, dialog.MemoryLimitChoice));
        Assert.All(dialog.SecondTangentButtons, b => Assert.True(Holds(flver, b)));
        Assert.True(Holds(maps, dialog.TexconvPathBox));
        Assert.All(dialog.MapFormatButtons.Concat(dialog.EncoderButtons), b => Assert.True(Holds(maps, b)));
        Assert.True(Holds(maps, dialog.DecodeChoice.Control));
        Assert.True(Holds(maps, dialog.EncodeChoice.Control));
        Assert.True(Holds(maps, dialog.DdsWarningBox));
        Assert.True(Holds(maps, dialog.LargeMapWarningBox));
        dialog.Close();
    });

    [Fact]
    public void SwitchingTabsKeepsTheWindowsSizeInBothLanguages() => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        void EveryTabTheSameHeight(string language)
        {
            double height = dialog.ActualHeight;
            foreach (var tab in dialog.TabItems)
            {
                Select(tab);
                Assert.True(Math.Abs(dialog.ActualHeight - height) < 0.5, $"{language} {tab.Header}: {dialog.ActualHeight} against {height}");
            }
            Select(dialog.TabItems[0]);
        }
        EveryTabTheSameHeight("en");
        dialog.LanguageChoice.SelectedIndex = 2;
        Sta.Settle();
        EveryTabTheSameHeight("zh-CN");
        dialog.LanguageChoice.SelectedIndex = 1;
        Sta.Settle();
        EveryTabTheSameHeight("en again");
        dialog.Close();
    });

    // ---- The choices ----

    [Theory]
    [InlineData("r8g8b8a8", 0)]
    [InlineData("bc7", 1)]
    [InlineData("png", 0)]
    public void TheOutputFormatShowsTheSavedOneAndGivesThePickedOne(string saved, int shown) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings { FixedMapFormat = saved });
        var buttons = dialog.MapFormatButtons;
        Assert.Equal(new[] { "32 bpp R8G8B8A8_UNORM: exact, about 4 times the size of BC7 (default)",
            "BC7_UNORM: smaller, the game's own format, with a little loss each time it is written" },
            buttons.Select(b => SettingsWindow.Label(b).Text));
        Assert.Equal(new bool?[] { shown == 0, shown == 1 }, buttons.Select(b => b.IsChecked));
        Select(buttons[1 - shown]);
        Assert.Equal(shown == 0 ? "bc7" : "r8g8b8a8", dialog.Result.FixedMapFormat);
        dialog.Close();
    });

    [Theory]
    [InlineData("cpu", 0)]
    [InlineData("gpu", 1)]
    [InlineData("vulkan", 0)]
    public void TheEncoderShowsTheSavedOneAndGivesThePickedOne(string saved, int shown) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings { Bc7Encoder = saved });
        var buttons = dialog.EncoderButtons;
        Assert.Equal(new[] { "CPU: slower, closer to the original (default)", "GPU: faster, with a little more loss" },
            buttons.Select(b => SettingsWindow.Label(b).Text));
        Assert.Equal(new bool?[] { shown == 0, shown == 1 }, buttons.Select(b => b.IsChecked));
        Select(buttons[1 - shown]);
        Assert.Equal(shown == 0 ? "gpu" : "cpu", dialog.Result.Bc7Encoder);
        dialog.Close();
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void BothWarningsShowTheSavedOnesAndToggle(bool dds, bool large) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings { WarnBeforeDdsReencode = dds, WarnBeforeLargeBc7 = large });
        Assert.Equal("Warn before fixing a DDS by itself", dialog.DdsWarningBox.Content);
        Assert.Equal("Warn before a BC7 write of a map over 2,048 pixels a side", dialog.LargeMapWarningBox.Content);
        Assert.Equal((dds, large), (dialog.DdsWarningBox.IsChecked == true, dialog.LargeMapWarningBox.IsChecked == true));
        Toggle(dialog.DdsWarningBox);
        Assert.Equal((!dds, large), (dialog.Result.WarnBeforeDdsReencode, dialog.Result.WarnBeforeLargeBc7));
        Toggle(dialog.LargeMapWarningBox);
        Assert.Equal((!dds, !large), (dialog.Result.WarnBeforeDdsReencode, dialog.Result.WarnBeforeLargeBc7));
        dialog.Close();
    });

    public static TheoryData<bool, string, int[], string[], string[]> Sliders => new()
    {
        { true, "Time limit to read a map", new[] { 1, 2, 5, 10, 30, 0 },
            new[] { "1 min", "2 min", "5 min", "10 min", "30 min", "No limit" },
            new[] { "1 分钟", "2 分钟", "5 分钟", "10 分钟", "30 分钟", "不限" } },
        { false, "Time limit to write a map", new[] { 5, 10, 20, 30, 60, 0 },
            new[] { "5 min", "10 min", "20 min", "30 min", "60 min", "No limit" },
            new[] { "5 分钟", "10 分钟", "20 分钟", "30 分钟", "60 分钟", "不限" } },
    };

    [Theory]
    [MemberData(nameof(Sliders))]
    public void EveryStopOfATimeSliderGivesItsLimitAndShowsItsName(bool read, string heading, int[] minutes, string[] english, string[] chinese) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        Select(dialog.TabItems[2]);
        var slider = read ? dialog.DecodeChoice : dialog.EncodeChoice;
        Assert.Contains(heading, AllTexts(dialog.Pages[2]));
        Assert.Equal(english, slider.Labels);
        for (int stop = 0; stop < minutes.Length; stop++)
        {
            Slide(slider.Control, stop);
            Assert.Equal(minutes[stop], read ? dialog.Result.DecodeTimeoutMinutes : dialog.Result.EncodeTimeoutMinutes);
            Assert.Equal(english[stop], slider.Shown);
        }
        dialog.LanguageChoice.SelectedIndex = 2;
        Sta.Settle();
        Assert.Equal(chinese, slider.Labels);
        Assert.Equal(chinese[^1], slider.Shown);
        dialog.Close();
    });

    [Theory]
    [InlineData(5, 20, 5, 20)]
    [InlineData(30, 60, 30, 60)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(7, 7, 5, 20)]
    public void TheSavedTimeLimitsAreShownAndUnknownOnesShowTheDefaults(int decode, int encode, int shownDecode, int shownEncode) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings { DecodeTimeoutMinutes = decode, EncodeTimeoutMinutes = encode });
        Assert.Equal((shownDecode, shownEncode), (dialog.Result.DecodeTimeoutMinutes, dialog.Result.EncodeTimeoutMinutes));
        Assert.Equal((shownDecode, shownEncode), (dialog.DecodeChoice.Value, dialog.EncodeChoice.Value));
        dialog.Close();
    });

    [Fact]
    public void TheTimeSlidersLabelsSitUnderTheirTicksInsideTheWindow() => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        Select(dialog.TabItems[2]);
        foreach (var slider in new[] { dialog.DecodeChoice, dialog.EncodeChoice })
        {
            var labels = slider.Positions;
            Assert.Equal(6, labels.Count);
            Assert.All(labels.Zip(labels.Skip(1)), pair => Assert.True(pair.First.Right <= pair.Second.Left, $"{pair.First} overlaps {pair.Second}"));
            Assert.True(labels[0].Left >= 0 && labels[^1].Right <= slider.Control.ActualWidth + 0.5, string.Join(", ", labels));
        }
        dialog.Close();
    });

    // ---- texconv's version ----

    [Fact]
    public void NoPathShowsNoVersionLine() => Sta.Run(async () =>
    {
        var dialog = Dialog(new AppSettings());
        await dialog.VersionShown;
        Assert.Equal("", dialog.TexconvVersionShown);
        dialog.Close();
    });

    [Fact]
    public void APathWithNoFileSaysSo() => Sta.Run(async () =>
    {
        var dialog = Dialog(new AppSettings { TexconvPath = Path.Combine(samples.Folder, "missing", "texconv.exe") });
        await dialog.VersionShown;
        Assert.Equal("No file at this path", dialog.TexconvVersionShown);
        dialog.Close();
    });

    [Theory]
    [InlineData("en", "2026.5.8.1", "Version found: 2026.5.8.1")]
    [InlineData("en", null, "texconv didn't report a version")]
    [InlineData("zh-CN", "2026.5.8.1", "检测到的版本：2026.5.8.1")]
    [InlineData("zh-CN", null, "texconv 未报告版本")]
    public void TheVersionFoundOrItsAbsenceIsShown(string language, string? version, string expected) => Sta.Run(async () =>
    {
        string texconv = FakeTexconv();
        var asked = new List<string>();
        var dialog = Dialog(new AppSettings { TexconvPath = texconv, Language = language }, path =>
        {
            lock (asked)
                asked.Add(path);
            return version;
        }, Strings.ForSetting(language, English));
        await dialog.VersionShown;
        Assert.Equal(expected, dialog.TexconvVersionShown);
        Assert.Equal(new[] { texconv }, asked);
        dialog.Close();
    });

    [Fact]
    public void WhileTexconvRunsTheLineSaysSoAndANewerPathWins() => Sta.Run(async () =>
    {
        string first = FakeTexconv();
        string second = Path.Combine(samples.Folder, "other", "texconv.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        File.WriteAllBytes(second, Array.Empty<byte>());
        var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = Dialog(new AppSettings { TexconvPath = first }, path => path == first ? release.Task.GetAwaiter().GetResult() : "2.0.0.0");
        Assert.Equal("Checking the version...", dialog.TexconvVersionShown);
        var firstShown = dialog.VersionShown;
        Select(dialog.TabItems[2]);
        Type(dialog.TexconvPathBox, second);
        LeavePathBox(dialog);
        await dialog.VersionShown;
        Assert.Equal("Version found: 2.0.0.0", dialog.TexconvVersionShown);
        // The first path's answer comes last; the newer one stays.
        release.SetResult("1.0.0.0");
        await firstShown;
        Sta.Settle();
        Assert.Equal("Version found: 2.0.0.0", dialog.TexconvVersionShown);
        dialog.Close();
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Dialog, Task Shown) ClosedWhileTexconvRuns(string texconv, Task<string?> answer)
    {
        var dialog = Dialog(new AppSettings { TexconvPath = texconv }, _ => answer.GetAwaiter().GetResult());
        var shown = dialog.VersionShown;
        dialog.Close();
        return (new WeakReference(dialog), shown);
    }

    [Fact]
    public void AnAnswerAfterTheDialogClosedRaisesNothingAndTheDialogIsCollected() => Sta.Run(async () =>
    {
        var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (dialog, shown) = ClosedWhileTexconvRuns(FakeTexconv(), release.Task);
        release.SetResult("1.0.0.0");
        await shown;
        Sta.Settle();
        AutomationHolds.Release();
        for (int i = 0; i < 3 && dialog.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Sta.Settle();
        }
        Assert.False(dialog.IsAlive, "the closed Settings window is still held");
    });

    [Fact]
    public void BrowsingOrLeavingThePathBoxLooksTheVersionUpAgain() => Sta.Run(async () =>
    {
        string texconv = FakeTexconv();
        int calls = 0;
        var dialog = Dialog(new AppSettings(), _ => $"{Interlocked.Increment(ref calls)}.0");
        await dialog.VersionShown;
        Assert.Equal(0, calls);
        Select(dialog.TabItems[2]);
        Type(dialog.TexconvPathBox, texconv);
        LeavePathBox(dialog);
        await dialog.VersionShown;
        Assert.Equal("Version found: 1.0", dialog.TexconvVersionShown);
        Type(dialog.TexconvPathBox, "");
        LeavePathBox(dialog);
        await dialog.VersionShown;
        Assert.Equal("", dialog.TexconvVersionShown);
        Assert.Equal(1, calls);
        dialog.Close();
    });

    [TexconvFact]
    public void TheRealTexconvsVersionIsShown() => Sta.Run(async () =>
    {
        // The default lookup, which runs texconv: the version as texconv's banner gives it.
        var dialog = new SettingsWindow(new AppSettings { TexconvPath = TexconvFactAttribute.Path }, Strings.English, English, () => LightWindows);
        dialog.Show();
        Sta.Settle();
        await dialog.VersionShown;
        Assert.Matches(@"^Version found: \d+(\.\d+)+$", dialog.TexconvVersionShown);
        dialog.Close();
    });

    // ---- Through the main window ----

    MainWindow Window(AppSettings settings, Func<string, string?> version) =>
        new(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), settings, SettingsFile, English, () => LightWindows)
        {
            ApplyMemoryLimit = _ => Core.Diagnostics.MemoryLimit.Outcome.FromEnvironment,
            TexconvVersion = version,
        };

    /// <summary>Answers Settings once it shows: <paramref name="answer"/>, then OK or Cancel.</summary>
    static void Answer(MainWindow window, Action<SettingsWindow> answer, bool ok)
    {
        void Opened(SettingsWindow dialog)
        {
            window.SettingsOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() =>
            {
                answer(dialog);
                Invoke(ok ? dialog.OkButton : dialog.CancelButton);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.SettingsOpened += Opened;
    }

    /// <summary>Changes every normal-map control from its default.</summary>
    static void ChangeEveryMapControl(SettingsWindow dialog)
    {
        Select(dialog.TabItems[2]);
        Select(dialog.MapFormatButtons[1]);
        Select(dialog.EncoderButtons[1]);
        Slide(dialog.DecodeChoice.Control, 4);
        Slide(dialog.EncodeChoice.Control, 5);
        Toggle(dialog.DdsWarningBox);
        Toggle(dialog.LargeMapWarningBox);
    }

    [Fact]
    public void OkSavesEveryMapSettingAndTheFileReadsThemBack() => Sta.Run(() =>
    {
        var window = Window(new AppSettings(), _ => null);
        Answer(window, ChangeEveryMapControl, ok: true);
        Invoke(window.SettingsButton);
        var saved = AppSettings.Load(SettingsFile);
        Assert.Equal(("bc7", "gpu", 30, 0, false, false),
            (saved.FixedMapFormat, saved.Bc7Encoder, saved.DecodeTimeoutMinutes, saved.EncodeTimeoutMinutes, saved.WarnBeforeDdsReencode, saved.WarnBeforeLargeBc7));
    });

    [Fact]
    public void CancelAfterChangingEveryControlLeavesTheSettingsAsTheyWere() => Sta.Run(() =>
    {
        var before = new AppSettings();
        before.Save(SettingsFile);
        string file = File.ReadAllText(SettingsFile);
        var window = Window(before, _ => null);
        Answer(window, dialog =>
        {
            dialog.LanguageChoice.SelectedIndex = 2;
            dialog.ThemeChoice.SelectedIndex = 2;
            Slide(dialog.MemoryLimitChoice, 3);
            Select(dialog.TabItems[1]);
            Select(dialog.SecondTangentButtons[2]);
            Type(dialog.TexconvPathBox, Path.Combine("somewhere", "texconv.exe"));
            ChangeEveryMapControl(dialog);
        }, ok: false);
        Invoke(window.SettingsButton);
        Assert.Equal(file, File.ReadAllText(SettingsFile));
        Assert.Equal(Strings.English.Name, window.Culture.Name);
        Assert.False(window.IsDarkTheme);
    });

    [Fact]
    public void TheMainWindowsVersionLookupReachesSettings() => Sta.Run(async () =>
    {
        string texconv = FakeTexconv();
        var window = Window(new AppSettings { TexconvPath = texconv }, _ => "9.9.9");
        string? shown = null;
        void Opened(SettingsWindow dialog)
        {
            window.SettingsOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(async () =>
            {
                await dialog.VersionShown;
                shown = dialog.TexconvVersionShown;
                Invoke(dialog.CancelButton);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.SettingsOpened += Opened;
        Invoke(window.SettingsButton);
        await Task.Yield();
        Assert.Equal("Version found: 9.9.9", shown);
    });

    /// <summary>The texts of a page's text blocks and the like, in tree order.</summary>
    static List<string> AllTexts(DependencyObject node)
    {
        var texts = new List<string>();
        void Walk(DependencyObject n)
        {
            if (n is TextBlock t)
                texts.Add(t.Text);
            foreach (var child in LogicalTreeHelper.GetChildren(n).OfType<DependencyObject>())
                Walk(child);
        }
        Walk(node);
        return texts;
    }
}
