using ERConventionChecker.Core.Maps;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// A stand-in for texconv: <see cref="Decode"/> writes the R16 DDS that <see cref="Pixels"/> makes from the input's
/// bytes, and <see cref="Encode"/> the file that <see cref="Encoded"/> makes; either gives the failure <see cref="Fail"/>
/// names. It records each input it was given, and what was in it. As the real texconv, it fails when the output folder
/// is missing.
/// </summary>
sealed class FakeTexconv : ITexconv
{
    /// <summary>The decoded file's bytes for an input's bytes; by default a 4 x 4 map of mid grey.</summary>
    public Func<byte[], byte[]> Pixels { get; init; } = _ => DdsBytes.R16(4, 4, (_, _) => (32768, 32768));

    /// <summary>When set, the output text of a failed call (exit code 1), and nothing is written.</summary>
    public string? Fail { get; init; }

    public bool TimesOut { get; init; }

    /// <summary>The reading line's format for an image input.</summary>
    public string ImageFormat { get; init; } = "B8G8R8A8_UNORM";

    /// <summary>
    /// Words texconv adds after the input's dimension on the reading line, as <c>" α:Opaque"</c> for an image with no
    /// alpha (probe 2a); none by default.
    /// </summary>
    public string ReadingWords { get; init; } = "";

    /// <summary>The encoded file's bytes for an input's bytes and the target; by default the input's bytes.</summary>
    public Func<byte[], TexconvTarget, byte[]> Encoded { get; init; } = (bytes, _) => bytes;

    public List<(string Input, byte[] Bytes, bool IsImage)> Calls { get; } = new();

    /// <summary>The level count of each decode, in order.</summary>
    public List<int> DecodeLevels { get; } = new();

    public List<(string Input, byte[] Bytes, TexconvTarget Target)> EncodeCalls { get; } = new();

    public string? Version() => "2026.5.8.1";

    public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels)
    {
        var bytes = File.ReadAllBytes(input);
        Calls.Add((input, bytes, isImage));
        DecodeLevels.Add(levels);
        if (TimesOut)
            return new TexconvResult(-1, "", true);
        if (Fail != null)
            return new TexconvResult(1, Fail, false);
        // As the real texconv: a missing output folder fails (HRESULT 80070003, seen by the opt-in tests).
        if (!Directory.Exists(outputFolder))
            return new TexconvResult(1, $"reading {input} (4x4 BC7_UNORM 2D) as (4x4 R16G16B16A16_UNORM 2D) FAILED (80070003: x)", false);
        var output = Pixels(bytes);
        int width = BitConverter.ToInt32(output, 16), height = BitConverter.ToInt32(output, 12);
        File.WriteAllBytes(Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(input) + ".dds"), output);
        return new TexconvResult(0, $"reading {input} ({width}x{height} {(isImage ? ImageFormat : "BC7_UNORM")} 2D{ReadingWords}) as ({width}x{height} R16G16B16A16_UNORM 2D{ReadingWords})\r\n", false);
    }

    public TexconvResult Encode(string input, string outputFolder, TexconvTarget target)
    {
        var bytes = File.ReadAllBytes(input);
        EncodeCalls.Add((input, bytes, target));
        if (TimesOut)
            return new TexconvResult(-1, "", true);
        if (Fail != null)
            return new TexconvResult(1, Fail, false);
        if (!Directory.Exists(outputFolder))
            return new TexconvResult(1, $"reading {input} (4x4 R16G16B16A16_UNORM 2D) as (4x4 {target.Format} 2D) FAILED (80070003: x)", false);
        File.WriteAllBytes(Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(input) + "." + target.FileType), Encoded(bytes, target));
        return new TexconvResult(0, "", false);
    }
}
