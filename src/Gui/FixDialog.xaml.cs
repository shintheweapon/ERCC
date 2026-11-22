using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// Fix selected's last look before anything is written: the preview in parts. Will be fixed lists each file's changes;
/// files at a FLVER version the game's own files don't have get a tick each, off by default, with their changes below,
/// and are fixed only when ticked; Inconclusive items get a tick each, off by default, and are fixed only when ticked;
/// won't be fixed lists refused files with the reason and items with nothing to change. Fix is counted by the files that
/// will change.
/// </summary>
internal partial class FixDialog : Window
{
    readonly CultureInfo culture;
    readonly List<string> willLines = new(), wontLines = new();
    readonly List<(CheckBox Box, string Path, int Mesh, string CheckId, bool Changes)> inconclusive = new();
    readonly HashSet<string> changing = new(StringComparer.OrdinalIgnoreCase);
    readonly IReadOnlyDictionary<string, int> unseen;
    readonly List<(CheckBox Box, string Path, bool Changes, List<string> Lines)> versions = new();

    /// <summary>Every file is known by its full path (keys ignore case, as the window's list does); labels show them.</summary>
    public FixDialog(FixPreview preview, AppSettings settings, CultureInfo culture, SystemLook system)
    {
        InitializeComponent();
        this.culture = culture;
        unseen = new Dictionary<string, int>(preview.UnseenVersions, StringComparer.OrdinalIgnoreCase);
        Title = T("gui.fix.title");
        MaxHeight = SystemParameters.WorkArea.Height * 0.8;
        string choice = T($"gui.settings.second_tangent.{(FixOptions.FromName(settings.SecondTangent) is { } o ? FixOptions.Name(o.SecondTangent) : "always").Replace('-', '_')}");
        SettingsText.Text = Fill("gui.fix.settings", new() { ["second"] = choice });
        CancelButton.Content = T("gui.cancel");

        // Paths in upper case, so the tuple keys ignore case as the list's paths do.
        var asked = preview.Inconclusive.Select(i => (Path.GetFullPath(i.Path).ToUpperInvariant(), i.Result.Mesh, i.Result.CheckId)).ToHashSet();
        var byPath = preview.Reports.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var report in preview.Reports)
        {
            string file = preview.LabelOf(report.Path);
            string key = Path.GetFullPath(report.Path).ToUpperInvariant();
            if (report.Status is FileFixStatus.Refused or FileFixStatus.Failed)
            {
                wontLines.Add(Fill("gui.fix.item", new() { ["check"] = file, ["text"] = T($"fix.kind.{report.Kind}") }));
                continue;
            }
            var own = report.Outcomes.Where(o => !asked.Contains((key, o.Mesh, o.CheckId))).ToList();
            var changes = own.Where(o => o.Status == FixStatus.Changed).ToList();
            if (unseen.TryGetValue(report.Path, out int version))
            {
                var box = Box($"{file}  0x{version:X}");
                versions.Add((box, report.Path, report.Status == FileFixStatus.WouldWrite && changes.Count > 0,
                    changes.Select(o => "  " + Line(o, Detail(o))).ToList()));
            }
            else if (report.Status == FileFixStatus.WouldWrite && changes.Count > 0)
            {
                changing.Add(report.Path);
                willLines.Add(file);
                willLines.AddRange(changes.Select(o => "  " + Line(o, Detail(o))));
            }
            var rest = own.Where(o => o.Status != FixStatus.Changed).ToList();
            if (rest.Count > 0)
            {
                wontLines.Add(file);
                wontLines.AddRange(rest.Select(o => "  " + Line(o, Prefixed(o))));
            }
        }
        foreach (var (path, result) in preview.Inconclusive)
        {
            byPath.TryGetValue(path, out var report);
            var outcome = report?.Outcomes.FirstOrDefault(o => o.Mesh == result.Mesh && o.CheckId == result.CheckId);
            string what = report is { Status: FileFixStatus.Refused or FileFixStatus.Failed } ? T($"fix.kind.{report.Kind}")
                : outcome != null ? Prefixed(outcome) : "";
            var box = Box($"{preview.LabelOf(path)}  {T("cli.mesh")} {result.Mesh}  {Item(result.CheckId, what)}");
            inconclusive.Add((box, path, result.Mesh, result.CheckId,
                report?.Status == FileFixStatus.WouldWrite && outcome?.Status == FixStatus.Changed));
        }

        AddPart(Fill("gui.fix.will", new() { ["files"] = (double)changing.Count }), willLines);
        if (versions.Count > 0)
        {
            Parts.Children.Add(Heading(Fill("gui.fix.version", new() { ["files"] = (double)versions.Count })));
            foreach (var item in versions)
            {
                Parts.Children.Add(item.Box);
                foreach (var line in item.Lines)
                    Parts.Children.Add(LineBlock(line));
            }
        }
        if (inconclusive.Count > 0)
        {
            Parts.Children.Add(Heading(Fill("gui.fix.inconclusive", new() { ["items"] = (double)inconclusive.Count })));
            foreach (var item in inconclusive)
                Parts.Children.Add(item.Box);
        }
        AddPart(T("gui.fix.wont"), wontLines);
        ShowCount();
        SourceInitialized += (_, _) => Theme.Apply(this, settings.Theme, system);
        Theme.Apply(this, settings.Theme, system);
    }

    /// <summary>The "will be fixed" part: each file's name, then its changes indented.</summary>
    internal IReadOnlyList<string> WillBeFixedLines => willLines;

    /// <summary>The "won't be fixed" part: refused files with the reason, and items with nothing to change.</summary>
    internal IReadOnlyList<string> WontBeFixedLines => wontLines;

    internal IReadOnlyList<CheckBox> InconclusiveBoxes => inconclusive.Select(i => i.Box).ToList();

    /// <summary>The ticks of the files at a FLVER version the game's own files don't have.</summary>
    internal IReadOnlyList<CheckBox> VersionBoxes => versions.Select(v => v.Box).ToList();

    /// <summary>The version part: each file's tick label, then its changes indented.</summary>
    internal IReadOnlyList<string> VersionLines => versions.SelectMany(v => v.Lines.Prepend(Label(v.Box))).ToList();

    /// <summary>The unseen-version files ticked, by full path.</summary>
    internal IReadOnlyList<string> ConfirmedVersionFiles => versions.Where(v => v.Box.IsChecked == true).Select(v => v.Path).ToList();

    /// <summary>An Inconclusive item's label, as shown next to its tick.</summary>
    internal static string Label(CheckBox box) => ((TextBlock)box.Content).Text;

    internal string SettingsLine => SettingsText.Text;

    internal Button FixButtonControl => FixButton;

    internal Button CancelButtonControl => CancelButton;

    internal ScrollViewer Scroller => ListScroller;

    /// <summary>The Inconclusive items ticked, by file path, mesh and check.</summary>
    internal IReadOnlyList<(string Path, int Mesh, string CheckId)> ConfirmedInconclusive =>
        inconclusive.Where(i => i.Box.IsChecked == true).Select(i => (i.Path, i.Mesh, i.CheckId)).ToList();

    /// <summary>
    /// The files that will change with the current ticks. An unseen-version file counts only with its own tick on, even
    /// when one of its Inconclusive items is ticked.
    /// </summary>
    internal int FilesToFix
    {
        get
        {
            var confirmed = ConfirmedVersionFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool Allowed(string file) => !unseen.ContainsKey(file) || confirmed.Contains(file);
            return changing
                .Union(inconclusive.Where(i => i.Changes && i.Box.IsChecked == true && Allowed(i.Path)).Select(i => i.Path), StringComparer.OrdinalIgnoreCase)
                .Union(versions.Where(v => v.Changes && v.Box.IsChecked == true).Select(v => v.Path), StringComparer.OrdinalIgnoreCase)
                .Count();
        }
    }

    /// <summary>A tick, off, that recounts the files on every change.</summary>
    CheckBox Box(string text)
    {
        // A TextBlock, not a string: a string content reads its first underscore as an access key (HD_M shows as HDM).
        var box = new CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(0, 2, 0, 2),
        };
        box.Checked += (_, _) => ShowCount();
        box.Unchecked += (_, _) => ShowCount();
        return box;
    }

    void ShowCount()
    {
        int files = FilesToFix;
        FixButton.Content = Fill("gui.fix.fix_files", new() { ["files"] = (double)files });
        FixButton.IsEnabled = files > 0;
    }

    void AddPart(string heading, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
            return;
        Parts.Children.Add(Heading(heading));
        foreach (var line in lines)
            Parts.Children.Add(LineBlock(line));
    }

    /// <summary>A file's line (unindented, semibold) or one of its items (indented).</summary>
    static TextBlock LineBlock(string line)
    {
        bool fileLine = !line.StartsWith(' ');
        return new TextBlock
        {
            Text = line.TrimStart(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(fileLine ? 0 : 16, fileLine ? 4 : 1, 0, 1),
            FontWeight = fileLine ? FontWeights.SemiBold : FontWeights.Normal,
        };
    }

    static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        FontSize = 15,
        Margin = new Thickness(0, 12, 0, 4),
    };

    string Line(MeshFixOutcome o, string text) => $"{T("cli.mesh")} {o.Mesh}  {Item(o.CheckId, text)}";

    /// <summary>A check's name and what happens to it, joined as the language writes it (": " or "：").</summary>
    string Item(string checkId, string text) => Fill("gui.fix.item", new() { ["check"] = Strings.CheckName(checkId, culture), ["text"] = text });

    string Detail(MeshFixOutcome o) => Strings.Fill(T(o.DetailKey), o.Numbers.ToDictionary(n => n.Key, n => (object)n.Value));

    /// <summary>The outcome's text with its status in front, as <c>ercc fix</c> writes it.</summary>
    string Prefixed(MeshFixOutcome o) => Fill(o.Status switch
    {
        FixStatus.Changed => "cli.fix.would_fix",
        FixStatus.Unchanged => "cli.fix.unchanged",
        _ => "cli.fix.not_fixable",
    }, new() { ["detail"] = Detail(o) });

    string T(string key) => Strings.Get(key, culture);

    string Fill(string key, Dictionary<string, object> values) => Strings.Fill(T(key), values);

    void OnFix(object sender, RoutedEventArgs e) => DialogResult = true;
}
