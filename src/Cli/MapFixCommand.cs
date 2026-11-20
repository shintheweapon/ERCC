using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Cli;

/// <summary>
/// The normal maps of an <c>ercc fix</c> run (phase 5b part 3): each map is checked (with its source image when
/// <c>--source</c> names one), its fixes chosen by the run's rule, its warnings printed (<see cref="MapFixWarnings"/>),
/// and it is fixed by <see cref="MapFixRunner"/>, or previewed in a dry run. Every confirm is given once for the run.
/// </summary>
sealed class MapFixCommand(MapFixCommand.Flags flags, MapOptions options, AppSettings settings, string rule,
    IReadOnlyCollection<string>? checks, bool dryRun, CultureInfo culture, FixReport report, CrashLog log, SlowFileNotice slow, TextWriter output)
{
    /// <summary>
    /// The map options of <c>ercc fix</c> beyond <see cref="MapOptions"/>. Pairs and choices are keyed by the DDS's full
    /// path, case ignored; <see cref="Take"/> refuses the same DDS twice, one image for two DDS files, and a DDS as its own
    /// source, and <see cref="Valid"/> refuses a choice for a DDS that isn't a pair.
    /// </summary>
    internal sealed class Flags
    {
        public Dictionary<string, string> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, MapSourceChoice> Use { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool DdsOnly, ConfirmLayout, ConfirmNotNormal, AcceptAlpha, NoDdsWarning, NoLargeMapWarning;

        /// <summary>Whether any map option was given.</summary>
        public bool Any => Sources.Count > 0 || Use.Count > 0 || DdsOnly || ConfirmLayout || ConfirmNotNormal || AcceptAlpha || NoDdsWarning || NoLargeMapWarning;

        /// <summary>Takes one option: null when it isn't a map option, false when its values are bad.</summary>
        public bool? Take(string arg, Func<string?> next)
        {
            switch (arg)
            {
                case "--source":
                    if (next() is not { } dds || next() is not { } image)
                        return false;
                    string ddsPath = Path.GetFullPath(dds), imagePath = Path.GetFullPath(image);
                    if (string.Equals(ddsPath, imagePath, StringComparison.OrdinalIgnoreCase)
                        || Sources.Values.Contains(imagePath, StringComparer.OrdinalIgnoreCase))
                        return false;
                    return Sources.TryAdd(ddsPath, imagePath);
                case "--use-source" or "--use-dds":
                    return next() is { } chosen
                        && Use.TryAdd(Path.GetFullPath(chosen), arg == "--use-source" ? MapSourceChoice.Source : MapSourceChoice.Dds);
                case "--dds-only": DdsOnly = true; return true;
                case "--confirm-layout": ConfirmLayout = true; return true;
                case "--confirm-not-normal": ConfirmNotNormal = true; return true;
                case "--accept-alpha": AcceptAlpha = true; return true;
                case "--no-dds-warning": NoDdsWarning = true; return true;
                case "--no-large-map-warning": NoLargeMapWarning = true; return true;
                default: return null;
            }
        }

        /// <summary>Every choice names a <c>--source</c> DDS.</summary>
        public bool Valid() => Use.Keys.All(Sources.ContainsKey);
    }

    /// <summary>
    /// The maps to fix, by full path: those found, plus each <c>--source</c> DDS not among them, less each image that
    /// is a source (it is fixed with its DDS, once). Sorted as discovery sorts.
    /// </summary>
    public static List<string> Maps(List<string> found, Flags flags)
    {
        var maps = found.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        maps.UnionWith(flags.Sources.Keys);
        maps.ExceptWith(flags.Sources.Values);
        return maps.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    bool ddsWarned, largeWarned;

    string T(string key) => Text.Get(key, culture);

    string Fill(string key, Dictionary<string, object> values) => Text.Fill(T(key), values);

    public void Run(IReadOnlyList<string> maps)
    {
        var (texconv, noTexconv) = CliApp.Texconv(options.TexconvPath(settings), options.Times);
        var runner = new MapFixRunner(new DiskFileSystem(), texconv ?? new NoTexconv(), DateTime.Now);
        foreach (var map in maps)
        {
            slow.Begin(map);
            var check = Checked(map, texconv, noTexconv);
            if (check == null)
                continue;
            string? image = flags.Sources.GetValueOrDefault(map);
            ResultsJson.FileOutcome? imageCheck = null;
            if (image != null && (imageCheck = Checked(image, texconv, noTexconv)) == null)
                continue;
            var choice = MapFixChoice.Choose(check.Results, rule, checks, flags.ConfirmLayout);
            var source = imageCheck == null ? null
                : new MapFixSource(image!, imageCheck.ContentHash!, imageCheck.Results,
                    MapFixChoice.Choose(imageCheck.Results, rule, checks, flags.ConfirmLayout).Chosen);
            var request = new MapFixRequest(map, check.ContentHash!, check.Results, choice.Chosen)
            {
                Source = source,
                Use = flags.Use.GetValueOrDefault(map),
                DdsOnly = flags.DdsOnly,
                ConfirmNotNormal = flags.ConfirmNotNormal,
                ConfirmLayout = flags.ConfirmLayout,
                AcceptAlpha = flags.AcceptAlpha,
            };
            if (image == null)
                output.WriteLine(Path.GetFileName(map));
            Warn(request);
            var reports = dryRun ? runner.Preview(request, options.Write) : runner.FixFile(request, options.Write);
            foreach (var fix in reports)
            {
                bool isImage = image != null && string.Equals(fix.Path, image, StringComparison.OrdinalIgnoreCase);
                if (image != null)
                    output.WriteLine(Path.GetFileName(fix.Path));
                var rows = isImage ? imageCheck!.Results : check.Results;
                var crash = fix.Error is { } e ? log.Write(dryRun ? "preview" : "fix", Path.GetFileName(fix.Path), e) : null;
                report.Map(fix, rows, Unconfirmed(fix, request, choice, isImage), crash);
            }
        }
    }

    /// <summary>A file's check, or null after reporting, under its name, why it couldn't be read.</summary>
    ResultsJson.FileOutcome? Checked(string path, ITexconv? texconv, string noTexconv)
    {
        var check = MapFiles.Check(path, texconv, noTexconv);
        if (check.ReadError == null)
            return check;
        output.WriteLine(Path.GetFileName(path));
        report.Unread(check, check.Error is { } e ? log.Write("check", check.File, e) : null);
        return null;
    }

    /// <summary>
    /// The layout fixes a report waits for, worded: the DDS's rows the rule ticked but the run didn't confirm (naming
    /// <c>--source</c> or <c>--dds-only</c> as well when the DDS has neither), and for a pair refused
    /// <c>layout_unconfirmed</c>, the image's own fix, which the runner always chooses for the image it trusts.
    /// </summary>
    List<string> Unconfirmed(FileFixReport fix, MapFixRequest request, MapFixChoiceResult choice, bool isImage)
    {
        var lines = new List<string>();
        if (isImage)
            return lines;
        if (fix.Kind == FixKinds.LayoutUnconfirmed && request.Source != null
            && request.Source.Results.FirstOrDefault(r => r.CheckId == LayoutCheck.Id) is { } imageRow && MapFixChoice.IsFixable(imageRow))
            lines.Add(Fill("cli.fix.unconfirmed", new() { ["detail"] = Detail(imageRow) }));
        else if (fix.Status is FileFixStatus.NothingToChange or FileFixStatus.WouldWrite or FileFixStatus.Written)
            foreach (var row in choice.Unconfirmed)
            {
                bool needsSource = request.Source == null && !request.DdsOnly && !MapFixRunner.IsImage(request.Path);
                lines.Add(Fill(needsSource ? "cli.fix.unconfirmed_source" : "cli.fix.unconfirmed", new() { ["detail"] = Detail(row) }));
            }
        return lines;
    }

    /// <summary>The fix a wrong layout row would get, worded as the fix's outcome is.</summary>
    string Detail(CheckResult row) => T(MapFixChoice.FixDetailKey(MapFixChoice.Outcome(row.DetailKey))!);

    /// <summary>The DDS warning and the large-map warning for this map, each in full the first time in the run, then as a line.</summary>
    void Warn(MapFixRequest request)
    {
        if (MapFixRunner.IsImage(request.Path))
            return;
        var headers = Headers(request);
        if (headers == null)
            return;
        var warnings = MapFixWarnings.Of(request, options.Write, headers);
        string name = Path.GetFileName(request.Path);
        if (warnings.DdsOnly && settings.WarnBeforeDdsReencode && !flags.NoDdsWarning)
        {
            string format = T(options.Write.Format == MapWriteOptions.Bc7 ? "cli.fix.format_bc7" : "cli.fix.format_rgba32");
            report.Line(ddsWarned
                ? Fill("cli.fix.dds_warning_again", new() { ["file"] = name })
                : Fill("cli.fix.dds_warning", new() { ["file"] = name, ["format"] = format }));
            ddsWarned = true;
        }
        if (warnings.LargeBc7 && settings.WarnBeforeLargeBc7 && !flags.NoLargeMapWarning)
        {
            var values = new Dictionary<string, object> { ["file"] = name, ["width"] = (double)headers.Dds.Width, ["height"] = (double)headers.Dds.Height };
            report.Line(Fill(largeWarned ? "cli.fix.large_map_again" : "cli.fix.large_map_warning", values));
            largeWarned = true;
        }
    }

    /// <summary>The DDS's size and its source's channels and size, from their headers; null when the DDS header can't be read.</summary>
    static MapHeaders? Headers(MapFixRequest request)
    {
        try
        {
            using var stream = File.OpenRead(request.Path);
            var head = new byte[148];
            int got = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            var info = DdsHeader.Read(Path.GetFileName(request.Path), head[..got], stream.Length);
            if (request.Source == null)
                return new MapHeaders((info.Width, info.Height));
            var bytes = File.ReadAllBytes(request.Source.Path);
            return new MapHeaders((info.Width, info.Height), ImageChannels.Read(request.Source.Path, bytes), ImageChannels.Size(request.Source.Path, bytes));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Core.Flver.FlverReadException)
        {
            return null;
        }
    }

    /// <summary>The runner's texconv when none is set: never called, since every map is then a read error before the runner.</summary>
    sealed class NoTexconv : ITexconv
    {
        public string? Version() => null;
        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels) => throw new InvalidOperationException("texconv is not set");
        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) => throw new InvalidOperationException("texconv is not set");
    }
}
