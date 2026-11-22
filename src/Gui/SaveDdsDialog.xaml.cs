using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// An image for the Save as DDS dialog: its request with no yes given, the DDS it is saved as (full path), its size from
/// its header (null when unknown), and a reason the window has already found for not saving it, or null.
/// </summary>
sealed record SaveDdsItem(ToDdsRequest Request, string Dds, (int Width, int Height)? Size, string? Reason = null);

/// <summary>
/// The Normal maps tab's Save selected as DDS dialog (5c part 4, as the mockup the user approved): will be saved; the
/// layout fixes, made in the new DDS only, and the images that may not be normal maps, each saved only when ticked
/// (<see cref="MapToDds.Needs"/>); the large-map note with "Don't show this again"; won't be saved. Every tick asks the
/// rule again, so the parts and the Save count follow it.
/// </summary>
internal partial class SaveDdsDialog : Window
{
    sealed class Entry(SaveDdsItem item)
    {
        public SaveDdsItem Item { get; } = item;
        public CheckBox? Layout, NotNormal;
    }

    readonly CultureInfo culture;
    readonly AppSettings settings;
    readonly MapWriteOptions options;
    readonly IReadOnlyDictionary<string, string> labels;
    readonly List<Entry> entries = new();
    readonly List<CheckBox> layoutBoxes = new();
    readonly List<string> willLines = new(), wontLines = new();
    readonly CheckBox dontShowLarge;
    readonly Border largeNote;
    readonly TextBlock largeText = DialogParts.Wrapped();
    bool built;

    public SaveDdsDialog(IReadOnlyList<SaveDdsItem> items, AppSettings settings, IReadOnlyDictionary<string, string> labels, CultureInfo culture, SystemLook system)
    {
        InitializeComponent();
        this.culture = culture;
        this.settings = settings;
        this.labels = labels;
        options = settings.MapWrite;
        Title = T("gui.save_dds");
        MaxHeight = SystemParameters.WorkArea.Height * 0.8;
        SettingsText.Text = Fill("gui.savedds.settings", new() { ["format"] = DialogParts.FormatName(options, culture) });
        CancelButton.Content = T("gui.cancel");
        foreach (var item in items)
        {
            if (item.Reason != null)
                wontLines.Add(Fill("gui.fix.item", new() { ["check"] = Label(item.Request.Path), ["text"] = item.Reason }));
            else
                entries.Add(new Entry(item));
        }
        BuildAsks();
        dontShowLarge = DialogParts.Box(T("gui.mapfix.dont_show"), "", Recompute);
        largeNote = DialogParts.Note(largeText, dontShowLarge);
        NotesPanel.Children.Add(largeNote);
        built = true;
        Recompute();
        SourceInitialized += (_, _) => Theme.Apply(this, settings.Theme, system);
        Theme.Apply(this, settings.Theme, system);
    }

    internal IReadOnlyList<string> WillBeSavedLines => willLines;

    internal IReadOnlyList<string> WontBeSavedLines => wontLines;

    internal IReadOnlyList<CheckBox> LayoutBoxes => layoutBoxes;

    internal Button? TickAllButton { get; private set; }

    internal IReadOnlyList<CheckBox> NotNormalBoxes => entries.Where(e => e.NotNormal != null).Select(e => e.NotNormal!).ToList();

    internal IReadOnlyList<string> AskLines => DialogParts.Texts(AskPanel);

    internal bool LargeNoteShown => largeNote.Visibility == Visibility.Visible;

    internal string LargeNoteText => largeText.Text;

    internal CheckBox DontShowLargeBox => dontShowLarge;

    internal bool DontShowLarge => LargeNoteShown && dontShowLarge.IsChecked == true;

    internal string SettingsLine => SettingsText.Text;

    internal Button SaveButtonControl => SaveButton;

    internal Button CancelButtonControl => CancelButton;

    internal ScrollViewer Scroller => ListScroller;

    /// <summary>The requests the saver gets, with the answers given: the images that will be saved, in order.</summary>
    internal IReadOnlyList<ToDdsRequest> Confirmed => entries.Select(Answered).Where(r => MapToDds.Needs(r).Count == 0).ToList();

    ToDdsRequest Answered(Entry e) => e.Item.Request with
    {
        ConfirmLayout = e.Layout?.IsChecked == true,
        ConfirmNotNormal = e.NotNormal?.IsChecked == true,
    };

    void BuildAsks()
    {
        var layout = entries.Where(e => MapToDds.Needs(e.Item.Request).Contains(MapYes.Layout)).ToList();
        if (layout.Count > 0)
        {
            TickAllButton = new Button { Content = T("gui.mapfix.tick_all") };
            TickAllButton.Click += (_, _) =>
            {
                foreach (var box in layoutBoxes)
                    box.IsChecked = true;
            };
            AskPanel.Children.Add(DialogParts.HeadingWith(Fill("gui.savedds.layout", new() { ["items"] = (double)layout.Count }), TickAllButton));
            foreach (var e in layout)
            {
                e.Layout = DialogParts.Box($"{Label(e.Item.Request.Path)}  {Fill("cli.fix.would_fix", new() { ["detail"] = FixDetail(e.Item.Request) })}", "", Recompute);
                layoutBoxes.Add(e.Layout);
                AskPanel.Children.Add(e.Layout);
            }
        }
        var notNormal = entries.Where(e => MapToDds.Needs(e.Item.Request).Contains(MapYes.NotNormal)).ToList();
        if (notNormal.Count > 0)
        {
            AskPanel.Children.Add(DialogParts.Heading(Fill("gui.savedds.not_normal", new() { ["items"] = (double)notNormal.Count })));
            foreach (var e in notNormal)
            {
                var row = e.Item.Request.Results.First(r => r.CheckId == NormalLikeCheck.Id);
                e.NotNormal = DialogParts.Box($"{Label(e.Item.Request.Path)}  {Fill("gui.fix.item", new() { ["check"] = Strings.CheckName(NormalLikeCheck.Id, culture), ["text"] = Strings.Detail(row, culture) })}", "", Recompute);
                AskPanel.Children.Add(e.NotNormal);
            }
        }
    }

    /// <summary>Will be saved, the large-map note, won't be saved and the Save button, from the rule with the current ticks.</summary>
    void Recompute()
    {
        if (!built)
            return;
        willLines.Clear();
        int large = 0, files = 0;
        foreach (var e in entries)
        {
            var request = Answered(e);
            if (MapToDds.Needs(request).Count > 0)
                continue;
            files++;
            willLines.Add(Fill("gui.savedds.as", new() { ["image"] = Label(request.Path), ["dds"] = Path.GetFileName(e.Item.Dds) }));
            if (MapToDds.FixOf(request) != null)
                willLines.Add("  " + Fill("gui.fix.item", new() { ["check"] = Strings.CheckName(LayoutCheck.Id, culture), ["text"] = FixDetail(request) }));
            if (e.Item.Size is { } size && MapFixWarnings.LargeBc7ToDds(request, options, size))
                large++;
        }
        DialogParts.Part(WillPanel, Fill("gui.savedds.will", new() { ["files"] = (double)files }), willLines);
        DialogParts.Part(WontPanel, T("gui.savedds.wont"), wontLines);
        largeText.Text = Fill("gui.mapfix.large_note", new() { ["files"] = (double)large });
        largeNote.Visibility = large > 0 && settings.WarnBeforeLargeBc7 ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Content = Fill("gui.savedds.save_files", new() { ["files"] = (double)files });
        SaveButton.IsEnabled = files > 0;
    }

    string FixDetail(ToDdsRequest request) => T(MapFixChoice.FixDetailKey(MapToDds.FixOf(request)) ?? "layout.fix_from_source");

    string Label(string path) => FileLabels.Of(labels, path);

    string T(string key) => Strings.Get(key, culture);

    string Fill(string key, Dictionary<string, object> values) => Strings.Fill(T(key), values);

    void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;
}
