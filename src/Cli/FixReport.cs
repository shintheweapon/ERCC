using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Cli;

/// <summary>
/// The lines of <c>ercc fix</c> and <c>ercc to-dds</c>, and the counts and exit code they add up to (moved from
/// <c>FixCommand</c>, phase 5b part 3). One report holds a run's FLVER files and maps alike. <paramref name="summaryKeys"/>
/// is <c>cli.fix</c>, or <c>cli.to_dds</c> for saving images as DDS files.
/// </summary>
sealed class FixReport(TextWriter output, CultureInfo culture, bool dryRun, string summaryKeys = "cli.fix")
{
    int fixedFiles, nothing, notFixed;
    bool error, found, confirmHint;

    bool ToDds => summaryKeys == "cli.to_dds";

    /// <summary>The run's labels by path (<see cref="FileLabels"/>), so same-named files show their folders.</summary>
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new Dictionary<string, string>();

    /// <summary>How the run names a file: its label, or its file name.</summary>
    public string Label(string path) => FileLabels.Of(Labels, path);

    string T(string key) => Text.Get(key, culture);

    string Fill(string key, Dictionary<string, object> values) => Text.Fill(T(key), values);

    string Mesh(int mesh, string checkId) => $"  {T("cli.mesh")} {mesh}  {Text.CheckName(checkId, culture)}  ";

    public int ExitCode => error ? CliApp.Error : found ? CliApp.Found : CliApp.AllPass;

    /// <summary>A line of the report as it is, such as a warning.</summary>
    public void Line(string text) => output.WriteLine(text);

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

    /// <summary>A FLVER file's fix: the skipped Inconclusive items, each outcome by mesh, then the file's status.</summary>
    public void File(string path, ResultsJson.FileOutcome check, FixChoiceResult choice, FileFixReport fix, LogWrite? crash)
    {
        foreach (var skipped in choice.SkippedInconclusive)
            output.WriteLine(Mesh(skipped.Mesh, skipped.CheckId) + T("cli.fix.skipped"));
        foreach (var outcome in fix.Outcomes)
        {
            output.WriteLine(Mesh(outcome.Mesh, outcome.CheckId) + Outcome(outcome));
            if (outcome.Numbers.GetValueOrDefault("second_left") == 1)
                output.WriteLine("    " + T("cli.fix.second_left"));
        }
        Status(path, check.Results, fix, crash);
    }

    /// <summary>
    /// A map's fix, or an image saved as a DDS: the layout fixes not confirmed (<paramref name="unconfirmed"/>, already
    /// worded), each outcome by check (a map has no meshes), then the status. A fix left for want of the confirm is not
    /// an error, and its hint comes once after the summary; for <c>to-dds</c> it counts as found (the DDS asked for wasn't
    /// made).
    /// </summary>
    public void Map(FileFixReport fix, IReadOnlyList<CheckResult> before, IReadOnlyList<string> unconfirmed, LogWrite? crash)
    {
        foreach (var line in unconfirmed)
            output.WriteLine("  " + line);
        confirmHint |= unconfirmed.Count > 0;
        foreach (var outcome in fix.Outcomes)
            output.WriteLine($"  {Text.CheckName(outcome.CheckId, culture)}  {Outcome(outcome)}");
        bool waiting = unconfirmed.Count > 0 && (fix.Kind == FixKinds.LayoutUnconfirmed || fix.Status == FileFixStatus.NothingToChange);
        if (waiting)
        {
            notFixed++;
            if (ToDds || before.Any(r => r.Verdict is Verdict.Fail or Verdict.Inconclusive))
                found = true;
            Leftovers(fix);
            return;
        }
        if (ToDds && fix.Status is FileFixStatus.Written or FileFixStatus.WouldWrite)
            output.WriteLine("  " + Fill("cli.to_dds.saved", new() { ["name"] = Label(fix.Path) }));
        Status(fix.Path, before, fix, crash);
        if (fix.Kind == FixKinds.SourceDiffers)
            output.WriteLine("  " + Fill("cli.fix.choose_pair", new() { ["dds"] = fix.Path }));
    }

    string Outcome(MeshFixOutcome outcome)
    {
        string prefix = outcome.Status switch
        {
            FixStatus.Changed => dryRun ? "cli.fix.would_fix" : "cli.fix.fixed",
            FixStatus.Unchanged => "cli.fix.unchanged",
            _ => "cli.fix.not_fixable",
        };
        string detail = Text.Fill(T(outcome.DetailKey), outcome.Numbers.ToDictionary(n => n.Key, n => (object)n.Value));
        return Fill(prefix, new() { ["detail"] = detail });
    }

    void Status(string path, IReadOnlyList<CheckResult> before, FileFixReport fix, LogWrite? crash)
    {
        var results = before;
        string Relative(string backup) => Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(path))!, backup);
        switch (fix.Status)
        {
            case FileFixStatus.Written:
                fixedFiles++;
                if (fix.BackupPath != null)
                    output.WriteLine("  " + Fill("cli.fix.backup", new() { ["path"] = Relative(fix.BackupPath) }));
                if (fix.After is { ReadError: { } unread })
                {
                    // The fix went in, but the file couldn't be read again to check it: say so, and exit 2 as check does
                    // for a file it can't read (2026-11-23 review, bug 5).
                    output.WriteLine("  " + Fill("cli.fix.after_unread", new() { ["message"] = unread }));
                    error = true;
                    break;
                }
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
                    output.WriteLine("  " + Fill("cli.fix.backup", new() { ["path"] = Relative(fix.BackupPath) }));
                break;
        }
        // A version another program saved in the instant before the swap, kept beside the file (2026-11-23 review, bug N).
        if (fix.SetAside != null)
            output.WriteLine("  " + Fill("cli.fix.set_aside", new() { ["name"] = Path.GetFileName(fix.SetAside) }));
        Leftovers(fix);
        if (results.Any(r => r.Verdict is Verdict.Fail or Verdict.Inconclusive))
            found = true;
    }

    void Leftovers(FileFixReport fix)
    {
        foreach (var leftover in fix.Leftovers)
            output.WriteLine("  " + Fill("cli.fix.leftover", new() { ["name"] = Path.GetFileName(leftover) }));
    }

    static Dictionary<string, object> Counts(IReadOnlyList<CheckResult> results) => new()
    {
        ["pass"] = (double)results.Count(r => r.Verdict == Verdict.Pass),
        ["review"] = (double)results.Count(r => r.Verdict == Verdict.Review),
        ["fail"] = (double)results.Count(r => r.Verdict == Verdict.Fail),
        ["inconclusive"] = (double)results.Count(r => r.Verdict == Verdict.Inconclusive),
    };

    /// <summary>The counts, the confirm hint when a layout fix waited for it, and the dry run's hint.</summary>
    public void Summary()
    {
        output.WriteLine(Fill(dryRun ? $"{summaryKeys}.summary_dry" : $"{summaryKeys}.summary", new()
        {
            ["files"] = (double)(fixedFiles + nothing + notFixed),
            ["fixed"] = (double)fixedFiles,
            ["nothing"] = (double)nothing,
            ["not_fixed"] = (double)notFixed,
        }));
        if (confirmHint)
            output.WriteLine(T("cli.fix.confirm_hint"));
        if (dryRun)
            output.WriteLine(T($"{summaryKeys}.dry_run_hint"));
    }
}
