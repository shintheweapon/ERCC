using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phases 5a and 5b: what texconv prints (lines as the 5a probes saw them) and the arguments it is given.</summary>
public class TexconvTests
{
    [Theory]
    [InlineData("reading t\\input.dds FAILED (80070026: \u5df2\u5230\u6587\u4ef6\u7ed3\u5c3e\u3002 )\r\n", "80070026")]
    [InlineData("reading t\\input.dds (1024x1024,11 BC7_UNORM 2D) as FAILED [convert] (8007000E: x )\r\n", "8007000E")]
    [InlineData("reading t\\input.png FAILED [decompress] (88982f50: x)", "88982F50")]
    [InlineData("reading t\\input.dds (4x4 BC7_UNORM 2D) as (4x4 R16G16B16A16_UNORM 2D)\r\nwriting t\\out\\input.dds\r\n", null)]
    [InlineData("", null)]
    public void TheFailCodeIsTheHexHResult(string output, string? code) => Assert.Equal(code, TexconvOutput.FailCode(output));

    [Theory]
    [InlineData("reading t\\input.png (1024x512 B8G8R8A8_UNORM 2D) as (1024x512 R16G16B16A16_UNORM 2D \u03b1:NonPM)", 1024, 512, "B8G8R8A8_UNORM")]
    [InlineData("reading t\\input.dds (2048x2048,12 BC7_UNORM 2D) as (2048x2048 R16G16B16A16_UNORM 2D \u03b1:Opaque)", 2048, 2048, "BC7_UNORM")]
    [InlineData("reading t (x)\\input.tif (3x5 R16G16B16A16_UNORM 2D) as (3x5 R16G16B16A16_UNORM 2D)", 3, 5, "R16G16B16A16_UNORM")]
    // An opaque image (no alpha): texconv adds its alpha word to the input's part too (probe 2a). The alpha sign comes
    // through the console's code page, so it is given here as Unicode, as replacement characters and as question marks.
    [InlineData("reading t\\input.png (300x200 R8G8B8A8_UNORM 2D α:Opaque) as (300x200 R16G16B16A16_UNORM 2D α:Opaque)\r\n", 300, 200, "R8G8B8A8_UNORM")]
    [InlineData("reading t\\input.tga (301x199 R8G8B8A8_UNORM 2D ��:Opaque) as (301x199 R16G16B16A16_UNORM 2D ��:Opaque)", 301, 199, "R8G8B8A8_UNORM")]
    [InlineData("reading t\\input.tif (64x32 R16G16B16A16_UNORM 2D ??:Opaque) as (64x32 R16G16B16A16_UNORM 2D ??:Opaque)", 64, 32, "R16G16B16A16_UNORM")]
    [InlineData("reading t\\input.png (8x8 B8G8R8A8_UNORM 2D any other words) as (8x8 R16G16B16A16_UNORM 2D)", 8, 8, "B8G8R8A8_UNORM")]
    public void TheReadingLineGivesTheInputsSizeAndFormat(string output, int width, int height, string format) =>
        Assert.Equal((width, height, format), TexconvOutput.Reading(output));

    [Fact]
    public void NoReadingLineGivesNull() => Assert.Null(TexconvOutput.Reading("reading t\\x.png FAILED (88982F50: x)"));

    /// <summary>The words after the dimension stay on the reading line: a bracket on the next line doesn't close it.</summary>
    [Fact]
    public void AReadingLineDoesntRunOnToTheNextLine() =>
        Assert.Null(TexconvOutput.Reading("reading t\\x.png (8x8 B8G8R8A8_UNORM 2D cut\r\nshort) as (8x8 R16G16B16A16_UNORM 2D)"));

    [Theory]
    [InlineData("Microsoft (R) DirectX Texture Converter [DirectXTex] Version 2026.5.8.1\r\nCopyright (C) Microsoft Corp.", "2026.5.8.1")]
    [InlineData("Version 2025.10.28.1", "2025.10.28.1")]
    [InlineData("something else", null)]
    public void TheVersionComesFromTheBanner(string output, string? version) => Assert.Equal(version, TexconvOutput.Version(output));

    [Fact]
    public void DecodeAsksForTheGivenLevelsIn16BitsAndIgnoresAnImagesGamma()
    {
        Assert.Equal(new[] { "-nologo", "-m", "1", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "in.dds" },
            TexconvProcess.DecodeArguments("in.dds", "out", false, 1));
        Assert.Equal(new[] { "-nologo", "-m", "12", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "in.dds" },
            TexconvProcess.DecodeArguments("in.dds", "out", false, 12));
        Assert.Equal(new[] { "-nologo", "-m", "1", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "--ignore-srgb", "in.png" },
            TexconvProcess.DecodeArguments("in.png", "out", true, 1));
    }

    /// <summary>Phase 5b: BC7 keeps the given levels, with the CPU encoder unless the GPU one is chosen.</summary>
    [Fact]
    public void Bc7KeepsItsLevelsAndUsesTheCpuUnlessTheGpuIsChosen()
    {
        Assert.Equal(new[] { "-nologo", "-m", "9", "-f", "BC7_UNORM", "-ft", "dds", "-y", "-nogpu", "-o", "out", "in.dds" },
            TexconvProcess.EncodeArguments("in.dds", "out", TexconvTarget.Bc7(9, useGpu: false)));
        Assert.Equal(new[] { "-nologo", "-m", "9", "-f", "BC7_UNORM", "-ft", "dds", "-y", "-o", "out", "in.dds" },
            TexconvProcess.EncodeArguments("in.dds", "out", TexconvTarget.Bc7(9, useGpu: true)));
    }

    [Theory]
    [InlineData("png", "R16G16B16A16_UNORM")]
    [InlineData("tga", "B8G8R8A8_UNORM")]
    [InlineData("tif", "R8G8B8A8_UNORM")]
    public void AnImageIsWrittenInItsTypeAndFormatAsOneLevel(string type, string format) =>
        Assert.Equal(new[] { "-nologo", "-m", "1", "-f", format, "-ft", type, "-y", "-o", "out", "in.dds" },
            TexconvProcess.EncodeArguments("in.dds", "out", TexconvTarget.Image(type, format)));

    /// <summary>A chain made from an image: <c>-m 0</c> (a full chain), and the image's gamma ignored as for a decode.</summary>
    [Fact]
    public void AnR16ChainFromAnImageAsksForAFullChain()
    {
        Assert.Equal(new[] { "-nologo", "-m", "0", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "--ignore-srgb", "in.png" },
            TexconvProcess.EncodeArguments("in.png", "out", TexconvTarget.R16Chain));
        Assert.Equal(new[] { "-nologo", "-m", "0", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "--ignore-srgb", "in.TIFF" },
            TexconvProcess.EncodeArguments("in.TIFF", "out", TexconvTarget.R16Chain));
    }

    /// <summary>Phase 5b part 2: a chain scaled to a DDS's size asks texconv for that width and height.</summary>
    [Fact]
    public void AScaledChainAsksForTheWidthAndHeight() =>
        Assert.Equal(new[] { "-nologo", "-m", "0", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-w", "2048", "-h", "1024", "-o", "out", "--ignore-srgb", "in.png" },
            TexconvProcess.EncodeArguments("in.png", "out", TexconvTarget.R16ChainAt(2048, 1024)));

    [Fact]
    public void TexconvTakesTheDefaultLimitsUnlessGivenOthers()
    {
        Assert.Equal(TexconvTimes.Default, new TexconvProcess("t.exe").Times);
        var times = new TexconvTimes(TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan);
        Assert.Equal(times, new TexconvProcess("t.exe", times).Times);
    }
}
