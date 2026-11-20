using System.Globalization;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Cli;

/// <summary>
/// ercc to-dds &lt;images or folders&gt;... [--confirm-layout] [--confirm-not-normal] [--no-large-map-warning] [--dry-run]
/// [--lang en|zh-CN], and <see cref="MapOptions"/>. Each image (named, or <c>*_n.png</c>, <c>.tga</c>, <c>.tif</c> and
/// <c>.tiff</c> in folders) is checked and saved as <c>&lt;image name&gt;.dds</c> beside it (<see cref="MapToDds"/>); a
/// wrong layout is fixed in the DDS only, when confirmed. Two images that would be saved as one DDS: the second in
/// sorted order is refused. Exit code 2 for a bad argument, or an image that couldn't be read, was refused or failed;
/// otherwise 1 when an image waited for the confirm or a new DDS's check is Fail or Inconclusive; otherwise 0.
/// </summary>
static class ToDdsCommand
{
    public static int Run(string[] args, TextWriter output, TextWriter error, CultureInfo culture, AppSettings settings)
    {
        var (rest, maps, bad) = MapOptions.Take(args[1..], settings, writing: true);
        if (bad)
            return CliApp.Usage(error, culture);
        bool confirmLayout = false, confirmNotNormal = false, noLargeMapWarning = false, dryRun = false;
        var inputs = new List<string>();
        for (int i = 0; i < rest.Length; i++)
        {
            switch (rest[i])
            {
                case "--confirm-layout":
                    confirmLayout = true;
                    break;
                case "--confirm-not-normal":
                    confirmNotNormal = true;
                    break;
                case "--no-large-map-warning":
                    noLargeMapWarning = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--lang" when i + 1 < rest.Length && rest[i + 1] is "en" or "zh-CN":
                    culture = rest[++i] == "en" ? Text.English : Text.Chinese;
                    break;
                case var a when a.StartsWith("--", StringComparison.Ordinal):
                    return CliApp.Usage(error, culture);
                default:
                    inputs.Add(rest[i]);
                    break;
            }
        }
        if (inputs.Count == 0)
            return CliApp.Usage(error, culture);
        if (CliApp.ReportMissing(inputs, error, culture) || CliApp.ReportMissingTexconv(maps.Texconv, error, culture))
            return CliApp.Error;
        var images = FileDiscovery.NormalMapImages(inputs).Where(MapFixRunner.IsImage).ToList();
        if (images.Count == 0)
        {
            error.WriteLine(Text.Get("cli.no_image_files", culture));
            return CliApp.Error;
        }

        var (texconv, noTexconv) = CliApp.Texconv(maps.TexconvPath(settings), maps.Times);
        var saver = texconv == null ? null : new MapToDds(new DiskFileSystem(), texconv, DateTime.Now);
        var log = new CrashLog(settings.CrashLogFolder);
        var report = new FixReport(output, culture, dryRun, "cli.to_dds");
        using var slow = new SlowFileNotice(error, culture, CliApp.Clock);
        // The output is the key: a.png and a.tga in one folder both name a.dds, and the second in sorted order is refused.
        var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool warned = false;
        foreach (var image in images)
        {
            slow.Begin(image);
            output.WriteLine(Path.GetFileName(image));
            string dds = MapToDds.OutputOf(Path.GetFullPath(image));
            if (!outputs.Add(dds))
            {
                var same = new FileFixReport(image, FileFixStatus.Refused, FixKinds.SameOutput, Path.GetFileName(dds),
                    Array.Empty<MeshFixOutcome>(), null, null, Array.Empty<string>());
                report.Map(same, Array.Empty<Core.Checks.CheckResult>(), Array.Empty<string>(), null);
                continue;
            }
            var check = MapFiles.Check(image, texconv, noTexconv);
            if (check.ReadError != null || saver == null)
            {
                report.Unread(check, check.Error is { } e ? log.Write("check", check.File, e) : null);
                continue;
            }
            var request = new ToDdsRequest(image, check.ContentHash!, check.Results) { ConfirmLayout = confirmLayout, ConfirmNotNormal = confirmNotNormal };
            if (!noLargeMapWarning && settings.WarnBeforeLargeBc7 && Size(image) is { } size && MapFixWarnings.LargeBc7ToDds(request, maps.Write, size))
            {
                var values = new Dictionary<string, object> { ["file"] = Path.GetFileName(image), ["width"] = (double)size.Width, ["height"] = (double)size.Height };
                report.Line(Text.Fill(Text.Get(warned ? "cli.fix.large_map_again" : "cli.fix.large_map_warning", culture), values));
                warned = true;
            }
            var fix = dryRun ? saver.Preview(request, maps.Write) : saver.Save(request, maps.Write);
            var unconfirmed = fix.Kind == FixKinds.LayoutUnconfirmed && MapToDds.FixOf(request) is { } outcome
                ? new[] { Text.Fill(Text.Get("cli.fix.unconfirmed", culture), new Dictionary<string, object>
                    { ["detail"] = Text.Get(MapFixChoice.FixDetailKey(outcome)!, culture) }) }
                : Array.Empty<string>();
            var crash = fix.Error is { } error2 ? log.Write(dryRun ? "preview" : "fix", Path.GetFileName(image), error2) : null;
            report.Map(fix, check.Results, unconfirmed, crash);
        }
        report.Summary();
        return report.ExitCode;
    }

    /// <summary>The image's size from its header, read before any texconv call; null when it can't be read.</summary>
    static (int Width, int Height)? Size(string image)
    {
        try
        {
            return ImageChannels.Size(image, File.ReadAllBytes(image));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
