using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: what texconv prints (lines as the 5a probes saw them) and the arguments it is given.</summary>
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
    public void TheReadingLineGivesTheInputsSizeAndFormat(string output, int width, int height, string format) =>
        Assert.Equal((width, height, format), TexconvOutput.Reading(output));

    [Fact]
    public void NoReadingLineGivesNull() => Assert.Null(TexconvOutput.Reading("reading t\\x.png FAILED (88982F50: x)"));

    [Theory]
    [InlineData("Microsoft (R) DirectX Texture Converter [DirectXTex] Version 2026.5.8.1\r\nCopyright (C) Microsoft Corp.", "2026.5.8.1")]
    [InlineData("Version 2025.10.28.1", "2025.10.28.1")]
    [InlineData("something else", null)]
    public void TheVersionComesFromTheBanner(string output, string? version) => Assert.Equal(version, TexconvOutput.Version(output));

    [Fact]
    public void DecodeAsksForTheTopLevelIn16BitsAndIgnoresAnImagesGamma()
    {
        Assert.Equal(new[] { "-nologo", "-m", "1", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "in.dds" },
            TexconvProcess.DecodeArguments("in.dds", "out", false));
        Assert.Equal(new[] { "-nologo", "-m", "1", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", "out", "--ignore-srgb", "in.png" },
            TexconvProcess.DecodeArguments("in.png", "out", true));
    }
}
