using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Cli;

/// <summary>
/// ercc check &lt;files or folders&gt;... [--json] [--lang en|zh-CN] [--texconv &lt;path&gt;] [--decode-timeout ...], ercc fix
/// (<see cref="FixCommand"/>) and ercc to-dds (<see cref="ToDdsCommand"/>). check takes FLVER files and normal maps (<see cref="InputFiles.Split"/>); a map needs
/// texconv, from --texconv or the saved setting, and without it is that map's read error.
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
    /// For tests only: the texconv a run uses in this flow, made from the path and the time limits in force, in place of
    /// the real one (<see cref="Texconv"/>); nothing else sets it. The path must still name a file.
    /// </summary>
    internal static readonly AsyncLocal<Func<string, Core.Maps.TexconvTimes, Core.Maps.ITexconv>?> TestTexconv = new();

    /// <summary>
    /// Runs <paramref name="body"/>; an unexpected exception writes a crash log, prints one line to
    /// <paramref name="error"/> and gives <see cref="Error"/>. A folder that can't be searched prints one plain line
    /// and gives <see cref="Error"/>, with no crash log: that's the folder's state, not a fault in the tool.
    /// </summary>
    internal static int Guarded(Func<int> body, TextWriter error, CultureInfo culture, ICrashLog log)
    {
        try
        {
            return body();
        }
        catch (FolderSearchException e)
        {
            error.WriteLine(e.Line("cli.folder_unsearchable", culture));
            return Error;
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

    /// <summary>"could not be checked: something went wrong (&lt;message&gt;)" (<see cref="ResultsText.Internal"/>).</summary>
    internal static string Internal(string? message, CultureInfo culture) => ResultsText.Internal(message, culture);

    /// <summary>"details: &lt;log&gt;", or why the log couldn't be written (<see cref="Text.LogDetails"/>).</summary>
    internal static string Details(LogWrite written, CultureInfo culture) => Text.LogDetails(written, culture);

    static int RunCommand(string[] args, TextWriter output, TextWriter error, CultureInfo systemCulture, AppSettings settings)
    {
        var culture = Text.ForSetting(settings.Language, systemCulture);
        bool json = false;
        var inputs = new List<string>();
        if (args.Length > 0 && args[0] == "fix")
            return FixCommand.Run(args, output, error, culture, settings);
        if (args.Length > 0 && args[0] == "to-dds")
            return ToDdsCommand.Run(args, output, error, culture, settings);
        if (args.Length == 0 || args[0] != "check")
            return Usage(error, culture);
        var (rest, mapOptions, bad) = MapOptions.Take(args[1..], settings, writing: false);
        if (bad)
            return Usage(error, culture);
        for (int i = 0; i < rest.Length; i++)
        {
            switch (rest[i])
            {
                case "--json":
                    json = true;
                    break;
                case "--lang" when i + 1 < rest.Length && rest[i + 1] is "en" or "zh-CN":
                    culture = rest[++i] == "en" ? Text.English : Text.Chinese;
                    break;
                case var a when a.StartsWith("--", StringComparison.Ordinal):
                    return Usage(error, culture);
                default:
                    inputs.Add(rest[i]);
                    break;
            }
        }
        if (inputs.Count == 0)
            return Usage(error, culture);
        if (ReportMissing(inputs, error, culture))
            return Error;
        var kinds = InputFiles.Split(inputs);
        bool unsupported = ReportUnsupported(kinds.Unsupported, "files.not_supported", error, culture);
        var files = FileDiscovery.FlverFiles(kinds.Flver);
        var maps = FileDiscovery.NormalMapFiles(kinds.Maps);
        if (files.Count == 0 && maps.Count == 0)
        {
            error.WriteLine(Text.Get("cli.no_check_files", culture));
            return Error;
        }
        // Only maps use texconv: a --texconv that names no file stops a run with maps, before anything is checked, and
        // is ignored by one with FLVER files only (2026-11-23 review, bug 13).
        if (maps.Count > 0 && ReportMissingTexconv(mapOptions.Texconv, error, culture))
            return Error;
        var (texconv, noTexconv) = Texconv(mapOptions.TexconvPath(settings), mapOptions.Times);
        // Same-named files from different folders are told apart by their folders, in the text, the JSON and the logs.
        var labels = FileLabels.For(files.Concat(maps), culture);
        List<ResultsJson.FileOutcome> outcomes;
        using (var slow = new SlowFileNotice(error, culture, Clock, labels))
            outcomes = files.Select(file =>
            {
                slow.Begin(file);
                return FileDiscovery.Check(file) with { File = FileLabels.Of(labels, file) };
            }).Concat(maps.Select(map =>
            {
                slow.Begin(map);
                return Core.Maps.MapFiles.Check(map, texconv, noTexconv) with { File = FileLabels.Of(labels, map) };
            })).ToList();
        var log = new CrashLog(settings.CrashLogFolder);
        var logs = outcomes.Where(o => o.Error != null).ToDictionary(o => o, o => log.Write("check", o.File, o.Error!));
        if (json)
        {
            output.WriteLine(ResultsJson.Write(outcomes));
            foreach (var (o, written) in logs)
                error.WriteLine($"{o.File}: {Details(written, culture)}");
        }
        else
            ResultsText.Write(outcomes, logs, output, culture);
        if (unsupported || outcomes.Any(o => o.ReadError != null))
            return Error;
        return outcomes.SelectMany(o => o.Results).Any(r => r.Verdict is Verdict.Fail or Verdict.Inconclusive) ? Found : AllPass;
    }

    /// <summary>
    /// texconv at <paramref name="path"/> under the time limits <paramref name="times"/>, or none, with the message a map
    /// then gets (<see cref="Core.Maps.TexconvProcess.At"/>, which the window uses too); tests give their own through
    /// <see cref="TestTexconv"/>.
    /// </summary>
    internal static (Core.Maps.ITexconv? Texconv, string NoTexconv) Texconv(string path, Core.Maps.TexconvTimes times) =>
        Core.Maps.TexconvProcess.At(path, times, TestTexconv.Value);

    /// <summary>Writes a line when <c>--texconv</c> names no file; true when it did.</summary>
    internal static bool ReportMissingTexconv(string? texconvOption, TextWriter error, CultureInfo culture)
    {
        if (texconvOption == null || File.Exists(texconvOption))
            return false;
        error.WriteLine(Text.Fill(Text.Get("cli.texconv_missing", culture), new Dictionary<string, object> { ["path"] = texconvOption }));
        return true;
    }

    /// <summary>
    /// Writes a line for each file named directly of a type the command doesn't take, with the reason
    /// <paramref name="reasonKey"/> gives; true when there was one. The run goes on with the other files.
    /// </summary>
    internal static bool ReportUnsupported(IReadOnlyList<string> files, string reasonKey, TextWriter error, CultureInfo culture)
    {
        foreach (var p in files)
            error.WriteLine($"{Path.GetFileName(p)}: {Text.Get(reasonKey, culture)}");
        return files.Count > 0;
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
