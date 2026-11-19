using System.Text;

namespace ERConventionChecker.Tests.Regression;

/// <summary>
/// Writes the regression tests' reports to the file ERCC_REPORT names, when it is set. The first report a test run
/// writes to a file replaces it, so the file holds that run's reports only; every later one is added after it, so the
/// reports of tests running in parallel are all kept.
/// </summary>
static class RegressionReport
{
    static readonly object Gate = new();

    /// <summary>The files this test run has written to, by full path.</summary>
    static readonly HashSet<string> Written = new(StringComparer.OrdinalIgnoreCase);

    static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Writes the report to the file ERCC_REPORT names; does nothing when it isn't set.</summary>
    public static void Write(string text) => Write(Environment.GetEnvironmentVariable("ERCC_REPORT"), text);

    /// <summary>
    /// Writes the report to <paramref name="path"/>, ending with a line break; does nothing when the path is null or
    /// empty. One writer at a time, since the regression tests run in parallel.
    /// </summary>
    internal static void Write(string? path, string text)
    {
        if (string.IsNullOrEmpty(path))
            return;
        if (!text.EndsWith('\n'))
            text += Environment.NewLine;
        lock (Gate)
        {
            if (Written.Add(Path.GetFullPath(path)))
                File.WriteAllText(path, text, Utf8);
            else
                File.AppendAllText(path, text, Utf8);
        }
    }
}
