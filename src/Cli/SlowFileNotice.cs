using System.Globalization;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Cli;

/// <summary>
/// ercc's slow-file notice: one line on standard error for a file that has taken a minute (<see cref="SlowFileWatch"/>),
/// from a timer that asks every second while the files are worked on. <paramref name="error"/> must be safe to write
/// from two threads (<see cref="CliApp.Run"/> makes it so).
/// </summary>
sealed class SlowFileNotice : IDisposable
{
    readonly SlowFileWatch watch;
    readonly Timer timer;
    readonly TextWriter error;
    readonly CultureInfo culture;
    readonly IReadOnlyDictionary<string, string> labels;

    /// <summary>A notice that names each file by its label in <paramref name="labels"/> (<see cref="FileLabels"/>), or by its file name.</summary>
    public SlowFileNotice(TextWriter error, CultureInfo culture, TimeProvider clock, IReadOnlyDictionary<string, string>? labels = null)
    {
        this.error = error;
        this.culture = culture;
        this.labels = labels ?? new Dictionary<string, string>();
        watch = new SlowFileWatch(clock);
        timer = new Timer(_ => Tell(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>The file now in hand.</summary>
    public void Begin(string path) => watch.Begin(path);

    void Tell()
    {
        if (watch.Due() is { } file)
            error.WriteLine(Text.Fill(Text.Get("cli.slow", culture), new Dictionary<string, object>
            {
                ["file"] = FileLabels.Of(labels, file),
                ["seconds"] = SlowFileWatch.After.TotalSeconds,
            }));
    }

    public void Dispose()
    {
        watch.End();
        timer.Dispose();
    }
}
