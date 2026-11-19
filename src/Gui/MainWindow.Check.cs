using System.IO;
using System.Globalization;
using System.Windows;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>The main window's check run: in the background, with a status line and a Cancel button.</summary>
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

    /// <summary>The paths of the files in the list.</summary>
    internal IReadOnlyList<string> ListedFiles => checkedFiles.Select(f => f.Path).ToList();

    /// <summary>
    /// Checks the .flver files named or found under the folders named, and adds them to the list. Other files are
    /// left out. While a check runs, a new one isn't started.
    /// </summary>
    internal async Task CheckAsync(IEnumerable<string> inputs)
    {
        if (busy)
            return;
        busy = true;
        ShowCheckAgain();
        // While the files are being found, the bar has no end yet.
        RunProgress.IsIndeterminate = true;
        RunProgress.Visibility = Visibility.Visible;
        SetStatus(c => Strings.Get("gui.status.finding", c));
        try
        {
            var named = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            var files = (await Task.Run(() => FileDiscovery.FlverFiles(named)))
                .Where(p => p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase)).ToList();
            if (files.Count == 0)
                SetStatus(c => Strings.Get("cli.no_files", c));
            else
                await Run(files);
        }
        finally
        {
            busy = false;
            RunProgress.Visibility = Visibility.Collapsed;
            ShowCheckAgain();
        }
    }

    /// <summary>
    /// Checks every listed file again. Files that no longer exist are taken off the list first, and the status line
    /// says how many.
    /// </summary>
    internal async Task RecheckAsync()
    {
        if (busy || checkedFiles.Count == 0)
            return;
        int removed = checkedFiles.RemoveAll(f => !File.Exists(f.Path));
        if (removed > 0)
            ShowRows();
        var listed = checkedFiles.Select(f => f.Path).ToList();
        if (listed.Count > 0)
            await CheckAsync(listed);
        ShowCheckAgain();
        if (removed == 0)
            return;
        var after = statusText;
        SetStatus(c => Strings.Fill(Strings.Get("gui.status.removed", c), new Dictionary<string, object>
        {
            ["summary"] = listed.Count > 0 && after != null ? after(c) : Summary(c),
            ["removed"] = (double)removed,
        }));
    }

    async Task Run(List<string> files)
    {
        running = new CancellationTokenSource();
        var token = running.Token;
        CancelButton.Visibility = Visibility.Visible;
        RunProgress.IsIndeterminate = false;
        RunProgress.Minimum = 0;
        RunProgress.Maximum = files.Count;
        RunProgress.Value = 0;
        // The source checks the files in order, so the file in hand is the one after the last done.
        Slow.Next(files[0]);
        SetStatus(c => Checked(c, 0, files.Count) + Slow.Suffix(c));
        var progress = new Progress<int>(done =>
        {
            if (running == null || token.IsCancellationRequested)
                return;
            RunProgress.Value = done;
            if (done < files.Count)
                Slow.Next(files[done]);
            SetStatus(c => Checked(c, done, files.Count) + Slow.Suffix(c));
        });
        try
        {
            var outcomes = await source.CheckAsync(files, progress, token);
            Merge(files, outcomes);
            ShowRows();
            SetStatus(Summary);
            ShowCrashedFiles(files.Select(Path.GetFullPath).Zip(outcomes));
        }
        catch (OperationCanceledException)
        {
            SetStatus(c => Strings.Get("gui.status.cancelled", c));
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            // The list keeps what it showed before; the window stays usable.
            ShowCrash("check", e);
        }
        finally
        {
            Slow.Stop();
            running.Dispose();
            running = null;
            CancelButton.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Stops the running check or fix after the file in hand (a file is never stopped halfway); the status line says
    /// so until the run ends. A check's list keeps what it showed before.
    /// </summary>
    internal void CancelCheck()
    {
        if (running == null || running.IsCancellationRequested)
            return;
        running.Cancel();
        SetStatus(c => Strings.Get("gui.status.stopping", c));
    }

    void ShowRows()
    {
        rows.Show(checkedFiles.Select(f => (f.Path, f.Outcome)));
        ResultGrid.ItemsSource = rows.View;
        ShowTickCount();
        ShowFilterState();
    }

    /// <summary>Check again and Fix selected follow whether a check or fix is running.</summary>
    void ShowCheckAgain()
    {
        CheckAgainButton.IsEnabled = !busy && checkedFiles.Count > 0;
        ShowFixButton();
    }

    void Merge(IReadOnlyList<string> files, IReadOnlyList<ResultsJson.FileOutcome> outcomes)
    {
        for (int i = 0; i < files.Count; i++)
        {
            string path = Path.GetFullPath(files[i]);
            int at = checkedFiles.FindIndex(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
                checkedFiles[at] = (path, outcomes[i]);
            else
                checkedFiles.Add((path, outcomes[i]));
        }
    }

    static string Checked(CultureInfo c, int done, int files) =>
        Strings.Fill(Strings.Get("gui.status.checking", c), new Dictionary<string, object> { ["done"] = (double)done, ["files"] = (double)files });

    string Summary(CultureInfo c)
    {
        var all = checkedFiles.SelectMany(f => f.Outcome.Results).ToList();
        return Strings.Fill(Strings.Get("cli.summary", c), new Dictionary<string, object>
        {
            ["files"] = (double)checkedFiles.Count,
            ["pass"] = (double)all.Count(r => r.Verdict == Verdict.Pass),
            ["review"] = (double)all.Count(r => r.Verdict == Verdict.Review),
            ["fail"] = (double)all.Count(r => r.Verdict == Verdict.Fail),
            ["inconclusive"] = (double)all.Count(r => r.Verdict == Verdict.Inconclusive),
            ["errors"] = (double)checkedFiles.Count(f => f.Outcome.ReadError != null),
        });
    }

    void SetStatus(Func<CultureInfo, string> text)
    {
        statusText = text;
        ShowStatus();
    }

    void ShowStatus() => StatusLine.Text = statusText?.Invoke(culture) ?? "";
}
