using System.IO;
using System.Globalization;
using System.Windows;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The main window's check run: in the background, with a status line and a Cancel button. FLVER files go to the FLVER
/// tab, normal maps to the Normal maps tab (MainWindow.Maps.cs), found as ercc finds them.
/// </summary>
internal partial class MainWindow
{
    // One outcome per checked file, by full path; checking a file again replaces its outcome.
    readonly List<(string Path, ResultsJson.FileOutcome Outcome)> checkedFiles = new();
    CancellationTokenSource? running;
    SlowFileStatus? slow;
    Func<CultureInfo, string>? statusText;
    bool busy;

    /// <summary>The clock the slow-file notice times files with. Tests give one they move by hand.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The slow-file notice, made on first use (after <see cref="Clock"/> is set).</summary>
    SlowFileStatus Slow => slow ??= new SlowFileStatus(Clock, Dispatcher, ShowStatus);

    /// <summary>Whether the slow-file timer runs; it runs only while a check or fix runs.</summary>
    internal bool SlowFileTimerRunning => slow?.Running ?? false;

    /// <summary>Whether a check is running (from finding the files to the last result).</summary>
    internal bool IsChecking => busy;

    /// <summary>The paths of the files in the FLVER list.</summary>
    internal IReadOnlyList<string> ListedFiles => checkedFiles.Select(f => f.Path).ToList();

    /// <summary>
    /// Checks what is named, as ercc does (<see cref="InputFiles.Split"/>): the .flver files named or found under the
    /// folders, and the normal maps named or found under them (<see cref="FileDiscovery.NormalMapFiles"/>: a folder gives
    /// its <c>*_n.dds</c>). Other files in a folder are left out; other files named directly get one message naming
    /// them, before the check starts. A check that adds only one kind shows that kind's tab. While a check runs, a new
    /// one isn't started.
    /// </summary>
    internal async Task CheckAsync(IEnumerable<string> inputs)
    {
        if (busy)
            return;
        await Busy(async () =>
        {
            var named = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            var (flver, maps, unsupported) = await Task.Run(() =>
            {
                var kinds = InputFiles.Split(named);
                return (FileDiscovery.FlverFiles(kinds.Flver), FileDiscovery.NormalMapFiles(kinds.Maps),
                    kinds.Unsupported.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            });
            if (unsupported.Count > 0)
                ShowMessage(Strings.Fill(Strings.Get("gui.not_supported", culture), new Dictionary<string, object>
                {
                    ["list"] = FileListText(unsupported.Select(p => Path.GetFileName(p)).ToList()),
                    ["reason"] = Strings.Get("files.not_supported", culture),
                }));
            if (flver.Count == 0 && maps.Count == 0)
            {
                SetStatus(c => Strings.Get("cli.no_check_files", c));
                return;
            }
            if (await RunAndShow(flver, maps, withSources: false) && (flver.Count == 0) != (maps.Count == 0))
                ShowTab(flver.Count == 0 ? 1 : 0);
        });
    }

    /// <summary>
    /// Checks every listed file again, and each map's source image. Files that no longer exist are taken off the lists
    /// first, a source image that no longer exists is taken off its map, and the status line says how many; a source goes
    /// with its map, uncounted.
    /// </summary>
    internal async Task RecheckAsync()
    {
        if (busy || checkedFiles.Count + checkedMaps.Count == 0)
            return;
        int removed = checkedFiles.RemoveAll(f => !File.Exists(f.Path)) + checkedMaps.RemoveAll(f => !File.Exists(f.Path));
        foreach (var dds in sources.Where(s => !File.Exists(s.Value.Path)).Select(s => s.Key).ToList())
        {
            sources.Remove(dds);
            removed++;
        }
        foreach (var dds in sources.Keys.Where(d => !checkedMaps.Any(m => SamePath(m.Path, d))).ToList())
            sources.Remove(dds);
        if (removed > 0)
        {
            ShowRows();
            ShowMapRows();
        }
        var flver = checkedFiles.Select(f => f.Path).ToList();
        var maps = checkedMaps.Select(f => f.Path).ToList();
        if (flver.Count + maps.Count > 0)
            await Busy(() => RunAndShow(flver, maps, withSources: true));
        ShowCheckAgain();
        if (removed == 0)
            return;
        var after = statusText;
        bool any = flver.Count + maps.Count > 0;
        SetStatus(c => Strings.Fill(Strings.Get("gui.status.removed", c), new Dictionary<string, object>
        {
            ["summary"] = any && after != null ? after(c) : Summary(c),
            ["removed"] = (double)removed,
        }));
    }

    /// <summary>
    /// Runs <paramref name="work"/> as a check: Check again and Fix selected off, the bar running until it ends. An
    /// unexpected error in it is logged and shown, since the callers start it without awaiting it. A folder that can't
    /// be searched is said plainly, with no crash log; what was listed stays listed.
    /// </summary>
    async Task Busy(Func<Task> work)
    {
        busy = true;
        ShowCheckAgain();
        // While the files are being found, the bar has no end yet.
        RunProgress.IsIndeterminate = true;
        RunProgress.Visibility = Visibility.Visible;
        SetStatus(c => Strings.Get("gui.status.finding", c));
        try
        {
            await work();
        }
        catch (FolderSearchException e)
        {
            SetStatus(c => Strings.Get("gui.status.search_stopped", c));
            ShowMessage(e.Line("gui.folder_unsearchable", culture));
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            ShowCrash("check", e);
        }
        finally
        {
            busy = false;
            RunProgress.Visibility = Visibility.Collapsed;
            ShowCheckAgain();
        }
    }

    /// <summary>
    /// Checks the FLVER files and the maps, puts their outcomes in the lists (and, with <paramref name="withSources"/>,
    /// checks each source image again too), and shows them; false when the run was cancelled or failed.
    /// </summary>
    async Task<bool> RunAndShow(List<string> flver, List<string> maps, bool withSources)
    {
        var mapRun = maps.Concat(withSources ? sources.Values.Select(s => s.Path) : Enumerable.Empty<string>())
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = await CheckFiles(flver, mapRun);
        if (result is not { } done)
            return false;
        Merge(checkedFiles, flver, done.Flver);
        var byPath = mapRun.Zip(done.Maps).ToDictionary(p => p.First, p => p.Second, StringComparer.OrdinalIgnoreCase);
        Merge(checkedMaps, maps, maps.Select(m => byPath[Path.GetFullPath(m)]).ToList());
        if (withSources)
            foreach (var dds in sources.Keys.ToList())
                sources[dds] = (sources[dds].Path, byPath[sources[dds].Path]);
        ShowRows();
        ShowMapRows();
        SetStatus(Summary);
        ShowCrashedFiles(flver.Select(Path.GetFullPath).Zip(done.Flver).Concat(mapRun.Zip(done.Maps)));
        return true;
    }

    /// <summary>
    /// Checks FLVER files with the window's source, then maps with <see cref="MapSource"/>, as one run: one progress bar,
    /// the slow-file notice, and Cancel, after which nothing changes. Null when cancelled or failed unexpectedly (the lists
    /// keep what they showed before; the window stays usable).
    /// </summary>
    async Task<(IReadOnlyList<ResultsJson.FileOutcome> Flver, IReadOnlyList<ResultsJson.FileOutcome> Maps)?> CheckFiles(
        IReadOnlyList<string> flver, IReadOnlyList<string> maps)
    {
        var files = flver.Concat(maps).ToList();
        running = new CancellationTokenSource();
        var token = running.Token;
        CancelButton.Visibility = Visibility.Visible;
        RunProgress.IsIndeterminate = false;
        RunProgress.Minimum = 0;
        RunProgress.Maximum = files.Count;
        RunProgress.Value = 0;
        // The sources check the files in order, so the file in hand is the one after the last done.
        Slow.Next(files[0]);
        SetStatus(c => Checked(c, 0, files.Count) + Slow.Suffix(c));
        Progress<int> From(int offset) => new(done =>
        {
            if (running == null || token.IsCancellationRequested)
                return;
            done += offset;
            RunProgress.Value = done;
            if (done < files.Count)
                Slow.Next(files[done]);
            SetStatus(c => Checked(c, done, files.Count) + Slow.Suffix(c));
        });
        try
        {
            var flverOutcomes = flver.Count > 0 ? await source.CheckAsync(flver, From(0), token) : Array.Empty<ResultsJson.FileOutcome>();
            var mapOutcomes = maps.Count > 0 ? await MapSource.CheckAsync(maps, From(flver.Count), token) : Array.Empty<ResultsJson.FileOutcome>();
            return (flverOutcomes, mapOutcomes);
        }
        catch (OperationCanceledException)
        {
            SetStatus(c => Strings.Get("gui.status.cancelled", c));
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            ShowCrash("check", e);
        }
        finally
        {
            Slow.Stop();
            running.Dispose();
            running = null;
            CancelButton.Visibility = Visibility.Collapsed;
        }
        return null;
    }

    /// <summary>
    /// Stops the running check or fix after the file in hand (a file is never stopped halfway); the status line says
    /// so until the run ends. A check's lists keep what they showed before.
    /// </summary>
    internal void CancelCheck()
    {
        if (running == null || running.IsCancellationRequested)
            return;
        running.Cancel();
        SetStatus(c => Strings.Get("gui.status.stopping", c));
    }

    void ShowRows() => FlverList.Show(checkedFiles.Select(f => (f.Path, f.Outcome)));

    /// <summary>
    /// Check again, Fix selected, Pick source image... and Remove highlighted files follow whether a check or fix is
    /// running.
    /// </summary>
    void ShowCheckAgain()
    {
        CheckAgainButton.IsEnabled = !busy && checkedFiles.Count + checkedMaps.Count > 0;
        FlverList.CanRemove = MapList.CanRemove = !busy;
        ShowFixButton();
        ShowPickSource();
        ShowPreviewState();
    }

    /// <summary>Puts each file's outcome in <paramref name="list"/>: replacing the entry with its full path, or adding one.</summary>
    static void Merge(List<(string Path, ResultsJson.FileOutcome Outcome)> list, IReadOnlyList<string> files, IReadOnlyList<ResultsJson.FileOutcome> outcomes)
    {
        for (int i = 0; i < files.Count; i++)
        {
            string path = Path.GetFullPath(files[i]);
            int at = list.FindIndex(f => SamePath(f.Path, path));
            if (at >= 0)
                list[at] = (path, outcomes[i]);
            else
                list.Add((path, outcomes[i]));
        }
    }

    static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>File names for a message, one per line: the first ten, then how many more.</summary>
    string FileListText(IReadOnlyList<string> names)
    {
        const int Shown = 10;
        var lines = names.Take(Shown).ToList();
        if (names.Count > Shown)
            lines.Add(Strings.Fill(Strings.Get("gui.list.more", culture), new Dictionary<string, object> { ["count"] = (double)(names.Count - Shown) }));
        return string.Join("\n", lines);
    }

    static string Checked(CultureInfo c, int done, int files) =>
        Strings.Fill(Strings.Get("gui.status.checking", c), new Dictionary<string, object> { ["done"] = (double)done, ["files"] = (double)files });

    /// <summary>Both tabs' files (a map's source image counts as a file) and their rows, by result.</summary>
    string Summary(CultureInfo c)
    {
        var outcomes = checkedFiles.Select(f => f.Outcome).Concat(checkedMaps.Select(f => f.Outcome)).Concat(sources.Values.Select(s => s.Outcome)).ToList();
        var all = outcomes.SelectMany(o => o.Results).ToList();
        return Strings.Fill(Strings.Get("cli.summary", c), new Dictionary<string, object>
        {
            ["files"] = (double)outcomes.Count,
            ["pass"] = (double)all.Count(r => r.Verdict == Verdict.Pass),
            ["review"] = (double)all.Count(r => r.Verdict == Verdict.Review),
            ["fail"] = (double)all.Count(r => r.Verdict == Verdict.Fail),
            ["inconclusive"] = (double)all.Count(r => r.Verdict == Verdict.Inconclusive),
            ["errors"] = (double)outcomes.Count(o => o.ReadError != null),
        });
    }

    void SetStatus(Func<CultureInfo, string> text)
    {
        statusText = text;
        ShowStatus();
    }

    void ShowStatus() => StatusLine.Text = statusText?.Invoke(culture) ?? "";
}
