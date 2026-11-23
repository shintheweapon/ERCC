using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>One picture in the lit preview, with its caption.</summary>
internal sealed record PreviewPicture(BitmapSource Image, string Caption);

/// <summary>
/// What the lit preview shows besides its fixed texts: the file's label, its pictures, a line on the layout check's
/// result (a pass, or one that couldn't tell), and a message (reading, a run going, why it can't be shown).
/// </summary>
internal sealed record PreviewContent(string Label, IReadOnlyList<PreviewPicture> Pictures, string? Verdict, bool VerdictPass, string? Message);

/// <summary>
/// The lit preview (phase 5c part 5), a window of its own beside the main window: the light's mark, the file shown, one
/// picture or two (before and after the layout fix), the layout line, the bump to compare with and three notes on how to
/// read it. It only draws; the main window (MainWindow.Preview.cs) reads the map and says what to show.
/// </summary>
internal partial class MapPreviewWindow : Window
{
    CultureInfo culture;
    string theme;
    SystemLook system;

    public MapPreviewWindow(CultureInfo culture, string theme, SystemLook system, BitmapSource bump)
    {
        InitializeComponent();
        this.culture = culture;
        this.theme = theme;
        this.system = system;
        BumpImage.Source = bump;
        zoom.Changed += ShowZoom;
        Localize(culture);
        // The title bar takes its colour once the window has a handle (Theme.SetTitleBar), as the dialogs do.
        SourceInitialized += (_, _) => Theme.Apply(this, this.theme, this.system);
        IsDarkTheme = Theme.Apply(this, theme, system);
    }

    /// <summary>Whether the window shows the dark theme.</summary>
    internal bool IsDarkTheme { get; private set; }

    /// <summary>The file's label as shown.</summary>
    internal string LabelShown => LabelText.Text;

    /// <summary>The pictures' captions, in order.</summary>
    internal IReadOnlyList<string> CaptionsShown => Captions.Select(c => c.Text).ToList();

    /// <summary>The pictures, in order.</summary>
    internal IReadOnlyList<BitmapSource> PicturesShown => Images.Select(i => (BitmapSource)i.Source).ToList();

    /// <summary>The boxes the pictures are drawn in (each clips its zoomed picture), by column.</summary>
    List<Border> Boxes => Pictures.Children.OfType<Border>().OrderBy(Grid.GetColumn).ToList();

    /// <summary>The pictures' images, by column.</summary>
    List<Image> Images => Boxes.Select(b => (Image)b.Child).ToList();

    /// <summary>The pictures' captions, by column.</summary>
    List<TextBlock> Captions => Pictures.Children.OfType<TextBlock>().OrderBy(Grid.GetColumn).ToList();

    /// <summary>The layout line's text, or null when it doesn't show.</summary>
    internal string? VerdictShown => VerdictBand.Visibility == Visibility.Visible ? VerdictText.Text : null;

    /// <summary>Whether the layout line is a pass's (else one the check couldn't tell).</summary>
    internal bool VerdictIsPass { get; private set; }

    /// <summary>The message line's text; empty when there is none.</summary>
    internal string MessageShown => MessageText.Text;

    /// <summary>The bump's caption and the four notes (the zoom's last), in order.</summary>
    internal IReadOnlyList<string> NotesShown => new[] { BumpText.Text, NoteLight.Text, NoteBump.Text, NoteUse.Text, NoteZoom.Text };

    /// <summary>Whether the light's mark shows.</summary>
    internal bool MarkShown => Mark.Visibility == Visibility.Visible && Mark.Children.Count > 0;

    /// <summary>The pictures' drawn heights, in DIPs, in order.</summary>
    internal IReadOnlyList<double> PictureHeights
    {
        get
        {
            UpdateLayout();
            return Images.Select(i => i.ActualHeight).ToList();
        }
    }

    /// <summary>For each picture, the space between the picture's bottom and its caption's top, in DIPs.</summary>
    internal IReadOnlyList<double> CaptionGaps
    {
        get
        {
            UpdateLayout();
            return Images.Zip(Captions, (image, caption) =>
                caption.TranslatePoint(new Point(0, 0), Pictures).Y - image.TranslatePoint(new Point(0, image.ActualHeight), Pictures).Y).ToList();
        }
    }

    /// <summary>
    /// Whether every note (the light, bump and use notes and the zoom note) ends inside the window's content (the notes
    /// were once pushed out of view by a picture).
    /// </summary>
    internal bool NotesInView
    {
        get
        {
            UpdateLayout();
            return new[] { NoteLight, NoteBump, NoteUse, NoteZoom }.All(note =>
                note.ActualHeight > 0 && Bottom(note) <= Root.ActualHeight + 0.5);
        }
    }

    /// <summary>The space from the lowest caption's bottom to the zoom note's top, in DIPs.</summary>
    internal double ZoomNoteGap
    {
        get
        {
            UpdateLayout();
            return NoteZoom.TranslatePoint(new Point(0, 0), Root).Y - Captions.Max(Bottom);
        }
    }

    /// <summary>Whether the zoom note ends above the divider's top.</summary>
    internal bool ZoomNoteAboveDivider
    {
        get
        {
            UpdateLayout();
            return Bottom(NoteZoom) <= Divider.TranslatePoint(new Point(0, 0), Root).Y + 0.5;
        }
    }

    /// <summary>The zoom note's text alignment, and whether its foreground is the window's secondary text brush.</summary>
    internal (TextAlignment Alignment, bool SecondaryText) ZoomNoteLook =>
        (NoteZoom.TextAlignment, ReferenceEquals(NoteZoom.Foreground, TryFindResource("TextFillColorSecondaryBrush")));

    /// <summary>An element's bottom in the window's content, in DIPs.</summary>
    double Bottom(FrameworkElement element) => element.TranslatePoint(new Point(0, element.ActualHeight), Root).Y;

    /// <summary>Sets the window's own texts in a language.</summary>
    internal void Localize(CultureInfo language)
    {
        culture = language;
        Title = T("gui.preview.title");
        BumpText.Text = T("gui.preview.bump");
        NoteLight.Text = T("gui.preview.note_light");
        NoteBump.Text = T("gui.preview.note_bump");
        NoteUse.Text = T("gui.preview.note_use");
        NoteZoom.Text = T("gui.preview.zoom_note");
    }

    /// <summary>Takes a theme setting, as the main window's.</summary>
    internal void ApplyTheme(string setting, SystemLook look)
    {
        theme = setting;
        system = look;
        IsDarkTheme = Theme.Apply(this, theme, system);
        ShowVerdictColours();
    }

    /// <summary>
    /// Shows the file, its pictures, the layout line and the message. <paramref name="keepZoom"/> keeps the zoom (the
    /// same map shown again, as after a language switch); any other content starts at the whole map.
    /// </summary>
    internal void ShowContent(PreviewContent content, bool keepZoom = false)
    {
        LabelText.Text = content.Label;
        // A row of pictures filling the height left, over a row of captions as tall as the longest, so each caption sits
        // under its picture even when another caption wraps to two lines.
        Pictures.Children.Clear();
        Pictures.ColumnDefinitions.Clear();
        captionTexts = content.Pictures.Select(p => p.Caption).ToList();
        for (int column = 0; column < content.Pictures.Count; column++)
        {
            var picture = content.Pictures[column];
            Pictures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var box = Box(picture.Image, column);
            var caption = new TextBlock
            {
                Text = picture.Caption, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(3, 4, 3, 0),
            };
            Grid.SetColumn(box, column);
            Grid.SetColumn(caption, column);
            Grid.SetRow(caption, 1);
            Pictures.Children.Add(box);
            Pictures.Children.Add(caption);
        }
        if (keepZoom)
            ShowZoom();
        else
            zoom.Reset();
        VerdictText.Text = content.Verdict ?? "";
        VerdictIsPass = content.VerdictPass;
        VerdictBand.Visibility = content.Verdict != null ? Visibility.Visible : Visibility.Collapsed;
        ShowVerdictColours();
        MessageText.Text = content.Message ?? "";
        MessageText.Visibility = content.Message != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A pass's line in the result list's Pass colours, one that couldn't tell in its Inconclusive colours.</summary>
    void ShowVerdictColours()
    {
        string tag = VerdictIsPass ? "Tag.Pass" : "Tag.Inconclusive";
        VerdictBand.SetResourceReference(Border.BackgroundProperty, tag + ".Back");
        VerdictText.SetResourceReference(TextBlock.ForegroundProperty, tag + ".Fore");
    }

    string T(string key) => Strings.Get(key, culture);
}
