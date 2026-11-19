using System.Globalization;
using System.IO;
using System.Windows.Threading;
using ERConventionChecker.Core.Diagnostics;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The status line's slow-file notice for the window's runs: a <see cref="SlowFileWatch"/> told which file is in hand,
/// and a timer that asks it every second while a run goes on. When a file has taken a minute, the status line is shown
/// again with <see cref="Suffix"/> naming it.
/// </summary>
sealed class SlowFileStatus
{
    readonly SlowFileWatch watch;
    readonly DispatcherTimer timer;

    public SlowFileStatus(TimeProvider clock, Dispatcher dispatcher, Action changed)
    {
        watch = new SlowFileWatch(clock);
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (watch.Due() != null)
                changed();
        };
    }

    /// <summary>Whether the timer runs (only while a run goes on).</summary>
    public bool Running => timer.IsEnabled;

    /// <summary>A run starts, or goes on to the next file, with <paramref name="path"/> in hand.</summary>
    public void Next(string path)
    {
        watch.Begin(path);
        timer.Start();
    }

    /// <summary>The run is over: the timer stops, so nothing keeps the window alive.</summary>
    public void Stop()
    {
        timer.Stop();
        watch.End();
    }

    /// <summary>" &lt;file&gt; has taken over 60 s; ...", for the end of the status line, or "" when no file is slow.</summary>
    public string Suffix(CultureInfo culture) => watch.Slow is { } file
        ? " " + Strings.Fill(Strings.Get("gui.status.slow", culture), new Dictionary<string, object>
        {
            ["file"] = Path.GetFileName(file),
            ["seconds"] = SlowFileWatch.After.TotalSeconds,
        })
        : "";
}
