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
    internal IReadOnlyList<string> CaptionsShown => Pictures.Children.OfType<StackPanel>()
        .Select(p => p.Children.OfType<TextBlock>().Single().Text).ToList();

    /// <summary>The pictures, in order.</summary>
    internal IReadOnlyList<BitmapSource> PicturesShown => Pictures.Children.OfType<StackPanel>()
        .Select(p => (BitmapSource)p.Children.OfType<Image>().Single().Source).ToList();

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

    /// <summary>
    /// The tallest a picture is drawn, so at the window's first size the bump and the notes show under one picture without
    /// scrolling (a picture as wide as the window pushed them out of view).
    /// </summary>
    const double PictureHeight = 240;

    /// <summary>Whether the last note ends inside the visible part of the window, unscrolled.</summary>
    internal bool NotesInView
    {
        get
        {
            UpdateLayout();
            double bottom = NoteUse.TranslatePoint(new Point(0, NoteUse.ActualHeight), Scroller).Y;
            return Scroller.VerticalOffset == 0 && bottom <= Scroller.ViewportHeight;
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
        Pictures.Children.Clear();
        Pictures.Columns = Math.Max(1, content.Pictures.Count);
        foreach (var picture in content.Pictures)
        {
            var image = new Image { Source = picture.Image, Stretch = Stretch.Uniform, MaxHeight = PictureHeight, Margin = new Thickness(3, 0, 3, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            Pictures.Children.Add(new StackPanel
            {
                Children =
                {
                    image,
                    new TextBlock { Text = picture.Caption, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(3, 4, 3, 0) },
                },
            });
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
