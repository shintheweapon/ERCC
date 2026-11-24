using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using ERConventionChecker.Core.Settings;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4d4 in the window: 20 rounds of a check, Check again, Settings opened and closed, Fix selected on both tabs and Save selected as DDS through their
/// dialog (cancelled, and every fifth round confirmed on fresh copies), and the lit preview opened and closed, give back what they take. Every closed dialog
/// and a closed main window are collected, and the heap stays within a set limit. Handles: WPF itself keeps about five
/// for every window shown and closed in these tests, a plain Window as much as the app's dialogs, so the rounds may keep
/// as many as the same number of plain windows does, and only a few more.
/// </summary>
public sealed class WindowLeakTests(ITestOutputHelper log) : IDisposable
{
    const long HeapGrowth = 20L << 20;
    const int HandleGrowth = 20;

    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    /// <summary>
    /// A fresh folder of small FLVER files, their winding reversed, so each has a fix to make, and a normal map, which
    /// the Normal maps tab lists with made-up rows (<see cref="NamedMaps"/>) and fixes through a made-up fix source
    /// (5c part 4). The names differ from round to round: the lists hold every round's files.
    /// </summary>
    string Files(int round)
    {
        string folder = Directory.CreateDirectory(Path.Combine(samples.Folder, $"round{round:D2}")).FullName;
        for (int i = 0; i < 5; i++)
            FixWindowTests.WriteFlver(Path.Combine(folder, $"r{round:D2}_part{i}.flver"));
        File.WriteAllBytes(Path.Combine(folder, $"r{round:D2}_map_n.dds"), Array.Empty<byte>());
        return folder;
    }

    static async Task<(long Heap, int Handles)> Measure()
    {
        // Let the dispatcher finish closing windows, let go of UI Automation's references, then collect what nothing
        // holds.
        for (int i = 0; i < 3; i++)
        {
            await Task.Delay(50);
            Sta.Settle(DispatcherPriority.ContextIdle);
            AutomationHolds.Release();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return (GC.GetTotalMemory(true), process.HandleCount);
    }

    /// <summary>The handles that showing and closing <paramref name="count"/> plain WPF windows keeps.</summary>
    static async Task<int> PlainWindowHandles(int count)
    {
        var before = await Measure();
        for (int i = 0; i < count; i++)
        {
            var plain = new System.Windows.Window { Width = 200, Height = 100 };
            plain.Loaded += (_, _) => plain.Dispatcher.BeginInvoke(() => plain.Close(), DispatcherPriority.ApplicationIdle);
            plain.ShowDialog();
        }
        return (await Measure()).Handles - before.Handles;
    }

    /// <summary>One round in <paramref name="window"/>; the dialogs it opened are added to <paramref name="dialogs"/>.</summary>
    static async Task Round(MainWindow window, string folder, bool confirm, List<WeakReference> dialogs)
    {
        await window.CheckAsync(new[] { folder });
        await window.RecheckAsync();
        void Settings(SettingsWindow dialog)
        {
            window.SettingsOpened -= Settings;
            dialogs.Add(new WeakReference(dialog));
            dialog.Dispatcher.BeginInvoke(() => Invoke(dialog.CancelButton), DispatcherPriority.ApplicationIdle);
        }
        window.SettingsOpened += Settings;
        Invoke(window.SettingsButton);
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        void Fix(FixDialog dialog)
        {
            window.FixDialogOpened -= Fix;
            dialogs.Add(new WeakReference(dialog));
            dialog.Dispatcher.BeginInvoke(() => Invoke(confirm ? dialog.FixButtonControl : dialog.CancelButtonControl), DispatcherPriority.ApplicationIdle);
        }
        window.FixDialogOpened += Fix;
        await window.FixSelectedAsync();
        Invoke(window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        void MapFix(MapFixDialog dialog)
        {
            window.MapFixDialogOpened -= MapFix;
            dialogs.Add(new WeakReference(dialog));
            dialog.Dispatcher.BeginInvoke(() =>
            {
                Invoke(dialog.TickAllButton!);
                Invoke(confirm ? dialog.FixButtonControl : dialog.CancelButtonControl);
            }, DispatcherPriority.ApplicationIdle);
        }
        window.MapFixDialogOpened += MapFix;
        await window.MapFixSelectedAsync();
        // Save selected as DDS on the same ticks: the round's map is a DDS, so the dialog lists it as already a DDS.
        Invoke(window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        void Save(SaveDdsDialog dialog)
        {
            window.SaveDdsDialogOpened -= Save;
            dialogs.Add(new WeakReference(dialog));
            dialog.Dispatcher.BeginInvoke(() => Invoke(dialog.CancelButtonControl), DispatcherPriority.ApplicationIdle);
        }
        window.SaveDdsDialogOpened += Save;
        await window.SaveDdsSelectedAsync();
        // The lit preview (5c part 5): opened by its button on the round's map, read, and closed.
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.Last(r => r.SourceOf == null);
        Sta.Settle();
        Invoke(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        // Zoomed and moved once through its handlers (commit 2).
        window.PreviewWindow!.ZoomAt(0, new System.Windows.Point(10, 10), 2);
        window.PreviewWindow.DragBy(new System.Windows.Vector(-5, -5));
        Sta.Settle();
        dialogs.Add(new WeakReference(window.PreviewWindow!));
        window.PreviewWindow!.Close();
        Sta.Settle();
    }

    /// <summary>Made-up rows for every map, by its name: a wrong layout, so each has a fix to ask about.</summary>
    sealed class NamedMaps : IResultSource
    {
        public Task<IReadOnlyList<Core.Output.ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<Core.Output.ResultsJson.FileOutcome>>(files.Select(f => MapWindowTests.MapOutcome(Path.GetFileName(f))).ToList());
    }

    /// <summary>A fix source that reads no file: fixed headers, and every map reported written with a passing check.</summary>
    sealed class MadeUpMapFixes : IMapFixSource
    {
        public Task<IReadOnlyList<Core.Maps.MapHeaders?>> HeadersAsync(IReadOnlyList<Core.Maps.MapFixRequest> requests) =>
            Task.FromResult<IReadOnlyList<Core.Maps.MapHeaders?>>(requests.Select(_ => (Core.Maps.MapHeaders?)new Core.Maps.MapHeaders((512, 256))).ToList());

        public Task<IReadOnlyList<Core.Writing.FileFixReport>> FixAsync(IReadOnlyList<Core.Maps.MapFixRequest> requests, IProgress<int> progress, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<Core.Writing.FileFixReport>>(requests.Select(r => new Core.Writing.FileFixReport(r.Path,
                Core.Writing.FileFixStatus.Written, null, null, Array.Empty<Core.Fixes.MeshFixOutcome>(), null,
                MapWindowTests.MapOutcome(Path.GetFileName(r.Path), Core.Checks.Verdict.Pass), Array.Empty<string>())).ToList());

        public Task<IReadOnlyList<(int Width, int Height)?>> SizesAsync(IReadOnlyList<string> images) =>
            Task.FromResult<IReadOnlyList<(int Width, int Height)?>>(images.Select(_ => ((int, int)?)(512, 256)).ToList());

        public Task<IReadOnlyList<Core.Writing.FileFixReport>> SaveAsync(IReadOnlyList<Core.Maps.ToDdsRequest> requests, IProgress<int> progress, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<Core.Writing.FileFixReport>>(Array.Empty<Core.Writing.FileFixReport>());
    }

    readonly List<string> messages = new();

    /// <summary>
    /// A window with its own crash log folder and messages caught, so nothing reaches the real ones; texconv's path names
    /// a file that exists (so the map tab's Fix selected is there), and Settings asks nothing of it.
    /// </summary>
    MainWindow NewWindow()
    {
        string texconv = Path.Combine(samples.Folder, "texconv.exe");
        File.WriteAllBytes(texconv, Array.Empty<byte>());
        var window = new MainWindow(new FlverResultSource(), new AppSettings { TexconvPath = texconv }, Path.Combine(samples.Folder, "settings.json"), English,
            () => new SystemLook(false, false))
        {
            CrashLog = new Core.Diagnostics.CrashLog(Path.Combine(samples.Folder, "logs")),
            MapSource = new NamedMaps(),
            MapFixes = new MadeUpMapFixes(),
            MapPreviews = new FakePreviews(),
            TexconvVersion = _ => null,
        };
        window.ShowMessage = messages.Add;
        return window;
    }

    [Fact]
    public void TwentyRoundsGiveBackTheirWindowsMemoryAndHandles() => Sta.Run(async () =>
    {
        var dialogs = new List<WeakReference>();
        var window = NewWindow();
        await Round(window, Files(0), confirm: true, dialogs);
        var before = await Measure();
        for (int round = 1; round <= 20; round++)
            await Round(window, Files(round), confirm: round % 5 == 0, dialogs);
        var after = await Measure();
        // Five windows a round (Settings, both Fix dialogs, Save as DDS and the lit preview), 20 rounds.
        int plain = await PlainWindowHandles(100);
        log.WriteLine($"heap {before.Heap >> 10} KiB to {after.Heap >> 10} KiB, handles {before.Handles} to {after.Handles}; 100 plain windows (as many as the rounds showed) kept {plain}");
        Assert.Empty(messages);
        Assert.False(Directory.Exists(Path.Combine(samples.Folder, "logs")), "a crash log was written");
        Assert.Equal(105, dialogs.Count);
        Assert.True(dialogs.All(d => !d.IsAlive), $"{dialogs.Count(d => d.IsAlive)} of {dialogs.Count} closed dialogs are still held");
        Assert.True(after.Heap - before.Heap <= HeapGrowth, $"the heap grew from {before.Heap} to {after.Heap} bytes");
        Assert.True(after.Handles - before.Handles <= plain + HandleGrowth, $"handles grew from {before.Handles} to {after.Handles}; 100 plain windows kept {plain}");
        Assert.False(window.SlowFileTimerRunning);
        window.Close();
    });

    [Fact]
    public void AClosedMainWindowIsCollected() => Sta.Run(async () =>
    {
        var closed = await OneWindow();
        await Measure();
        Assert.False(closed.IsAlive, "the closed main window is still held");
    });

    /// <summary>A window that runs one round and is closed; only a weak reference to it leaves this method.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<WeakReference> OneWindow()
    {
        var window = NewWindow();
        window.Show();
        await Round(window, Files(99), confirm: true, new List<WeakReference>());
        window.Close();
        return new WeakReference(window);
    }

    /// <summary>
    /// A main window that is built and never shown is collected once dropped: many tests build one without showing or
    /// closing it, and a heap dump of a full window run (2026-11-24) found 17 such windows held through Windows' setting
    /// event for the rest of the run.
    /// </summary>
    [Fact]
    public void AMainWindowNeverShownIsCollected() => Sta.Run(async () =>
    {
        var dropped = NeverShown();
        await Measure();
        Assert.False(dropped.IsAlive, "the never-shown main window is still held");
    });

    /// <summary>A window that is built and dropped; only a weak reference to it leaves this method.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    WeakReference NeverShown() => new(NewWindow());
}
