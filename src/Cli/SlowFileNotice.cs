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

    public SlowFileNotice(TextWriter error, CultureInfo culture, TimeProvider clock)
    {
        this.error = error;
        this.culture = culture;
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
                ["file"] = Path.GetFileName(file),
                ["seconds"] = SlowFileWatch.After.TotalSeconds,
            }));
    }

    public void Dispose()
    {
        watch.End();
        timer.Dispose();
    }
}
