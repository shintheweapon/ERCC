namespace ERConventionChecker.Tests;

/// <summary>A clock that moves only when a test moves it, for the slow-file watch.</summary>
sealed class ManualClock : TimeProvider
{
    long ticks;

    public override long GetTimestamp() => Interlocked.Read(ref ticks);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
}
