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

    /// <summary>The pictures' images, by column.</summary>
    List<Image> Images => Pictures.Children.OfType<Image>().OrderBy(Grid.GetColumn).ToList();

    /// <summary>The pictures' captions, by column.</summary>
    List<TextBlock> Captions => Pictures.Children.OfType<TextBlock>().OrderBy(Grid.GetColumn).ToList();

    /// <summary>The layout line's text, or null when it doesn't show.</summary>
    internal string? VerdictShown => VerdictBand.Visibility == Visibility.Visible ? VerdictText.Text : null;

    /// <summary>Whether the layout line is a pass's (else one the check couldn't tell).</summary>
    internal bool VerdictIsPass { get; private set; }

    /// <summary>The message line's text; empty when there is none.</summary>
    internal string MessageShown => MessageText.Text;

    /// <summary>The bump's caption and the three notes, in order.</summary>
    internal IReadOnlyList<string> NotesShown => new[] { BumpText.Text, NoteLight.Text, NoteBump.Text, NoteUse.Text };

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

    /// <summary>Whether the last note ends inside the window's content (it was once pushed out of view by a picture).</summary>
    internal bool NotesInView
    {
        get
        {
            UpdateLayout();
            double bottom = NoteUse.TranslatePoint(new Point(0, NoteUse.ActualHeight), Root).Y;
            return NoteUse.ActualHeight > 0 && bottom <= Root.ActualHeight + 0.5;
        }
    }

    /// <summary>Sets the window's own texts in a language.</summary>
    internal void Localize(CultureInfo language)
    {
        culture = language;
        Title = T("gui.preview.title");
        BumpText.Text = T("gui.preview.bump");
        NoteLight.Text = T("gui.preview.note_light");
        NoteBump.Text = T("gui.preview.note_bump");
        NoteUse.Text = T("gui.preview.note_use");
    }

    /// <summary>Takes a theme setting, as the main window's.</summary>
    internal void ApplyTheme(string setting, SystemLook look)
    {
        theme = setting;
        system = look;
        IsDarkTheme = Theme.Apply(this, theme, system);
        ShowVerdictColours();
    }

    /// <summary>Shows the file, its pictures, the layout line and the message.</summary>
    internal void ShowContent(PreviewContent content)
    {
        LabelText.Text = content.Label;
        // A row of pictures filling the height left, over a row of captions as tall as the longest, so each caption sits
        // under its picture even when another caption wraps to two lines.
        Pictures.Children.Clear();
        Pictures.ColumnDefinitions.Clear();
        for (int column = 0; column < content.Pictures.Count; column++)
        {
            var picture = content.Pictures[column];
            Pictures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var image = new Image { Source = picture.Image, Stretch = Stretch.Uniform, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Bottom };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var caption = new TextBlock
            {
                Text = picture.Caption, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(3, 4, 3, 0),
            };
            Grid.SetColumn(image, column);
            Grid.SetColumn(caption, column);
            Grid.SetRow(caption, 1);
            Pictures.Children.Add(image);
            Pictures.Children.Add(caption);
        }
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
