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
/// ercc fix &lt;files or folders&gt;... [--select &lt;rule&gt;] [--checks &lt;id,...&gt;] [--confirm-inconclusive] [--confirm-version]
/// [--second-tangent always|copy-where-matched|leave] [--dry-run] [--lang en|zh-CN], and the map options
/// (<see cref="MapFixCommand.Flags"/>, <see cref="MapOptions"/>). Inputs split as ercc check splits them
/// (<see cref="InputFiles.Split"/>): FLVER files, then normal maps. Each file is checked, the results the rule ticks are
/// chosen (<see cref="FixChoice"/>), and the file is fixed with a backup (<see cref="FixRunner"/>; maps
/// <see cref="MapFixCommand"/>), or, with --dry-run, only previewed. With --checks, FLVER files are taken only when it
/// names a FLVER check, and maps only when it names a map check. Exit code 2 for a bad argument or a file that couldn't
/// be read, was refused or failed; otherwise 1 when a result after the fix (in a dry run, before it) is Fail or
/// Inconclusive; otherwise 0.
/// </summary>
static class FixCommand
{
    /// <summary>The checks a map fix undoes, which --checks also takes.</summary>
    static readonly string[] MapChecks = { LayoutCheck.Id, DdsFormatCheck.Id };

    public static int Run(string[] args, TextWriter output, TextWriter error, CultureInfo culture, AppSettings settings)
    {
        var (rest, maps, bad) = MapOptions.Take(args[1..], settings, writing: true);
        if (bad)
            return CliApp.Usage(error, culture);
        string rule = "failing";
        List<string>? checks = null;
        bool confirm = false, confirmVersion = false, dryRun = false;
        var options = FixOptions.FromName(settings.SecondTangent) ?? FixOptions.Default;
        var flags = new MapFixCommand.Flags();
        var inputs = new List<string>();
        for (int i = 0; i < rest.Length; i++)
        {
            string? Next() => i + 1 < rest.Length ? rest[++i] : null;
            switch (rest[i])
            {
                case "--select":
                    if (Next() is not { } name || FixChoice.RuleId(name) is not { } id)
                        return CliApp.Usage(error, culture);
                    rule = id;
                    break;
                case "--checks":
                    checks = Next()?.Split(',').ToList();
                    if (checks == null || checks.Count == 0 || checks.Any(c => !FixChoice.FixableChecks.Contains(c) && !MapChecks.Contains(c)))
                        return CliApp.Usage(error, culture);
                    break;
                case "--confirm-inconclusive":
                    confirm = true;
                    break;
                case "--confirm-version":
                    confirmVersion = true;
                    break;
                case "--second-tangent":
                    if (Next() is not { } choice || FixOptions.FromName(choice) is not { } chosen)
                        return CliApp.Usage(error, culture);
                    options = chosen;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--lang" when i + 1 < rest.Length && rest[i + 1] is "en" or "zh-CN":
                    culture = rest[++i] == "en" ? Text.English : Text.Chinese;
                    break;
                case var a when flags.Take(a, Next) is { } taken:
                    if (!taken)
                        return CliApp.Usage(error, culture);
                    break;
                case var a when a.StartsWith("--", StringComparison.Ordinal):
                    return CliApp.Usage(error, culture);
                default:
                    inputs.Add(rest[i]);
                    break;
            }
        }
        bool takeFlver = checks == null || checks.Any(c => !MapChecks.Contains(c));
        bool takeMaps = checks == null || checks.Any(MapChecks.Contains);
        if (inputs.Count == 0 || !flags.Valid() || (!takeMaps && flags.Any))
            return CliApp.Usage(error, culture);
        if (CliApp.ReportMissing(inputs, error, culture))
            return CliApp.Error;
        var kinds = InputFiles.Split(inputs);
        bool unsupported = CliApp.ReportUnsupported(kinds.Unsupported, "files.not_supported", error, culture);
        var files = takeFlver ? FileDiscovery.FlverFiles(kinds.Flver) : new List<string>();
        var mapFiles = takeMaps ? MapFixCommand.Maps(FileDiscovery.NormalMapFiles(kinds.Maps), flags) : new List<string>();
        if (files.Count == 0 && mapFiles.Count == 0)
        {
            error.WriteLine(Text.Get(takeMaps ? "cli.no_check_files" : "cli.no_files", culture));
            return CliApp.Error;
        }
        // Only maps use texconv: a --texconv that names no file stops a run with maps, before anything is fixed, and is
        // ignored by one with FLVER files only (2026-11-23 review, bug 13).
        if (mapFiles.Count > 0 && CliApp.ReportMissingTexconv(maps.Texconv, error, culture))
            return CliApp.Error;

        var runner = new FixRunner(new DiskFileSystem(), DateTime.Now);
        var log = new CrashLog(settings.CrashLogFolder);
        // Same-named files from different folders are told apart by their folders: the FLVER files, the maps and the
        // source images the run names.
        var labels = FileLabels.For(files.Concat(mapFiles).Concat(flags.Sources.Values), culture);
        var report = new FixReport(output, culture, dryRun) { Labels = labels };
        using var slow = new SlowFileNotice(error, culture, CliApp.Clock, labels);
        var flverChecks = checks?.Where(c => !MapChecks.Contains(c)).ToList();
        foreach (var file in files)
        {
            slow.Begin(file);
            output.WriteLine(report.Label(file));
            var check = FileDiscovery.Check(file);
            if (check.ReadError != null)
            {
                report.Unread(check, check.Error is { } e ? log.Write("check", report.Label(file), e) : null);
                continue;
            }
            var choice = FixChoice.Choose(check.Results, rule, flverChecks, confirm);
            var request = new FixRequest(file, check.ContentHash!, choice.Chosen) { ConfirmVersion = confirmVersion };
            var fix = dryRun ? runner.Preview(request, options) : runner.FixFile(request, options);
            report.File(file, check, choice, fix, fix.Error is { } error2 ? log.Write(dryRun ? "preview" : "fix", report.Label(file), error2) : null);
        }
        if (mapFiles.Count > 0)
            new MapFixCommand(flags, maps, settings, rule, checks?.Where(MapChecks.Contains).ToList(), dryRun, culture, report, log, slow, output)
                .Run(mapFiles);
        report.Summary();
        return unsupported ? CliApp.Error : report.ExitCode;
    }
}
