namespace ERConventionChecker.Core.Diagnostics;

/// <summary>
/// Times the file in hand, so a run can say when one takes very long (likely a very large or damaged file). A file is
/// due once, when it has taken <see cref="After"/>; the window and <c>ercc</c> then name it. Safe to use from the
/// thread that works on the files and the one that asks.
/// </summary>
public sealed class SlowFileWatch(TimeProvider clock)
{
    /// <summary>How long a file takes before it is named: 60 seconds.</summary>
    public static readonly TimeSpan After = TimeSpan.FromSeconds(60);

    readonly object gate = new();
    string? file;
    long started;
    bool due;

    /// <summary>Starts timing <paramref name="path"/>, the file now in hand.</summary>
    public void Begin(string path)
    {
        lock (gate)
        {
            file = path;
            started = clock.GetTimestamp();
            due = false;
        }
    }

    /// <summary>Stops timing: no file is in hand.</summary>
    public void End()
    {
        lock (gate)
            file = null;
    }

    /// <summary>The file in hand, once, when it has taken <see cref="After"/>; null before that and after.</summary>
    public string? Due()
    {
        lock (gate)
        {
            if (file == null || due || clock.GetElapsedTime(started) < After)
                return null;
            due = true;
            return file;
        }
    }

    /// <summary>The file in hand once it has been due, for a status line that keeps naming it; null otherwise.</summary>
    public string? Slow
    {
        get
        {
            lock (gate)
                return due ? file : null;
        }
    }
}
