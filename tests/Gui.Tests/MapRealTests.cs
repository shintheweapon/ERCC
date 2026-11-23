using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The Normal maps tab with the real texconv (opt-in, ERCC_TEXCONV): maps made here in a known layout, without texconv,
/// read in the window as they were made; and with ERCC_PARTS and ERCC_CONVENTIONS, every game map in the parts folder
/// listed, one group per map er_conventions lists.
/// </summary>
public sealed class MapRealTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    /// <summary>
    /// The slopes (dh/du, dh/dv) of the height field h(u, v) = sin(u / 17) cos(v / 23) + 0.6 sin((u + 2v) / 31), as the
    /// Core tests' synthetic maps use, laid out as <paramref name="layout"/> and stored as 0.5 + 4 x slope.
    /// </summary>
    static (double Red, double Green) Slopes(string layout, int x, int y)
    {
        double hu = Math.Cos(x / 17.0) * Math.Cos(y / 23.0) / 17 + 0.6 * Math.Cos((x + 2.0 * y) / 31) / 31;
        double hv = -Math.Sin(x / 17.0) * Math.Sin(y / 23.0) / 23 + 1.2 * Math.Cos((x + 2.0 * y) / 31) / 31;
        var (r, g) = layout switch
        {
            "directx" => (hu, hv),
            "green_inverted" => (hu, -hv),
            _ => (hv, hu),
        };
        return (0.5 + 4 * r, 0.5 + 4 * g);
    }

    /// <summary>A 32 bpp DDS of one level, written by Core's own writer (no texconv).</summary>
    static void WriteDds(string path, string layout, int size)
    {
        int n = size * size;
        ushort[] red = new ushort[n], green = new ushort[n], blue = new ushort[n], alpha = new ushort[n];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (r, g) = Slopes(layout, x, y);
                // 8-bit values in 16 bits (v x 257), as a 32 bpp file holds them.
                red[y * size + x] = (ushort)(Math.Round(Math.Clamp(r, 0, 1) * 255) * 257);
                green[y * size + x] = (ushort)(Math.Round(Math.Clamp(g, 0, 1) * 255) * 257);
                blue[y * size + x] = 230 * 257;
                alpha[y * size + x] = 65535;
            }
        using var file = File.Create(path);
        DdsWriter.WriteRgba32(file, new MapImage(new[] { new MapLevel(size, size, red, green, blue, alpha) }));
    }

    /// <summary>An 8-bit PNG written by WPF's encoder (no texconv).</summary>
    static void WritePng(string path, string layout, int size)
    {
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (r, g) = Slopes(layout, x, y);
                int i = (y * size + x) * 4;
                pixels[i] = 230;
                pixels[i + 1] = (byte)Math.Round(Math.Clamp(g, 0, 1) * 255);
                pixels[i + 2] = (byte)Math.Round(Math.Clamp(r, 0, 1) * 255);
                pixels[i + 3] = 255;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4)));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    [TexconvFact]
    public void MapsMadeInAKnownLayoutReadAsMadeAndAPickedSourceToo() => Sta.Run(async () =>
    {
        string Path(string name) => System.IO.Path.Combine(samples.Folder, name);
        WriteDds(Path("directx_n.dds"), "directx", 512);
        WriteDds(Path("inverted_n.dds"), "green_inverted", 512);
        WriteDds(Path("swapped_n.dds"), "swapped", 512);
        WritePng(Path("source.png"), "directx", 512);
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new AppSettings { TexconvPath = TexconvFactAttribute.Path },
            Path("settings.json"), English, () => new SystemLook(false, false)) { PickSourceFile = () => Path("source.png") };
        await window.CheckAsync(new[] { samples.Folder });
        Assert.Equal(new[] { "directx_n.dds", "inverted_n.dds", "swapped_n.dds" }, window.ListedMaps.Select(System.IO.Path.GetFileName));
        CheckResult Layout(string file, bool source = false) => window.MapList.Rows.Items
            .Single(r => r.Row.Result?.CheckId == LayoutCheck.Id && System.IO.Path.GetFileName(r.Group.Path) == file && (r.SourceOf != null) == source).Row.Result!;
        Assert.Equal((Verdict.Pass, "layout.directx"), (Layout("directx_n.dds").Verdict, Layout("directx_n.dds").DetailKey));
        Assert.NotEqual(Verdict.Pass, Layout("inverted_n.dds").Verdict);
        Assert.Equal("layout.green_inverted", Layout("inverted_n.dds").DetailKey);
        Assert.NotEqual(Verdict.Pass, Layout("swapped_n.dds").Verdict);
        Assert.Equal("layout.swapped", Layout("swapped_n.dds").DetailKey);

        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => System.IO.Path.GetFileName(r.Group.Path) == "inverted_n.dds");
        Sta.Settle();
        await window.PickSourceAsync();
        Assert.Equal((Verdict.Pass, "layout.directx"), (Layout("inverted_n.dds", source: true).Verdict, Layout("inverted_n.dds", source: true).DetailKey));
    });

    [TexconvFact]
    public void FixSelectedFixesAMadeMapWithTheRealTexconv() => Sta.Run(async () =>
    {
        string Path(string name) => System.IO.Path.Combine(samples.Folder, name);
        WriteDds(Path("inverted_n.dds"), "green_inverted", 512);
        var messages = new List<string>();
        var crashes = new RecordingLog();
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new AppSettings { TexconvPath = TexconvFactAttribute.Path },
            Path("settings.json"), English, () => new SystemLook(false, false)) { CrashLog = crashes };
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { Path("inverted_n.dds") });
        window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Sta.Settle();
        bool asked = false;
        window.MapFixDialogOpened += dialog => dialog.Dispatcher.BeginInvoke(() =>
        {
            asked = dialog.LayoutBoxes.Count == 1;
            foreach (var box in dialog.LayoutBoxes)
                box.IsChecked = true;
            dialog.DialogResult = true;
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await window.MapFixSelectedAsync();
        Assert.True(asked, "the dialog didn't ask about the layout fix");
        Assert.Empty(messages);
        Assert.Empty(crashes.Entries);
        var layout = window.MapList.Rows.Items.Single(r => r.Row.Result?.CheckId == LayoutCheck.Id).Row.Result!;
        Assert.Equal((Verdict.Pass, "layout.directx"), (layout.Verdict, layout.DetailKey));
        Assert.True(Directory.EnumerateFiles(Path("_backup"), "inverted_n.dds", SearchOption.AllDirectories).Any(), "no backup of the original");
    });

    [TexconvFact]
    public void SaveSelectedAsDdsSavesAMadeImageWithTheRealTexconv() => Sta.Run(async () =>
    {
        string Path(string name) => System.IO.Path.Combine(samples.Folder, name);
        WritePng(Path("inverted_n.png"), "green_inverted", 512);
        byte[] imageBefore = File.ReadAllBytes(Path("inverted_n.png"));
        var messages = new List<string>();
        var crashes = new RecordingLog();
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new AppSettings { TexconvPath = TexconvFactAttribute.Path },
            Path("settings.json"), English, () => new SystemLook(false, false)) { CrashLog = crashes };
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { Path("inverted_n.png") });
        window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Sta.Settle();
        bool asked = false;
        window.SaveDdsDialogOpened += dialog => dialog.Dispatcher.BeginInvoke(() =>
        {
            asked = dialog.LayoutBoxes.Count == 1;
            foreach (var box in dialog.LayoutBoxes)
                box.IsChecked = true;
            dialog.DialogResult = true;
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await window.SaveDdsSelectedAsync();
        Assert.True(asked, "the dialog didn't ask about the layout fix");
        Assert.Empty(messages);
        Assert.Empty(crashes.Entries);
        Assert.True(File.Exists(Path("inverted_n.dds")), "no DDS was saved");
        var layout = window.MapList.Rows.Items.Single(r => r.Row.Result?.CheckId == LayoutCheck.Id && r.Group.Path == Path("inverted_n.dds") && r.SourceOf == null).Row.Result!;
        Assert.Equal((Verdict.Pass, "layout.directx"), (layout.Verdict, layout.DetailKey));
        Assert.Equal(imageBefore, File.ReadAllBytes(Path("inverted_n.png")));
    });

    /// <summary>A FLVER source that checks nothing: this test is about the maps in the parts folder.</summary>
    sealed class NamesOnly : IResultSource
    {
        public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ResultsJson.FileOutcome>>(files.Select(f => new ResultsJson.FileOutcome(System.IO.Path.GetFileName(f), 0x2001A, Array.Empty<CheckResult>(), null)).ToList());
    }

    [PartsFact]
    public void EveryGameMapInThePartsFolderIsListedWithItsThreeRowsAndNothingHidden() => Sta.Run(async () =>
    {
        string conventions = Environment.GetEnvironmentVariable("ERCC_CONVENTIONS") ?? "";
        if (!File.Exists(TexconvFactAttribute.Path) || !Directory.Exists(conventions))
            return;
        // er_conventions' own list of the game's normal maps, one row per map name.
        var lines = File.ReadAllLines(System.IO.Path.Combine(conventions, "layout_maps.csv"));
        int column = Array.IndexOf(lines[0].Split(','), "file");
        int names = lines.Skip(1).Where(l => l.Length > 0).Select(l => l.Split(',')[column].ToLowerInvariant()).Distinct().Count();
        // Since the 2026-11-23 review (finding 2) every file is listed, copies under one name too: every *_n.dds in the
        // folder, counted here outside any _backup folder.
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        int expected = Directory.EnumerateFiles(parts, "*_n.dds", SearchOption.AllDirectories)
            .Count(p => !System.IO.Path.GetRelativePath(parts, p).Split('\\').Any(part => part.Equals("_backup", StringComparison.OrdinalIgnoreCase)));

        var window = new MainWindow(new NamesOnly(), new AppSettings { TexconvPath = TexconvFactAttribute.Path },
            System.IO.Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false));
        await window.CheckAsync(new[] { Environment.GetEnvironmentVariable("ERCC_PARTS")! });
        var groups = window.MapList.Rows.Groups;
        Assert.Equal(expected, groups.Count);
        Assert.Equal(names, groups.Select(g => System.IO.Path.GetFileName(g.Path).ToLowerInvariant()).Distinct().Count());
        Assert.All(groups, g => Assert.Equal(3, g.Rows.Count));
        Assert.Equal(groups.Count * 4, window.MapList.Rows.View.Cast<RowView>().Count());

        // 5c part 4: every map ticked, the Fix dialog built from the forecasts and the real headers (nothing fixed). Each
        // map shows in the dialog: in won't be fixed, or in the asks (a map may be in two asks), never in both.
        var messages = new List<string>();
        window.ShowMessage = messages.Add;
        var crashes = new RecordingLog();
        window.CrashLog = crashes;
        window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Sta.Settle();
        HashSet<string>? asked = null, wont = null, will = null;
        window.MapFixDialogOpened += dialog => dialog.Dispatcher.BeginInvoke(() =>
        {
            asked = dialog.LayoutBoxes.Concat(dialog.NotNormalBoxes).Concat(dialog.AlphaBoxes)
                .Select(b => MapFixDialog.Label(b).Split("  ")[0]).Concat(dialog.Choices.Select(c => System.IO.Path.GetFileName(c.Dds))).ToHashSet();
            // A label can hold a folder with a drive letter's colon; the reason follows ": ".
            wont = dialog.WontBeFixedLines.Select(l => l[..l.IndexOf(": ", StringComparison.Ordinal)]).ToHashSet();
            will = dialog.WillBeFixedLines.Where(l => !l.StartsWith(' ')).ToHashSet();
            dialog.Close();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await window.MapFixSelectedAsync();
        Assert.Empty(crashes.Entries);
        Assert.Empty(messages);
        var labels = groups.Select(g => g.Label).ToHashSet();
        Assert.True(asked != null, "the dialog didn't open");
        Assert.Empty(will!);
        Assert.Empty(asked!.Intersect(wont!));
        var missing = labels.Except(asked).Except(wont!).ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} maps aren't in the dialog: {string.Join(", ", missing.Take(10))}");
        Assert.True(asked.Count > 0, "no game map was asked about; the regression's wrong layouts should be");
    }, TimeSpan.FromMinutes(20));
}
