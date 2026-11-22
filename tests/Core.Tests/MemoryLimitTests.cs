using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Tests that change the whole test process's memory limit: xUnit runs this collection on its own, after every
/// parallel collection has finished (<see cref="RunOrder"/> checks that).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Alone
{
    public const string Name = "Alone";
}

/// <summary>When the parallel probe ran, so a test in <see cref="Alone"/> can check that it ran after it.</summary>
static class RunOrder
{
    public static DateTime? ParallelStarted, ParallelEnded;
}

/// <summary>A test in a parallel collection that takes a moment, for <see cref="RunOrder"/>.</summary>
public class ParallelOrderProbe
{
    [Fact]
    public void RecordsWhenItRan()
    {
        RunOrder.ParallelStarted = DateTime.UtcNow;
        Thread.Sleep(300);
        RunOrder.ParallelEnded = DateTime.UtcNow;
    }
}

/// <summary>Phase 4d1: the memory limit setting applied to the process, and running out of memory for real under it.</summary>
[Collection(Alone.Name)]
public sealed class MemoryLimitTests : IDisposable
{
    const long GiB = 1L << 30, MiB = 1L << 20;

    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_limit_{Guid.NewGuid():N}")).FullName;

    // The limit the test run started with: its environment cap, or none.
    readonly long found = MemoryLimit.FromEnvironmentVariable(Environment.GetEnvironmentVariable) ? MemoryLimit.InForce : 0;

    readonly DateTime started = DateTime.UtcNow;

    public void Dispose()
    {
        Assert.Equal(MemoryLimit.Outcome.Applied, MemoryLimit.Set(found));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void ThisCollectionRunsAfterTheParallelOnes()
    {
        // Only a run that includes the probe can show the order; a filtered run of this class alone shows nothing.
        if (RunOrder.ParallelStarted is null)
            return;
        Assert.NotNull(RunOrder.ParallelEnded);
        Assert.True(RunOrder.ParallelEnded <= started, $"the probe ended at {RunOrder.ParallelEnded:O}, after this test started at {started:O}");
    }

    [Fact]
    public void EveryChoiceIsAppliedAndShownInForce()
    {
        Assert.Equal(new[] { 2, 4, 8, 16, 32, 0 }, MemoryLimit.Choices);
        foreach (int gb in MemoryLimit.Choices)
        {
            Assert.Equal(MemoryLimit.Outcome.Applied, MemoryLimit.Set(MemoryLimit.Bytes(gb)));
            if (gb > 0)
                Assert.Equal(gb * GiB, MemoryLimit.InForce);
            else
                Assert.True(MemoryLimit.InForce > 2 * GiB, $"no limit shows the computer's memory, not {MemoryLimit.InForce}");
        }
    }

    [Theory]
    [InlineData("DOTNET_GCHeapHardLimit")]
    [InlineData("COMPlus_GCHeapHardLimit")]
    public void ACapFromTheEnvironmentWins(string variable)
    {
        long before = MemoryLimit.InForce;
        Assert.Equal(MemoryLimit.Outcome.FromEnvironment, MemoryLimit.Apply(8, name => name == variable ? "0x100000000" : null));
        Assert.Equal(before, MemoryLimit.InForce);
    }

    [Fact]
    public void WithoutACapFromTheEnvironmentTheSettingIsApplied()
    {
        Assert.Equal(MemoryLimit.Outcome.Applied, MemoryLimit.Apply(16, _ => null));
        Assert.Equal(16 * GiB, MemoryLimit.InForce);
    }

    [Fact]
    public void RunningOutOfMemoryForRealIsOneFilesErrorAndTheNextFileIsChecked()
    {
        var flver = ReadingTests.SmallFlver();
        string big = Path.Combine(folder, "Big.flver"), next = Path.Combine(folder, "Next.flver");
        flver.Write(big);
        flver.Write(next);
        GC.Collect();
        long limit = GC.GetGCMemoryInfo().TotalCommittedBytes + 300 * MiB;
        Assert.Equal(MemoryLimit.Outcome.Applied, MemoryLimit.Set(limit));
        Guard.TestHook.Value = (file, stage) =>
        {
            if (file != "Big.flver" || stage != "check")
                return;
            // Held only here, so it is garbage once the check's guard catches the runtime's own exception.
            var held = new List<byte[]>();
            for (int i = 0; i < 1000; i++)
                held.Add(new byte[10 * MiB]);
        };
        var outcome = FileDiscovery.Check(big);
        Assert.Equal(ReadErrorKind.OutOfMemory, outcome.ReadErrorKind);
        // The memory comes back (MemoryLimit.Reclaim): with a plain collection instead, about 275 MB stayed
        // committed under this limit and this test ran out of memory again.
        var small = new List<byte[]>();
        for (int i = 0; i < 3200; i++)
            small.Add(new byte[64 * 1024]);
        Assert.Equal(3200, small.Count);
        small.Clear();
        var after = FileDiscovery.Check(next);
        Assert.Null(after.ReadError);
        Assert.NotEmpty(after.Results);
    }
}

/// <summary>Phase 4d1: <c>ercc --memory-limit</c> is taken from the arguments before the command runs.</summary>
public class MemoryLimitOptionTests
{
    [Theory]
    [InlineData("2", 2)]
    [InlineData("4", 4)]
    [InlineData("8", 8)]
    [InlineData("16", 16)]
    [InlineData("32", 32)]
    [InlineData("unlimited", 0)]
    public void EveryValueIsTakenOut(string value, int gb)
    {
        var (rest, taken, bad) = CliApp.TakeMemoryLimit(new[] { "check", "--memory-limit", value, "a.flver" });
        Assert.Equal(new[] { "check", "a.flver" }, rest);
        Assert.Equal(gb, taken);
        Assert.False(bad);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void TheOptionCanStandAnywhere(int at)
    {
        var args = new List<string> { "fix", "a.flver", "--dry-run" };
        args.InsertRange(at, new[] { "--memory-limit", "4" });
        var (rest, taken, bad) = CliApp.TakeMemoryLimit(args.ToArray());
        Assert.Equal(new[] { "fix", "a.flver", "--dry-run" }, rest);
        Assert.Equal(4, taken);
        Assert.False(bad);
    }

    [Fact]
    public void WithoutTheOptionNothingIsTaken()
    {
        var (others, gb, bad) = CliApp.TakeMemoryLimit(new[] { "check", "a.flver" });
        Assert.Equal(new[] { "check", "a.flver" }, others);
        Assert.Null(gb);
        Assert.False(bad);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("0")]
    [InlineData("2GB")]
    [InlineData("--json")]
    [InlineData(null)]
    public void AMissingOrUnknownValueIsBad(string? value)
    {
        var args = value is null ? new[] { "check", "a.flver", "--memory-limit" } : new[] { "check", "--memory-limit", value, "a.flver" };
        Assert.True(CliApp.TakeMemoryLimit(args).Bad);
    }

    [Fact]
    public void TheUsageNamesTheOption()
    {
        foreach (var culture in new[] { ERConventionChecker.Core.Output.Text.English, ERConventionChecker.Core.Output.Text.Chinese })
            // check, fix and to-dds (phase 5b part 3).
            Assert.Equal(3, ERConventionChecker.Core.Output.Text.Get("cli.usage", culture).Split("[--memory-limit 2|4|8|16|32|unlimited]").Length - 1);
    }
}
