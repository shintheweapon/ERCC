using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Settings;
using Microsoft.Win32;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// Settings: language, theme, texconv path, warnings, the second tangent, the memory limit and the backup note. A language or theme change shows in this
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
        Localized("gui.settings.memory", s => MemoryHeading.Text = s);
        Localized("gui.settings.memory_note", _ => MemoryNote.Text = Note());
        Localized("gui.settings.memory.gb", _ => ShowMemoryLimit());
        Localized("gui.settings.backups", s => BackupsHeading.Text = s);
        Localized("gui.settings.backup_note", s => BackupNote.Text = s);
        Localized("gui.ok", s => OkButton.Content = s);
        Localized("gui.cancel", s => CancelButton.Content = s);

        TexconvBox.Text = settings.TexconvPath;
        DdsWarning.IsChecked = settings.WarnBeforeDdsReencode;
        choices[Math.Max(0, Array.IndexOf(SecondTangentValues, settings.SecondTangent))].IsChecked = true;
        // An unknown saved value shows the default, as AppSettings reads it.
        MemoryLimitSlider.Value = Math.Max(0, MemoryLimit.Choices.ToList().IndexOf(settings.MemoryLimitGb));
        MemoryLimitSlider.ValueChanged += (_, _) => ShowMemoryLimit();
        MemoryLimitSlider.SizeChanged += (_, _) => PlaceMemoryLabels();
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
        MemoryLimitGb = MemoryLimit.Choices[(int)Math.Round(MemoryLimitSlider.Value)],
    };

    /// <summary>The memory limit slider: one stop per <see cref="MemoryLimit.Choices"/>, in their order.</summary>
    internal Slider MemoryLimitChoice => MemoryLimitSlider;

    /// <summary>The labels under the slider's stops, in their order.</summary>
    internal IReadOnlyList<string> MemoryLimitLabels => MemoryLabels.Children.OfType<TextBlock>().Select(t => t.Text).ToList();

    /// <summary>Where each label sits along the slider: its left and right edges, from the slider's left edge.</summary>
    internal IReadOnlyList<(double Left, double Right)> MemoryLabelPositions => MemoryLabels.Children.OfType<TextBlock>()
        .Select(t => MemoryLabels.TranslatePoint(new Point(Canvas.GetLeft(t), 0), MemoryLimitSlider).X)
        .Zip(MemoryLabels.Children.OfType<TextBlock>(), (left, t) => (left, left + t.ActualWidth)).ToList();

    /// <summary>The text beside the heading: the limit chosen.</summary>
    internal string MemoryLimitShown => MemoryValue.Text;

    /// <summary>The note under the slider.</summary>
    internal string MemoryLimitNote => MemoryNote.Text;

    /// <summary>A limit's name: "2 GB" and so on, or "No limit" for 0.</summary>
    string LimitName(int gb) => gb == 0
        ? Strings.Get("gui.settings.memory.unlimited", culture)
        : Strings.Fill(Strings.Get("gui.settings.memory.gb", culture), new Dictionary<string, object> { ["gb"] = Gb(gb * (1L << 30)) });

    /// <summary>A size in GB to one decimal place, as the note shows it ("2", "31.9").</summary>
    static string Gb(long bytes) => (bytes / (double)(1L << 30)).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The note: this computer's memory, the limit in force now, and what the limit does.</summary>
    string Note()
    {
        long total = ComputerMemory.Total, now = MemoryLimit.InForce;
        string GbName(long bytes) => Strings.Fill(Strings.Get("gui.settings.memory.gb", culture), new Dictionary<string, object> { ["gb"] = Gb(bytes) });
        return Strings.Fill(Strings.Get("gui.settings.memory_note", culture), new Dictionary<string, object>
        {
            ["total"] = GbName(total),
            // With no limit, the runtime gives the computer's memory as the limit.
            ["now"] = total > 0 && now >= total ? Strings.Get("gui.settings.memory.unlimited", culture) : GbName(now),
        });
    }

    /// <summary>The chosen limit beside the heading, and the labels under the stops.</summary>
    void ShowMemoryLimit()
    {
        MemoryValue.Text = LimitName(MemoryLimit.Choices[(int)Math.Round(MemoryLimitSlider.Value)]);
        MemoryLabels.Children.Clear();
        foreach (int gb in MemoryLimit.Choices)
        {
            var label = new TextBlock { Text = LimitName(gb) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            MemoryLabels.Children.Add(label);
        }
        PlaceMemoryLabels();
    }

    /// <summary>
    /// Centres each label under its tick. The ticks run across the track from half a thumb in from each end, so the
    /// labels are placed from the track's thumb once the slider has its size.
    /// </summary>
    void PlaceMemoryLabels()
    {
        if (MemoryLimitSlider.Template?.FindName("PART_Track", MemoryLimitSlider) is not Track { ActualWidth: > 0 } track)
            return;
        double thumb = track.Thumb?.ActualWidth ?? 0;
        double start = track.TranslatePoint(new Point(thumb / 2, 0), MemoryLabels).X;
        double step = (track.ActualWidth - thumb) / (MemoryLimit.Choices.Count - 1);
        var labels = MemoryLabels.Children.OfType<TextBlock>().ToList();
        for (int i = 0; i < labels.Count; i++)
        {
            labels[i].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = labels[i].DesiredSize.Width;
            // The end labels stay inside the canvas.
            double left = Math.Clamp(start + i * step - width / 2, 0, Math.Max(0, MemoryLabels.Width - width));
            Canvas.SetLeft(labels[i], left);
        }
    }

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
