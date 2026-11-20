using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Tests.Malformed;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5a, in <see cref="Alone"/> (after the parallel tests, so their memory, temporary folders and texconv runs
/// don't count): a map too large for the memory limit, repeated runs that must give back what they take, and damaged
/// copies of a game map through the real texconv.
/// </summary>
[Collection(Alone.Name)]
public sealed class MapAloneTests(ITestOutputHelper log) : IDisposable
{
    const long MiB = 1L << 20;

    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapalone_{Guid.NewGuid():N}")).FullName;

    readonly long found = MemoryLimit.FromEnvironmentVariable(Environment.GetEnvironmentVariable) ? MemoryLimit.InForce : 0;

    public void Dispose()
    {
        Assert.Equal(MemoryLimit.Outcome.Applied, MemoryLimit.Set(found));
        Directory.Delete(folder, true);
    }

    string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static int TempFolders() => Directory.EnumerateDirectories(Path.GetTempPath(), MapSource.TempPrefix + "*").Count();

    static int TexconvProcesses() => Process.GetProcessesByName("texconv").Length;

    /// <summary>A texconv stand-in that copies a decoded file made beforehand, so it takes no memory of its own.</summary>
    sealed class CopyTexconv(string decoded) : ITexconv
    {
        public string? Version() => null;

        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels)
        {
            File.Copy(decoded, Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(input) + ".dds"));
            return new TexconvResult(0, "", false);
        }

        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) =>
            throw new NotSupportedException("only decodes");
    }

    /// <summary>A 6,144 x 6,144 map needs about 1.4 GB to check; under a limit 300 MB above what the process holds, it runs out.</summary>
    [Fact]
    public void AMapTooLargeForTheLimitIsItsOwnErrorAndTheNextMapIsChecked()
    {
        const int side = 6144;
        string decoded = Path.Combine(folder, "decoded.dds");
        using (var stream = File.Create(decoded))
        {
            var header = DdsBytes.R16(1, 1, (_, _) => (0, 0))[..128];
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), side);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), side);
            stream.Write(header);
            var row = new byte[side * 8];
            for (int x = 0; x < side; x++)
                row[x * 8] = (byte)x;
            for (int y = 0; y < side; y++)
                stream.Write(row);
        }
        string big = Write("big_n.dds", DdsBytes.Dx10(side, side));
        string next = Write("next_n.dds", DdsBytes.Dx10(256, 256));
        GC.Collect();
        Assert.Equal(MemoryLimit.Outcome.Applied, MemoryLimit.Set(GC.GetGCMemoryInfo().TotalCommittedBytes + 300 * MiB));
        var outcome = MapFiles.Check(big, new CopyTexconv(decoded));
        Assert.Equal(ReadErrorKind.OutOfMemory, outcome.ReadErrorKind);
        var after = MapFiles.Check(next, new FakeTexconv { Pixels = _ => Synthetic.R16Bytes("directx+", 256, 256) });
        Assert.Null(after.ReadError);
        Assert.Equal(3, after.Results.Count);
    }

    static (long Heap, int Handles) Measure()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return (GC.GetTotalMemory(true), process.HandleCount);
    }

    /// <summary>The maps of a round: a sound one, and damaged copies of it.</summary>
    static List<Damage.Case> Maps()
    {
        var original = DdsBytes.Dx10(256, 256, 9);
        return Damage.Sample("leak", original).Select(c => c with { Name = Path.ChangeExtension(c.Name, null) + "_n.dds" })
            .Prepend(new Damage.Case("sound_n.dds", original)).ToList();
    }

    /// <summary>20 rounds of map checks (with the fake, then with the real texconv when set) give back their memory and handles.</summary>
    [Fact]
    public void TwentyRoundsOfMapChecksGiveBackTheirMemoryAndHandles()
    {
        var maps = Maps();
        var fake = new FakeTexconv { Pixels = _ => Synthetic.R16Bytes("directx+", 256, 256) };
        bool real = File.Exists(TexconvFactAttribute.Path);
        int temps = TempFolders(), texconvs = TexconvProcesses();
        void Round(int round)
        {
            string files = Directory.CreateDirectory(Path.Combine(folder, $"round{round:D2}")).FullName;
            foreach (var c in maps)
                File.WriteAllBytes(Path.Combine(files, c.Name), c.Bytes);
            foreach (var c in maps)
                MapFiles.Check(Path.Combine(files, c.Name), fake);
            if (real)
                CliApp.Run(new[] { "check", "--texconv", TexconvFactAttribute.Path, files }, TextWriter.Null, TextWriter.Null,
                    CultureInfo.GetCultureInfo("en-GB"), new AppSettings { CrashLogFolder = Path.Combine(folder, "logs") });
            Assert.Equal(maps.Select(c => c.Name).OrderBy(n => n), Directory.EnumerateFiles(files).Select(Path.GetFileName).OrderBy(n => n));
            Directory.Delete(files, true);
        }
        Round(0);
        var before = Measure();
        for (int round = 1; round <= 20; round++)
            Round(round);
        var after = Measure();
        log.WriteLine($"{maps.Count} maps a round, real texconv {real}; heap {before.Heap >> 10} KiB to {after.Heap >> 10} KiB, handles {before.Handles} to {after.Handles}");
        Assert.True(after.Heap - before.Heap <= 20 * MiB, $"the heap grew from {before.Heap} to {after.Heap} bytes");
        Assert.True(after.Handles - before.Handles <= 20, $"handles grew from {before.Handles} to {after.Handles}");
        Assert.Equal(temps, TempFolders());
        Assert.Equal(texconvs, TexconvProcesses());
        Assert.False(Directory.Exists(Path.Combine(folder, "logs")), "a crash log was written");
    }

    /// <summary>Opt-in (ERCC_PARTS and ERCC_TEXCONV): damaged copies of a game map through the real texconv.</summary>
    [Fact]
    public void DamagedCopiesOfAGameMapGiveRowsOrAReadErrorThroughTheRealTexconv()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS") ?? "";
        if (!Directory.Exists(parts) || !File.Exists(TexconvFactAttribute.Path))
            return;
        string source = Directory.EnumerateFiles(parts, "*_n.dds", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).First();
        var original = File.ReadAllBytes(source);
        var texconv = new TexconvProcess(TexconvFactAttribute.Path);
        int temps = TempFolders(), texconvs = TexconvProcesses();
        var kinds = new Dictionary<string, int>();
        foreach (var c in Damage.Sample("game", original)
                     .Concat(Enumerable.Range(1, 37).Select(i => i * 4).SelectMany(o => Damage.HugeValues.Select(v => Damage.HugeField("game", original, o, v))))
                     .DistinctBy(c => c.Name))
        {
            var outcome = MapFiles.Check(Write(Path.ChangeExtension(c.Name, null) + "_n.dds", c.Bytes), texconv);
            Assert.True(outcome.ReadError != null || outcome.Results.Count > 0, c.Name);
            Assert.Null(outcome.Error);
            string key = outcome.ReadErrorKind?.ToString() ?? "read";
            kinds[key] = kinds.GetValueOrDefault(key) + 1;
        }
        log.WriteLine(string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        Assert.Equal(temps, TempFolders());
        Assert.Equal(texconvs, TexconvProcesses());
    }
}
