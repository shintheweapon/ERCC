using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// A map for the Fix dialog: its request as the ticks chose it, with no yes given (the layout fixes ticked in the list
/// are in <see cref="MapFixRequest.Chosen"/>), its headers (null when they can't be read), and a reason the window has
/// already found for not fixing it (one image under two pairs in one click), or null.
/// </summary>
sealed record MapFixItem(MapFixRequest Request, MapHeaders? Headers, string? Reason = null);

/// <summary>
/// The Normal maps tab's Fix selected dialog (5c part 4, as the mockups the user approved): every confirm and warning of
/// one click, built from <see cref="MapFixForecast"/> without a texconv run. Will be fixed lists what the runner will
/// write with the current answers; below it the asks (layout fixes with Tick all, maps that may not be normal maps, the
/// choice for each pair that differs, the added alpha); the DDS and large-map warnings as notes with "Don't show this
/// again"; won't be fixed lists what no answer can change. Every tick or choice asks the forecast again, so the parts
/// and the Fix count follow Core's rule.
/// </summary>
internal partial class MapFixDialog : Window
{
    /// <summary>One map's state in the dialog: its item, its forecast with no yes, and its ask controls.</summary>
    sealed class Entry(MapFixItem item, MapForecast bare)
    {
        public MapFixItem Item { get; } = item;
        public MapForecast Bare { get; } = bare;
        public CheckBox? Layout, NotNormal, Alpha;
        public RadioButton? UseSource, UseDds, Skip;
        public MapFixRequest Request => Item.Request;
    }

    readonly CultureInfo culture;
    readonly AppSettings settings;
    readonly MapWriteOptions options;
    readonly IReadOnlyDictionary<string, string> labels;
    readonly List<Entry> entries = new();
    readonly List<string> fixedWont = new();
    readonly List<CheckBox> layoutBoxes = new();
    readonly CheckBox dontShowDds, dontShowLarge;
    readonly Border ddsNote, largeNote;
    readonly TextBlock ddsText = Wrapped(), largeText = Wrapped();
    readonly List<string> willLines = new(), wontLines = new();
    // Off while the asks are built: setting a pair's Skip on raises its Checked event before the notes exist.
    bool built;

    public MapFixDialog(IReadOnlyList<MapFixItem> items, AppSettings settings, IReadOnlyDictionary<string, string> labels, CultureInfo culture, SystemLook system)
    {
        InitializeComponent();
        this.culture = culture;
        this.settings = settings;
        this.labels = labels;
        options = settings.MapWrite;
        Title = T("gui.fix.title");
        MaxHeight = SystemParameters.WorkArea.Height * 0.8;
        SettingsText.Text = Fill("gui.mapfix.settings", new() { ["format"] = FormatName() });
        CancelButton.Content = T("gui.cancel");

        foreach (var item in items)
        {
            if (item.Reason != null)
                fixedWont.Add(Fill("gui.fix.item", new() { ["check"] = Label(item.Request.Path), ["text"] = item.Reason }));
            else if (item.Headers == null)
                fixedWont.Add(Fill("gui.fix.item", new() { ["check"] = Label(item.Request.Path), ["text"] = T("fix.kind.unreadable") }));
            else
                entries.Add(new Entry(item, MapFixForecast.Of(item.Request, options, item.Headers)));
        }
        BuildAsks();
        dontShowDds = Box(T("gui.mapfix.dont_show"));
        dontShowLarge = Box(T("gui.mapfix.dont_show"));
        ddsNote = Note(ddsText, dontShowDds);
        largeNote = Note(largeText, dontShowLarge);
        NotesPanel.Children.Add(ddsNote);
        NotesPanel.Children.Add(largeNote);
        built = true;
        Recompute();
        SourceInitialized += (_, _) => Theme.Apply(this, settings.Theme, system);
        Theme.Apply(this, settings.Theme, system);
    }

    /// <summary>The "will be fixed" part: each file's label, then its changes indented.</summary>
    internal IReadOnlyList<string> WillBeFixedLines => willLines;

    /// <summary>The "won't be fixed" part: each map's label and reason.</summary>
    internal IReadOnlyList<string> WontBeFixedLines => wontLines;

    /// <summary>The layout ticks, in order, and the button that ticks them all.</summary>
    internal IReadOnlyList<CheckBox> LayoutBoxes => layoutBoxes;

    internal Button? TickAllButton { get; private set; }

    internal IReadOnlyList<CheckBox> NotNormalBoxes => entries.Where(e => e.NotNormal != null).Select(e => e.NotNormal!).ToList();

    internal IReadOnlyList<CheckBox> AlphaBoxes => entries.Where(e => e.Alpha != null).Select(e => e.Alpha!).ToList();

    /// <summary>Each differing pair's three choices, by the DDS's full path.</summary>
    internal IReadOnlyList<(string Dds, RadioButton UseSource, RadioButton UseDds, RadioButton Skip)> Choices =>
        entries.Where(e => e.Skip != null).Select(e => (e.Request.Path, e.UseSource!, e.UseDds!, e.Skip!)).ToList();

    /// <summary>The lines of the asks part, as shown (headings, tick labels, differences).</summary>
    internal IReadOnlyList<string> AskLines => Texts(AskPanel);

    internal bool DdsNoteShown => ddsNote.Visibility == Visibility.Visible;

    internal bool LargeNoteShown => largeNote.Visibility == Visibility.Visible;

    internal string DdsNoteText => ddsText.Text;

    internal string LargeNoteText => largeText.Text;

    internal CheckBox DontShowDdsBox => dontShowDds;

    internal CheckBox DontShowLargeBox => dontShowLarge;

    /// <summary>Whether the user ticked "Don't show this again" on a note that shows.</summary>
    internal bool DontShowDds => DdsNoteShown && dontShowDds.IsChecked == true;

    internal bool DontShowLarge => LargeNoteShown && dontShowLarge.IsChecked == true;

    internal string SettingsLine => SettingsText.Text;

    internal Button FixButtonControl => FixButton;

    internal Button CancelButtonControl => CancelButton;

    internal ScrollViewer Scroller => ListScroller;

    /// <summary>The requests the runner gets, with the answers given: the maps that will be fixed, in order.</summary>
    internal IReadOnlyList<MapFixRequest> Confirmed => Writing().ToList();

    /// <summary>The files that will be written with the current answers (a pair whose image is fixed counts two).</summary>
    internal int FilesToFix => Writing().Sum(Files);

    IEnumerable<MapFixRequest> Writing() => entries.Select(e => (Request: Answered(e), e.Item.Headers))
        .Where(x => MapFixForecast.Of(x.Request, options, x.Headers!).Status == FileFixStatus.WouldWrite).Select(x => x.Request);

    /// <summary>
    /// Whether the dialog asks about this map's layout fix: the forecast needs the yes, or a map without a source has a
    /// layout fix chosen that can be made (every layout fix asks first; the runner itself asks this only of a pair).
    /// </summary>
    bool AsksLayout(Entry e) =>
        e.Bare.Needs.Contains(MapYes.Layout)
        || e.Request.Source == null && e.Request.Chosen.Contains(LayoutCheck.Id)
           && MapFixForecast.Of(MapFixForecast.WithYeses(e.Request, Enum.GetValues<MapYes>()), options, e.Item.Headers!).Status == FileFixStatus.WouldWrite;

    /// <summary>
    /// The request with the dialog's answers: a layout fix not ticked is left out (as <c>ercc</c> leaves an unconfirmed
    /// one out), so the rest of the map's fixes still go.
    /// </summary>
    MapFixRequest Answered(Entry e)
    {
        var r = e.Request;
        if (e.Layout != null)
            r = e.Layout.IsChecked == true
                ? MapFixForecast.WithYeses(r, new[] { MapYes.Layout })
                : r with { Chosen = r.Chosen.Where(c => c != LayoutCheck.Id).ToList() };
        if (e.NotNormal?.IsChecked == true)
            r = r with { ConfirmNotNormal = true };
        if (e.Alpha?.IsChecked == true)
            r = r with { AcceptAlpha = true };
        if (e.Skip != null)
            r = r with { Use = e.UseSource!.IsChecked == true ? MapSourceChoice.Source : e.UseDds!.IsChecked == true ? MapSourceChoice.Dds : MapSourceChoice.Ask };
        return r;
    }

    /// <summary>The files a write touches: the DDS (or image), and a pair's image when it is fixed too.</summary>
    static int Files(MapFixRequest r) =>
        r.Source != null && r.Use != MapSourceChoice.Dds && r.ConfirmLayout
        && MapFixRunner.IsImage(r.Source.Path) && r.Source.Results.FirstOrDefault(x => x.CheckId == LayoutCheck.Id) is { } row && MapFixChoice.IsFixable(row) ? 2 : 1;

    /// <summary>The asks, built once: their ticks and choices stay while the other parts follow them.</summary>
    void BuildAsks()
    {
        var layout = entries.Where(AsksLayout).ToList();
        if (layout.Count > 0)
        {
            TickAllButton = new Button { Content = T("gui.mapfix.tick_all"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            TickAllButton.Click += (_, _) =>
            {
                foreach (var box in layoutBoxes)
                    box.IsChecked = true;
            };
            var heading = new DockPanel { Margin = new Thickness(0, 12, 0, 4) };
            DockPanel.SetDock(TickAllButton, Dock.Right);
            heading.Children.Add(TickAllButton);
            heading.Children.Add(Heading(Fill("gui.mapfix.layout", new() { ["items"] = (double)layout.Count }), 0));
            AskPanel.Children.Add(heading);
            foreach (var e in layout)
            {
                var through = e.Request.Source;
                var row = Row(through?.Results ?? e.Request.Results, LayoutCheck.Id)!;
                string label = Label(through?.Path ?? e.Request.Path);
                string sub = through != null ? Fill("gui.mapfix.rebuilt", new() { ["dds"] = Label(e.Request.Path) })
                    : MapFixRunner.IsImage(e.Request.Path) ? "" : T("gui.mapfix.dds_alone");
                e.Layout = Box($"{label}  {Item(LayoutCheck.Id, Fill("cli.fix.would_fix", new() { ["detail"] = FixDetail(row) }))}", sub);
                layoutBoxes.Add(e.Layout);
                AskPanel.Children.Add(e.Layout);
            }
        }
        var notNormal = entries.Where(e => e.Bare.Needs.Contains(MapYes.NotNormal)).ToList();
        if (notNormal.Count > 0)
        {
            AskPanel.Children.Add(Heading(Fill("gui.mapfix.not_normal", new() { ["items"] = (double)notNormal.Count })));
            foreach (var e in notNormal)
            {
                bool viaSource = e.Request.Source != null && e.Request.Use != MapSourceChoice.Dds;
                var rows = viaSource ? e.Request.Source!.Results : e.Request.Results;
                var row = Row(rows, NormalLikeCheck.Id)!;
                e.NotNormal = Box($"{Label(viaSource ? e.Request.Source!.Path : e.Request.Path)}  {Item(NormalLikeCheck.Id, Strings.Detail(row, culture))}");
                AskPanel.Children.Add(e.NotNormal);
            }
        }
        var pairs = entries.Where(e => e.Bare.Needs.Contains(MapYes.Choice)).ToList();
        if (pairs.Count > 0)
        {
            AskPanel.Children.Add(Heading(Fill("gui.mapfix.pairs", new() { ["pairs"] = (double)pairs.Count })));
            foreach (var e in pairs)
            {
                AskPanel.Children.Add(Line(Fill("gui.mapfix.pair", new() { ["dds"] = Label(e.Request.Path), ["image"] = Label(e.Request.Source!.Path) }), file: true));
                foreach (var difference in Differences(e.Bare.Differences!))
                    AskPanel.Children.Add(Line(difference, file: false));
                string group = "pair" + entries.IndexOf(e);
                e.UseSource = Radio(T("gui.mapfix.use_source"), group);
                e.UseDds = Radio(T("gui.mapfix.use_dds"), group);
                e.Skip = Radio(T("gui.mapfix.skip"), group);
                e.Skip.IsChecked = true;
                AskPanel.Children.Add(e.UseSource);
                AskPanel.Children.Add(e.UseDds);
                AskPanel.Children.Add(e.Skip);
            }
        }
        var alpha = entries.Where(e => e.Bare.Needs.Contains(MapYes.Alpha)).ToList();
        if (alpha.Count > 0)
        {
            AskPanel.Children.Add(Heading(Fill("gui.mapfix.alpha", new() { ["items"] = (double)alpha.Count })));
            foreach (var e in alpha)
            {
                e.Alpha = Box(Fill("gui.mapfix.alpha_item", new() { ["image"] = Label(e.Request.Source!.Path) }), T("gui.mapfix.alpha_off"));
                AskPanel.Children.Add(e.Alpha);
            }
        }
    }

    /// <summary>A pair's differences in the window's language.</summary>
    IEnumerable<string> Differences(MapDifference d)
    {
        if (d.Layout)
            yield return Fill("gui.mapfix.differ_layout", new() { ["image"] = Reading(d.ImageLayout), ["dds"] = Reading(d.DdsLayout) });
        if (d.Image is { } image && image != d.Dds)
            yield return Fill("gui.mapfix.differ_size", new()
            {
                ["iw"] = (double)image.Width, ["ih"] = (double)image.Height, ["dw"] = (double)d.Dds.Width, ["dh"] = (double)d.Dds.Height,
            });
        else if (d.Image == null)
            yield return Fill("gui.mapfix.differ_size_unknown", new() { ["dw"] = (double)d.Dds.Width, ["dh"] = (double)d.Dds.Height });
    }

    string Reading(string? detailKey) => T("gui.mapfix.reading." + (detailKey is { } key && key.StartsWith("layout.", StringComparison.Ordinal) ? key["layout.".Length..] : "none"));

    /// <summary>Will be fixed, the notes, won't be fixed and the Fix button, from the forecasts with the current answers.</summary>
    void Recompute()
    {
        if (!built)
            return;
        willLines.Clear();
        wontLines.Clear();
        int ddsAlone = 0, large = 0;
        foreach (var e in entries)
        {
            var request = Answered(e);
            var now = MapFixForecast.Of(request, options, e.Item.Headers!);
            if (now.Status == FileFixStatus.WouldWrite)
            {
                willLines.AddRange(WillLines(request));
                ddsAlone += now.Warnings.DdsOnly ? 1 : 0;
                large += now.Warnings.LargeBc7 ? 1 : 0;
            }
            else if (e.Bare.Needs.Count == 0 && e.Layout == null)
                wontLines.Add(Fill("gui.fix.item", new() { ["check"] = Label(e.Request.Path), ["text"] = Reason(now) }));
        }
        wontLines.AddRange(fixedWont);
        Part(WillPanel, Fill("gui.fix.will", new() { ["files"] = (double)FilesToFix }), willLines);
        Part(WontPanel, T("gui.fix.wont"), wontLines);
        ddsText.Text = Fill("gui.mapfix.dds_note", new() { ["files"] = (double)ddsAlone, ["format"] = FormatName() });
        ddsNote.Visibility = ddsAlone > 0 && settings.WarnBeforeDdsReencode ? Visibility.Visible : Visibility.Collapsed;
        largeText.Text = Fill("gui.mapfix.large_note", new() { ["files"] = (double)large });
        largeNote.Visibility = large > 0 && settings.WarnBeforeLargeBc7 ? Visibility.Visible : Visibility.Collapsed;
        int files = FilesToFix;
        FixButton.Content = Fill("gui.fix.fix_files", new() { ["files"] = (double)files });
        FixButton.IsEnabled = files > 0;
    }

    /// <summary>What a write will change: the file's label, then each change indented (a pair's image named first).</summary>
    IEnumerable<string> WillLines(MapFixRequest r)
    {
        yield return Label(r.Path);
        var source = r.Source;
        if (source != null && r.Use != MapSourceChoice.Dds && Files(r) == 2)
            yield return "  " + Label(source.Path) + "  " + Item(LayoutCheck.Id, FixDetail(Row(source.Results, LayoutCheck.Id)!));
        bool viaSource = source != null && r.Use != MapSourceChoice.Dds
            && (Files(r) == 2 || Row(r.Results, LayoutCheck.Id)?.DetailKey != Row(source.Results, LayoutCheck.Id)?.DetailKey);
        if (viaSource)
            yield return "  " + Item(LayoutCheck.Id, T("layout.fix_from_source"));
        else if (r.Chosen.Contains(LayoutCheck.Id))
            yield return "  " + Item(LayoutCheck.Id, FixDetail(Row(r.Results, LayoutCheck.Id)!));
        if (r.Chosen.Contains(DdsFormatCheck.Id) || viaSource && Row(r.Results, DdsFormatCheck.Id)?.DetailKey == "dds_format.srgb")
            yield return "  " + Item(DdsFormatCheck.Id, T("dds_format.fix_unorm"));
    }

    /// <summary>Why no answer changes a map: nothing to change, a grey or palette source, or the runner's own reason.</summary>
    string Reason(MapForecast f) => f.Status == FileFixStatus.NothingToChange ? T("gui.mapfix.reason.nothing")
        : f.Kind == FixKinds.GreyWrite ? T("gui.mapfix.reason.grey")
        : f.Kind == FixKinds.PaletteWrite ? T("gui.mapfix.reason.palette")
        : T($"fix.kind.{f.Kind}");

    string FixDetail(CheckResult row) => T(MapFixChoice.FixDetailKey(MapFixChoice.Outcome(row.DetailKey)) ?? "layout.fix_from_source");

    string FormatName() => options.Format == MapWriteOptions.Bc7
        ? Fill("gui.mapfix.format_bc7", new() { ["encoder"] = options.Bc7Encoder.ToUpperInvariant() })
        : T("gui.mapfix.format_rgba32");

    string Label(string path) => FileLabels.Of(labels, path);

    string Item(string checkId, string text) => Fill("gui.fix.item", new() { ["check"] = Strings.CheckName(checkId, culture), ["text"] = text });

    CheckBox Box(string text, string sub = "")
    {
        var content = new StackPanel();
        // TextBlocks, not strings: a string content reads its first underscore as an access key.
        content.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        if (sub.Length > 0)
        {
            // A reference, not a lookup: the theme's brushes are there only once the theme is applied.
            var line = new TextBlock { Text = sub, TextWrapping = TextWrapping.Wrap };
            line.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            content.Children.Add(line);
        }
        var box = new CheckBox { Content = content, Margin = new Thickness(0, 2, 0, 2) };
        box.Checked += (_, _) => Recompute();
        box.Unchecked += (_, _) => Recompute();
        return box;
    }

    RadioButton Radio(string text, string group)
    {
        var radio = new RadioButton { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, GroupName = group, Margin = new Thickness(16, 2, 0, 2) };
        radio.Checked += (_, _) => Recompute();
        return radio;
    }

    /// <summary>A tick or radio's label, as shown (its first line).</summary>
    internal static string Label(ContentControl control) => control.Content switch
    {
        TextBlock block => block.Text,
        StackPanel { Children: [TextBlock first, ..] } => first.Text,
        _ => "",
    };

    static Border Note(TextBlock text, CheckBox dontShow)
    {
        text.SetResourceReference(TextBlock.ForegroundProperty, "Band.Fore");
        var panel = new StackPanel();
        panel.Children.Add(text);
        dontShow.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(dontShow);
        var border = new Border { Child = panel, Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 12, 0, 0) };
        border.SetResourceReference(Border.BackgroundProperty, "Band.Back");
        return border;
    }

    static TextBlock Wrapped() => new() { TextWrapping = TextWrapping.Wrap };

    static void Part(StackPanel panel, string heading, IReadOnlyList<string> lines)
    {
        panel.Children.Clear();
        if (lines.Count == 0)
            return;
        panel.Children.Add(Heading(heading));
        foreach (var line in lines)
            panel.Children.Add(Line(line.TrimStart(), file: !line.StartsWith(' ')));
    }

    static TextBlock Line(string text, bool file) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(file ? 0 : 16, file ? 4 : 1, 0, 1),
        FontWeight = file ? FontWeights.SemiBold : FontWeights.Normal,
    };

    static TextBlock Heading(string text, double top = 12) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        FontSize = 15,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 4),
    };

    /// <summary>The texts shown in a panel, in order: lines, headings, tick and radio labels.</summary>
    static IReadOnlyList<string> Texts(Panel panel) => panel.Children.Cast<UIElement>().SelectMany(child => child switch
    {
        TextBlock block => new[] { block.Text },
        DockPanel dock => dock.Children.OfType<TextBlock>().Select(t => t.Text),
        ContentControl control => new[] { Label(control) },
        _ => Array.Empty<string>(),
    }).ToList();

    static CheckResult? Row(IReadOnlyList<CheckResult> rows, string checkId) => rows.FirstOrDefault(r => r.CheckId == checkId);

    string T(string key) => Strings.Get(key, culture);

    string Fill(string key, Dictionary<string, object> values) => Strings.Fill(T(key), values);

    void OnFix(object sender, RoutedEventArgs e) => DialogResult = true;
}
