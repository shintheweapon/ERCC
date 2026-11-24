using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Tests.Malformed;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: one map checked inside the per-file guard, with a fake texconv.</summary>
public sealed class MapFilesTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapfiles_{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        Guard.TestHook.Value = null;
        Guard.FaultFile.Value = null;
        Directory.Delete(folder, true);
    }

    string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A fake whose output is a 256 x 256 DirectX map from a height field.</summary>
    static FakeTexconv Texconv() => new() { Pixels = _ => Synthetic.R16Bytes("directx+", 256, 256) };

    [Fact]
    public void AMapGivesItsRowsItsHashAndItsKind()
    {
        var bytes = DdsBytes.Dx10(256, 256);
        var outcome = MapFiles.Check(Write("a_n.dds", bytes), Texconv());
        Assert.Equal(("a_n.dds", ResultsJson.NormalMapKind, (string?)null, ContentHash.Of(bytes)), (outcome.File, outcome.Kind, outcome.ReadError, outcome.ContentHash));
        Assert.Equal(new[] { LayoutCheck.Id, DdsFormatCheck.Id, NormalLikeCheck.Id }, outcome.Results.Select(r => r.CheckId));
        Assert.Null(outcome.Version);
    }

    [Fact]
    public void WithoutTexconvAMapIsNoTexconvWithTheMessageGiven()
    {
        string path = Write("a_n.dds", DdsBytes.Dx10(4, 4));
        var outcome = MapFiles.Check(path, null);
        Assert.Equal((ReadErrorKind.NoTexconv, MapFiles.NotSet, ResultsJson.NormalMapKind), (outcome.ReadErrorKind, outcome.ReadError, outcome.Kind));
        Assert.Equal("texconv not found at t\\texconv.exe", MapFiles.Check(path, null, "texconv not found at t\\texconv.exe").ReadError);
    }

    [Fact]
    public void AReadErrorKeepsTheMapsKind()
    {
        var outcome = MapFiles.Check(Write("a_n.dds", DdsBytes.Dx10(4, 4, caps2: 0xFE00)), Texconv());
        Assert.Equal((ReadErrorKind.Not2D, ResultsJson.NormalMapKind), (outcome.ReadErrorKind, outcome.Kind));
        Assert.Empty(outcome.Results);
    }

    /// <summary>
    /// A map another program holds open can't be opened, and says so (2026-11-23 review, bug 4); before, it was "not an
    /// image texconv can read".
    /// </summary>
    [Theory]
    [InlineData("a_n.dds")]
    [InlineData("a.png")]
    public void AMapHeldByAnotherProgramCantBeOpened(string name)
    {
        string path = Write(name, name.EndsWith(".dds", StringComparison.Ordinal)
            ? DdsBytes.Dx10(4, 4) : ImageBytes.Png(4, 4, 3, 8, (x, y, c) => c == 2 ? 255 : 128));
        ResultsJson.FileOutcome outcome;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            outcome = MapFiles.Check(path, Texconv());
        Assert.Equal(((ReadErrorKind?)ReadErrorKind.CantOpen, ResultsJson.NormalMapKind), (outcome.ReadErrorKind, outcome.Kind));
        Assert.Empty(outcome.Results);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("check")]
    public void RunningOutOfMemoryIsThatMapsErrorAndTheNextGoesOn(string stage)
    {
        Guard.TestHook.Value = (file, at) =>
        {
            if (at == stage && file == "big_n.dds")
                throw new OutOfMemoryException("test");
        };
        var big = MapFiles.Check(Write("big_n.dds", DdsBytes.Dx10(256, 256)), Texconv());
        var next = MapFiles.Check(Write("next_n.dds", DdsBytes.Dx10(256, 256)), Texconv());
        Assert.Equal((ReadErrorKind.OutOfMemory, ResultsJson.NormalMapKind), (big.ReadErrorKind, big.Kind));
        Assert.Null(next.ReadError);
        Assert.Equal(3, next.Results.Count);
    }

    [Fact]
    public void AFaultIsInternalWithItsExceptionForTheLog()
    {
        Guard.FaultFile.Value = "f_n.dds";
        var outcome = MapFiles.Check(Write("f_n.dds", DdsBytes.Dx10(256, 256)), Texconv());
        Assert.Equal((ReadErrorKind.Internal, ResultsJson.NormalMapKind), (outcome.ReadErrorKind, outcome.Kind));
        Assert.IsType<InvalidOperationException>(outcome.Error);
    }

    /// <summary>Damaged copies of a map, as phase 4c's for FLVERs: each gives rows or a read error, never a throw.</summary>
    [Fact]
    public void DamagedCopiesGiveRowsOrAReadError()
    {
        var original = DdsBytes.Dx10(256, 256, 9);
        // Damage's sample, and every header field (up to the DX10 header's end) set to each huge value.
        var cases = Damage.Sample("map", original)
            .Concat(Enumerable.Range(0, 148 / 4).Select(i => i * 4).Where(o => o >= 4)
                .SelectMany(o => Damage.HugeValues.Select(v => Damage.HugeField("map", original, o, v))))
            .Select(c => c with { Name = Path.ChangeExtension(c.Name, null) + "_n.dds" })
            .DistinctBy(c => c.Name).ToList();
        Assert.True(cases.Count >= 80, $"{cases.Count} cases");
        foreach (var c in cases)
        {
            var outcome = MapFiles.Check(Write(c.Name, c.Bytes), Texconv());
            Assert.True(outcome.ReadError != null || outcome.Results.Count > 0, c.Name);
            Assert.Null(outcome.Error);
        }
    }
}
