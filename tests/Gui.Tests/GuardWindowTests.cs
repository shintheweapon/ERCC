using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using ERConventionChecker.Tests;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4a in the window: an unexpected error in a check or a fix is logged and shown, and the window stays usable.
/// Runs start through the buttons' automation peers, as a click starts them (without being awaited).
/// </summary>
public sealed class GuardWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    MainWindow Window(IResultSource source, RecordingLog log, List<string> messages, IFixSource? fixes = null)
    {
        var window = new MainWindow(source, new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English,
            () => new SystemLook(Dark: false, HighContrast: false))
        {
            CrashLog = log,
            ShowMessage = messages.Add,
        };
        if (fixes != null)
            window.FixSource = fixes;
        return window;
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    /// <summary>Lets the window's unawaited run finish: until it is no longer busy, or 10 seconds.</summary>
    static async Task Idle(MainWindow window)
    {
        for (int i = 0; i < 200 && window.IsChecking; i++)
            await Task.Delay(50);
        Sta.Settle();
    }

    [Fact]
    public void ACheckThatThrowsIsLoggedShownAndTheWindowStaysUsable() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var source = new ThrowingSource(outcomes);
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = Window(source, log, messages);
        await window.CheckAsync(samples.Files(outcomes));
        source.Throw = true;
        Invoke(window.CheckAgain);
        await Idle(window);
        var message = Assert.Single(messages);
        Assert.Contains("boom", message);
        Assert.Contains(RecordingLog.PathOf(1), message);
        Assert.Equal("check", Assert.Single(log.Entries).Action);
        Assert.False(window.IsChecking);
        Assert.True(window.CheckAgain.IsEnabled);
    });

    /// <summary>
    /// Finding 7 of the 2026-11-23 review: an error after the source's run (here the merge into the lists, given fewer
    /// outcomes than files) was lost, since Check again starts its run without awaiting it.
    /// </summary>
    [Fact]
    public void AnErrorAfterCheckAgainIsLoggedShownAndTheWindowStaysUsable() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var source = new ShrinkingSource(outcomes);
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = Window(source, log, messages);
        await window.CheckAsync(samples.Files(outcomes));
        source.Empty = true;
        Invoke(window.CheckAgain);
        await Idle(window);
        Assert.Contains(RecordingLog.PathOf(1), Assert.Single(messages));
        Assert.Equal("check", Assert.Single(log.Entries).Action);
        Assert.Equal("Stopped: something went wrong.", window.StatusText);
        Assert.False(window.IsChecking);
        Assert.True(window.CheckAgain.IsEnabled);
    });

    /// <summary>The same error on a first check, the path a drop and Open files take.</summary>
    [Fact]
    public void AnErrorAfterAFirstCheckIsLoggedShownAndTheWindowStaysUsable() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var log = new RecordingLog();
        var messages = new List<string>();
        var source = new ShrinkingSource(outcomes) { Empty = true };
        var window = Window(source, log, messages);
        await window.CheckAsync(samples.Files(outcomes));
        Assert.Contains(RecordingLog.PathOf(1), Assert.Single(messages));
        Assert.Equal("check", Assert.Single(log.Entries).Action);
        Assert.Equal("Stopped: something went wrong.", window.StatusText);
        Assert.False(window.IsChecking);
        // Nothing is listed, so Check again stays off; a check that works lists the files and turns it on.
        Assert.False(window.CheckAgain.IsEnabled);
        source.Empty = false;
        await window.CheckAsync(samples.Files(outcomes));
        Assert.Single(messages);
        Assert.True(window.CheckAgain.IsEnabled);
    });

    /// <summary>
    /// A dropped folder that can't be searched is said plainly, with no crash log, and what was listed stays; before,
    /// it showed as "Something went wrong" with a log.
    /// </summary>
    [Fact]
    public void ADropOfAFolderThatCantBeSearchedSaysSoWithNoCrashLog() => Sta.Run(async () =>
    {
        using var locked = new LockedFolder();
        var outcomes = Samples.Outcomes();
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = Window(new FixedSource(outcomes), log, messages);
        await window.CheckAsync(samples.Files(outcomes));
        int listed = window.Rows.Items.Count;
        await window.CheckAsync(new[] { locked.Outer });
        Assert.Equal("The folder outer could not be searched: " + locked.Denied, Assert.Single(messages));
        Assert.Empty(log.Entries);
        Assert.Equal("Stopped: a folder could not be searched.", window.StatusText);
        Assert.False(window.IsChecking);
        Assert.Equal(listed, window.Rows.Items.Count);
        Assert.True(window.CheckAgain.IsEnabled);
    });

    [Fact]
    public void AFixPreviewThatThrowsIsLoggedShownAndTheWindowStaysUsable() => Sta.Run(async () =>
    {
        var outcomes = Samples.Hashed(Samples.Outcomes());
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = Window(new FixedSource(outcomes), log, messages, new ThrowingFixSource());
        await window.CheckAsync(samples.Files(outcomes));
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Invoke(window.Fix);
        await Idle(window);
        var message = Assert.Single(messages);
        Assert.Contains("preview boom", message);
        Assert.Equal("preview", Assert.Single(log.Entries).Action);
        Assert.False(window.IsChecking);
        Assert.True(window.Fix.IsEnabled);
    });

    [Fact]
    public void AFileThatHitsAnUnexpectedErrorShowsItsRowAndItsLog() => Sta.Run(async () =>
    {
        string good = Path.Combine(samples.Folder, "good.flver"), bad = Path.Combine(samples.Folder, "bad.flver");
        FixWindowTests.WriteFlver(good);
        FixWindowTests.WriteFlver(bad);
        // The test fault makes bad.flver's check throw, as a fault in the tool would (the data guards leave no real data
        // that does); it flows into the window's background run.
        Guard.FaultFile.Value = "bad.flver";
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = Window(new FlverResultSource(), log, messages);
        await window.CheckAsync(new[] { samples.Folder });
        var badRow = Assert.Single(window.Rows.Items, r => r.Row.File == "bad.flver");
        Assert.Equal("could not be checked: something went wrong", badRow.Detail);
        Assert.Contains(window.Rows.Items, r => r.Row.File == "good.flver" && r.Row.Result != null);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(("check", "bad.flver"), (entry.Action, entry.File));
        var message = Assert.Single(messages);
        Assert.Contains("bad.flver", message);
        Assert.Contains(RecordingLog.PathOf(1), message);
    });

    [Fact]
    public void TheDispatcherHandlerLogsShowsAndKeepsTheDispatcherRunning() => Sta.Run(async () =>
    {
        var log = new RecordingLog();
        var messages = new List<string>();
        var dispatcher = Dispatcher.CurrentDispatcher;
        CrashHandler.AttachDispatcher(dispatcher, log, () => English, messages.Add);
        bool secondRan = false;
        await dispatcher.BeginInvoke(() => throw new InvalidOperationException("window boom")).Task.ContinueWith(_ => { });
        await dispatcher.BeginInvoke(() => secondRan = true);
        Assert.True(secondRan);
        Assert.Contains("window boom", Assert.Single(messages));
        Assert.Equal("window", Assert.Single(log.Entries).Action);
    });
}

/// <summary>A crash log that records what it is given, and says each log went to log-N.log.</summary>
sealed class RecordingLog : ICrashLog
{
    public List<(string Action, string? File, Exception Error)> Entries { get; } = new();

    public static string PathOf(int n) => $"log-{n}.log";

    public LogWrite Write(string action, string? file, Exception error)
    {
        Entries.Add((action, file, error));
        return new(PathOf(Entries.Count), null);
    }
}

/// <summary>Gives the outcomes, then throws once <see cref="Throw"/> is set.</summary>
sealed class ThrowingSource(IReadOnlyList<ResultsJson.FileOutcome> outcomes) : IResultSource
{
    readonly FixedSource inner = new(outcomes);

    public bool Throw { get; set; }

    public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token) =>
        Throw ? Task.Run(Fail<IReadOnlyList<ResultsJson.FileOutcome>>("boom"), token) : inner.CheckAsync(files, progress, token);

    internal static Func<T> Fail<T>(string message) => () => throw new InvalidOperationException(message);
}

/// <summary>Gives the outcomes, or an empty list once <see cref="Empty"/> is set, so what comes after the run fails.</summary>
sealed class ShrinkingSource(IReadOnlyList<ResultsJson.FileOutcome> outcomes) : IResultSource
{
    readonly FixedSource inner = new(outcomes);

    public bool Empty { get; set; }

    public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token) =>
        Empty ? Task.FromResult<IReadOnlyList<ResultsJson.FileOutcome>>(Array.Empty<ResultsJson.FileOutcome>()) : inner.CheckAsync(files, progress, token);
}

/// <summary>A fix source whose preview throws.</summary>
sealed class ThrowingFixSource : IFixSource
{
    public Task<IReadOnlyList<FileFixReport>> PreviewAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
        Task.Run(ThrowingSource.Fail<IReadOnlyList<FileFixReport>>("preview boom"), token);

    public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
        throw new InvalidOperationException("not reached");
}
