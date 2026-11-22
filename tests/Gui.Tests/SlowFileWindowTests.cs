using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Tests;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4d3 in the window: a file the real source holds while a test clock moves past a minute is named in the
/// status line; Cancel says the run stops after it; the timer stops with the run.
/// </summary>
public sealed class SlowFileWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    /// <summary>Waits, letting the dispatcher run, until <paramref name="done"/> or <paramref name="seconds"/>.</summary>
    static async Task<bool> Until(Func<bool> done, double seconds)
    {
        for (int i = 0; i < seconds * 20 && !done(); i++)
            await Task.Delay(50);
        Sta.Settle();
        return done();
    }

    [Theory]
    [InlineData("en", "B.flver has taken over 60 s; it may be very large or damaged. Cancel stops after this file.", "Stopping after the current file.", "Check cancelled; the list is unchanged.")]
    [InlineData("zh-CN", "B.flver 已用时超过 60 秒，可能过大或已损坏。点“取消”会在此文件完成后停止。", "将在当前文件完成后停止。", "检查已取消，列表未改变。")]
    public void ASlowFileIsNamedAndCancelStopsAfterIt(string language, string slowText, string stopping, string cancelled) => Sta.Run(async () =>
    {
        string folder = Directory.CreateDirectory(Path.Combine(samples.Folder, "files")).FullName;
        foreach (var name in new[] { "A.flver", "B.flver", "C.flver" })
            FixWindowTests.WriteFlver(Path.Combine(folder, name));
        var clock = new ManualClock();
        var window = new MainWindow(new FlverResultSource(), new AppSettings { Language = language }, Path.Combine(samples.Folder, "settings.json"),
            English, () => new SystemLook(false, false)) { Clock = clock };
        using var release = new ManualResetEventSlim();
        Guard.TestHook.Value = (file, stage) =>
        {
            if (file != "B.flver" || stage != "check")
                return;
            // Time passes while the file is held: the window starts timing B.flver when the progress for A.flver
            // reaches it, a moment after this thread has started on B.flver.
            for (int i = 0; i < 200 && !release.Wait(100); i++)
                clock.Advance(TimeSpan.FromSeconds(10));
        };
        var run = window.CheckAsync(new[] { folder });
        Assert.True(await Until(() => window.StatusText.EndsWith(slowText), 3), $"status: {window.StatusText}");
        Assert.True(window.SlowFileTimerRunning);
        Invoke(window.CancelButton);
        Assert.Equal(stopping, window.StatusText);
        release.Set();
        await run;
        Sta.Settle();
        Assert.Equal(cancelled, window.StatusText);
        Assert.False(window.SlowFileTimerRunning);
    });

    [Fact]
    public void AQuickRunNamesNoFileAndStopsTheTimer() => Sta.Run(async () =>
    {
        string folder = Directory.CreateDirectory(Path.Combine(samples.Folder, "files")).FullName;
        FixWindowTests.WriteFlver(Path.Combine(folder, "A.flver"));
        var window = new MainWindow(new FlverResultSource(), new AppSettings(), Path.Combine(samples.Folder, "settings.json"),
            English, () => new SystemLook(false, false)) { Clock = new ManualClock() };
        await window.CheckAsync(new[] { folder });
        Assert.DoesNotContain("has taken over", window.StatusText);
        Assert.False(window.SlowFileTimerRunning);
    });
}
