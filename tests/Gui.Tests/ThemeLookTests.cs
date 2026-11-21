using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Every control keeps the Fluent look: each button, tick box, radio button, slider, drop-down and text box in a shown
/// window, unless the window gives it a template of its own, draws with the template of the theme's own style for its
/// type. Why (5c part 2): a style based on the implicit radio-button style resolved to the classic style, because the
/// Fluent theme comes with <c>ThemeMode</c>, set after the XAML loads; 137 tests passed and only a screenshot showed it.
/// </summary>
public sealed class ThemeLookTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    static readonly Type[] Themed =
        { typeof(Button), typeof(CheckBox), typeof(RadioButton), typeof(Slider), typeof(ComboBox), typeof(TextBox) };

    /// <summary>
    /// The template an unstyled control of <paramref name="type"/> gets in <paramref name="window"/>: one is added to the
    /// window's root panel, laid out, read and taken out again. (Reading the theme style's template setter is not enough:
    /// the theme's slider style picks its template by orientation, likely through a trigger.)
    /// </summary>
    static ControlTemplate? ThemeTemplate(Window window, Type type)
    {
        var panel = (Panel)window.Content;
        var probe = (Control)Activator.CreateInstance(type)!;
        panel.Children.Add(probe);
        window.UpdateLayout();
        var template = probe.Template;
        panel.Children.Remove(probe);
        return template;
    }

    static IEnumerable<DependencyObject> Tree(DependencyObject node)
    {
        yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Tree(VisualTreeHelper.GetChild(node, i)))
                yield return child;
    }

    /// <summary>
    /// The themed controls in the window's visual tree that draw with another template than the theme's, as lines. Left
    /// out: parts of another control's template (a drop-down's own button), and controls the window gives a template of
    /// its own (the file header row's button, in the main window's <c>HeaderRow</c>).
    /// </summary>
    static List<string> OffTheme(Window window)
    {
        var lines = new List<string>();
        int checkedControls = 0;
        var controls = Tree(window).OfType<Control>().Where(c => Themed.Contains(c.GetType())).ToList();
        var expectedOf = controls.Select(c => c.GetType()).Distinct().ToDictionary(t => t, t => ThemeTemplate(window, t));
        foreach (var control in controls)
        {
            if (control.TemplatedParent != null || control.ReadLocalValue(Control.TemplateProperty) != DependencyProperty.UnsetValue)
                continue;
            checkedControls++;
            var expected = expectedOf[control.GetType()];
            if (expected == null || !ReferenceEquals(control.Template, expected))
                lines.Add($"{control.GetType().Name} {(control as FrameworkElement).Name} '{Label(control)}'");
        }
        Assert.True(checkedControls > 0, "no themed control was found: the walk reached nothing");
        return lines;
    }

    static string Label(Control control) => control switch
    {
        ContentControl { Content: TextBlock t } => t.Text,
        ContentControl { Content: string s } => s,
        _ => "",
    };

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void EverySettingsTabKeepsTheThemesLook(string theme) => Sta.Run(async () =>
    {
        var dialog = new SettingsWindow(new AppSettings { Theme = theme }, Strings.English, English, () => new SystemLook(false, false))
        {
            TexconvVersion = _ => null,
        };
        dialog.Show();
        await dialog.VersionShown;
        var off = new List<string>();
        foreach (var tab in dialog.TabItems)
        {
            tab.IsSelected = true;
            Sta.Settle();
            off.AddRange(OffTheme(dialog).Select(line => $"{tab.Header}: {line}"));
        }
        Assert.True(off.Count == 0, string.Join("\n", off.Distinct()));
        dialog.Close();
    });

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void TheMainWindowKeepsTheThemesLook(string theme) => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = new MainWindow(new FixedSource(outcomes), new AppSettings { Theme = theme }, Path.Combine(samples.Folder, "settings.json"),
            English, () => new SystemLook(false, false));
        window.Show();
        await window.CheckAsync(samples.Files(outcomes));
        Sta.Settle();
        var off = OffTheme(window);
        Assert.True(off.Count == 0, string.Join("\n", off.Distinct()));
        window.Close();
    });

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void TheNormalMapsTabKeepsTheThemesLook(string theme) => Sta.Run(async () =>
    {
        string dds = Path.Combine(samples.Folder, "a_n.dds"), image = Path.Combine(samples.Folder, "s.png");
        File.WriteAllBytes(dds, Array.Empty<byte>());
        File.WriteAllBytes(image, Array.Empty<byte>());
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new AppSettings { Theme = theme },
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds"), MapWindowTests.MapOutcome("s.png") }),
            PickSourceFile = () => image,
        };
        window.Show();
        await window.CheckAsync(new[] { dds });
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items[0];
        Sta.Settle();
        await window.PickSourceAsync();
        Sta.Settle();
        Assert.True(window.PickSourceButton.IsEnabled);
        Assert.Contains(window.MapList.Rows.Entries, e => e.IsSourceLine);
        var off = OffTheme(window);
        Assert.True(off.Count == 0, string.Join("\n", off.Distinct()));
        window.Close();
    });

    /// <summary>
    /// The lit preview has no themed control of its own (it only draws), so instead: it takes the theme, and its layout
    /// line takes the result list's Pass and Inconclusive colours, also after a switch of theme.
    /// </summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void TheLitPreviewTakesTheThemeAndItsLineTheResultColours(string theme) => Sta.Run(() =>
    {
        var picture = System.Windows.Media.Imaging.BitmapSource.Create(2, 2, 96, 96, PixelFormats.Gray8, null, new byte[4], 2);
        picture.Freeze();
        var window = new MapPreviewWindow(Strings.English, theme, new SystemLook(false, false), picture);
        window.Show();
        foreach (var setting in new[] { theme, theme == "dark" ? "light" : "dark" })
        {
            window.ApplyTheme(setting, new SystemLook(false, false));
            bool dark = setting == "dark";
            Assert.Equal(dark, window.IsDarkTheme);
            Assert.Equal(dark ? ThemeMode.Dark : ThemeMode.Light, window.ThemeMode);
            foreach (bool pass in new[] { true, false })
            {
                window.ShowContent(new PreviewContent("a_n.dds", new[] { new PreviewPicture(picture, "As the game reads it") }, "line", pass, null));
                Sta.Settle();
                string tag = pass ? "Tag.Pass" : "Tag.Inconclusive";
                Assert.Equal(Theme.ColourOf(tag + ".Back", dark), ((SolidColorBrush)window.VerdictBand.Background).Color);
                Assert.Equal(Theme.ColourOf(tag + ".Fore", dark), ((SolidColorBrush)window.VerdictText.Foreground).Color);
            }
        }
        window.Close();
    });

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void TheSaveDdsDialogKeepsTheThemesLook(string theme) => Sta.Run(() =>
    {
        var dialog = SaveDdsWindowTests.EveryPart(new AppSettings { Theme = theme, FixedMapFormat = Core.Maps.MapWriteOptions.Bc7 }, Strings.English);
        dialog.Show();
        foreach (var box in dialog.LayoutBoxes)
            box.IsChecked = true;
        Sta.Settle();
        Assert.True(dialog.LargeNoteShown, "the large-map note isn't shown, so its controls aren't checked");
        var off = OffTheme(dialog);
        Assert.True(off.Count == 0, string.Join("\n", off.Distinct()));
        dialog.Close();
    });

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void TheMapFixDialogKeepsTheThemesLook(string theme) => Sta.Run(() =>
    {
        var dialog = MapFixWindowTests.EveryPart(new AppSettings { Theme = theme, FixedMapFormat = Core.Maps.MapWriteOptions.Bc7 }, Strings.English);
        dialog.Show();
        foreach (var box in dialog.LayoutBoxes)
            box.IsChecked = true;
        Sta.Settle();
        Assert.True(dialog.DdsNoteShown && dialog.LargeNoteShown, "a note isn't shown, so its controls aren't checked");
        var off = OffTheme(dialog);
        Assert.True(off.Count == 0, string.Join("\n", off.Distinct()));
        dialog.Close();
    });

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void TheFixDialogKeepsTheThemesLook(string theme) => Sta.Run(() =>
    {
        var (preview, inconclusive) = FixWindowTests.EveryPart();
        var dialog = new FixDialog(FixWindowTests.Preview(preview, inconclusive), new AppSettings { Theme = theme }, Strings.English,
            new SystemLook(false, false));
        dialog.Show();
        Sta.Settle();
        var off = OffTheme(dialog);
        Assert.True(off.Count == 0, string.Join("\n", off.Distinct()));
        dialog.Close();
    });
}
