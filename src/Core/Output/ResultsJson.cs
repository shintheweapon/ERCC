using System.Text.Json;
using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Output;

/// <summary>Writes results as JSON: English keys and values, so scripts don't depend on the display language.</summary>
public static class ResultsJson
{
    /// <summary>One file's outcome: its results, or the message when it couldn't be read.</summary>
    public sealed record FileOutcome(string File, int? Version, IReadOnlyList<CheckResult> Results, string? ReadError);

    /// <summary>The JSON text for a run. Only file names appear, never folders.</summary>
    public static string Write(IEnumerable<FileOutcome> files)
    {
        var doc = new
        {
            files = files.Select(f => new
            {
                file = f.File,
                version = f.Version is { } v ? $"0x{v:X}" : null,
                read_error = f.ReadError,
                results = f.Results.Select(r => new
                {
                    mesh = r.Mesh,
                    check = r.CheckId,
                    verdict = r.Verdict.ToString().ToLowerInvariant(),
                    confidence = r.Confidence?.ToString().ToLowerInvariant(),
                    detail = Text.Detail(r, Text.English),
                    numbers = r.Numbers,
                }),
            }),
        };
        return JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
    }
}
