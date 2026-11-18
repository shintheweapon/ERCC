using System.Globalization;
using System.Windows;
using ERConventionChecker.Core.Settings;
using Microsoft.Win32;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// Settings: language, theme, texconv path, warnings, the second tangent and the backup note. A language or theme change shows in this
/// window at once, and in the main window on OK. <see cref="Result"/> holds the settings chosen.
/// </summary>
internal partial class SettingsWindow : Window
{
    static readonly string[] LanguageValues = { AppSettings.SystemLanguage, AppSettings.EnglishLanguage, AppSettings.ChineseLanguage };

    /// <summary>The second-tangent values, in the drop-down's order (<c>FixOptions.FromName</c> spells them).</summary>
    static readonly string[] SecondTangentValues = { "always", "copy-where-matched", "leave" };
    static readonly string[] ThemeValues = { AppSettings.SystemTheme, AppSettings.LightTheme, AppSettings.DarkTheme };

    readonly AppSettings original;
    readonly CultureInfo systemCulture;
    readonly Func<SystemLook> system;
    readonly List<(string Key, Action<string> Set)> texts = new();
    CultureInfo culture;
    bool localizing;

    public SettingsWindow(AppSettings settings, CultureInfo culture, CultureInfo systemCulture, Func<SystemLook> system)
    {
        InitializeComponent();
        original = settings;
        this.culture = culture;
        this.systemCulture = systemCulture;
        this.system = system;
        Localized("gui.settings", s => Title = s);
        Localized("gui.settings.language", s => LanguageHeading.Text = s);
        Localized("gui.settings.theme", s => ThemeHeading.Text = s);
        Localized("gui.settings.texconv", s => TexconvHeading.Text = s);
        Localized("gui.settings.browse", s => BrowseButton.Content = s);
        Localized("gui.settings.texconv_note", s => TexconvNote.Text = s);
        Localized("gui.settings.warnings", s => WarningsHeading.Text = s);
        Localized("gui.settings.dds_warning", s => DdsWarning.Content = s);
        Localized("gui.settings.second_tangent", s => SecondTangentHeading.Text = s);
        Localized("gui.settings.second_tangent_note", s => SecondTangentNote.Text = s);
        var choices = SecondTangentButtons;
        foreach (var (key, button) in new[] { "always", "copy_where_matched", "leave" }.Zip(choices))
            Localized($"gui.settings.second_tangent.{key}", s => ((System.Windows.Controls.TextBlock)button.Content).Text = s);
        Localized("gui.settings.backups", s => BackupsHeading.Text = s);
        Localized("gui.settings.backup_note", s => BackupNote.Text = s);
        Localized("gui.ok", s => OkButton.Content = s);
        Localized("gui.cancel", s => CancelButton.Content = s);

        TexconvBox.Text = settings.TexconvPath;
        DdsWarning.IsChecked = settings.WarnBeforeDdsReencode;
        choices[Math.Max(0, Array.IndexOf(SecondTangentValues, settings.SecondTangent))].IsChecked = true;
        Localize(Math.Max(0, Array.IndexOf(LanguageValues, settings.Language)), Math.Max(0, Array.IndexOf(ThemeValues, settings.Theme)));
        LanguageBox.SelectionChanged += (_, _) =>
        {
            if (localizing || LanguageBox.SelectedIndex < 0)
                return;
            this.culture = Strings.ForSetting(LanguageValues[LanguageBox.SelectedIndex], systemCulture);
            Localize(LanguageBox.SelectedIndex, ThemeBox.SelectedIndex);
        };
        ThemeBox.SelectionChanged += (_, _) =>
        {
            if (!localizing && ThemeBox.SelectedIndex >= 0)
                Theme.Apply(this, ThemeValues[ThemeBox.SelectedIndex], system());
        };
        SourceInitialized += (_, _) => Theme.Apply(this, Result.Theme, system());
        Theme.Apply(this, settings.Theme, system());
    }

    /// <summary>The settings as chosen in the window.</summary>
    public AppSettings Result => original with
    {
        Language = LanguageValues[Math.Max(0, LanguageBox.SelectedIndex)],
        Theme = ThemeValues[Math.Max(0, ThemeBox.SelectedIndex)],
        TexconvPath = TexconvBox.Text.Trim(),
        WarnBeforeDdsReencode = DdsWarning.IsChecked == true,
        SecondTangent = SecondTangentValues[Math.Max(0, Array.FindIndex(SecondTangentButtons, b => b.IsChecked == true))],
    };

    /// <summary>The second-tangent choices, in <see cref="SecondTangentValues"/>' order. Only their text follows the language.</summary>
    internal System.Windows.Controls.RadioButton[] SecondTangentButtons => new[] { SecondTangentAlways, SecondTangentMatched, SecondTangentLeave };

    internal System.Windows.Controls.ComboBox LanguageChoice => LanguageBox;

    internal System.Windows.Controls.ComboBox ThemeChoice => ThemeBox;

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    void Localize(int language, int theme)
    {
        // Refilling the lists raises SelectionChanged, which would localize again.
        localizing = true;
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        LanguageBox.Items.Clear();
        // The language names are written in their own language, so they read the same in either.
        foreach (var name in new[] { Strings.Get("gui.settings.language.system", culture), "English", "中文" })
            LanguageBox.Items.Add(name);
        ThemeBox.Items.Clear();
        foreach (var key in new[] { "gui.settings.theme.system", "gui.settings.theme.light", "gui.settings.theme.dark" })
            ThemeBox.Items.Add(Strings.Get(key, culture));
        LanguageBox.SelectedIndex = language;
        ThemeBox.SelectedIndex = theme;
        localizing = false;
    }

    void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "texconv.exe|texconv.exe|*.exe|*.exe", FileName = TexconvBox.Text };
        if (dialog.ShowDialog(this) == true)
            TexconvBox.Text = dialog.FileName;
    }

    void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
