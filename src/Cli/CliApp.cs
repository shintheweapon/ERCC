using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Cli;

/// <summary>
/// ercc check &lt;files or folders&gt;... [--json] [--lang en|zh-CN], and ercc fix (<see cref="FixCommand"/>).
/// check: exit code 0 when every result is Pass or Info,
/// 1 when any is Fail or Inconclusive (Need User Review alone gives 0), 2 on a read error or a bad argument. Without --lang, the text follows the
/// saved language setting, which by default follows the system language. An unexpected error in one file is that
/// file's error, with a crash log; one anywhere else stops the run with exit code 2 and a log
/// (<see cref="Guarded"/>).
/// </summary>
public static class CliApp
{
    public const int AllPass = 0, Found = 1, Error = 2;

    public static int Run(string[] args, TextWriter output, TextWriter error, CultureInfo systemCulture, AppSettings settings)
    {
        // The slow-file notice writes from a timer's thread.
        error = TextWriter.Synchronized(error);
        return Guarded(() => RunCommand(args, output, error, systemCulture, settings), error,
            Text.ForSetting(settings.Language, systemCulture), new CrashLog(settings.CrashLogFolder));
    }

    /// <summary>For tests only: the clock of the slow-file notice in this flow (<see cref="Clock"/>); nothing else sets it.</summary>
    internal static readonly AsyncLocal<TimeProvider?> TestClock = new();

    /// <summary>The clock the slow-file notice times files with: the system's, or a test's.</summary>
    internal static TimeProvider Clock => TestClock.Value ?? TimeProvider.System;

    /// <summary>
    /// Runs <paramref name="body"/>; an unexpected exception writes a crash log, prints one line to
    /// <paramref name="error"/> and gives <see cref="Error"/>.
    /// </summary>
    internal static int Guarded(Func<int> body, TextWriter error, CultureInfo culture, ICrashLog log)
    {
        try
        {
            return body();
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            var written = log.Write("ercc", null, e);
            error.WriteLine(Text.Fill(Text.Get("cli.crash", culture), new Dictionary<string, object>
            {
                ["message"] = e.Message,
                ["details"] = Details(written, culture),
            }));
            return Error;
        }
    }

    /// <summary>
    /// Takes <c>--memory-limit 2|4|8|16|32|unlimited</c> out of the arguments, wherever it stands, for Program.cs to
    /// apply before the command runs (so <see cref="Run"/> never changes the process's limit). <c>Gb</c> is null without
    /// the option and 0 for unlimited; <c>Bad</c> is true for a missing or unknown value.
    /// </summary>
    internal static (string[] Others, int? Gb, bool Bad) TakeMemoryLimit(string[] args)
    {
        var others = new List<string>(args.Length);
        int? gb = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--memory-limit")
            {
                others.Add(args[i]);
                continue;
            }
            string? value = i + 1 < args.Length ? args[++i] : null;
            int? chosen = value == "unlimited" ? 0
                : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 && MemoryLimit.Choices.Contains(n) ? n
                : null;
            if (chosen is null)
                return (args, null, true);
            gb = chosen;
        }
        return (others.ToArray(), gb, false);
    }

    /// <summary>"could not be checked: something went wrong (&lt;message&gt;)", in the culture's brackets.</summary>
    internal static string Internal(string? message, CultureInfo culture) =>
        Text.Fill(Text.Get("cli.internal", culture), new Dictionary<string, object>
        {
            ["reason"] = Text.Get("read.internal", culture),
            ["message"] = message ?? "",
        });

    /// <summary>"details: &lt;log&gt;", or why the log couldn't be written (<see cref="Text.LogDetails"/>).</summary>
    internal static string Details(LogWrite written, CultureInfo culture) => Text.LogDetails(written, culture);

    static int RunCommand(string[] args, TextWriter output, TextWriter error, CultureInfo systemCulture, AppSettings settings)
    {
        var culture = Text.ForSetting(settings.Language, systemCulture);
        bool json = false;
        var inputs = new List<string>();
        if (args.Length > 0 && args[0] == "fix")
            return FixCommand.Run(args, output, error, culture, settings);
        if (args.Length == 0 || args[0] != "check")
            return Usage(error, culture);
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--json":
                    json = true;
                    break;
                case "--lang" when i + 1 < args.Length && args[i + 1] is "en" or "zh-CN":
                    culture = args[++i] == "en" ? Text.English : Text.Chinese;
                    break;
                case var a when a.StartsWith("--", StringComparison.Ordinal):
                    return Usage(error, culture);
                default:
                    inputs.Add(args[i]);
                    break;
            }
        }
        if (inputs.Count == 0)
            return Usage(error, culture);
        if (ReportMissing(inputs, error, culture))
            return Error;
        var files = FileDiscovery.FlverFiles(inputs);
        if (files.Count == 0)
        {
            error.WriteLine(Text.Get("cli.no_files", culture));
            return Error;
        }
        List<ResultsJson.FileOutcome> outcomes;
        using (var slow = new SlowFileNotice(error, culture, Clock))
            outcomes = files.Select(file =>
            {
                slow.Begin(file);
                return FileDiscovery.Check(file);
            }).ToList();
        var log = new CrashLog(settings.CrashLogFolder);
        var logs = outcomes.Where(o => o.Error != null).ToDictionary(o => o, o => log.Write("check", o.File, o.Error!));
        if (json)
        {
            output.WriteLine(ResultsJson.Write(outcomes));
            foreach (var (o, written) in logs)
                error.WriteLine($"{o.File}: {Details(written, culture)}");
        }
        else
            WriteText(outcomes, logs, output, culture);
        if (outcomes.Any(o => o.ReadError != null))
            return Error;
        return outcomes.SelectMany(o => o.Results).Any(r => r.Verdict is Verdict.Fail or Verdict.Inconclusive) ? Found : AllPass;
    }

    static void WriteText(List<ResultsJson.FileOutcome> outcomes, Dictionary<ResultsJson.FileOutcome, LogWrite> logs,
        TextWriter output, CultureInfo culture)
    {
        string mesh = Text.Get("cli.mesh", culture), file = Text.Get("cli.file", culture);
        foreach (var o in outcomes)
        {
            output.WriteLine(o.File);
            if (logs.TryGetValue(o, out var written))
            {
                output.WriteLine("  " + Internal(o.ReadError, culture));
                output.WriteLine("  " + Details(written, culture));
                continue;
            }
            if (o.ReadErrorKind == Core.Flver.ReadErrorKind.OutOfMemory)
            {
                // The runtime's own message says nothing useful; the text says what may help.
                output.WriteLine("  " + Text.Get("read.out_of_memory", culture));
                continue;
            }
            if (o.ReadError != null)
            {
                output.WriteLine("  " + Text.Fill(Text.Get("cli.read_error", culture), new Dictionary<string, object> { ["message"] = o.ReadError }));
                continue;
            }
            foreach (var r in o.Results)
            {
                string confidence = Text.ConfidenceName(r.Confidence, culture);
                output.WriteLine($"  {(r.Mesh == VersionCheck.FileRow ? file : $"{mesh} {r.Mesh}")}  {Text.CheckName(r.CheckId, culture)}  {Text.VerdictName(r.Verdict, culture)}"
                    + (confidence.Length > 0 ? $"  {confidence}" : "") + $"  {Text.Detail(r, culture)}");
            }
        }
        var all = outcomes.SelectMany(o => o.Results).ToList();
        output.WriteLine(Text.Fill(Text.Get("cli.summary", culture), new Dictionary<string, object>
        {
            ["files"] = (double)outcomes.Count,
            ["pass"] = (double)all.Count(r => r.Verdict == Verdict.Pass),
            ["review"] = (double)all.Count(r => r.Verdict == Verdict.Review),
            ["fail"] = (double)all.Count(r => r.Verdict == Verdict.Fail),
            ["inconclusive"] = (double)all.Count(r => r.Verdict == Verdict.Inconclusive),
            ["errors"] = (double)outcomes.Count(o => o.ReadError != null),
        }));
    }

    /// <summary>Writes a line for each input that is neither a file nor a folder; true when there was one.</summary>
    internal static bool ReportMissing(IEnumerable<string> inputs, TextWriter error, CultureInfo culture)
    {
        var missing = inputs.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
        foreach (var p in missing)
            error.WriteLine($"{Path.GetFileName(p)}: {Text.Fill(Text.Get("cli.read_error", culture), new Dictionary<string, object> { ["message"] = "not found" })}");
        return missing.Count > 0;
    }

    internal static int Usage(TextWriter error, CultureInfo culture)
    {
        error.WriteLine(Text.Get("cli.usage", culture));
        return Error;
    }
}
