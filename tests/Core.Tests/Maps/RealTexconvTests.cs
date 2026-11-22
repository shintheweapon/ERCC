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
        var result = ProcessRun.Run(TexconvFactAttribute.Path, TexconvProcess.DecodeArguments(input, System.IO.Path.Combine(folder, "out"), false, 1),
            TexconvLimits.DefaultDecode, 16L << 20);
        Assert.True(result.InJob);
        Assert.Equal((1, "8007000E"), (result.ExitCode, TexconvOutput.FailCode(result.Output)));
        var uncapped = ProcessRun.Run(TexconvFactAttribute.Path, TexconvProcess.DecodeArguments(input, System.IO.Path.Combine(folder, "out"), false, 1),
            TexconvLimits.DefaultDecode, 1L << 30);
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

    /// <summary>Phase 5b: a map of 16-bit values in every channel, every level different.</summary>
    static MapImage Sixteen(int width, int height, int levels, bool eightBit = false) =>
        new(Enumerable.Range(0, levels).Select(level =>
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            ushort[] Channel(int k) => Enumerable.Range(0, w * h).Select(i =>
            {
                int v = (i * 7919 + level * 104729 + k * 1237) % 65536;
                return (ushort)(eightBit ? v % 256 * 257 : v);
            }).ToArray();
            return new MapLevel(w, h, Channel(0), Channel(1), Channel(2), Channel(3));
        }).ToList());

    string WriteR16(string name, MapImage image)
    {
        string path = System.IO.Path.Combine(folder, name);
        using var stream = File.Create(path);
        DdsWriter.WriteR16(stream, image);
        return path;
    }

    string Out()
    {
        string path = System.IO.Path.Combine(folder, "out_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    static void Same(MapImage expected, MapImage actual)
    {
        Assert.Equal(expected.Levels.Count, actual.Levels.Count);
        for (int i = 0; i < expected.Levels.Count; i++)
        {
            Assert.Equal(expected.Levels[i].Red, actual.Levels[i].Red);
            Assert.Equal(expected.Levels[i].Green, actual.Levels[i].Green);
            Assert.Equal(expected.Levels[i].Blue, actual.Levels[i].Blue);
            Assert.Equal(expected.Levels[i].Alpha, actual.Levels[i].Alpha);
        }
    }

    /// <summary>Phase 5b: Core's 32 bpp header equals texconv's, with one level and with a chain.</summary>
    [TexconvFact]
    public void Core32BppHeaderEqualsTexconvs()
    {
        foreach (var (width, height, levels) in new[] { (64, 32, 7), (16, 16, 1), (5, 3, 3) })
        {
            var image = Sixteen(width, height, levels, eightBit: true);
            string input = WriteR16("h.dds", image), output = Out();
            var made = ProcessRun.Run(TexconvFactAttribute.Path, new[] { "-nologo", "-m", levels.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-f", "R8G8B8A8_UNORM", "-ft", "dds", "-y", "-o", output, input }, TexconvLimits.DefaultDecode, 1L << 30);
            Assert.Equal(0, made.ExitCode);
            var theirs = File.ReadAllBytes(System.IO.Path.Combine(output, "h.dds"));
            using var ours = new MemoryStream();
            DdsWriter.WriteRgba32(ours, image);
            Assert.Equal(theirs, ours.ToArray());
        }
    }

    /// <summary>Phase 5b: decoding every level gives each level's values back.</summary>
    [TexconvFact]
    public void DecodingEveryLevelGivesThemBack()
    {
        var image = Sixteen(64, 32, 7);
        string output = Out();
        var result = Texconv.Decode(WriteR16("d.dds", image), output, false, 7);
        Assert.Equal(0, result.ExitCode);
        Same(image, MapImage.ReadDecoded("d.dds", System.IO.Path.Combine(output, "d.dds"), 64, 32, 7));
    }

    /// <summary>Phase 5b: BC7 keeps the levels it is given, with either encoder.</summary>
    [TexconvFact]
    public void Bc7KeepsItsLevels()
    {
        foreach (bool gpu in new[] { false, true })
        {
            string output = Out();
            var result = Texconv.Encode(WriteR16("b.dds", Sixteen(64, 32, 4, eightBit: true)), output, TexconvTarget.Bc7(4, gpu));
            Assert.Equal(0, result.ExitCode);
            var info = DdsHeader.Read("b.dds", File.ReadAllBytes(System.IO.Path.Combine(output, "b.dds")));
            Assert.Equal(("BC7_UNORM", 4, 64, 32), (info.Format.Name, info.Mips, info.Width, info.Height));
        }
    }

    /// <summary>Phase 5b: an image written in its own type and format decodes to the same values.</summary>
    [TexconvFact]
    public void AnImageInItsOwnFormatRoundTripsExactly()
    {
        foreach (var (type, format, eightBit) in new[] { ("png", "R16G16B16A16_UNORM", false), ("png", "R8G8B8A8_UNORM", true),
            ("tif", "R16G16B16A16_UNORM", false), ("tif", "R8G8B8A8_UNORM", true), ("tga", "R8G8B8A8_UNORM", true) })
        {
            var image = Sixteen(17, 9, 1, eightBit);
            string output = Out();
            Assert.Equal(0, Texconv.Encode(WriteR16("i.dds", image), output, TexconvTarget.Image(type, format)).ExitCode);
            string written = System.IO.Path.Combine(output, "i." + type), decoded = Out();
            Assert.Equal(0, Texconv.Decode(written, decoded, true, 1).ExitCode);
            Same(image, MapImage.ReadDecoded("i." + type, System.IO.Path.Combine(decoded, "i.dds"), 17, 9, 1));
        }
    }

    /// <summary>Phase 5b: a chain made from an image has every level, its top level the image's values.</summary>
    [TexconvFact]
    public void AChainFromAnImageHasEveryLevel()
    {
        var image = Sixteen(64, 32, 1);
        string output = Out();
        Assert.Equal(0, Texconv.Encode(WriteR16("c.dds", image), output, TexconvTarget.Image("png", "R16G16B16A16_UNORM")).ExitCode);
        string chain = Out();
        Assert.Equal(0, Texconv.Encode(System.IO.Path.Combine(output, "c.png"), chain, TexconvTarget.R16Chain).ExitCode);
        var read = MapImage.ReadDecoded("c.dds", System.IO.Path.Combine(chain, "c.dds"), 64, 32, 7);
        Assert.Equal(image.Levels[0].Red, read.Levels[0].Red);
        Assert.Equal(image.Levels[0].Green, read.Levels[0].Green);
    }

    /// <summary>
    /// Every kind of image a modder may save a normal map as, written by hand (<see cref="ImageBytes"/>, never by
    /// texconv) with the same synthetic DirectX map: its name, and its bytes.
    /// </summary>
    internal static IEnumerable<(string Name, byte[] Bytes)> ImageKinds()
    {
        const int w = 300, h = 200;
        var eight = Synthetic.Map("directx+", w, h, 8);
        var sixteen = Synthetic.Map("directx+", w, h, 16);
        var odd = Synthetic.Map("directx+", 301, 199, 8);
        static int Alpha(int x, int y) => (x + y * 3) % 256;
        ImageBytes.Sample Eight(MapPixels m, int width) => (x, y, c) => c switch
        {
            0 => m.Red[y * width + x] / 257,
            1 => m.Green[y * width + x] / 257,
            2 => 255,
            _ => Alpha(x, y),
        };
        ImageBytes.Sample Sixteen(MapPixels m) => (x, y, c) => c switch
        {
            0 => m.Red[y * w + x],
            1 => m.Green[y * w + x],
            2 => 65535,
            _ => Alpha(x, y) * 257,
        };
        ImageBytes.Sample Grey = (x, y, c) => c == 0 ? eight.Red[y * w + x] / 257 : Alpha(x, y);
        yield return ("rgb8_n.png", ImageBytes.Png(w, h, 3, 8, Eight(eight, w)));
        yield return ("rgba8_n.png", ImageBytes.Png(w, h, 4, 8, Eight(eight, w)));
        yield return ("rgb16_n.png", ImageBytes.Png(w, h, 3, 16, Sixteen(sixteen)));
        yield return ("rgba16_n.png", ImageBytes.Png(w, h, 4, 16, Sixteen(sixteen)));
        yield return ("grey8_n.png", ImageBytes.Png(w, h, 1, 8, Grey));
        yield return ("greya8_n.png", ImageBytes.Png(w, h, 2, 8, Grey));
        yield return ("palette_n.png", ImageBytes.PalettePng(w, h, (x, y) => (eight.Red[y * w + x] / 257, eight.Green[y * w + x] / 257)));
        yield return ("srgb8_n.png", ImageBytes.Png(w, h, 3, 8, Eight(eight, w), srgb: true));
        yield return ("odd8_n.png", ImageBytes.Png(301, 199, 3, 8, Eight(odd, 301)));
        yield return ("rgb8_n.tga", ImageBytes.Tga(w, h, 3, Eight(eight, w)));
        yield return ("rgba8_n.tga", ImageBytes.Tga(w, h, 4, Eight(eight, w)));
        yield return ("rle8_n.tga", ImageBytes.Tga(w, h, 3, Eight(eight, w), rle: true));
        yield return ("rgb8_n.tif", ImageBytes.Tif(w, h, 3, Eight(eight, w)));
        yield return ("rgba8_n.tif", ImageBytes.Tif(w, h, 4, Eight(eight, w)));
    }

    /// <summary>
    /// The bug fix before 5b part 2: every kind of image is read, with or without alpha. Before it, an image with no
    /// alpha gave "texconv failed (no reading line)", because texconv's reading line then carries "α:Opaque" on the
    /// input's part (probe 2a).
    /// </summary>
    [TexconvFact]
    public void EveryKindOfImageIsRead()
    {
        // As a first run after the fix gave them (2026-11-20): the format texconv reads, its bits, and the layout row.
        // Built with Add, so a kind named twice throws.
        var expected = new Dictionary<string, string>
        {
            { "rgb8_n.png", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rgba8_n.png", "read; B8G8R8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rgb16_n.png", "read; R16G16B16A16_UNORM bits 16; layout Pass layout.directx" },
            { "rgba16_n.png", "read; R16G16B16A16_UNORM bits 16; layout Pass layout.directx" },
            { "grey8_n.png", "read; R8_UNORM bits 8; layout Inconclusive layout.tie" },
            { "greya8_n.png", "read; B8G8R8A8_UNORM bits 8; layout Inconclusive layout.tie" },
            { "palette_n.png", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "srgb8_n.png", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "odd8_n.png", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rgb8_n.tga", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rgba8_n.tga", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rle8_n.tga", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rgb8_n.tif", "read; R8G8B8A8_UNORM bits 8; layout Pass layout.directx" },
            { "rgba8_n.tif", "read; B8G8R8A8_UNORM bits 8; layout Pass layout.directx" },
        };
        var actual = new Dictionary<string, string>();
        foreach (var (name, bytes) in ImageKinds())
        {
            string path = System.IO.Path.Combine(folder, name);
            File.WriteAllBytes(path, bytes);
            var outcome = MapFiles.Check(path, Texconv);
            string Row(string id) => outcome.Results.FirstOrDefault(r => r.CheckId == id) is { } r ? $"{r.Verdict} {r.DetailKey}" : "-";
            var format = outcome.Results.FirstOrDefault(r => r.CheckId == DdsFormatCheck.Id);
            actual.Add(name, $"{outcome.ReadError ?? "read"}; {format?.Words?.GetValueOrDefault("format")} bits {format?.Numbers.GetValueOrDefault("bits")}; layout {Row(LayoutCheck.Id)}");
        }
        Assert.Equal(expected, actual);
    }
}
