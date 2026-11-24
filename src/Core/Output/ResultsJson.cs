using System.Text.Json;
using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Output;

/// <summary>Writes results as JSON: English keys and values, so scripts don't depend on the display language.</summary>
public static class ResultsJson
{
    /// <summary>One file's outcome: its results, or the reader's message when it couldn't be read.</summary>
    public sealed record FileOutcome(string File, int? Version, IReadOnlyList<CheckResult> Results, string? ReadError)
    {
        /// <summary>Why the file couldn't be read, when it couldn't.</summary>
        public Flver.ReadErrorKind? ReadErrorKind { get; init; }

        /// <summary>
        /// The SHA-256 of the file's bytes as they were checked (upper-case hex), or null when the bytes couldn't be
        /// read. A fix compares it with the file's bytes, to refuse a file changed since its check. JSON leaves it out.
        /// </summary>
        public string? ContentHash { get; init; }

        /// <summary>
        /// The unexpected exception behind a <see cref="Flver.ReadErrorKind.Internal"/> outcome, for the caller's crash
        /// log; null otherwise. JSON leaves it out.
        /// </summary>
        public Exception? Error { get; init; }

        /// <summary>What kind of file it is: <see cref="FlverKind"/> or <see cref="NormalMapKind"/> (JSON <c>kind</c>).</summary>
        public string Kind { get; init; } = FlverKind;
    }

    /// <summary>The kinds of file: a FLVER, or a normal map (whose rows have no mesh).</summary>
    public const string FlverKind = "flver", NormalMapKind = "normal_map";

    /// <summary>
    /// A read-error kind as a key: not_found, cant_open, not_flver2, unreadable, internal, too_large, out_of_memory, and
    /// for normal maps no_texconv, not_image, not_dds, truncated, not_2d, texconv_failed or texconv_timed_out.
    /// </summary>
    public static string KindKey(Flver.ReadErrorKind kind) => kind switch
    {
        Flver.ReadErrorKind.NotFound => "not_found",
        Flver.ReadErrorKind.CantOpen => "cant_open",
        Flver.ReadErrorKind.NotFlver2 => "not_flver2",
        Flver.ReadErrorKind.Internal => "internal",
        Flver.ReadErrorKind.TooLarge => "too_large",
        Flver.ReadErrorKind.OutOfMemory => "out_of_memory",
        Flver.ReadErrorKind.NoTexconv => "no_texconv",
        Flver.ReadErrorKind.NotImage => "not_image",
        Flver.ReadErrorKind.NotDds => "not_dds",
        Flver.ReadErrorKind.Truncated => "truncated",
        Flver.ReadErrorKind.Not2D => "not_2d",
        Flver.ReadErrorKind.TexconvFailed => "texconv_failed",
        Flver.ReadErrorKind.TexconvTimedOut => "texconv_timed_out",
        _ => "unreadable",
    };

    /// <summary>
    /// The JSON text for a run: each file's kind, and a map's rows with no mesh. <c>file</c> is the file's label
    /// (<see cref="FileLabels"/>): its name, with its folder when another file of the run has the same name.
    /// <c>read_error</c> is the reader's message, which can hold the file's path.
    /// </summary>
    public static string Write(IEnumerable<FileOutcome> files)
    {
        var doc = new
        {
            files = files.Select(f => new
            {
                file = f.File,
                kind = f.Kind,
                version = f.Version is { } v ? $"0x{v:X}" : null,
                read_error = f.ReadError,
                read_error_kind = f.ReadErrorKind is { } k ? KindKey(k) : null,
                results = f.Results.Select(r => new
                {
                    mesh = r.Mesh == Checks.VersionCheck.FileRow || f.Kind == NormalMapKind ? (int?)null : r.Mesh,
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
