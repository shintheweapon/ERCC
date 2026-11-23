using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The Normal maps tab's Fix selected (5c part 4): the ticks become map fix requests (a tick on a DDS or on its source
/// image brings the pair in), the headers are read away from the window's thread, <see cref="MapFixDialog"/> asks
/// everything at once, and the maps are fixed with backups; the fixed files' rows then show their check after the fix,
/// wherever they are listed.
/// </summary>
internal partial class MainWindow
{
    IMapFixSource? mapFixes;

    /// <summary>Where map headers are read and maps fixed: by default on the disk with texconv from the settings in force. Tests give their own.</summary>
    internal IMapFixSource MapFixes
    {
        get => mapFixes ??= new DiskMapFixes(() => settings, MakeTexconv);
        init => mapFixes = value;
    }

    /// <summary>The Normal maps tab's Fix selected, in its list's Actions.</summary>
    internal readonly Button MapFixButton = new() { IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };

    /// <summary>Raised when the map Fix dialog has loaded, so a test can answer it as a user would.</summary>
    internal event Action<MapFixDialog>? MapFixDialogOpened;

    /// <summary>The run a click on the map tab's Fix selected started, so a test can wait for it.</summary>
    internal Task? LastMapFix { get; private set; }

    void SetUpMapFix(StackPanel actions)
    {
        Localized("gui.fix", s => MapFixButton.Content = s);
        MapFixButton.Click += (_, _) => LastMapFix = MapFixSelectedAsync();
        actions.Children.Add(MapFixButton);
        MapList.TicksChanged += (_, _) => ShowMapFixButton();
    }

    /// <summary>Fix selected and Save selected as DDS on the Normal maps tab are there to click when a row is ticked, nothing runs, and texconv is set.</summary>
    void ShowMapFixButton() =>
        MapFixButton.IsEnabled = SaveDdsButton.IsEnabled = !busy && MapList.Rows.TickedCount > 0 && TexconvBand.Visibility != Visibility.Visible;

    /// <summary>
    /// The ticked maps as requests with no yes given, in list order. A DDS with a source comes in when a row of either
    /// file is ticked (on the DDS, under it, or on the image listed on its own), with the image's ticks from both places.
    /// An image that is the source of a pair in this click goes with the pair; one image under two ticked pairs goes
    /// with the first, and the second waits for the next click (its reason says so).
    /// </summary>
    List<MapFixItem> MapFixItems()
    {
        var none = Array.Empty<CheckResult>();
        var ticked = MapList.Rows.TickedMaps.ToDictionary(t => t.Group.Path, t => (t.Own, t.Source), StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<CheckResult> Own(string path) => ticked.TryGetValue(path, out var t) ? t.Own : none;
        IReadOnlyList<CheckResult> Under(string path) => ticked.TryGetValue(path, out var t) ? t.Source : none;
        bool Usable(ResultsJson.FileOutcome o) => o.ReadError == null && o.ContentHash != null;

        // The pairs this click brings in, by DDS; an image found in one is fixed with it.
        var pairs = checkedMaps.Where(m => Usable(m.Outcome) && !MapFixRunner.IsImage(m.Path)
                && sources.TryGetValue(m.Path, out var s) && Usable(s.Outcome)
                && Own(m.Path).Count + Under(m.Path).Count + Own(s.Path).Count > 0)
            .Select(m => m.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inPairs = pairs.Select(d => sources[d].Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<MapFixItem>();
        foreach (var (path, outcome) in checkedMaps)
        {
            if (!Usable(outcome))
                continue;
            if (pairs.Contains(path))
            {
                var source = sources[path];
                var request = new MapFixRequest(path, outcome.ContentHash!, outcome.Results, MapFixChoice.Split(Own(path), confirmLayout: true).Chosen)
                {
                    Source = new MapFixSource(source.Path, source.Outcome.ContentHash!, source.Outcome.Results,
                        MapFixChoice.Split(Under(path).Concat(Own(source.Path)), confirmLayout: true).Chosen),
                };
                if (claimed.TryGetValue(source.Path, out var first))
                    items.Add(new MapFixItem(request, null, Strings.Fill(Strings.Get("gui.mapfix.reason.claimed", culture),
                        new Dictionary<string, object> { ["dds"] = MapList.Rows.LabelOf(first) })));
                else
                {
                    claimed[source.Path] = path;
                    items.Add(new MapFixItem(request, null));
                }
            }
            else if (Own(path).Count > 0 && !inPairs.Contains(path))
                items.Add(new MapFixItem(new MapFixRequest(path, outcome.ContentHash!, outcome.Results,
                    MapFixChoice.Split(Own(path), confirmLayout: true).Chosen), null));
        }
        return items;
    }

    /// <summary>Asks in the dialog, then fixes the maps it confirms; "Don't show this again" is saved on Fix.</summary>
    internal async Task MapFixSelectedAsync()
    {
        if (busy)
            return;
        var items = MapFixItems();
        if (items.Count == 0)
            return;
        busy = true;
        ShowCheckAgain();
        string stage = "preview";
        try
        {
            var toRead = items.Where(i => i.Reason == null).ToList();
            var headers = await MapFixes.HeadersAsync(toRead.Select(i => i.Request).ToList());
            var byRequest = toRead.Zip(headers).ToDictionary(p => p.First, p => p.Second);
            items = items.Select(i => i.Reason == null ? i with { Headers = byRequest[i] } : i).ToList();
            var dialog = new MapFixDialog(items, settings, MapList.Rows.Labels, culture, system());
            if (IsVisible)
                dialog.Owner = this;
            dialog.Loaded += (_, _) => MapFixDialogOpened?.Invoke(dialog);
            if (dialog.ShowDialog() != true)
            {
                SetStatus(c => Strings.Get("gui.status.fix_cancelled", c));
                return;
            }
            if (dialog.DontShowDds || dialog.DontShowLarge)
                SaveSettings(settings with
                {
                    WarnBeforeDdsReencode = settings.WarnBeforeDdsReencode && !dialog.DontShowDds,
                    WarnBeforeLargeBc7 = settings.WarnBeforeLargeBc7 && !dialog.DontShowLarge,
                });
            var confirmed = dialog.Confirmed;
            stage = "fix";
            var reports = await Step(confirmed.Select(r => r.Path).ToList(), "gui.status.fixing", (p, t) => MapFixes.FixAsync(confirmed, p, t))
                ?? Array.Empty<FileFixReport>();
            ShowMapFixed(reports);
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

    /// <summary>Saves and applies settings changed from a dialog; a file that can't be written is said, as Settings says it.</summary>
    void SaveSettings(AppSettings changed)
    {
        try
        {
            changed.Save(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage(Strings.Fill(Strings.Get("gui.settings_not_saved", culture), new Dictionary<string, object> { ["message"] = ex.Message }));
        }
        ApplySettings(changed);
    }

    /// <summary>
    /// The fixed files' rows show their check after the fix wherever they are listed (as a map, and as every DDS's source
    /// that is that image); the status line and a message say what happened.
    /// </summary>
    void ShowMapFixed(IReadOnlyList<FileFixReport> reports)
    {
        foreach (var report in reports.Where(r => r.After != null))
        {
            string path = Path.GetFullPath(report.Path);
            int at = checkedMaps.FindIndex(m => SamePath(m.Path, path));
            if (at >= 0)
                checkedMaps[at] = (path, report.After!);
            foreach (var dds in sources.Where(s => SamePath(s.Value.Path, path)).Select(s => s.Key).ToList())
                sources[dds] = (path, report.After!);
        }
        ShowMapRows();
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
                ["check"] = LabelOf(Path.GetFullPath(r.Path)),
                ["text"] = (r.Kind == DiskMapFixes.NoTexconv ? Strings.Get("gui.mapfix.no_texconv", culture) : Strings.Get($"fix.kind.{r.Kind}", culture))
                    + (CrashDetails(r) is { } details ? $"\n  {details}" : ""),
            })));
            ShowMessage(Strings.Fill(Strings.Get("gui.fix.not_fixed", culture), new Dictionary<string, object> { ["list"] = list }));
        }
        ShowSetAside(reports, LabelOf);
    }
}
