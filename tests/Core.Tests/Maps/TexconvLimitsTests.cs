using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b: texconv's time limits, and how fixed maps are written.</summary>
public class TexconvLimitsTests
{
    static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    /// <summary>No limit reaches the process wait as an infinite time, which it accepts (probe: it returns true).</summary>
    [Fact]
    public void NoLimitLetsAProgramRunToItsEnd()
    {
        Assert.Equal(Timeout.InfiniteTimeSpan, TexconvLimits.Time(0));
        var result = ProcessRun.Run(Cmd, new[] { "/c", "exit 4" }, TexconvLimits.Time(0), 1L << 30);
        Assert.Equal((4, false), (result.ExitCode, result.TimedOut));
    }

    [Fact]
    public void TheChoicesAndDefaultsAreTheAgreedOnes()
    {
        Assert.Equal(new[] { 1, 2, 5, 10, 30, 0 }, TexconvLimits.DecodeChoices);
        Assert.Equal(new[] { 5, 10, 20, 30, 60, 0 }, TexconvLimits.EncodeChoices);
        Assert.Equal(TimeSpan.FromMinutes(5), TexconvLimits.DefaultDecode);
        Assert.Equal(TimeSpan.FromMinutes(20), TexconvLimits.DefaultEncode);
        Assert.Contains(TexconvLimits.DefaultDecodeMinutes, TexconvLimits.DecodeChoices);
        Assert.Contains(TexconvLimits.DefaultEncodeMinutes, TexconvLimits.EncodeChoices);
    }

    [Fact]
    public void NoListHoldsAValueTwice()
    {
        Assert.Equal(TexconvLimits.DecodeChoices.Count, TexconvLimits.DecodeChoices.Distinct().Count());
        Assert.Equal(TexconvLimits.EncodeChoices.Count, TexconvLimits.EncodeChoices.Distinct().Count());
        Assert.Equal(MapWriteOptions.Formats.Count, MapWriteOptions.Formats.Distinct().Count());
        Assert.Equal(MapWriteOptions.Encoders.Count, MapWriteOptions.Encoders.Distinct().Count());
    }

    [Theory]
    [InlineData(1, 5, 1, 5)]
    [InlineData(30, 60, 30, 60)]
    [InlineData(0, 0, -1, -1)]
    [InlineData(3, 20, 5, 20)]
    [InlineData(5, 1, 5, 20)]
    [InlineData(-1, 7, 5, 20)]
    public void MinutesGiveTheirTimesAndUnknownOnesTheDefault(int decode, int encode, int decodeExpected, int encodeExpected)
    {
        static TimeSpan Time(int minutes) => minutes < 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(minutes);
        Assert.Equal(new TexconvTimes(Time(decodeExpected), Time(encodeExpected)), TexconvTimes.FromMinutes(decode, encode));
    }

    [Fact]
    public void TheWriteDefaultsAre32BppAndTheCpu()
    {
        Assert.Equal(new MapWriteOptions("r8g8b8a8", "cpu"), MapWriteOptions.Default);
        Assert.Equal(new[] { "r8g8b8a8", "bc7" }, MapWriteOptions.Formats);
        Assert.Equal(new[] { "cpu", "gpu" }, MapWriteOptions.Encoders);
        Assert.False(MapWriteOptions.Default.UseGpu);
        Assert.True(new MapWriteOptions("bc7", "gpu").UseGpu);
    }
}
