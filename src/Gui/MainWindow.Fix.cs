using System.IO;
using System.Windows;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The main window's Fix selected: it previews the ticked items in the background, shows the preview in
/// <see cref="FixDialog"/>, and on Fix fixes them with backups; the fixed files' rows then show their check after the
/// fix.
/// </summary>
internal partial class MainWindow
{
    Action<string>? showMessage;

    /// <summary>Where previews and fixes run. Tests give their own.</summary>
    internal IFixSource FixSource { get; set; } = new FlverFixSource();

    /// <summary>Raised when the dialog has loaded, so a test can answer it as a user would.</summary>
    internal event Action<FixDialog>? FixDialogOpened;

    /// <summary>Shows the list of files that weren't fixed. Tests catch it instead of a message box.</summary>
    internal Action<string> ShowMessage
    {
        get => showMessage ?? (text => MessageBox.Show(this, text, Title, MessageBoxButton.OK, MessageBoxImage.Warning));
        set => showMessage = value;
    }

    /// <summary>Fix selected is there to click when a row is ticked and no check or fix is running.</summary>
    void ShowFixButton()
    {
        FixButton.IsEnabled = !busy && rows.TickedCount > 0;
        ShowMapFixButton();
    }

    void OnFixSelected(object sender, RoutedEventArgs e) => _ = FixSelectedAsync();

    /// <summary>
    /// Previews every ticked item (the Inconclusive ones and unseen-version files included, so the dialog can say what
    /// each would do), asks in the dialog, then fixes the chosen items, the Inconclusive ones ticked there, and the
    /// unseen-version files ticked there.
    /// </summary>
    internal async Task FixSelectedAsync()
    {
        if (busy)
            return;
        var files = new List<(string Path, ResultsJson.FileOutcome Outcome, FixChoiceResult Split)>();
        foreach (var (group, ticked) in rows.TickedByFile)
        {
            // A file is known by its full path, which Merge keeps one entry each for; two listed files can share a name.
            var entry = checkedFiles.FirstOrDefault(f => string.Equals(f.Path, group.Path, StringComparison.OrdinalIgnoreCase));
            if (entry.Path == null || entry.Outcome.ContentHash == null)
                continue;
            var split = FixChoice.Split(ticked, confirmInconclusive: false);
            if (split.Chosen.Count + split.SkippedInconclusive.Count > 0)
                files.Add((entry.Path, entry.Outcome, split));
        }
        if (files.Count == 0)
            return;
        var options = FixOptions.FromName(settings.SecondTangent) ?? FixOptions.Default;
        busy = true;
        ShowCheckAgain();
        string stage = "preview";
        try
        {
            // Files at a FLVER version the game's own files don't have are previewed as if confirmed, so the dialog can
            // say what each would change; it then asks about each one.
            var unseen = files.Where(f => !VersionCheck.IsSeen(f.Outcome.Version))
                .ToDictionary(f => f.Path, f => f.Outcome.Version!.Value, StringComparer.OrdinalIgnoreCase);
            var previewRequests = files.Select(f => new FixRequest(f.Path, f.Outcome.ContentHash!,
                f.Split.Chosen.Concat(f.Split.SkippedInconclusive.Select(r => (r.Mesh, r.CheckId))).ToList())
                { ConfirmVersion = unseen.ContainsKey(f.Path) }).ToList();
            var preview = await Step(previewRequests.Select(r => r.Path).ToList(), "gui.status.previewing", (p, t) => FixSource.PreviewAsync(previewRequests, options, p, t));
            if (preview == null)
            {
                SetStatus(c => Strings.Get("gui.status.fix_cancelled", c));
                return;
            }
            var asked = files.SelectMany(f => f.Split.SkippedInconclusive.Select(r => (f.Path, r))).ToList();
            var dialog = new FixDialog(new FixPreview(preview, asked, unseen, rows.Labels), settings, culture, system());
            // A window can own a dialog only once it is shown (tests build windows they never show).
            if (IsVisible)
                dialog.Owner = this;
            dialog.Loaded += (_, _) => FixDialogOpened?.Invoke(dialog);
            if (dialog.ShowDialog() != true)
            {
                SetStatus(c => Strings.Get("gui.status.fix_cancelled", c));
                return;
            }
            var confirmed = dialog.ConfirmedInconclusive;
            // An unseen-version file goes only when its tick is on, as an Inconclusive item does.
            var versions = dialog.ConfirmedVersionFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fixRequests = files.Where(f => !unseen.ContainsKey(f.Path) || versions.Contains(f.Path))
                .Select(f => new FixRequest(f.Path, f.Outcome.ContentHash!, f.Split.Chosen
                    .Concat(confirmed.Where(c => string.Equals(c.Path, f.Path, StringComparison.OrdinalIgnoreCase)).Select(c => (c.Mesh, c.CheckId)))
                    .ToList()) { ConfirmVersion = versions.Contains(f.Path) })
                .Where(r => r.Chosen.Count > 0).ToList();
            stage = "fix";
            var reports = await Step(fixRequests.Select(r => r.Path).ToList(), "gui.status.fixing", (p, t) => FixSource.FixAsync(fixRequests, options, p, t))
                ?? Array.Empty<FileFixReport>();
            ShowFixed(reports);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            ShowCrash(stage, e);
        }
        finally
        {
            busy = false;
            ShowCheckAgain();
        }
    }

    /// <summary>The fixed files' rows show their check after the fix; the status line and a message say what happened.</summary>
    void ShowFixed(IReadOnlyList<FileFixReport> reports)
    {
        foreach (var report in reports.Where(r => r.After != null))
        {
            string path = Path.GetFullPath(report.Path);
            int at = checkedFiles.FindIndex(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
                checkedFiles[at] = (path, report.After!);
        }
        ShowRows();
        int written = reports.Count(r => r.Status == FileFixStatus.Written);
        var notFixed = reports.Where(r => r.Status is FileFixStatus.Refused or FileFixStatus.Failed).ToList();
        SetStatus(c => Strings.Fill(Strings.Get("gui.status.fixed", c), new Dictionary<string, object>
        {
            ["fixed"] = (double)written,
            ["not_fixed"] = (double)notFixed.Count,
        }));
        if (notFixed.Count > 0)
        {
            string list = string.Join("\n", notFixed.Select(r => Strings.Fill(Strings.Get("gui.fix.item", culture), new Dictionary<string, object>
            {
                ["check"] = rows.LabelOf(r.Path),
                ["text"] = Strings.Get($"fix.kind.{r.Kind}", culture) + (CrashDetails(r) is { } details ? $"\n  {details}" : ""),
            })));
            ShowMessage(Strings.Fill(Strings.Get("gui.fix.not_fixed", culture), new Dictionary<string, object> { ["list"] = list }));
        }
        ShowSetAside(reports, rows.LabelOf);
    }

    /// <summary>
    /// A message naming each file whose fix or save kept another program's version beside it, saved in the instant
    /// before the swap (2026-11-23 review, bug N); nothing when there is none. Used after Fix selected on both tabs and
    /// after Save selected as DDS.
    /// </summary>
    void ShowSetAside(IReadOnlyList<FileFixReport> reports, Func<string, string> labelOf)
    {
        var setAside = reports.Where(r => r.SetAside != null).ToList();
        if (setAside.Count == 0)
            return;
        string list = string.Join("\n", setAside.Select(r => Strings.Fill(Strings.Get("gui.fix.item", culture), new Dictionary<string, object>
        {
            ["check"] = labelOf(Path.GetFullPath(r.Path)),
            ["text"] = Path.GetFileName(r.SetAside!),
        })));
        ShowMessage(Strings.Fill(Strings.Get("gui.fix.set_aside", culture), new Dictionary<string, object> { ["list"] = list }));
    }

    /// <summary>
    /// Runs one step (a preview or a fix, of either tab) over files in the given order, with the progress bar and Cancel,
    /// as a check runs; null when a preview is cancelled.
    /// </summary>
    async Task<IReadOnlyList<FileFixReport>?> Step(IReadOnlyList<string> requests, string statusKey,
        Func<IProgress<int>, CancellationToken, Task<IReadOnlyList<FileFixReport>>> step)
    {
        running = new CancellationTokenSource();
        var token = running.Token;
        CancelButton.Visibility = Visibility.Visible;
        RunProgress.IsIndeterminate = false;
        RunProgress.Minimum = 0;
        RunProgress.Maximum = Math.Max(1, requests.Count);
        RunProgress.Value = 0;
        RunProgress.Visibility = Visibility.Visible;
        string Status(System.Globalization.CultureInfo c, int done) => Strings.Fill(Strings.Get(statusKey, c),
            new Dictionary<string, object> { ["done"] = (double)done, ["files"] = (double)requests.Count });
        if (requests.Count > 0)
            Slow.Next(requests[0]);
        SetStatus(c => Status(c, 0) + Slow.Suffix(c));
        var progress = new Progress<int>(done =>
        {
            if (running == null || token.IsCancellationRequested)
                return;
            RunProgress.Value = done;
            if (done < requests.Count)
                Slow.Next(requests[done]);
            SetStatus(c => Status(c, done) + Slow.Suffix(c));
        });
        try
        {
            return await step(progress, token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            Slow.Stop();
            running.Dispose();
            running = null;
            CancelButton.Visibility = Visibility.Collapsed;
            RunProgress.Visibility = Visibility.Collapsed;
        }
    }
}
