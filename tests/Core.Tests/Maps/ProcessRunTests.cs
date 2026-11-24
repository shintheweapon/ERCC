using System.Diagnostics;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: running another program, with cmd.exe standing in for texconv.</summary>
public class ProcessRunTests
{
    static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Fact]
    public void TheExitCodeAndBothOutputsAreRead()
    {
        var result = ProcessRun.Run(Cmd, new[] { "/c", "echo out& echo err 1>&2& exit 3" }, TimeSpan.FromSeconds(30), 1L << 30);
        Assert.Equal((3, false, true), (result.ExitCode, result.TimedOut, result.InJob));
        Assert.Contains("out", result.Output);
        Assert.Contains("err", result.Output);
    }

    [Fact]
    public void ArgumentsArePassedAsGivenWithoutAShell()
    {
        var result = ProcessRun.Run(Cmd, new[] { "/c", "echo", "a b" }, TimeSpan.FromSeconds(30), 1L << 30);
        Assert.Contains("\"a b\"", result.Output);
    }

    [Fact]
    public void AMissingProgramThrows() =>
        Assert.ThrowsAny<System.ComponentModel.Win32Exception>(() =>
            ProcessRun.Run(Path.Combine(Path.GetTempPath(), $"ercc_none_{Guid.NewGuid():N}.exe"), Array.Empty<string>(), TimeSpan.FromSeconds(5), 0));

    /// <summary>The program and the child it started are both gone when the time limit stops them.</summary>
    [Fact]
    public void TheTimeLimitStopsTheProgramAndItsChildren()
    {
        var watch = Stopwatch.StartNew();
        // cmd starts ping as its child.
        var result = ProcessRun.Run(Cmd, new[] { "/c", "ping -n 60 127.0.0.1" }, TimeSpan.FromSeconds(1), 1L << 30);
        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"stopped after {watch.Elapsed}");
        Assert.True(SpinWait.SpinUntil(() => !Process.GetProcessesByName("PING").Any(p => StartedAfter(p, DateTime.Now - watch.Elapsed)),
            TimeSpan.FromSeconds(10)), "no ping started by this run is left");
    }

    /// <summary>
    /// A program past its time limit that can't be stopped (the stop throws, as Windows sometimes makes it) is still
    /// reported as timed out, and the job's closing ends it and its child (2026-11-23 review, bug 9). Before, the
    /// stop's exception escaped the run.
    /// </summary>
    [Theory]
    [InlineData("win32")]
    [InlineData("aggregate")]
    public void AStopThatFailsStillTimesOutAndTheJobEndsTheProgram(string failure)
    {
        ProcessRun.KillHook.Value = _ => throw (failure == "win32"
            ? new System.ComponentModel.Win32Exception(5, "Access is denied.")
            : new AggregateException(new System.ComponentModel.Win32Exception(5, "Access is denied.")));
        try
        {
            var watch = Stopwatch.StartNew();
            var result = ProcessRun.Run(Cmd, new[] { "/c", "ping -n 60 127.0.0.1" }, TimeSpan.FromSeconds(1), 1L << 30);
            Assert.Equal((true, -1), (result.TimedOut, result.ExitCode));
            Assert.True(SpinWait.SpinUntil(() => !Process.GetProcessesByName("PING").Any(p => StartedAfter(p, DateTime.Now - watch.Elapsed)),
                TimeSpan.FromSeconds(10)), "no ping started by this run is left");
        }
        finally
        {
            ProcessRun.KillHook.Value = null;
        }
    }

    static bool StartedAfter(Process p, DateTime start)
    {
        try
        {
            return !p.HasExited && p.StartTime >= start.AddSeconds(-1);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
