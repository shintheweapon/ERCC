using System.Globalization;
using ERConventionChecker.Core.Checks;
using Strings = ERConventionChecker.Core.Output.Text;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Gui;

/// <summary>
/// The main window: a toolbar (Add files, Settings), a drop area, and the FLVER and Normal maps tabs. This file builds
/// the layout and sets its text; <c>MainForm.Check.cs</c> runs the checks.
/// </summary>
sealed partial class MainForm : Form
{
    readonly IResultSource source;
    readonly string settingsPath;
    readonly CultureInfo systemCulture;
    readonly List<(string Key, Action<string> Set)> texts = new();
    readonly ToolTip toolTip = new();

    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly ResultList results = new() { Dock = DockStyle.Fill };
    readonly List<(SelectionRule Rule, Button Button)> selectButtons = new();
    readonly Button fixButton = new() { AutoSize = true, Enabled = false };
    readonly Label fixLater = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 7, 0, 0) };
    readonly Label tickCount = new() { AutoSize = true, Padding = new Padding(0, 7, 0, 0) };
    readonly Label status = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    readonly Button cancelButton = new() { AutoSize = true, Visible = false };
    readonly Label texconvBand = new()
    {
        Dock = DockStyle.Top, AutoSize = false, Height = 64, Padding = new Padding(10),
        BackColor = Color.FromArgb(0xFC, 0xEF, 0xD6), ForeColor = Color.FromArgb(0x5C, 0x3C, 0x00),
    };
    readonly Label normalMapsLater = new() { Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(10) };

    AppSettings settings;
    CultureInfo culture;

    public MainForm(IResultSource source, AppSettings settings, string settingsPath, CultureInfo systemCulture)
    {
        this.source = source;
        this.settings = settings;
        this.settingsPath = settingsPath;
        this.systemCulture = systemCulture;
        culture = Strings.ForSetting(settings.Language, systemCulture);

        AutoScaleMode = AutoScaleMode.Font;
        AutoScaleDimensions = new SizeF(7F, 15F);
        ClientSize = new Size(1000, 620);
        MinimumSize = new Size(760, 420);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        tabs.TabPages.Add(FlverTab());
        tabs.TabPages.Add(NormalMapsTab());
        Controls.Add(tabs);
        Controls.Add(DropArea());
        Controls.Add(Toolbar());
        Controls.Add(StatusBar());
        Localized("gui.title", s => Text = s);

        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;
        results.TicksChanged += (_, _) => ShowTickCount();
        Localize(culture);
        ShowNormalMapsState();
    }

    /// <summary>The language the window shows.</summary>
    internal CultureInfo Culture => culture;

    internal ResultList Results => results;

    internal Button FixButton => fixButton;

    internal IReadOnlyList<(SelectionRule Rule, Button Button)> SelectButtons => selectButtons;

    internal string StatusText => status.Text;

    // Control.Visible reads false until the window is shown, so the tab's state is kept here.
    internal bool TexconvBandShown { get; private set; }

    /// <summary>Shows a tab: 0 for FLVER, 1 for Normal maps.</summary>
    internal void ShowTab(int index) => tabs.SelectedIndex = index;

    /// <summary>Sets every text in the window, and the list's, in a language.</summary>
    internal void Localize(CultureInfo language)
    {
        culture = language;
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        toolTip.SetToolTip(fixLater, Strings.Get("gui.fix_later", culture));
        results.Localize(culture);
        ShowTickCount();
        ShowStatus();
    }

    /// <summary>Takes new settings: the language at once, and the Normal maps tab's state.</summary>
    internal void ApplySettings(AppSettings newSettings)
    {
        settings = newSettings;
        Localize(Strings.ForSetting(settings.Language, systemCulture));
        ShowNormalMapsState();
    }

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    Control Toolbar()
    {
        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
        var add = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text };
        var open = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Text };
        add.Click += (_, _) => AddFiles();
        open.Click += (_, _) => OpenSettings();
        Localized("gui.add_files", s => add.Text = s);
        Localized("gui.settings", s => open.Text = s);
        bar.Items.Add(add);
        bar.Items.Add(open);
        return bar;
    }

    Control DropArea()
    {
        var label = new Label
        {
            Dock = DockStyle.Top, Height = 56, TextAlign = ContentAlignment.MiddleCenter, ForeColor = SystemColors.GrayText,
            BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(8), AllowDrop = true,
        };
        label.DragEnter += OnDragEnter;
        label.DragDrop += OnDragDrop;
        Localized("gui.drop", s => label.Text = s);
        var holder = new Panel { Dock = DockStyle.Top, Height = 72, Padding = new Padding(8) };
        holder.Controls.Add(label);
        return holder;
    }

    TabPage FlverTab()
    {
        var page = new TabPage { Padding = new Padding(6) };
        Localized("gui.tab.flver", s => page.Text = s);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(0, 6, 0, 0) };
        foreach (var rule in Selection.Rules)
        {
            var button = new Button { AutoSize = true };
            button.Click += (_, _) => results.Tick(rule);
            Localized($"gui.select.{rule.Id}", s => button.Text = s);
            selectButtons.Add((rule, button));
            buttons.Controls.Add(button);
        }
        var help = new LinkLabel { AutoSize = true, Padding = new Padding(8, 7, 8, 0) };
        help.LinkClicked += (_, _) => MessageBox.Show(this, Strings.Get("gui.confidence_help", culture),
            Strings.Get("gui.confidence_link", culture), MessageBoxButtons.OK, MessageBoxIcon.Information);
        Localized("gui.confidence_link", s => help.Text = s);
        Localized("gui.fix", s => fixButton.Text = s);
        Localized("gui.fix_later", s => fixLater.Text = s);
        buttons.Controls.Add(tickCount);
        buttons.Controls.Add(help);
        buttons.Controls.Add(fixButton);
        buttons.Controls.Add(fixLater);
        page.Controls.Add(results);
        page.Controls.Add(buttons);
        return page;
    }

    TabPage NormalMapsTab()
    {
        var page = new TabPage { Padding = new Padding(6) };
        Localized("gui.tab.normal_maps", s => page.Text = s);
        Localized("gui.texconv_missing", s => texconvBand.Text = s);
        Localized("gui.normal_maps_later", s => normalMapsLater.Text = s);
        page.Controls.Add(normalMapsLater);
        page.Controls.Add(texconvBand);
        return page;
    }

    Control StatusBar()
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8, 2, 8, 4), WrapContents = false };
        cancelButton.Click += (_, _) => CancelCheck();
        Localized("gui.cancel", s => cancelButton.Text = s);
        bar.Controls.Add(status);
        bar.Controls.Add(cancelButton);
        return bar;
    }

    void ShowTickCount() =>
        tickCount.Text = Strings.Fill(Strings.Get("gui.ticked", culture),
            new Dictionary<string, object> { ["ticked"] = (double)results.TickedResults.Count() });

    void ShowNormalMapsState()
    {
        bool texconv = settings.TexconvPath.Length > 0 && File.Exists(settings.TexconvPath);
        TexconvBandShown = !texconv;
        texconvBand.Visible = !texconv;
        normalMapsLater.Visible = texconv;
    }

    void AddFiles()
    {
        using var dialog = new OpenFileDialog { Multiselect = true, Filter = Strings.Get("gui.flver_filter", culture) };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _ = CheckAsync(dialog.FileNames);
    }

    void OpenSettings()
    {
        using var dialog = new SettingsForm(settings, culture, systemCulture);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            dialog.Result.Save(settingsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Strings.Fill(Strings.Get("gui.settings_not_saved", culture),
                new Dictionary<string, object> { ["message"] = e.Message }), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        ApplySettings(dialog.Result);
    }

    static void OnDragEnter(object? sender, DragEventArgs e) =>
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;

    void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
            _ = CheckAsync(paths);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            toolTip.Dispose();
            running?.Dispose();
        }
        base.Dispose(disposing);
    }
}
