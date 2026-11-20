using System.Globalization;
using System.Text.RegularExpressions;

namespace ERConventionChecker.Core.Maps;

/// <summary>What one texconv call gave.</summary>
public sealed record TexconvResult(int ExitCode, string Output, bool TimedOut)
{
    /// <summary>The HRESULT of a <c>FAILED</c> line, as 8 upper-case hex digits, or null when there is none.</summary>
    public string? FailCode => TexconvOutput.FailCode(Output);
}

/// <summary>The texconv calls the checks need; <see cref="TexconvProcess"/> runs the real one.</summary>
public interface ITexconv
{
    /// <summary>texconv's version (for example "2026.5.8.1"), or null when it doesn't say or doesn't run.</summary>
    string? Version();

    /// <summary>
    /// Decodes the top level of <paramref name="input"/> into <paramref name="outputFolder"/> as
    /// <c>&lt;input's name&gt;.dds</c> in R16G16B16A16_UNORM; <paramref name="isImage"/> adds <c>--ignore-srgb</c>. The
    /// output folder must exist: texconv doesn't create it.
    /// </summary>
    TexconvResult Decode(string input, string outputFolder, bool isImage);
}

/// <summary>Reads what texconv prints (the forms the 5a probes saw; the message after a code is in the system language).</summary>
public static partial class TexconvOutput
{
    /// <summary>The HRESULT of a line such as <c>reading x FAILED [convert] (8007000E: ...)</c>, or null.</summary>
    public static string? FailCode(string output) =>
        Fail().Match(output) is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>The input's width, height and format from the <c>reading x (WxH[,mips] FORMAT 2D) as ...</c> line.</summary>
    public static (int Width, int Height, string Format)? Reading(string output) =>
        ReadingLine().Match(output) is { Success: true } m
            ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Value)
            : null;

    /// <summary>The version from the banner's <c>Version x.y.z</c>, or null.</summary>
    public static string? Version(string output) => VersionWord().Match(output) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"FAILED(?: \[\w+\])? \(([0-9A-Fa-f]{8})")]
    private static partial Regex Fail();

    [GeneratedRegex(@"^reading .*? \((\d+)x(\d+)(?:,\d+)? (\w+) \w+\) as ", RegexOptions.Multiline)]
    private static partial Regex ReadingLine();

    [GeneratedRegex(@"\bVersion (\d+(?:\.\d+)+)")]
    private static partial Regex VersionWord();
}

/// <summary>The real texconv at a path, run through <see cref="ProcessRun"/> under the memory limit in force.</summary>
public sealed class TexconvProcess(string path) : ITexconv
{
    /// <summary>How long one call may take before it is stopped: 300 seconds.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(300);

    public string Path { get; } = path;

    /// <summary>Runs texconv with no arguments, which prints its banner; null when it doesn't run or say.</summary>
    public string? Version()
    {
        try
        {
            return TexconvOutput.Version(Run(Array.Empty<string>()).Output);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    public TexconvResult Decode(string input, string outputFolder, bool isImage)
    {
        var result = Run(DecodeArguments(input, outputFolder, isImage));
        return new TexconvResult(result.ExitCode, result.Output, result.TimedOut);
    }

    ProcessResult Run(IReadOnlyList<string> arguments) =>
        ProcessRun.Run(Path, arguments, TimeLimit, Diagnostics.MemoryLimit.InForce);

    /// <summary>
    /// The arguments of a decode call: the top level only, in R16G16B16A16_UNORM (exact for 8-bit and 16-bit inputs), as
    /// a DDS in the output folder; for an image, <c>--ignore-srgb</c>, without which an sRGB-tagged image is gamma
    /// converted (5a probe).
    /// </summary>
    internal static IReadOnlyList<string> DecodeArguments(string input, string outputFolder, bool isImage)
    {
        var args = new List<string> { "-nologo", "-m", "1", "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", outputFolder };
        if (isImage)
            args.Add("--ignore-srgb");
        args.Add(input);
        return args;
    }
}
