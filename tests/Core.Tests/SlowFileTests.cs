using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>A text writer that says when a line containing a given text has been written to it.</summary>
sealed class WatchedWriter(string awaited) : StringWriter
{
    public ManualResetEventSlim Seen { get; } = new();

    public override void WriteLine(string? value)
    {
        base.WriteLine(value);
        if (value?.Contains(awaited) == true)
            Seen.Set();
    }
}

/// <summary>Phase 4d3: a file that takes a minute is named, once, by the watch and by ercc.</summary>
public sealed class SlowFileTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_slow_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void AFileIsDueOnceAfterAMinute()
    {
        var clock = new ManualClock();
        var watch = new SlowFileWatch(clock);
        Assert.Null(watch.Due());
        watch.Begin("a.flver");
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Null(watch.Due());
        Assert.Null(watch.Slow);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("a.flver", watch.Due());
        Assert.Null(watch.Due());
        Assert.Equal("a.flver", watch.Slow);
        // The next file starts its own minute.
        watch.Begin("b.flver");
        Assert.Null(watch.Slow);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(watch.Due());
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal("b.flver", watch.Due());
        // Once the run ends, nothing is due.
        watch.Begin("c.flver");
        watch.End();
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(watch.Due());
        Assert.Null(watch.Slow);
    }

    string[] ThreeFiles()
    {
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        return new[] { "A.flver", "B.flver", "C.flver" }.Select(name =>
        {
            var path = Path.Combine(folder, name);
            flver.Write(path);
            return path;
        }).ToArray();
    }

    /// <summary>
    /// Runs ercc with B.flver held at <paramref name="stage"/> while the clock moves past a minute, until the notice
    /// is written (or 10 s).
    /// </summary>
    (int Code, string Out, string Err, bool Seen) RunHeld(string stage, string culture, string awaited, params string[] args)
    {
        ThreeFiles();
        var clock = new ManualClock();
        var error = new WatchedWriter(awaited);
        CliApp.TestClock.Value = clock;
        Guard.TestHook.Value = (file, at) =>
        {
            if (file != "B.flver" || at != stage)
                return;
            clock.Advance(TimeSpan.FromSeconds(61));
            error.Seen.Wait(TimeSpan.FromSeconds(10));
        };
        var output = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo(culture), new AppSettings { CrashLogFolder = Path.Combine(folder, "logs") });
        return (code, output.ToString(), error.ToString(), error.Seen.IsSet);
    }

    [Theory]
    [InlineData("en-GB", "B.flver: still in progress after 60 s; it may be very large or damaged")]
    [InlineData("zh-CN", "B.flver：已用时超过 60 秒，仍在处理；可能过大或已损坏")]
    public void CheckNamesASlowFileOnceOnStandardError(string culture, string expected)
    {
        var (_, output, error, seen) = RunHeld("check", culture, expected, "check", folder);
        Assert.True(seen, $"no notice: {error}");
        Assert.Equal(new[] { expected }, error.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0));
        Assert.Contains("C.flver", output);
    }

    [Theory]
    [InlineData("en-GB", "B.flver: still in progress after 60 s; it may be very large or damaged")]
    [InlineData("zh-CN", "B.flver：已用时超过 60 秒，仍在处理；可能过大或已损坏")]
    public void FixNamesASlowFileOnceOnStandardError(string culture, string expected)
    {
        var (code, _, error, seen) = RunHeld("fix", culture, expected, "fix", "--select", "all", folder);
        Assert.True(seen, $"no notice: {error}");
        Assert.Equal(new[] { expected }, error.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0));
        Assert.NotEqual(CliApp.Error, code);
    }

    [Fact]
    public void AQuickRunWritesNoNotice()
    {
        ThreeFiles();
        CliApp.TestClock.Value = new ManualClock();
        var error = new StringWriter();
        CliApp.Run(new[] { "check", folder }, new StringWriter(), error, CultureInfo.GetCultureInfo("en-GB"), new AppSettings { CrashLogFolder = Path.Combine(folder, "logs") });
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public void FixGivesTheOutOfMemoryAdviceForAFileItCouldNotCheck()
    {
        ThreeFiles();
        Guard.TestHook.Value = (file, at) =>
        {
            if (file == "B.flver" && at == "check")
                throw new OutOfMemoryException("test: out of memory");
        };
        var output = new StringWriter();
        int code = CliApp.Run(new[] { "fix", "--select", "all", folder }, output, new StringWriter(), CultureInfo.GetCultureInfo("en-GB"),
            new AppSettings { CrashLogFolder = Path.Combine(folder, "logs") });
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("could not be checked: it needs more memory than the memory limit", output.ToString());
        Assert.DoesNotContain("test: out of memory", output.ToString());
    }
}
