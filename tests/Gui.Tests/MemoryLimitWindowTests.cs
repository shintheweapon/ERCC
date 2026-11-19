using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Settings;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4d2: the memory limit slider in Settings, driven through its automation peer, and the limit applied when
/// Settings is closed with OK. The window's <see cref="MainWindow.ApplyMemoryLimit"/> is a recording one here, so the
/// tests never change their own process's limit.
/// </summary>
public sealed class MemoryLimitWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    static readonly SystemLook LightWindows = new(Dark: false, HighContrast: false);
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    string SettingsFile => Path.Combine(samples.Folder, "settings.json");

    static SettingsWindow Dialog(AppSettings settings, CultureInfo? culture = null)
    {
        var dialog = new SettingsWindow(settings, culture ?? Strings.English, English, () => LightWindows);
        dialog.Show();
        Sta.Settle();
        return dialog;
    }

    /// <summary>Moves the slider the way a user's assistive tool does, through its automation peer.</summary>
    static void Slide(SettingsWindow dialog, int stop)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(dialog.MemoryLimitChoice);
        ((IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)!).SetValue(stop);
        Sta.Settle();
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    [Fact]
    public void EveryStopGivesItsLimitAndShowsItsName() => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        Assert.Equal(2, dialog.Result.MemoryLimitGb);
        Assert.Equal("2 GB", dialog.MemoryLimitShown);
        Assert.Equal(new[] { "2 GB", "4 GB", "8 GB", "16 GB", "32 GB", "No limit" }, dialog.MemoryLimitLabels);
        var names = new List<string>();
        for (int stop = 0; stop < 6; stop++)
        {
            Slide(dialog, stop);
            Assert.Equal(MemoryLimit.Choices[stop], dialog.Result.MemoryLimitGb);
            names.Add(dialog.MemoryLimitShown);
        }
        Assert.Equal(dialog.MemoryLimitLabels, names);
        dialog.Close();
    });

    [Theory]
    [InlineData(16, 3)]
    [InlineData(0, 5)]
    [InlineData(3, 0)]
    public void TheSavedLimitIsShownAndAnUnknownOneShowsTheDefault(int saved, int stop) => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings { MemoryLimitGb = saved });
        Assert.Equal(stop, dialog.MemoryLimitChoice.Value);
        Assert.Equal(MemoryLimit.Choices[stop], dialog.Result.MemoryLimitGb);
        dialog.Close();
    });

    [Fact]
    public void TheLabelsAndTheNoteFollowTheLanguage() => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        string inForce = (MemoryLimit.InForce / (double)(1L << 30)).ToString("0.#", CultureInfo.InvariantCulture) + " GB";
        Assert.Contains("This computer has ", dialog.MemoryLimitNote);
        Assert.Contains($"the limit in force now is {inForce}.", dialog.MemoryLimitNote);
        Assert.Contains("With no limit, one file may use all of this computer's memory.", dialog.MemoryLimitNote);
        dialog.LanguageChoice.SelectedIndex = 2;
        Sta.Settle();
        Assert.Equal(new[] { "2 GB", "4 GB", "8 GB", "16 GB", "32 GB", "不限" }, dialog.MemoryLimitLabels);
        Assert.StartsWith("本机内存 ", dialog.MemoryLimitNote);
        Assert.Contains($"当前生效的上限为 {inForce}。", dialog.MemoryLimitNote);
        dialog.Close();
    });

    [Fact]
    public void TheLabelsSitUnderTheirTicksInsideTheWindow() => Sta.Run(() =>
    {
        var dialog = Dialog(new AppSettings());
        var labels = dialog.MemoryLabelPositions;
        Assert.Equal(6, labels.Count);
        Assert.All(labels.Zip(labels.Skip(1)), pair => Assert.True(pair.First.Right <= pair.Second.Left, $"{pair.First} overlaps {pair.Second}"));
        Assert.True(labels[0].Left >= 0 && labels[^1].Right <= dialog.MemoryLimitChoice.ActualWidth + 0.5, string.Join(", ", labels));
        dialog.Close();
    });

    // ---- OK in the main window ----

    MainWindow Window(List<int> applied, MemoryLimit.Outcome outcome, List<string> messages, AppSettings? settings = null)
    {
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), settings ?? new AppSettings(),
            SettingsFile, English, () => LightWindows)
        {
            ApplyMemoryLimit = gb =>
            {
                applied.Add(gb);
                return outcome;
            },
        };
        window.ShowMessage = messages.Add;
        return window;
    }

    /// <summary>Answers Settings once it shows: moves the slider to <paramref name="stop"/>, then clicks OK.</summary>
    static void Answer(MainWindow window, int stop)
    {
        void Opened(SettingsWindow dialog)
        {
            window.SettingsOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() =>
            {
                Slide(dialog, stop);
                Invoke(dialog.OkButton);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.SettingsOpened += Opened;
    }

    [Fact]
    public void OkAppliesANewLimitAndSavesIt() => Sta.Run(() =>
    {
        var applied = new List<int>();
        var messages = new List<string>();
        var window = Window(applied, MemoryLimit.Outcome.Applied, messages);
        Answer(window, 3);
        Invoke(window.SettingsButton);
        Assert.Equal(new[] { 16 }, applied);
        Assert.Empty(messages);
        Assert.Equal(16, AppSettings.Load(SettingsFile).MemoryLimitGb);
        // The same limit again changes nothing.
        Answer(window, 3);
        Invoke(window.SettingsButton);
        Assert.Equal(new[] { 16 }, applied);
    });

    [Theory]
    [InlineData("en", "The lower memory limit applies the next time the tool starts.")]
    [InlineData("zh-CN", "调低的内存上限将在下次启动时生效。")]
    public void ARefusedLowerLimitIsSavedAndAppliesAtTheNextStart(string language, string expected) => Sta.Run(() =>
    {
        var applied = new List<int>();
        var messages = new List<string>();
        var window = Window(applied, MemoryLimit.Outcome.Refused, messages, new AppSettings { Language = language, MemoryLimitGb = 8 });
        Answer(window, 0);
        Invoke(window.SettingsButton);
        Assert.Equal(new[] { 2 }, applied);
        Assert.Equal(new[] { expected }, messages);
        Assert.Equal(2, AppSettings.Load(SettingsFile).MemoryLimitGb);
    });
}
