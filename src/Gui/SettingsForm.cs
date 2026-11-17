using System.Globalization;
using ERConventionChecker.Core.Settings;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// Settings: language, texconv path, warnings and the backup note. A language change shows in this dialog at once,
/// and in the main window on OK. <see cref="Result"/> holds the settings chosen.
/// </summary>
sealed class SettingsForm : Form
{
    static readonly string[] LanguageValues = { AppSettings.SystemLanguage, AppSettings.EnglishLanguage, AppSettings.ChineseLanguage };

    readonly AppSettings original;
    readonly CultureInfo systemCulture;
    readonly List<(string Key, Action<string> Set)> texts = new();
    readonly ComboBox language = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    readonly TextBox texconv = new() { Width = 360 };
    readonly CheckBox ddsWarning = new() { AutoSize = true };
    CultureInfo culture;
    bool localizing;

    public SettingsForm(AppSettings settings, CultureInfo culture, CultureInfo systemCulture)
    {
        original = settings;
        this.culture = culture;
        this.systemCulture = systemCulture;
        AutoScaleMode = AutoScaleMode.Font;
        AutoScaleDimensions = new SizeF(7F, 15F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(Group("gui.settings.language", language));
        layout.Controls.Add(Group("gui.settings.texconv", TexconvRow(), Note("gui.settings.texconv_note")));
        layout.Controls.Add(Group("gui.settings.warnings", ddsWarning));
        layout.Controls.Add(Group("gui.settings.backups", Note("gui.settings.backup_note")));
        layout.Controls.Add(Buttons());
        Controls.Add(layout);
        Localized("gui.settings", s => Text = s);
        Localized("gui.settings.dds_warning", s => ddsWarning.Text = s);

        texconv.Text = settings.TexconvPath;
        ddsWarning.Checked = settings.WarnBeforeDdsReencode;
        Localize();
        language.SelectedIndex = Math.Max(0, Array.IndexOf(LanguageValues, settings.Language));
        language.SelectedIndexChanged += (_, _) =>
        {
            if (localizing || language.SelectedIndex < 0)
                return;
            this.culture = Strings.ForSetting(LanguageValues[language.SelectedIndex], systemCulture);
            Localize();
        };
    }

    /// <summary>The settings as chosen in the dialog.</summary>
    public AppSettings Result => original with
    {
        Language = LanguageValues[Math.Max(0, language.SelectedIndex)],
        TexconvPath = texconv.Text.Trim(),
        WarnBeforeDdsReencode = ddsWarning.Checked,
    };

    internal ComboBox LanguageBox => language;

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    void Localize()
    {
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        // Refilling the list fires SelectedIndexChanged, which would localize again.
        localizing = true;
        int selected = language.SelectedIndex;
        language.Items.Clear();
        // The language names are written in their own language, so they read the same in either.
        language.Items.AddRange(new object[] { Strings.Get("gui.settings.language.system", culture), "English", "中文" });
        language.SelectedIndex = selected;
        localizing = false;
    }

    GroupBox Group(string key, params Control[] contents)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, WrapContents = false };
        flow.Controls.AddRange(contents);
        var box = new GroupBox { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8), MinimumSize = new Size(480, 0) };
        box.Controls.Add(flow);
        Localized(key, s => box.Text = s);
        return box;
    }

    Label Note(string key)
    {
        var label = new Label { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText };
        Localized(key, s => label.Text = s);
        return label;
    }

    Control TexconvRow()
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var browse = new Button { AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "texconv.exe|texconv.exe|*.exe|*.exe", FileName = texconv.Text };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                texconv.Text = dialog.FileName;
        };
        Localized("gui.settings.browse", s => browse.Text = s);
        row.Controls.Add(texconv);
        row.Controls.Add(browse);
        return row;
    }

    Control Buttons()
    {
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
        var cancel = new Button { AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(80, 0) };
        var ok = new Button { AutoSize = true, DialogResult = DialogResult.OK, MinimumSize = new Size(80, 0) };
        Localized("gui.cancel", s => cancel.Text = s);
        Localized("gui.ok", s => ok.Text = s);
        row.Controls.Add(cancel);
        row.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;
        return row;
    }
}
