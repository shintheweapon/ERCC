using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using Microsoft.Win32;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// Settings, in three tabs: General (language, theme, memory limit, backups), FLVER fixes (the second tangent) and
/// Normal maps (texconv's path and version, the fixed maps' format, the BC7 encoder, texconv's time limits, the
/// warnings). A language or theme change shows in this window at once, and in the main window on OK.
/// <see cref="Result"/> holds the settings chosen.
/// </summary>
internal partial class SettingsWindow : Window
{
    static readonly string[] LanguageValues = { AppSettings.SystemLanguage, AppSettings.EnglishLanguage, AppSettings.ChineseLanguage };

    /// <summary>The second-tangent values, in the buttons' order (<c>FixOptions.FromName</c> spells them).</summary>
    static readonly string[] SecondTangentValues = { "always", "copy-where-matched", "leave" };
    static readonly string[] ThemeValues = { AppSettings.SystemTheme, AppSettings.LightTheme, AppSettings.DarkTheme };

    readonly AppSettings original;
    readonly CultureInfo systemCulture;
    readonly Func<SystemLook> system;
    readonly List<(string Key, Action<string> Set)> texts = new();
    readonly ChoiceSlider memory, decode, encode;
    CultureInfo culture;
    bool localizing, closed;
    // The version line, in any language; lookups are numbered so that only the newest one's answer shows.
    Func<CultureInfo, string> versionLine = _ => "";
    int lookups;
    Task versionShown = Task.CompletedTask;

    public SettingsWindow(AppSettings settings, CultureInfo culture, CultureInfo systemCulture, Func<SystemLook> system)
    {
        InitializeComponent();
        original = settings;
        this.culture = culture;
        this.systemCulture = systemCulture;
        this.system = system;
        Localized("gui.settings", s => Title = s);
        Localized("gui.settings.tab.general", s => GeneralTab.Header = s);
        Localized("gui.settings.tab.flver", s => FlverTab.Header = s);
        Localized("gui.settings.tab.maps", s => MapsTab.Header = s);
        Localized("gui.settings.language", s => LanguageHeading.Text = s);
        Localized("gui.settings.theme", s => ThemeHeading.Text = s);
        Localized("gui.settings.texconv", s => TexconvHeading.Text = s);
        Localized("gui.settings.browse", s => BrowseButton.Content = s);
        Localized("gui.settings.texconv_note", s => TexconvNote.Text = s);
        Localized("gui.settings.warnings", s => WarningsHeading.Text = s);
        Localized("gui.settings.dds_warning", s => DdsWarning.Content = s);
        Localized("gui.settings.large_map_warning", s => LargeMapWarning.Content = s);
        Localized("gui.settings.map_format", s => MapFormatHeading.Text = s);
        foreach (var (format, button) in MapWriteOptions.Formats.Zip(MapFormatButtons))
            Localized($"gui.settings.map_format.{format}", s => Label(button).Text = s);
        Localized("gui.settings.bc7_encoder", s => EncoderHeading.Text = s);
        foreach (var (encoder, button) in MapWriteOptions.Encoders.Zip(EncoderButtons))
            Localized($"gui.settings.bc7_encoder.{encoder}", s => Label(button).Text = s);
        Localized("gui.settings.bc7_encoder_note", s => EncoderNote.Text = s);
        Localized("gui.settings.decode_time", s => DecodeHeading.Text = s);
        Localized("gui.settings.encode_time", s => EncodeHeading.Text = s);
        Localized("gui.settings.time_note", s => TimeNote.Text = s);
        Localized("gui.settings.texconv_version", _ => TexconvVersionText.Text = versionLine(culture));
        Localized("gui.settings.second_tangent", s => SecondTangentHeading.Text = s);
        Localized("gui.settings.second_tangent_note", s => SecondTangentNote.Text = s);
        foreach (var (key, button) in new[] { "always", "copy_where_matched", "leave" }.Zip(SecondTangentButtons))
            Localized($"gui.settings.second_tangent.{key}", s => Label(button).Text = s);
        Localized("gui.settings.memory", s => MemoryHeading.Text = s);
        Localized("gui.settings.memory_note", _ => MemoryNote.Text = Note());
        Localized("gui.settings.backups", s => BackupsHeading.Text = s);
        Localized("gui.settings.backup_note", s => BackupNote.Text = s);
        Localized("gui.ok", s => OkButton.Content = s);
        Localized("gui.cancel", s => CancelButton.Content = s);

        TexconvBox.Text = settings.TexconvPath;
        DdsWarning.IsChecked = settings.WarnBeforeDdsReencode;
        LargeMapWarning.IsChecked = settings.WarnBeforeLargeBc7;
        // An unknown saved value shows the default (the first of each list), as AppSettings reads it.
        MapFormatButtons[Math.Max(0, MapWriteOptions.Formats.ToList().IndexOf(settings.FixedMapFormat))].IsChecked = true;
        EncoderButtons[Math.Max(0, MapWriteOptions.Encoders.ToList().IndexOf(settings.Bc7Encoder))].IsChecked = true;
        SecondTangentButtons[Math.Max(0, Array.IndexOf(SecondTangentValues, settings.SecondTangent))].IsChecked = true;
        // An unknown saved value shows the default, as AppSettings reads it.
        memory = new ChoiceSlider(MemoryLimitSlider, MemoryLabels, MemoryValue, MemoryLimit.Choices, settings.MemoryLimitGb, MemoryLimit.DefaultGb, LimitName);
        decode = new ChoiceSlider(DecodeSlider, DecodeLabels, DecodeValue, TexconvLimits.DecodeChoices, settings.DecodeTimeoutMinutes, TexconvLimits.DefaultDecodeMinutes, MinutesName);
        encode = new ChoiceSlider(EncodeSlider, EncodeLabels, EncodeValue, TexconvLimits.EncodeChoices, settings.EncodeTimeoutMinutes, TexconvLimits.DefaultEncodeMinutes, MinutesName);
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
        // The version is looked up once the seams are set (init properties are set after the constructor).
        Loaded += (_, _) =>
        {
            FitTallestTab();
            LookUpVersion();
        };
        Closed += (_, _) => closed = true;
        TexconvBox.LostFocus += (_, _) => LookUpVersion();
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
        MemoryLimitGb = memory.Value,
        FixedMapFormat = MapWriteOptions.Formats[Math.Max(0, Array.FindIndex(MapFormatButtons, b => b.IsChecked == true))],
        Bc7Encoder = MapWriteOptions.Encoders[Math.Max(0, Array.FindIndex(EncoderButtons, b => b.IsChecked == true))],
        DecodeTimeoutMinutes = decode.Value,
        EncodeTimeoutMinutes = encode.Value,
        WarnBeforeLargeBc7 = LargeMapWarning.IsChecked == true,
    };

    /// <summary>
    /// Finds texconv's version at a path: null when it doesn't run or say. Tests give their own, except the opt-in
    /// test of the real texconv's version; the default runs texconv when the file exists.
    /// </summary>
    internal Func<string, string?> TexconvVersion { get; init; } = path => File.Exists(path) ? new TexconvProcess(path).Version() : null;

    /// <summary>The latest version lookup, done when its line shows; tests await it.</summary>
    internal Task VersionShown => versionShown;

    /// <summary>The three tabs, in their order.</summary>
    internal IReadOnlyList<TabItem> TabItems => new[] { GeneralTab, FlverTab, MapsTab };

    /// <summary>The page each tab shows, in the tabs' order.</summary>
    internal IReadOnlyList<FrameworkElement> Pages => new FrameworkElement[] { GeneralPage, FlverPage, MapsPage };

    /// <summary>The memory limit slider: one stop per <see cref="MemoryLimit.Choices"/>, in their order.</summary>
    internal Slider MemoryLimitChoice => memory.Control;

    /// <summary>The labels under the memory slider's stops, in their order.</summary>
    internal IReadOnlyList<string> MemoryLimitLabels => memory.Labels;

    /// <summary>Where each memory label sits along the slider: its left and right edges, from the slider's left edge.</summary>
    internal IReadOnlyList<(double Left, double Right)> MemoryLabelPositions => memory.Positions;

    /// <summary>The text beside the memory heading: the limit chosen.</summary>
    internal string MemoryLimitShown => memory.Shown;

    /// <summary>The note under the memory slider.</summary>
    internal string MemoryLimitNote => MemoryNote.Text;

    /// <summary>texconv's read and write time sliders.</summary>
    internal ChoiceSlider DecodeChoice => decode;

    internal ChoiceSlider EncodeChoice => encode;

    /// <summary>The output format's buttons, in <see cref="MapWriteOptions.Formats"/>' order.</summary>
    internal RadioButton[] MapFormatButtons => new[] { MapFormatRgba32, MapFormatBc7 };

    /// <summary>The BC7 encoder's buttons, in <see cref="MapWriteOptions.Encoders"/>' order.</summary>
    internal RadioButton[] EncoderButtons => new[] { EncoderCpu, EncoderGpu };

    internal CheckBox DdsWarningBox => DdsWarning;

    internal CheckBox LargeMapWarningBox => LargeMapWarning;

    internal TextBox TexconvPathBox => TexconvBox;

    /// <summary>The line under texconv's path: its version, or why there is none.</summary>
    internal string TexconvVersionShown => TexconvVersionText.Text;

    /// <summary>The second-tangent choices, in <see cref="SecondTangentValues"/>' order. Only their text follows the language.</summary>
    internal RadioButton[] SecondTangentButtons => new[] { SecondTangentAlways, SecondTangentMatched, SecondTangentLeave };

    internal ComboBox LanguageChoice => LanguageBox;

    internal ComboBox ThemeChoice => ThemeBox;

    /// <summary>A radio button's label: its content is a text block, so long labels wrap.</summary>
    internal static TextBlock Label(RadioButton button) => (TextBlock)button.Content;

    /// <summary>A memory limit's name: "2 GB" and so on, or "No limit" for 0.</summary>
    string LimitName(int gb) => gb == 0
        ? Strings.Get("gui.settings.memory.unlimited", culture)
        : Strings.Fill(Strings.Get("gui.settings.memory.gb", culture), new Dictionary<string, object> { ["gb"] = Gb(gb * (1L << 30)) });

    /// <summary>A time limit's name: "5 min" and so on, or "No limit" for 0.</summary>
    string MinutesName(int minutes) => minutes == 0
        ? Strings.Get("gui.settings.no_time_limit", culture)
        : Strings.Fill(Strings.Get("gui.settings.minutes", culture), new Dictionary<string, object> { ["minutes"] = (double)minutes });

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

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    void Localize(int language, int theme)
    {
        // Refilling the lists raises SelectionChanged, which would localize again.
        localizing = true;
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        foreach (var slider in new[] { memory, decode, encode })
            slider.Show();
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
        // Text in another language wraps to another height.
        if (IsLoaded)
            FitTallestTab();
    }

    /// <summary>
    /// Gives every tab's page the height of the tallest, so switching tabs never resizes the window. A tab control lays
    /// out only the selected page, so each is selected in turn and measured, then the selection is put back.
    /// </summary>
    void FitTallestTab()
    {
        int selected = Tabs.SelectedIndex;
        double tallest = 0;
        foreach (var page in Pages)
            page.MinHeight = 0;
        for (int i = 0; i < TabItems.Count; i++)
        {
            Tabs.SelectedIndex = i;
            UpdateLayout();
            tallest = Math.Max(tallest, Pages[i].ActualHeight);
        }
        foreach (var page in Pages)
            page.MinHeight = tallest;
        Tabs.SelectedIndex = selected;
        UpdateLayout();
    }

    /// <summary>
    /// Looks texconv's version up for the path in the box, on a worker thread; the line says what it found. A newer
    /// lookup's answer replaces an older one's, and an answer after the window closed is dropped.
    /// </summary>
    void LookUpVersion()
    {
        string path = TexconvBox.Text.Trim();
        int lookup = ++lookups;
        if (path.Length == 0 || !File.Exists(path))
        {
            ShowVersion(path.Length == 0 ? _ => "" : c => Strings.Get("gui.settings.texconv_no_file", c));
            versionShown = Task.CompletedTask;
            return;
        }
        ShowVersion(c => Strings.Get("gui.settings.texconv_checking", c));
        var find = TexconvVersion;
        versionShown = ShowFound(lookup, Task.Run(() => find(path)));
    }

    async Task ShowFound(int lookup, Task<string?> finding)
    {
        string? version;
        try
        {
            version = await finding;
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            // A lookup that fails says only that no version came back; Settings stays usable.
            version = null;
        }
        if (closed || lookup != lookups)
            return;
        ShowVersion(version == null
            ? c => Strings.Get("gui.settings.texconv_no_version", c)
            : c => Strings.Fill(Strings.Get("gui.settings.texconv_version", c), new Dictionary<string, object> { ["version"] = version }));
    }

    void ShowVersion(Func<CultureInfo, string> line)
    {
        versionLine = line;
        TexconvVersionText.Text = line(culture);
    }

    void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "texconv.exe|texconv.exe|*.exe|*.exe", FileName = TexconvBox.Text };
        if (dialog.ShowDialog(this) == true)
        {
            TexconvBox.Text = dialog.FileName;
            LookUpVersion();
        }
    }

    void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
