using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Output;

/// <summary>
/// The text report of a check run, the counterpart of <see cref="ResultsJson"/>: each file's name, then its rows (a
/// FLVER's with "mesh N", a map's without) or why it couldn't be read, then the summary line.
/// </summary>
public static class ResultsText
{
    /// <summary>Writes the report; <paramref name="logs"/> holds the crash log written for each outcome that has one.</summary>
    public static void Write(IReadOnlyList<ResultsJson.FileOutcome> outcomes, IReadOnlyDictionary<ResultsJson.FileOutcome, LogWrite> logs,
        TextWriter output, CultureInfo culture)
    {
        string mesh = Text.Get("cli.mesh", culture), file = Text.Get("cli.file", culture);
        foreach (var o in outcomes)
        {
            output.WriteLine(o.File);
            if (logs.TryGetValue(o, out var written))
            {
                output.WriteLine("  " + Internal(o.ReadError, culture));
                output.WriteLine("  " + Text.LogDetails(written, culture));
                continue;
            }
            if (o.ReadErrorKind == ReadErrorKind.OutOfMemory)
            {
                // The runtime's own message says nothing useful; the text says what may help.
                output.WriteLine("  " + Text.Get("read.out_of_memory", culture));
                continue;
            }
            if (o.ReadErrorKind is { } kind && o.Kind == ResultsJson.NormalMapKind)
            {
                // A map's reasons are the tool's own, so they have text in each language; the detail is in brackets.
                output.WriteLine("  " + Text.Fill(Text.Get("cli.internal", culture), new Dictionary<string, object>
                {
                    ["reason"] = Text.Get($"read.{ResultsJson.KindKey(kind)}", culture),
                    ["message"] = o.ReadError ?? "",
                }));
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
                string where = o.Kind == ResultsJson.NormalMapKind ? "" : r.Mesh == VersionCheck.FileRow ? $"{file}  " : $"{mesh} {r.Mesh}  ";
                output.WriteLine($"  {where}{Text.CheckName(r.CheckId, culture)}  {Text.VerdictName(r.Verdict, culture)}"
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

    /// <summary>"could not be checked: something went wrong (&lt;message&gt;)", in the culture's brackets.</summary>
    public static string Internal(string? message, CultureInfo culture) =>
        Text.Fill(Text.Get("cli.internal", culture), new Dictionary<string, object>
        {
            ["reason"] = Text.Get("read.internal", culture),
            ["message"] = message ?? "",
        });
}
