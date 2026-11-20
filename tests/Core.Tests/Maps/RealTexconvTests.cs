using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>A test that runs only when ERCC_TEXCONV names texconv.exe on this machine (the path is never in the repo).</summary>
public sealed class TexconvFactAttribute : FactAttribute
{
    public TexconvFactAttribute()
    {
        if (!File.Exists(Path))
            Skip = "set ERCC_TEXCONV (the path to texconv.exe)";
    }

    public static string Path => Environment.GetEnvironmentVariable("ERCC_TEXCONV") ?? "";
}

/// <summary>Phase 5a, opt-in: the real texconv, as the 5a probes ran it.</summary>
public sealed class RealTexconvTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ercc_realtc_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static TexconvProcess Texconv => new(TexconvFactAttribute.Path);

    [TexconvFact]
    public void TheVersionIsRead() => Assert.Matches(@"^\d+(\.\d+)+$", Texconv.Version());

    /// <summary>The kind the game loads: every level present, and the top level's values decoded exactly.</summary>
    [TexconvFact]
    public void A32BppMapWithAFullMipChainIsReadExactly()
    {
        var bytes = DdsBytes.Rgba32WithMips(64, 32, (level, x, y) => ((byte)(x * 4 + level), (byte)(255 - y * 8), 200, 255));
        string path = System.IO.Path.Combine(folder, "a_n.dds");
        File.WriteAllBytes(path, bytes);
        var read = MapSource.Read(path, Texconv);
        Assert.Equal(("R8G8B8A8_UNORM", 7), (read.Format, read.Dds!.Mips));
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64; x++)
            {
                Assert.Equal(x * 4 * 257, read.Pixels!.Red[y * 64 + x]);
                Assert.Equal((255 - y * 8) * 257, read.Pixels.Green[y * 64 + x]);
            }
    }

    /// <summary>Under a cap too small for it, texconv runs out of memory (HRESULT 8007000E), which reads as out of memory.</summary>
    [TexconvFact]
    public void TexconvUnderTooSmallACapRunsOutOfMemory()
    {
        var bytes = DdsBytes.Rgba32WithMips(2048, 2048, (_, x, y) => ((byte)x, (byte)y, 0, 255));
        string input = System.IO.Path.Combine(folder, "input.dds");
        File.WriteAllBytes(input, bytes);
        Directory.CreateDirectory(System.IO.Path.Combine(folder, "out"));
        var result = ProcessRun.Run(TexconvFactAttribute.Path, TexconvProcess.DecodeArguments(input, System.IO.Path.Combine(folder, "out"), false),
            TexconvProcess.TimeLimit, 16L << 20);
        Assert.True(result.InJob);
        Assert.Equal((1, "8007000E"), (result.ExitCode, TexconvOutput.FailCode(result.Output)));
        var uncapped = ProcessRun.Run(TexconvFactAttribute.Path, TexconvProcess.DecodeArguments(input, System.IO.Path.Combine(folder, "out"), false),
            TexconvProcess.TimeLimit, 1L << 30);
        Assert.Equal(0, uncapped.ExitCode);
    }

    /// <summary>An sRGB-typed DDS is decoded relabelled, so its stored values come back unchanged.</summary>
    [TexconvFact]
    public void AnSrgbDdsGivesItsStoredValues()
    {
        // R8G8B8A8_UNORM_SRGB (DXGI 29) in a DX10 header, one level.
        var plain = DdsBytes.Dx10(16, 16, dxgi: 29);
        for (int i = 148; i < plain.Length; i += 4)
            (plain[i], plain[i + 1], plain[i + 2], plain[i + 3]) = ((byte)(i / 4 % 256), 64, 0, 255);
        string path = System.IO.Path.Combine(folder, "s_n.dds");
        File.WriteAllBytes(path, plain);
        var read = MapSource.Read(path, Texconv);
        Assert.Equal("R8G8B8A8_UNORM_SRGB", read.Format);
        for (int p = 0; p < 256; p++)
        {
            Assert.Equal(plain[148 + p * 4] * 257, read.Pixels!.Red[p]);
            Assert.Equal(64 * 257, read.Pixels.Green[p]);
        }
    }
}
