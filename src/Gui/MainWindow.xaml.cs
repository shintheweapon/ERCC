using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Settings;
using Microsoft.Win32;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The main window: Add files, Settings, a note that files and folders can be dropped anywhere on the window (the
/// window takes drops), and the FLVER and Normal maps tabs. The layout is in
/// MainWindow.xaml; this file sets the text, the theme and the buttons; MainWindow.Check.cs runs the checks. Each tab's
/// list is a <see cref="ResultList"/>.
/// </summary>
internal partial class MainWindow : Window
{
    readonly IResultSource source;
    readonly string settingsPath;
    readonly CultureInfo systemCulture;
    readonly Func<SystemLook> system;
    readonly List<(string Key, Action<string> Set)> texts = new();
    // The FLVER tab's Fix selected, in its list's Actions (made here: a XAML-defined control's content can't hold
    // named elements).
    internal readonly Button FixButton = new() { IsEnabled = false };
    AppSettings settings;
    CultureInfo culture;

    public MainWindow(IResultSource source, AppSettings settings, string settingsPath, CultureInfo systemCulture, Func<SystemLook> system)
    {
        InitializeComponent();
        this.source = source;
        this.settings = settings;
        this.settingsPath = settingsPath;
        this.systemCulture = systemCulture;
        this.system = system;
        culture = Strings.ForSetting(settings.Language, systemCulture);
        FixButton.Click += OnFixSelected;
        FlverList.Actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { FixButton } };

        // The version after the name, so screenshots and reports say which build they come from.
        Localized("gui.title", s => Title = $"{s} {AppVersion.Short}");
        Localized("gui.add_files", s => AddButton.Content = s);
        Localized("gui.check_again", s => CheckAgainButton.Content = s);
        Localized("gui.settings", s => SettingsButton.Content = s);
        Localized("gui.drop", s => DropText.Text = s);
        Localized("gui.tab.flver", s => FlverTab.Header = s);
        Localized("gui.tab.normal_maps", s => NormalMapsTab.Header = s);
        Localized("gui.fix", s => FixButton.Content = s);
        Localized("gui.cancel", s => CancelButton.Content = s);
        Localized("gui.texconv_missing", s => TexconvText.Text = s);
        SetUpMaps();
        SetUpRemove();

        FlverList.TicksChanged += (_, _) => ShowFixButton();
        DragOver += OnDragOver;
        Drop += OnDrop;
        // Windows' setting event is static: it holds whatever subscribes until it lets go. Subscribed once the window has
        // its Windows window, so a window built and never shown (as in tests) holds nothing; Closed only follows a shown
        // window, and removing a handler never added does nothing.
        SourceInitialized += (_, _) =>
        {
            Theme.SetTitleBar(this, IsDarkTheme);
            SystemEvents.UserPreferenceChanged += OnWindowsSettingChanged;
        };
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnWindowsSettingChanged;
        Localize(culture);
        ApplyTheme();
        ShowNormalMapsState();
    }

    /// <summary>The language the window shows.</summary>
    internal CultureInfo Culture => culture;

    /// <summary>Whether the window shows the dark theme (and asks Windows for a dark title bar).</summary>
    internal bool IsDarkTheme { get; private set; }

    /// <summary>The FLVER tab's rows.</summary>
    ResultRows rows => FlverList.Rows;

    // Test seams, as before the list became a control: they are the FLVER tab's.
    internal ResultRows Rows => FlverList.Rows;

    internal DataGrid Grid => FlverList.Grid;

    internal Button Fix => FixButton;

    internal Button CheckAgain => CheckAgainButton;

    internal Button ExpandAll => FlverList.ExpandAll;

    internal Button CollapseAll => FlverList.CollapseAll;

    internal ProgressBar Progress => RunProgress;

    internal IReadOnlyList<(SelectionRule Rule, Button Button)> SelectButtons => FlverList.SelectButtons;

    internal string StatusText => StatusLine.Text;

    internal string TickCountText => FlverList.TickCountText;

    /// <summary>The filtered column headers: Mesh index, Check, Result, Confidence and Detail, in column order.</summary>
    internal IReadOnlyList<FilterHeader> FilterHeaders => FlverList.FilterHeaders;

    /// <summary>The tick column's filter header.</summary>
    internal FilterHeader TickFilterHeader => FlverList.TickFilterHeader;

    internal TextBox FileFilter => FlverList.FileFilter;

    internal string FilterInfoText => FlverList.FilterInfoText;

    internal bool ClearFiltersShown => FlverList.ClearFiltersShown;

    internal bool TexconvBandShown => TexconvBand.Visibility == Visibility.Visible;

    /// <summary>Shows a tab: 0 for FLVER, 1 for Normal maps.</summary>
    internal void ShowTab(int index) => Tabs.SelectedIndex = index;

    /// <summary>Sets every text in the window, and the lists', in a language.</summary>
    internal void Localize(CultureInfo language)
    {
        culture = language;
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        FlverList.Localize(culture);
        MapList.Localize(culture);
        LocalizePreview();
        ShowStatus();
    }

    /// <summary>Takes new settings: the language and the theme at once, and the Normal maps tab's state.</summary>
    internal void ApplySettings(AppSettings newSettings)
    {
        settings = newSettings;
        Localize(Strings.ForSetting(settings.Language, systemCulture));
        ApplyTheme();
        ShowNormalMapsState();
    }

    void ApplyTheme()
    {
        IsDarkTheme = Theme.Apply(this, settings.Theme, system());
        FlverList.ApplyTheme(IsDarkTheme);
        MapList.ApplyTheme(IsDarkTheme);
        ThemePreview();
    }

    void OnWindowsSettingChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(ApplyTheme);

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    void ShowNormalMapsState()
    {
        bool texconv = settings.TexconvPath.Length > 0 && File.Exists(settings.TexconvPath);
        TexconvBand.Visibility = texconv ? Visibility.Collapsed : Visibility.Visible;
        ShowMapFixButton();
    }

    void OnCancel(object sender, RoutedEventArgs e) => CancelCheck();

    void OnCheckAgain(object sender, RoutedEventArgs e) => _ = RecheckAsync();

    void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = Strings.Get("gui.add_filter", culture) };
        if (dialog.ShowDialog(this) == true)
            _ = CheckAsync(dialog.FileNames);
    }

    /// <summary>
    /// Applies a memory limit chosen in Settings: <see cref="MemoryLimit.Apply(int)"/> in the app (set by
    /// <see cref="App"/>). The default changes nothing, so tests never change their own process's limit.
    /// </summary>
    internal Func<int, MemoryLimit.Outcome> ApplyMemoryLimit { get; init; } = _ => MemoryLimit.Outcome.FromEnvironment;

    /// <summary>
    /// How Settings finds texconv's version (<see cref="SettingsWindow.TexconvVersion"/>); null keeps Settings' own,
    /// which runs texconv. Tests give their own, so a window test finds no version by running texconv.
    /// </summary>
    internal Func<string, string?>? TexconvVersion { get; init; }

    /// <summary>Raised when Settings has loaded, so a test can answer it as a user would.</summary>
    internal event Action<SettingsWindow>? SettingsOpened;

    void OnSettings(object sender, RoutedEventArgs e)
    {
        var dialog = TexconvVersion is { } version
            ? new SettingsWindow(settings, culture, systemCulture, system) { TexconvVersion = version }
            : new SettingsWindow(settings, culture, systemCulture, system);
        // A window can own a dialog only once it is shown (tests build windows they never show).
        if (IsVisible)
            dialog.Owner = this;
        dialog.Loaded += (_, _) => SettingsOpened?.Invoke(dialog);
        if (dialog.ShowDialog() != true)
            return;
        int before = settings.MemoryLimitGb;
        try
        {
            dialog.Result.Save(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Strings.Fill(Strings.Get("gui.settings_not_saved", culture),
                new Dictionary<string, object> { ["message"] = ex.Message }), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        ApplySettings(dialog.Result);
        // A higher limit or none applies at once; the runtime may refuse a lower one while the app holds a lot.
        if (settings.MemoryLimitGb != before && ApplyMemoryLimit(settings.MemoryLimitGb) == MemoryLimit.Outcome.Refused)
            ShowMessage(Strings.Get("gui.settings.memory_later", culture));
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            _ = CheckAsync(paths);
    }
}
