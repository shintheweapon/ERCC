using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Output;
using Microsoft.Win32;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The Normal maps tab: its list (MainWindow.Check.cs fills it), the texconv band, and a source image for a DDS: Pick
/// source image... for the selected DDS, shown under it with Remove source. Fix selected is in MainWindow.MapFix.cs.
/// </summary>
internal partial class MainWindow
{
    // One outcome per listed map, by full path, as checkedFiles.
    readonly List<(string Path, ResultsJson.FileOutcome Outcome)> checkedMaps = new();
    // A DDS's source image and its outcome, by the DDS's full path; a second pick replaces the first.
    readonly Dictionary<string, (string Path, ResultsJson.FileOutcome Outcome)> sources = new(StringComparer.OrdinalIgnoreCase);
    IResultSource? mapSource;
    Func<string?>? pickSourceFile;

    /// <summary>Where maps are checked: by default with texconv from the settings in force at each run. Tests give their own.</summary>
    internal IResultSource MapSource
    {
        get => mapSource ??= new MapResultSource(() => settings, MakeTexconv);
        init => mapSource = value;
    }

    /// <summary>Builds texconv for the default map source instead of the real process (tests).</summary>
    internal Func<string, Core.Maps.TexconvTimes, Core.Maps.ITexconv>? MakeTexconv { get; init; }

    /// <summary>Asks for a source image's path (a file dialog); null when none is picked. Tests give their own.</summary>
    internal Func<string?> PickSourceFile
    {
        get => pickSourceFile ?? AskForSource;
        init => pickSourceFile = value;
    }

    /// <summary>The Normal maps tab's Pick source image... button, in its list's Actions.</summary>
    internal readonly Button PickSourceButton = new() { IsEnabled = false };

    /// <summary>The paths of the listed maps (not their sources).</summary>
    internal IReadOnlyList<string> ListedMaps => checkedMaps.Select(f => f.Path).ToList();

    /// <summary>The tab shown: 0 for FLVER, 1 for Normal maps.</summary>
    internal int TabShown => Tabs.SelectedIndex;

    /// <summary>The run a click on Pick source image... started, so a test can wait for it.</summary>
    internal Task? LastPick { get; private set; }

    /// <summary>The texconv band's text.</summary>
    internal string TexconvBandText => TexconvText.Text;

    /// <summary>Sets up the tab's button and list events (from the constructor).</summary>
    void SetUpMaps()
    {
        Localized("gui.pick_source", s => PickSourceButton.Content = s);
        PickSourceButton.Click += (_, _) => LastPick = PickSourceAsync();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { PickSourceButton } };
        MapList.Actions = actions;
        SetUpPreview(actions);
        SetUpSaveDds(actions);
        SetUpMapFix(actions);
        MapList.SelectedRowsChanged += (_, _) => ShowPickSource();
        MapList.RemoveSourceRequested += RemoveSource;
    }

    /// <summary>The listed maps as rows, each DDS with its source under it.</summary>
    void ShowMapRows() => MapList.Show(MapRows());

    /// <summary>The listed maps, each DDS with its source.</summary>
    IEnumerable<ListedFile> MapRows() => checkedMaps.Select(m => new ListedFile(m.Path, m.Outcome,
        sources.TryGetValue(m.Path, out var s) ? new ListedFile(s.Path, s.Outcome) : null));

    /// <summary>The DDS whose rows are selected, when the selected rows all belong to one listed DDS; null otherwise.</summary>
    string? SelectedDds => MapList.SelectedGroups is [var group] && group.Path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? group.Path : null;

    /// <summary>Pick source image... is there to click when one DDS is selected and nothing runs.</summary>
    void ShowPickSource() => PickSourceButton.IsEnabled = !busy && SelectedDds != null;

    /// <summary>
    /// Asks for a source image for the selected DDS, checks it as a map, and shows it under the DDS; a second pick
    /// replaces the first. The image may also be listed on its own, or be another DDS's source: it shows in each place.
    /// </summary>
    internal async Task PickSourceAsync()
    {
        if (busy || SelectedDds is not { } dds || PickSourceFile() is not { } picked || !File.Exists(picked))
            return;
        // A source image is what a map fix takes as one (MapFixRunner refuses any other).
        if (!Core.Maps.MapFixRunner.IsImage(picked))
        {
            ShowMessage(Strings.Fill(Strings.Get("gui.source_not_image", culture), new Dictionary<string, object> { ["name"] = Path.GetFileName(picked) }));
            return;
        }
        string image = Path.GetFullPath(picked);
        await Busy(async () =>
        {
            if (await CheckFiles(Array.Empty<string>(), new[] { image }) is not { } done)
                return;
            sources[dds] = (image, done.Maps[0]);
            ShowMapRows();
            SelectFirstRowOf(dds);
            SetStatus(Summary);
            ShowCrashedFiles(new[] { (image, done.Maps[0]) });
        });
    }

    /// <summary>Takes a DDS's source off it; the image stays listed if it is listed on its own.</summary>
    void RemoveSource(string dds)
    {
        if (busy || !sources.Remove(dds))
            return;
        ShowMapRows();
        SelectFirstRowOf(dds);
        SetStatus(Summary);
    }

    /// <summary>
    /// Selects a DDS's first row again after its rows were rebuilt (a pick or Remove source), so Pick source image...
    /// stays there to click.
    /// </summary>
    void SelectFirstRowOf(string dds)
    {
        MapList.Grid.SelectedItem = MapList.Rows.Items.FirstOrDefault(r => SamePath(r.Group.Path, dds) && r.SourceOf == null);
        ShowPickSource();
    }

    string? AskForSource()
    {
        var dialog = new OpenFileDialog { Filter = Strings.Get("gui.source_filter", culture) };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    /// <summary>A listed file's label, from the list it is in (a map's source from the Normal maps list).</summary>
    string LabelOf(string path) => FlverList.Rows.Labels.ContainsKey(path) ? FlverList.Rows.LabelOf(path) : MapList.Rows.LabelOf(path);
}
