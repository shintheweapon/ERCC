using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The Normal maps tab's lit preview (phase 5c part 5), in a window of its own (<see cref="MapPreviewWindow"/>). It opens
/// by itself on the first single-map selection of a run, when the app turns that on; while open it shows the selected
/// map, read with the check's own read (<see cref="MapPreviews"/>); once closed, only Lit preview opens it again. A
/// layout fix's outcome adds the picture after that fix; a map changed since its check, or never checked, shows as it is
/// with a note to check it again.
/// </summary>
internal partial class MainWindow
{
    /// <summary>The bump the maps are compared with, lit as they are; one for every window (frozen).</summary>
    static readonly Lazy<BitmapSource> BumpPicture = new(() => Grey(MapShading.Light(MapShading.Bump(BumpSide)), BumpSide, BumpSide));

    const int BumpSide = 128;

    IMapPreviewSource? mapPreviews;
    MapPreviewWindow? previewWindow;
    bool previewOpenedOnce;
    // Raised for every read started or dropped, so a read that ends late is dropped.
    int previewRequest;
    // The map the window shows, the outcome it was shown for, and its read; null when nothing read is shown.
    (string Path, ResultsJson.FileOutcome Outcome, MapPreview Read)? previewShown;

    /// <summary>Where the preview reads maps: by default with texconv from the settings in force at each read. Tests give their own.</summary>
    internal IMapPreviewSource MapPreviews
    {
        get => mapPreviews ??= new DiskMapPreview(() => settings, MakeTexconv);
        init => mapPreviews = value;
    }

    /// <summary>
    /// Whether the preview opens by itself on the first single-map selection of a run; the app turns it on, so a test
    /// that selects a map opens no window unless it asks.
    /// </summary>
    internal bool PreviewOpensItself { get; init; }

    /// <summary>The Normal maps tab's Lit preview button, in its list's Actions.</summary>
    internal readonly Button PreviewButton = new() { IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };

    /// <summary>The open preview window; null when none is open.</summary>
    internal MapPreviewWindow? PreviewWindow => previewWindow;

    /// <summary>The last read the preview started, so a test can wait for it.</summary>
    internal Task? LastPreview { get; private set; }

    void SetUpPreview(StackPanel actions)
    {
        Localized("gui.preview.title", s => PreviewButton.Content = s);
        PreviewButton.Click += (_, _) => OpenPreview(activate: true);
        actions.Children.Add(PreviewButton);
        MapList.SelectedRowsChanged += (_, _) => OnMapSelection();
        Closed += (_, _) => previewWindow?.Close();
    }

    /// <summary>
    /// The one map the selected rows belong to, with its outcome: a DDS's own rows give the DDS, a source line and its
    /// rows give the source image. Null when the rows belong to more than one file, or to none.
    /// </summary>
    (string Path, ResultsJson.FileOutcome Outcome)? SelectedMap()
    {
        var files = MapList.Grid.SelectedItems.OfType<RowView>()
            .Select(r => (Path: r.SourceOf ?? r.Group.Path, Dds: r.Group.Path, IsSource: r.SourceOf != null))
            .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (files is not [var file])
            return null;
        if (file.IsSource)
            return sources.TryGetValue(file.Dds, out var source) ? source : null;
        int at = checkedMaps.FindIndex(m => SamePath(m.Path, file.Path));
        return at >= 0 ? checkedMaps[at] : null;
    }

    void OnMapSelection()
    {
        ShowPreviewButton();
        if (previewWindow == null)
        {
            if (PreviewOpensItself && !previewOpenedOnce && IsVisible && SelectedMap() != null)
                OpenPreview(activate: false);
            return;
        }
        ShowPreview();
    }

    /// <summary>Lit preview is there to click when one map is selected.</summary>
    void ShowPreviewButton() => PreviewButton.IsEnabled = SelectedMap() != null;

    /// <summary>On a run's start and end (with Check again's state): the button, and the preview's wait or its map read again.</summary>
    void ShowPreviewState()
    {
        ShowPreviewButton();
        ShowPreview();
    }

    /// <summary>
    /// Opens the window (owned by this one, placed beside it) and shows the selection; when it is open already, brings
    /// it forward. <paramref name="activate"/> is false when it opens by itself, so the list keeps the focus.
    /// </summary>
    void OpenPreview(bool activate)
    {
        if (previewWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
                open.WindowState = WindowState.Normal;
            if (activate)
                open.Activate();
            return;
        }
        previewOpenedOnce = true;
        var window = new MapPreviewWindow(culture, settings.Theme, system(), BumpPicture.Value) { ShowActivated = activate };
        if (IsVisible)
        {
            window.Owner = this;
            PlaceBeside(window);
        }
        else
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.Closed += (_, _) =>
        {
            if (previewWindow != window)
                return;
            previewWindow = null;
            previewShown = null;
            previewRequest++;
        };
        previewWindow = window;
        previewShown = null;
        window.Show();
        ShowPreview();
    }

    /// <summary>
    /// Beside this window on its own screen (<see cref="PreviewPlacement"/>); a maximised main window counts as its whole
    /// work area, so the preview goes over its right side.
    /// </summary>
    void PlaceBeside(MapPreviewWindow window)
    {
        var work = PreviewPlacement.WorkArea(this);
        if (work.IsEmpty)
            return;
        var main = WindowState == WindowState.Maximized ? work : new Rect(Left, Top, ActualWidth, ActualHeight);
        var place = PreviewPlacement.Beside(main, new Size(window.Width, window.Height), work);
        (window.Left, window.Top, window.Width, window.Height) = (place.Left, place.Top, place.Width, place.Height);
    }

    /// <summary>
    /// Shows the selection in the open window: what to select, the run's wait, the map already read (when it is the
    /// same map with the same outcome), or a new read.
    /// </summary>
    void ShowPreview()
    {
        if (previewWindow is not { } window)
            return;
        if (SelectedMap() is not { } map)
        {
            DropPreview();
            window.ShowContent(new PreviewContent("", Array.Empty<PreviewPicture>(), null, false, T("gui.preview.none")));
            return;
        }
        string label = MapList.Rows.LabelOf(map.Path);
        if (busy)
        {
            // Read again after the run: a fix or a check may change the file or its outcome.
            DropPreview();
            window.ShowContent(new PreviewContent(label, Array.Empty<PreviewPicture>(), null, false, T("gui.preview.busy")));
            return;
        }
        if (previewShown is { } shown && SamePath(shown.Path, map.Path) && ReferenceEquals(shown.Outcome, map.Outcome))
        {
            // The same map with the same outcome (a language switch, a run's end): its zoom stays.
            window.ShowContent(ContentOf(map, shown.Read), keepZoom: true);
            return;
        }
        DropPreview();
        int request = previewRequest;
        window.ShowContent(new PreviewContent(label, Array.Empty<PreviewPicture>(), null, false, Fill("gui.preview.reading", new() { ["file"] = label })));
        LastPreview = ReadPreview(request, map);
    }

    /// <summary>Forgets what is shown and drops any read still running.</summary>
    void DropPreview()
    {
        previewShown = null;
        previewRequest++;
    }

    async Task ReadPreview(int request, (string Path, ResultsJson.FileOutcome Outcome) map)
    {
        MapPreview read;
        try
        {
            read = await MapPreviews.ReadAsync(map.Path, FixOf(map.Outcome));
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            ShowCrash("preview", e);
            return;
        }
        if (request != previewRequest || previewWindow is not { } window)
            return;
        if (read.Unread?.Error is { } error)
            CrashLog.Write("preview", read.Unread.File, error);
        previewShown = (map.Path, map.Outcome, read);
        window.ShowContent(ContentOf(map, read));
    }

    /// <summary>The layout fix's outcome for a map (<see cref="MapTransform.Fixable"/>), from its layout row; null when it has none.</summary>
    static string? FixOf(ResultsJson.FileOutcome outcome) =>
        LayoutRow(outcome) is { } row && MapFixChoice.IsFixable(row) && MapFixChoice.Outcome(row.DetailKey) is { } fix && MapTransform.Fixable.Contains(fix)
            ? fix : null;

    static CheckResult? LayoutRow(ResultsJson.FileOutcome outcome) => outcome.Results.FirstOrDefault(r => r.CheckId == LayoutCheck.Id);

    /// <summary>
    /// What the window shows for a map read: why it can't be shown; or one picture, with the layout line (a pass, or one
    /// the check couldn't tell) or a note to check it again; or, for a map with a layout fix as checked, before and after.
    /// </summary>
    PreviewContent ContentOf((string Path, ResultsJson.FileOutcome Outcome) map, MapPreview read)
    {
        string label = MapList.Rows.LabelOf(map.Path);
        var none = Array.Empty<PreviewPicture>();
        if (read.Unread is { } unread)
            return unread.ReadErrorKind == Core.Flver.ReadErrorKind.NoTexconv
                ? new(label, none, null, false, T("gui.preview.no_texconv"))
                : new(label, none, null, false, Failed(label, unread.ReadErrorKind is { } kind ? T($"read.{ResultsJson.KindKey(kind)}") : unread.ReadError ?? ""));
        if (read.SignedFormat is { } format)
            return new(label, none, null, false, Failed(label, Fill("dds_format.signed", new() { ["format"] = format })));
        var asIs = Grey(read.AsIs!, read.Width, read.Height);
        bool asChecked = map.Outcome.ContentHash != null && map.Outcome.ContentHash == read.ContentHash;
        if (!asChecked)
            return new(label, new[] { new PreviewPicture(asIs, T("gui.preview.as_is")) }, null, false, Fill("gui.preview.check_again", new() { ["file"] = label }));
        var layout = LayoutRow(map.Outcome);
        if (read.AsFixed is { } fixedBytes && FixOf(map.Outcome) != null)
            return new(label, new[]
            {
                new PreviewPicture(asIs, T("gui.preview.before")),
                new PreviewPicture(Grey(fixedBytes, read.Width, read.Height),
                    Fill("gui.preview.as_fixed", new() { ["fix"] = MapFixDialog.ReadingName(layout?.DetailKey, culture) })),
            }, null, false, null);
        bool passed = layout?.Verdict == Verdict.Pass;
        return new(label, new[] { new PreviewPicture(asIs, T("gui.preview.as_is")) },
            T(passed ? "gui.preview.correct" : "gui.preview.unsure"), passed, null);
    }

    string Failed(string label, string reason) => Fill("gui.preview.failed", new() { ["file"] = label, ["reason"] = reason });

    /// <summary>On a language change: the window's own texts, and what it shows, in the new language.</summary>
    void LocalizePreview()
    {
        if (previewWindow is not { } window)
            return;
        window.Localize(culture);
        ShowPreview();
    }

    void ThemePreview() => previewWindow?.ApplyTheme(settings.Theme, system());

    string T(string key) => Strings.Get(key, culture);

    string Fill(string key, Dictionary<string, object> values) => Strings.Fill(Strings.Get(key, culture), values);

    /// <summary>Grey bytes, one per pixel, as a frozen picture.</summary>
    static BitmapSource Grey(byte[] pixels, int width, int height)
    {
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
        picture.Freeze();
        return picture;
    }
}
