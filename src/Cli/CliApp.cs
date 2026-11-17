using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Cli;

/// <summary>
/// ercc check &lt;files or folders&gt;... [--json] [--lang en|zh-CN]. Exit code 0 when every result is Pass or Info,
/// 1 when any is Fail or Inconclusive, 2 on a read error or a bad argument.
/// </summary>
public static class CliApp
{
    public const int AllPass = 0, Found = 1, Error = 2;

    public static int Run(string[] args, TextWriter output, TextWriter error, CultureInfo systemCulture)
    {
        var culture = Text.ForSystem(systemCulture);
        bool json = false;
        var inputs = new List<string>();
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
        var missing = inputs.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
        if (missing.Count > 0)
        {
            foreach (var p in missing)
                error.WriteLine($"{Path.GetFileName(p)}: {Text.Fill(Text.Get("cli.read_error", culture), new Dictionary<string, object> { ["message"] = "not found" })}");
            return Error;
        }
        var files = FlverFiles(inputs);
        if (files.Count == 0)
        {
            error.WriteLine(Text.Get("cli.no_files", culture));
            return Error;
        }
        var outcomes = files.Select(Check).ToList();
        if (json)
            output.WriteLine(ResultsJson.Write(outcomes));
        else
            WriteText(outcomes, output, culture);
        if (outcomes.Any(o => o.ReadError != null))
            return Error;
        return outcomes.SelectMany(o => o.Results).Any(r => r.Verdict is Verdict.Fail or Verdict.Inconclusive) ? Found : AllPass;
    }

    /// <summary>
    /// The .flver files named or found under the folders named (recursively), one per file name: sorted with case
    /// ignored, and of files with the same name, the first in that order (as er_conventions' survey.flver_paths).
    /// </summary>
    public static List<string> FlverFiles(IEnumerable<string> inputs)
    {
        var found = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
                found.AddRange(Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
                    .Where(p => p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase)));
            else
                found.Add(input);
        }
        return found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .GroupBy(p => Path.GetFileName(p).ToLowerInvariant()).Select(g => g.First())
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static ResultsJson.FileOutcome Check(string path)
    {
        try
        {
            var flver = FlverSource.Load(path);
            return new(flver.FileName, flver.Version, CheckRegistry.Run(flver).ToList(), null);
        }
        catch (FlverReadException e)
        {
            return new(e.FileName, null, Array.Empty<CheckResult>(), e.InnerException?.Message ?? e.Message);
        }
    }

    static void WriteText(List<ResultsJson.FileOutcome> outcomes, TextWriter output, CultureInfo culture)
    {
        string mesh = Text.Get("cli.mesh", culture);
        foreach (var o in outcomes)
        {
            output.WriteLine(o.File);
            if (o.ReadError != null)
            {
                output.WriteLine("  " + Text.Fill(Text.Get("cli.read_error", culture), new Dictionary<string, object> { ["message"] = o.ReadError }));
                continue;
            }
            foreach (var r in o.Results)
            {
                string confidence = Text.ConfidenceName(r.Confidence, culture);
                output.WriteLine($"  {mesh} {r.Mesh}  {Text.CheckName(r.CheckId, culture)}  {Text.VerdictName(r.Verdict, culture)}"
                    + (confidence.Length > 0 ? $"  {confidence}" : "") + $"  {Text.Detail(r, culture)}");
            }
        }
        var all = outcomes.SelectMany(o => o.Results).ToList();
        output.WriteLine(Text.Fill(Text.Get("cli.summary", culture), new Dictionary<string, object>
        {
            ["files"] = (double)outcomes.Count,
            ["pass"] = (double)all.Count(r => r.Verdict == Verdict.Pass),
            ["fail"] = (double)all.Count(r => r.Verdict == Verdict.Fail),
            ["inconclusive"] = (double)all.Count(r => r.Verdict == Verdict.Inconclusive),
            ["errors"] = (double)outcomes.Count(o => o.ReadError != null),
        }));
    }

    static int Usage(TextWriter error, CultureInfo culture)
    {
        error.WriteLine(Text.Get("cli.usage", culture));
        return Error;
    }
}
