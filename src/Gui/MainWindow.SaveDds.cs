using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The Normal maps tab's Save selected as DDS (5c part 4): each ticked image, listed on its own or shown as a source
/// under a DDS, is saved beside it as <c>&lt;image name&gt;.dds</c> (<see cref="MapToDds"/>), after
/// <see cref="SaveDdsDialog"/> asks its questions. A ticked DDS is "already a DDS"; two images naming one DDS: the later
/// in list order is refused (ercc refuses the later in sorted order). Each new DDS is then listed with its check, and
/// its image as its source (the user's choice).
/// </summary>
internal partial class MainWindow
{
    /// <summary>The Normal maps tab's Save selected as DDS, in its list's Actions.</summary>
    internal readonly Button SaveDdsButton = new() { IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };

    /// <summary>Raised when the Save as DDS dialog has loaded, so a test can answer it as a user would.</summary>
    internal event Action<SaveDdsDialog>? SaveDdsDialogOpened;

    /// <summary>The run a click on Save selected as DDS started, so a test can wait for it.</summary>
    internal Task? LastSave { get; private set; }

    void SetUpSaveDds(StackPanel actions)
    {
        Localized("gui.save_dds", s => SaveDdsButton.Content = s);
        SaveDdsButton.Click += (_, _) => LastSave = SaveDdsSelectedAsync();
        actions.Children.Add(SaveDdsButton);
    }

    /// <summary>
    /// The ticked images in list order, each once by full path, with their outcomes; and the ticked DDS files, which are
    /// already DDS files.
    /// </summary>
    (List<(string Path, ResultsJson.FileOutcome Outcome)> Images, List<(string Path, ResultsJson.FileOutcome Outcome)> Dds) TickedForSave()
    {
        var images = new List<(string Path, ResultsJson.FileOutcome Outcome)>();
        var dds = new List<(string Path, ResultsJson.FileOutcome Outcome)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (group, own, source) in MapList.Rows.TickedMaps)
        {
            var listed = checkedMaps.First(m => SamePath(m.Path, group.Path));
            if (own.Count > 0)
            {
                if (MapFixRunner.IsImage(group.Path))
                {
                    if (seen.Add(group.Path))
                        images.Add(listed);
                }
                else
                    dds.Add(listed);
            }
            if (source.Count > 0 && sources.TryGetValue(group.Path, out var picked) && seen.Add(picked.Path))
                images.Add(picked);
        }
        return (images, dds);
    }

    /// <summary>Asks in the dialog, then saves the images it confirms; "Don't show this again" is saved on Save.</summary>
    internal async Task SaveDdsSelectedAsync()
    {
        if (busy)
            return;
        var (images, ddsFiles) = TickedForSave();
        images = images.Where(i => i.Outcome.ReadError == null && i.Outcome.ContentHash != null).ToList();
        if (images.Count + ddsFiles.Count == 0)
            return;
        busy = true;
        ShowCheckAgain();
        string stage = "preview";
        try
        {
            var sizes = await MapFixes.SizesAsync(images.Select(i => i.Path).ToList());
            var outputs = MapToDds.Outputs(images.Select(i => i.Path));
            var items = new List<SaveDdsItem>();
            for (int i = 0; i < images.Count; i++)
            {
                var (path, outcome) = images[i];
                var request = new ToDdsRequest(path, outcome.ContentHash!, outcome.Results);
                string? reason = outputs[i].Taken
                    ? Strings.Fill(Strings.Get("gui.savedds.reason.same", culture), new Dictionary<string, object> { ["dds"] = Path.GetFileName(outputs[i].Dds) })
                    : null;
                items.Add(new SaveDdsItem(request, outputs[i].Dds, sizes[i], reason));
            }
            items.AddRange(ddsFiles.Select(d => new SaveDdsItem(new ToDdsRequest(d.Path, d.Outcome.ContentHash ?? "", d.Outcome.Results), d.Path, null,
                Strings.Get("gui.savedds.reason.dds", culture))));
            var dialog = new SaveDdsDialog(items, settings, MapList.Rows.Labels, culture, system());
            if (IsVisible)
                dialog.Owner = this;
            dialog.Loaded += (_, _) => SaveDdsDialogOpened?.Invoke(dialog);
            if (dialog.ShowDialog() != true)
            {
                SetStatus(c => Strings.Get("gui.status.save_cancelled", c));
                return;
            }
            if (dialog.DontShowLarge)
                SaveSettings(settings with { WarnBeforeLargeBc7 = false });
            var confirmed = dialog.Confirmed;
            stage = "fix";
            var reports = await Step(confirmed.Select(r => r.Path).ToList(), "gui.status.saving", (p, t) => MapFixes.SaveAsync(confirmed, p, t))
                ?? Array.Empty<FileFixReport>();
            ShowSaved(reports, confirmed);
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

    /// <summary>
    /// Each new DDS is listed with its check (or its row updated when it was listed), with its image as its source; the
    /// status line and a message say what happened.
    /// </summary>
    void ShowSaved(IReadOnlyList<FileFixReport> reports, IReadOnlyList<ToDdsRequest> requests)
    {
        var imageOf = requests.ToDictionary(r => MapToDds.OutputOf(Path.GetFullPath(r.Path)), r => Path.GetFullPath(r.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var report in reports.Where(r => r.After != null && r.Status == FileFixStatus.Written))
        {
            string dds = Path.GetFullPath(report.Path);
            int at = checkedMaps.FindIndex(m => SamePath(m.Path, dds));
            if (at >= 0)
                checkedMaps[at] = (dds, report.After!);
            else
                checkedMaps.Add((dds, report.After!));
            if (imageOf.TryGetValue(dds, out var image) && ImageOutcome(image) is { } outcome)
                sources[dds] = (image, outcome);
        }
        ShowMapRows();
        int written = reports.Count(r => r.Status == FileFixStatus.Written);
        var notSaved = reports.Where(r => r.Status is FileFixStatus.Refused or FileFixStatus.Failed).ToList();
        SetStatus(c => Strings.Fill(Strings.Get("gui.status.saved", c), new Dictionary<string, object>
        {
            ["saved"] = (double)written,
            ["not_saved"] = (double)notSaved.Count,
        }));
        if (notSaved.Count > 0)
        {
            string list = string.Join("\n", notSaved.Select(r => Strings.Fill(Strings.Get("gui.fix.item", culture), new Dictionary<string, object>
            {
                ["check"] = LabelOf(Path.GetFullPath(r.Path)),
                ["text"] = (r.Kind == DiskMapFixes.NoTexconv ? Strings.Get("gui.mapfix.no_texconv", culture) : Strings.Get($"fix.kind.{r.Kind}", culture))
                    + (CrashDetails(r) is { } details ? $"\n  {details}" : ""),
            })));
            ShowMessage(Strings.Fill(Strings.Get("gui.savedds.not_saved", culture), new Dictionary<string, object> { ["list"] = list }));
        }
        ShowSetAside(reports, LabelOf);
    }

    /// <summary>An image's outcome, from where it is listed: on its own, or as a DDS's source.</summary>
    ResultsJson.FileOutcome? ImageOutcome(string image) =>
        checkedMaps.FirstOrDefault(m => SamePath(m.Path, image)) is { Path: not null } listed ? listed.Outcome
        : sources.Values.FirstOrDefault(s => SamePath(s.Path, image)) is { Path: not null } source ? source.Outcome
        : null;
}
