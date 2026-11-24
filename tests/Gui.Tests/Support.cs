using System.Runtime.ExceptionServices;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;

// The test classes run one at a time. WPF's window loading isn't safe when several threads build windows at once
// (two races, seen in this repo's runs): its cache of a type's XAML members is filled with no lock (a
// KeyNotFoundException inside the BAML reader), and the app's resource package that every window's XAML is read
// from isn't thread-safe (an ArgumentOutOfRangeException in PackagePart.GetStream). The app itself has one UI
// thread, so only the tests met them.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Runs a test body on an STA thread with a WPF dispatcher loop, so awaits come back to the window's thread. The
/// windows the body left open are closed and the dispatcher is shut down at the end.
/// </summary>
static class Sta
{
    /// <param name="limit">How long the body may take; 5 minutes unless a test over the game's files needs longer.</param>
    public static void Run(Func<Task> body, TimeSpan? limit = null)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            Task task;
            try
            {
                task = body();
            }
            catch (Exception e)
            {
                failure = e;
                dispatcher.InvokeShutdown();
                return;
            }
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(frame);
            if (task.Exception is { } e2)
                failure = e2.InnerExceptions.Count == 1 ? e2.InnerException : e2;
            CloseLeftOpen(dispatcher, ref failure);
            dispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(limit ?? TimeSpan.FromMinutes(5)))
            throw new TimeoutException("the STA test body did not finish");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>
    /// Closes every window the test left open on this thread, after its own checks: shutting the dispatcher down doesn't
    /// close them, and an open main window stays held by the app's subscriptions for the rest of the run (a heap dump,
    /// 2026-11-24). A window already closing is skipped; any other failure is reported, after the test's own.
    /// </summary>
    static void CloseLeftOpen(Dispatcher dispatcher, ref Exception? failure)
    {
        var open = PresentationSource.CurrentSources.OfType<HwndSource>()
            .Where(s => s.Dispatcher == dispatcher && !s.IsDisposed && s.RootVisual is Window).Select(s => (Window)s.RootVisual).ToList();
        foreach (var window in open)
        {
            try
            {
                if (PresentationSource.FromVisual(window) is { IsDisposed: false })
                    window.Close();
            }
            catch (InvalidOperationException)
            {
                // Closing already.
            }
            catch (Exception e)
            {
                failure ??= e;
            }
        }
    }

    public static void Run(Action body) => Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    /// <summary>Lets the dispatcher run everything queued below the given priority (layout, rendering, bindings).</summary>
    public static void Settle(DispatcherPriority priority = DispatcherPriority.ApplicationIdle) =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, priority);
}

/// <summary>
/// Tests that show windows on the screen and drive the real mouse. They run alone, after the other tests: run in
/// parallel with other test classes, a click could land on another test's window.
/// </summary>
[Xunit.CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Desktop
{
    public const string Name = "Desktop";
}

/// <summary>A result source that gives fixed outcomes, matched to the files by file name, and counts its runs.</summary>
sealed class FixedSource(IReadOnlyList<ResultsJson.FileOutcome> outcomes) : IResultSource
{
    public List<IReadOnlyList<string>> Runs { get; } = new();

    public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token)
    {
        Runs.Add(files);
        return Task.FromResult<IReadOnlyList<ResultsJson.FileOutcome>>(
            files.Select(f => outcomes.First(o => string.Equals(o.File, Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))).ToList());
    }
}

/// <summary>A result source that reports some progress, then waits until it is cancelled.</summary>
sealed class WaitingSource(int reportDone = 0) : IResultSource
{
    public TaskCompletionSource Started { get; } = new();

    public async Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token)
    {
        if (reportDone > 0)
            progress.Report(reportDone);
        Started.TrySetResult();
        await Task.Delay(Timeout.Infinite, token);
        throw new InvalidOperationException("not reached");
    }
}

/// <summary>Sample results with every verdict and confidence, and temporary .flver files to name them by.</summary>
sealed class Samples : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), $"ercc_gui_{Guid.NewGuid():N}");

    public Samples() => Directory.CreateDirectory(Folder);

    public void Dispose()
    {
        if (Directory.Exists(Folder))
            Directory.Delete(Folder, true);
    }

    /// <summary>Empty .flver files named after the outcomes, for the window to find; the fixed source never reads them.</summary>
    public string[] Files(IEnumerable<ResultsJson.FileOutcome> outcomes) => outcomes.Select(o =>
    {
        string path = Path.Combine(Folder, o.File);
        File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }).ToArray();

    static CheckResult R(string file, int mesh, string check, Verdict verdict, Confidence? confidence, string detail,
        params (string Key, double Value)[] numbers) =>
        new(file, mesh, check, verdict, confidence, $"{check}.{detail}", numbers.ToDictionary(n => n.Key, n => n.Value))
        {
            // Made-up material names, one per mesh, for the Mesh index column.
            Material = $"{Path.GetFileNameWithoutExtension(file)}_material_{mesh}",
        };

    static (string, double)[] Share(int held, int counted) => new[] { ("held", (double)held), ("counted", (double)counted), ("share", (double)held / counted) };

    /// <summary>
    /// The sample outcomes plus a file read fine with no results (no meshes), so every kind of row is there: results
    /// that can and can't be ticked, an unreadable file's row and a no-meshes note row.
    /// </summary>
    public static IReadOnlyList<ResultsJson.FileOutcome> WithAFileWithNoMeshes() => Outcomes()
        .Append(new ResultsJson.FileOutcome("sample_empty.flver", 0x2001A, Array.Empty<CheckResult>(), null)).ToList();

    /// <summary>
    /// The sample outcomes with sample_cape.flver at a FLVER version the game's own files don't have (its file row first,
    /// as a check gives it), plus a file at that version with no meshes, which has the file row only.
    /// </summary>
    public static IReadOnlyList<ResultsJson.FileOutcome> WithUnseenVersions()
    {
        static CheckResult Row(string file) => new(file, VersionCheck.FileRow, "version", Verdict.Review, Confidence.High,
            "version.unseen", new Dictionary<string, double> { ["version"] = 0x20010 });
        return Outcomes().Select(o => o.File == "sample_cape.flver"
                ? o with { Version = 0x20010, Results = o.Results.Prepend(Row(o.File)).ToList() }
                : o)
            .Append(new ResultsJson.FileOutcome("sample_odd_empty.flver", 0x20010, new[] { Row("sample_odd_empty.flver") }, null))
            .ToList();
    }

    /// <summary>The outcomes with a content hash on each readable file, as a real check gives one, so Fix selected takes them.</summary>
    public static IReadOnlyList<ResultsJson.FileOutcome> Hashed(IReadOnlyList<ResultsJson.FileOutcome> outcomes) =>
        outcomes.Select(o => o.ReadError == null ? o with { ContentHash = "sample" } : o).ToList();

    /// <summary>The sample outcomes repeated under numbered names, for a list long enough to scroll.</summary>
    public static IReadOnlyList<ResultsJson.FileOutcome> ManyOutcomes(int copies) =>
        Enumerable.Range(0, copies).SelectMany(i => Outcomes().Select(o =>
        {
            string name = $"part_{i:D2}_{o.File}";
            return o with { File = name, Results = o.Results.Select(r => r with { File = name }).ToList() };
        })).ToList();

    /// <summary>
    /// Two files with every verdict and every confidence level, and one file that can't be read. The results are not
    /// in the table's order on purpose, so the window's own ordering is tested.
    /// </summary>
    public static IReadOnlyList<ResultsJson.FileOutcome> Outcomes()
    {
        const string a = "sample_body.flver", b = "sample_cape.flver";
        var first = new[]
        {
            R(a, 0, "winding", Verdict.Fail, Confidence.High, "share", Share(6, 1210).Append(("skipped", 0)).ToArray()),
            R(a, 0, "tangent", Verdict.Fail, Confidence.High, "median", ("median", 0.02), ("counted", 4812)),
            R(a, 0, "w_rule", Verdict.Pass, Confidence.Medium, "share", Share(4624, 4812)),
            R(a, 0, "normal_w", Verdict.Pass, Confidence.High, "zero", Share(2406, 2406)),
            R(a, 0, "use_bone_weights", Verdict.Info, null, "on"),
            R(a, 0, "culling", Verdict.Info, null, "on"),
            R(a, 1, "winding", Verdict.Inconclusive, null, "none", ("skipped", 12)),
            R(a, 1, "w_rule", Verdict.Review, Confidence.Medium, "share", Share(430, 480)),
        };
        var second = new[]
        {
            R(b, 0, "cloth_w", Verdict.Fail, Confidence.Low, "share", Share(6, 24)),
            R(b, 0, "tangent", Verdict.Pass, Confidence.Low, "median", ("median", 0.91), ("counted", 24)),
            R(b, 0, "winding", Verdict.Pass, Confidence.High, "share", Share(9620, 9640).Append(("skipped", 3)).ToArray()),
            R(b, 0, "culling", Verdict.Info, null, "off"),
        };
        return new[]
        {
            new ResultsJson.FileOutcome(a, 0x2001A, first, null),
            new ResultsJson.FileOutcome(b, 0x2001A, second, null),
            new ResultsJson.FileOutcome("sample_broken.flver", null, Array.Empty<CheckResult>(), "Assertion failed: FLVER")
            {
                ReadErrorKind = Core.Flver.ReadErrorKind.NotFlver2,
            },
        };
    }
}
