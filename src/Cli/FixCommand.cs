using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Cli;

/// <summary>
/// ercc fix &lt;files or folders&gt;... [--select &lt;rule&gt;] [--checks &lt;id,...&gt;] [--confirm-inconclusive] [--confirm-version]
/// [--second-tangent always|copy-where-matched|leave] [--dry-run] [--lang en|zh-CN]. Each file is checked, the results
/// the rule ticks are chosen (<see cref="FixChoice"/>), and the file is fixed with a backup (<see cref="FixRunner"/>),
/// or, with --dry-run, only previewed. Exit code 2 for a bad argument or a file that couldn't be read, was refused
/// or failed; otherwise 1 when a result after the fix (in a dry run, before it) is Fail or Inconclusive; otherwise 0.
/// </summary>
static class FixCommand
{
    public static int Run(string[] args, TextWriter output, TextWriter error, CultureInfo culture, AppSettings settings)
    {
        string rule = "failing";
        List<string>? checks = null;
        bool confirm = false, confirmVersion = false, dryRun = false;
        var options = FixOptions.FromName(settings.SecondTangent) ?? FixOptions.Default;
        var inputs = new List<string>();
        for (int i = 1; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--select":
                    if (Next() is not { } name || FixChoice.RuleId(name) is not { } id)
                        return CliApp.Usage(error, culture);
                    rule = id;
                    break;
                case "--checks":
                    checks = Next()?.Split(',').ToList();
                    if (checks == null || checks.Count == 0 || checks.Any(c => !FixChoice.FixableChecks.Contains(c)))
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
                case "--lang" when i + 1 < args.Length && args[i + 1] is "en" or "zh-CN":
                    culture = args[++i] == "en" ? Text.English : Text.Chinese;
                    break;
                case var a when a.StartsWith("--", StringComparison.Ordinal):
                    return CliApp.Usage(error, culture);
                default:
                    inputs.Add(args[i]);
                    break;
            }
        }
        if (inputs.Count == 0)
            return CliApp.Usage(error, culture);
        if (CliApp.ReportMissing(inputs, error, culture))
            return CliApp.Error;
        var files = FileDiscovery.FlverFiles(inputs);
        if (files.Count == 0)
        {
            error.WriteLine(Text.Get("cli.no_files", culture));
            return CliApp.Error;
        }

        var runner = new FixRunner(new DiskFileSystem(), DateTime.Now);
        var log = new CrashLog(settings.CrashLogFolder);
        var report = new Report(output, culture, dryRun);
        using var slow = new SlowFileNotice(error, culture, CliApp.Clock);
        foreach (var file in files)
        {
            slow.Begin(file);
            output.WriteLine(Path.GetFileName(file));
            var check = FileDiscovery.Check(file);
            if (check.ReadError != null)
            {
                report.Unread(check, check.Error is { } e ? log.Write("check", check.File, e) : null);
                continue;
            }
            var choice = FixChoice.Choose(check.Results, rule, checks, confirm);
            var request = new FixRequest(file, check.ContentHash!, choice.Chosen) { ConfirmVersion = confirmVersion };
            var fix = dryRun ? runner.Preview(request, options) : runner.FixFile(request, options);
            report.File(file, check, choice, fix, fix.Error is { } error2 ? log.Write(dryRun ? "preview" : "fix", Path.GetFileName(file), error2) : null);
        }
        report.Summary(files.Count);
        return report.ExitCode;
    }

    /// <summary>The report's lines, and the counts and exit code they add up to.</summary>
    sealed class Report(TextWriter output, CultureInfo culture, bool dryRun)
    {
        int fixedFiles, nothing, notFixed;
        bool error, found;

        string T(string key) => Text.Get(key, culture);

        string Fill(string key, Dictionary<string, object> values) => Text.Fill(T(key), values);

        string Mesh(int mesh, string checkId) => $"  {T("cli.mesh")} {mesh}  {Text.CheckName(checkId, culture)}  ";

        public int ExitCode => error ? CliApp.Error : found ? CliApp.Found : CliApp.AllPass;

        public void Unread(ResultsJson.FileOutcome check, LogWrite? crash)
        {
            string message = check.ReadError!;
            output.WriteLine("  " + (crash != null ? CliApp.Internal(message, culture)
                // As in ercc check: the runtime's own message says nothing useful, the text says what may help.
                : check.ReadErrorKind == Core.Flver.ReadErrorKind.OutOfMemory ? T("read.out_of_memory")
                : Fill("cli.read_error", new() { ["message"] = message })));
            if (crash != null)
                output.WriteLine("  " + CliApp.Details(crash, culture));
            notFixed++;
            error = true;
        }

        public void File(string path, ResultsJson.FileOutcome check, FixChoiceResult choice, FileFixReport fix, LogWrite? crash)
        {
            foreach (var skipped in choice.SkippedInconclusive)
                output.WriteLine(Mesh(skipped.Mesh, skipped.CheckId) + T("cli.fix.skipped"));
            foreach (var outcome in fix.Outcomes)
            {
                string prefix = outcome.Status switch
                {
                    FixStatus.Changed => dryRun ? "cli.fix.would_fix" : "cli.fix.fixed",
                    FixStatus.Unchanged => "cli.fix.unchanged",
                    _ => "cli.fix.not_fixable",
                };
                string detail = Text.Fill(T(outcome.DetailKey), outcome.Numbers.ToDictionary(n => n.Key, n => (object)n.Value));
                output.WriteLine(Mesh(outcome.Mesh, outcome.CheckId) + Fill(prefix, new() { ["detail"] = detail }));
                if (outcome.Numbers.GetValueOrDefault("second_left") == 1)
                    output.WriteLine("    " + T("cli.fix.second_left"));
            }
            var results = check.Results;
            switch (fix.Status)
            {
                case FileFixStatus.Written:
                    fixedFiles++;
                    output.WriteLine("  " + Fill("cli.fix.backup", new() { ["path"] = Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(path))!, fix.BackupPath!) }));
                    results = fix.After?.Results ?? results;
                    output.WriteLine("  " + Fill("cli.fix.after", Counts(results)));
                    break;
                case FileFixStatus.WouldWrite:
                    fixedFiles++;
                    break;
                case FileFixStatus.NothingToChange:
                    nothing++;
                    output.WriteLine("  " + T("cli.fix.nothing"));
                    break;
                default:
                    notFixed++;
                    error = true;
                    output.WriteLine("  " + Fill("cli.fix.not_fixed", new() { ["reason"] = T($"fix.kind.{fix.Kind}"), ["message"] = fix.Message ?? "" }));
                    if (crash != null)
                        output.WriteLine("  " + CliApp.Details(crash, culture));
                    if (fix.BackupPath != null && System.IO.File.Exists(fix.BackupPath))
                        output.WriteLine("  " + Fill("cli.fix.backup", new() { ["path"] = Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(path))!, fix.BackupPath) }));
                    break;
            }
            foreach (var leftover in fix.Leftovers)
                output.WriteLine("  " + Fill("cli.fix.leftover", new() { ["name"] = Path.GetFileName(leftover) }));
            if (results.Any(r => r.Verdict is Verdict.Fail or Verdict.Inconclusive))
                found = true;
        }

        static Dictionary<string, object> Counts(IReadOnlyList<CheckResult> results) => new()
        {
            ["pass"] = (double)results.Count(r => r.Verdict == Verdict.Pass),
            ["review"] = (double)results.Count(r => r.Verdict == Verdict.Review),
            ["fail"] = (double)results.Count(r => r.Verdict == Verdict.Fail),
            ["inconclusive"] = (double)results.Count(r => r.Verdict == Verdict.Inconclusive),
        };

        public void Summary(int files)
        {
            output.WriteLine(Fill(dryRun ? "cli.fix.summary_dry" : "cli.fix.summary", new()
            {
                ["files"] = (double)files,
                ["fixed"] = (double)fixedFiles,
                ["nothing"] = (double)nothing,
                ["not_fixed"] = (double)notFixed,
            }));
            if (dryRun)
                output.WriteLine(T("cli.fix.dry_run_hint"));
        }
    }
}
