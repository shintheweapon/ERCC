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
/// The main window: Add files, Settings, a drop area, and the FLVER and Normal maps tabs. The layout is in
/// MainWindow.xaml; this file sets the text, the theme and the buttons; MainWindow.Check.cs runs the checks.
/// </summary>
internal partial class MainWindow : Window
{
    static readonly string[] HeaderKeys =
        { "", "gui.column.mesh", "gui.column.check", "gui.column.result", "gui.column.confidence", "gui.column.detail" };

    readonly IResultSource source;
    readonly string settingsPath;
    readonly CultureInfo systemCulture;
    readonly Func<SystemLook> system;
    readonly List<(string Key, Action<string> Set)> texts = new();
    readonly ResultRows rows = new();
    readonly List<(SelectionRule Rule, Button Button)> selectButtons = new();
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

        foreach (var rule in Selection.Rules)
        {
            var button = new Button { Margin = new Thickness(0, 0, 6, 6) };
            button.Click += (_, _) => rows.Tick(rule);
            Localized($"gui.select.{rule.Id}", s => button.Content = s);
            selectButtons.Add((rule, button));
            SelectRow.Children.Add(button);
        }
        // The version after the name, so screenshots and reports say which build they come from.
        Localized("gui.title", s => Title = $"{s} {AppVersion.Short}");
        Localized("gui.add_files", s => AddButton.Content = s);
        Localized("gui.check_again", s => CheckAgainButton.Content = s);
        Localized("gui.settings", s => SettingsButton.Content = s);
        Localized("gui.drop", s => DropText.Text = s);
        Localized("gui.tab.flver", s => FlverTab.Header = s);
        Localized("gui.tab.normal_maps", s => NormalMapsTab.Header = s);
        Localized("gui.confidence_link", s => HelpLinkText.Text = s);
        Localized("gui.confidence_help", s => HelpText.Text = s);
        Localized("gui.fix", s => FixButton.Content = s);
        Localized("gui.cancel", s => CancelButton.Content = s);
        Localized("gui.group.expand_all", s => ExpandAllButton.Content = s);
        Localized("gui.group.collapse_all", s => CollapseAllButton.Content = s);
        Localized("gui.texconv_missing", s => TexconvText.Text = s);
        Localized("gui.normal_maps_later", s => NormalMapsLater.Text = s);
        SetUpFilters();

        rows.TicksChanged += (_, _) => ShowTickCount();
        Loaded += (_, _) => ApplyRowStyle();
        // Each row takes its file's shade as it is loaded or reused. A local value, because the grid replaces a row
        // background that comes from a style with its own RowBackground.
        ResultGrid.LoadingRow += (_, e) => e.Row.SetResourceReference(BackgroundProperty,
            e.Row.Item is RowView { Group.Shade: 1 } ? "Group.Shade.Odd" : "Group.Shade.Even");
        DragOver += OnDragOver;
        Drop += OnDrop;
        SourceInitialized += (_, _) => Theme.SetTitleBar(this, IsDarkTheme);
        SystemEvents.UserPreferenceChanged += OnWindowsSettingChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnWindowsSettingChanged;
        Localize(culture);
        ApplyTheme();
        ShowNormalMapsState();
    }

    /// <summary>The language the window shows.</summary>
    internal CultureInfo Culture => culture;

    /// <summary>Whether the window shows the dark theme (and asks Windows for a dark title bar).</summary>
    internal bool IsDarkTheme { get; private set; }

    internal ResultRows Rows => rows;

    internal DataGrid Grid => ResultGrid;

    internal Button Fix => FixButton;

    internal Button CheckAgain => CheckAgainButton;

    internal Button ExpandAll => ExpandAllButton;

    internal Button CollapseAll => CollapseAllButton;

    internal ProgressBar Progress => RunProgress;

    internal IReadOnlyList<(SelectionRule Rule, Button Button)> SelectButtons => selectButtons;

    internal string StatusText => StatusLine.Text;

    internal string TickCountText => TickCount.Text;

    internal bool TexconvBandShown => TexconvBand.Visibility == Visibility.Visible;

    /// <summary>Shows a tab: 0 for FLVER, 1 for Normal maps.</summary>
    internal void ShowTab(int index) => Tabs.SelectedIndex = index;

    /// <summary>Sets every text in the window, and the rows', in a language.</summary>
    internal void Localize(CultureInfo language)
    {
        culture = language;
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        rows.Localize(culture);
        ShowTickCount();
        ShowFilterState();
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
        if (IsLoaded)
            ApplyRowStyle();
    }

    void OnWindowsSettingChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(ApplyTheme);

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    void ShowTickCount()
    {
        int hidden = rows.HiddenTickedCount;
        TickCount.Text = Strings.Fill(Strings.Get(hidden > 0 ? "gui.ticked_hidden" : "gui.ticked", culture),
            new Dictionary<string, object> { ["ticked"] = (double)rows.TickedCount, ["hidden"] = (double)hidden });
        ShowFixButton();
    }

    void ShowNormalMapsState()
    {
        bool texconv = settings.TexconvPath.Length > 0 && File.Exists(settings.TexconvPath);
        TexconvBand.Visibility = texconv ? Visibility.Collapsed : Visibility.Visible;
        NormalMapsLater.Visibility = texconv ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnHelp(object sender, RoutedEventArgs e) => HelpPopup.IsOpen = true;

    /// <summary>
    /// The rows' style, built on the theme's own row style: the header template for a file's header entry. It is built in
    /// code because the theme's style exists only once the theme is applied. The tick column's template follows the
    /// theme too: in dark it adds the selected row's accent bar (<c>TickCellDark</c> in the window's XAML).
    /// </summary>
    void ApplyRowStyle()
    {
        ((DataGridTemplateColumn)ResultGrid.Columns[0]).CellTemplate = (DataTemplate)FindResource(IsDarkTheme ? "TickCellDark" : "TickCell");
        var style = new Style(typeof(DataGridRow), ResultGrid.TryFindResource(typeof(DataGridRow)) as Style);
        var header = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(RowView.IsHeader)), Value = true };
        header.Setters.Add(new Setter(TemplateProperty, FindResource("HeaderRow")));
        style.Triggers.Add(header);
        ResultGrid.RowStyle = style;
    }

    void OnCancel(object sender, RoutedEventArgs e) => CancelCheck();

    /// <summary>
    /// A header was clicked: opens or closes its file. The change waits until the click is over, as it rebuilds the
    /// rows, the clicked one included.
    /// </summary>
    void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RowView { Group: var group } })
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => group.IsExpanded = !group.IsExpanded);
    }

    void OnExpandAll(object sender, RoutedEventArgs e) => rows.ExpandAll(true);

    void OnCollapseAll(object sender, RoutedEventArgs e) => rows.ExpandAll(false);

    void OnCheckAgain(object sender, RoutedEventArgs e) => _ = RecheckAsync();

    void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = Strings.Get("gui.flver_filter", culture) };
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
    /// which runs texconv. Tests give their own, so no window test runs a program.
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
