using System.Globalization;
using System.Text.RegularExpressions;

namespace ERConventionChecker.Core.Maps;

/// <summary>What one texconv call gave.</summary>
public sealed record TexconvResult(int ExitCode, string Output, bool TimedOut)
{
    /// <summary>The HRESULT of a <c>FAILED</c> line, as 8 upper-case hex digits, or null when there is none.</summary>
    public string? FailCode => TexconvOutput.FailCode(Output);
}

/// <summary>The texconv calls the checks and fixes need; <see cref="TexconvProcess"/> runs the real one.</summary>
public interface ITexconv
{
    /// <summary>texconv's version (for example "2026.5.8.1"), or null when it doesn't say or doesn't run.</summary>
    string? Version();

    /// <summary>
    /// Decodes the first <paramref name="levels"/> levels of <paramref name="input"/> into <paramref name="outputFolder"/>
    /// as <c>&lt;input's name&gt;.dds</c> in R16G16B16A16_UNORM (the checks ask for 1, the top level);
    /// <paramref name="isImage"/> adds <c>--ignore-srgb</c>. The output folder must exist: texconv doesn't create it.
    /// </summary>
    TexconvResult Decode(string input, string outputFolder, bool isImage, int levels);

    /// <summary>
    /// Writes <paramref name="input"/> as <paramref name="target"/> says into <paramref name="outputFolder"/>, as
    /// <c>&lt;input's name&gt;.&lt;target's file type&gt;</c>. The output folder must exist.
    /// </summary>
    TexconvResult Encode(string input, string outputFolder, TexconvTarget target);
}

/// <summary>
/// What an encode writes: a file type (<c>dds</c>, <c>png</c>, <c>tga</c>, <c>tif</c>), a DXGI format name, a level
/// count (0: texconv generates a full chain) and, for BC7, whether the GPU encoder may be used.
/// </summary>
public sealed record TexconvTarget(string FileType, string Format, int Levels, bool UseGpu)
{
    /// <summary>The output's width when texconv is to scale the input; null keeps the input's size.</summary>
    public int? Width { get; init; }

    /// <summary>The output's height when texconv is to scale the input; null keeps the input's size.</summary>
    public int? Height { get; init; }

    /// <summary><see cref="R16Chain"/> scaled to <paramref name="width"/> by <paramref name="height"/> (texconv's -w and -h).</summary>
    public static TexconvTarget R16ChainAt(int width, int height) => R16Chain with { Width = width, Height = height };

    /// <summary>BC7_UNORM in a DDS, keeping <paramref name="levels"/> levels; the CPU encoder unless <paramref name="useGpu"/>.</summary>
    public static TexconvTarget Bc7(int levels, bool useGpu) => new("dds", "BC7_UNORM", levels, useGpu);

    /// <summary>An image of <paramref name="fileType"/> in <paramref name="format"/> (one level).</summary>
    public static TexconvTarget Image(string fileType, string format) => new(fileType, format, 1, false);

    /// <summary>R16G16B16A16_UNORM in a DDS with a full chain generated from the top level.</summary>
    public static TexconvTarget R16Chain { get; } = new("dds", "R16G16B16A16_UNORM", 0, false);
}

/// <summary>Reads what texconv prints (the forms the 5a probes saw; the message after a code is in the system language).</summary>
public static partial class TexconvOutput
{
    /// <summary>The HRESULT of a line such as <c>reading x FAILED [convert] (8007000E: ...)</c>, or null.</summary>
    public static string? FailCode(string output) =>
        Fail().Match(output) is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>
    /// The input's width, height and format from the <c>reading x (WxH[,mips] FORMAT 2D) as ...</c> line. For an image
    /// with no alpha, texconv adds its alpha word after <c>2D</c> (<c>2D α:Opaque</c>), and any such words on the same
    /// line are allowed.
    /// </summary>
    public static (int Width, int Height, string Format)? Reading(string output) =>
        ReadingLine().Match(output) is { Success: true } m
            ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Value)
            : null;

    /// <summary>The version from the banner's <c>Version x.y.z</c>, or null.</summary>
    public static string? Version(string output) => VersionWord().Match(output) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"FAILED(?: \[\w+\])? \(([0-9A-Fa-f]{8})")]
    private static partial Regex Fail();

    [GeneratedRegex(@"^reading .*? \((\d+)x(\d+)(?:,\d+)? (\w+) \w+(?: [^)\r\n]*)?\) as ", RegexOptions.Multiline)]
    private static partial Regex ReadingLine();

    [GeneratedRegex(@"\bVersion (\d+(?:\.\d+)+)")]
    private static partial Regex VersionWord();
}

/// <summary>
/// The real texconv at a path, run through <see cref="ProcessRun"/> under the memory limit in force; decodes are stopped
/// after <see cref="TexconvTimes.Decode"/> and encodes after <see cref="TexconvTimes.Encode"/>.
/// </summary>
public sealed class TexconvProcess(string path, TexconvTimes? times = null) : ITexconv
{
    public string Path { get; } = path;

    public TexconvTimes Times { get; } = times ?? TexconvTimes.Default;

    /// <summary>
    /// texconv at <paramref name="path"/> under the time limits <paramref name="times"/>, or none, with the message a map
    /// then gets: not set (an empty path), or not found at the path. <paramref name="make"/> builds it instead of the real
    /// process (tests). The command line and the window both find texconv this way.
    /// </summary>
    public static (ITexconv? Texconv, string NoTexconv) At(string path, TexconvTimes times, Func<string, TexconvTimes, ITexconv>? make = null) =>
        path.Length == 0 ? (null, MapFiles.NotSet)
        : File.Exists(path) ? (make?.Invoke(path, times) ?? new TexconvProcess(path, times), MapFiles.NotSet)
        : (null, $"texconv not found at {path}");

    /// <summary>
    /// Runs texconv with no arguments, which prints its banner, under the default decode limit whatever the settings;
    /// null when it doesn't run or say.
    /// </summary>
    public string? Version()
    {
        try
        {
            return TexconvOutput.Version(Run(Array.Empty<string>(), TexconvLimits.DefaultDecode).Output);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels) =>
        Result(Run(DecodeArguments(input, outputFolder, isImage, levels), Times.Decode));

    public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) =>
        Result(Run(EncodeArguments(input, outputFolder, target), Times.Encode));

    static TexconvResult Result(ProcessResult result) => new(result.ExitCode, result.Output, result.TimedOut);

    ProcessResult Run(IReadOnlyList<string> arguments, TimeSpan timeLimit) =>
        ProcessRun.Run(Path, arguments, timeLimit, Diagnostics.MemoryLimit.InForce);

    /// <summary>
    /// The arguments of a decode call: <paramref name="levels"/> levels from the top, in R16G16B16A16_UNORM (exact for
    /// 8-bit and 16-bit inputs), as a DDS in the output folder; for an image, <c>--ignore-srgb</c>, without which an
    /// sRGB-tagged image is gamma converted (5a probe). <c>-m</c> is always given: without it texconv generates a
    /// chain for a one-level input (5b probe).
    /// </summary>
    internal static IReadOnlyList<string> DecodeArguments(string input, string outputFolder, bool isImage, int levels)
    {
        var args = new List<string> { "-nologo", "-m", Number(levels), "-f", "R16G16B16A16_UNORM", "-ft", "dds", "-y", "-o", outputFolder };
        if (isImage)
            args.Add("--ignore-srgb");
        args.Add(input);
        return args;
    }

    /// <summary>
    /// The arguments of an encode call: the target's level count, format and file type; <c>-nogpu</c> for BC7 unless the
    /// GPU encoder is chosen; <c>--ignore-srgb</c> for an image input, as for a decode.
    /// </summary>
    internal static IReadOnlyList<string> EncodeArguments(string input, string outputFolder, TexconvTarget target)
    {
        var args = new List<string> { "-nologo", "-m", Number(target.Levels), "-f", target.Format, "-ft", target.FileType, "-y" };
        if (target.Format == "BC7_UNORM" && !target.UseGpu)
            args.Add("-nogpu");
        if (target.Width is { } width && target.Height is { } height)
            args.AddRange(new[] { "-w", Number(width), "-h", Number(height) });
        args.AddRange(new[] { "-o", outputFolder });
        if (!string.Equals(System.IO.Path.GetExtension(input), ".dds", StringComparison.OrdinalIgnoreCase))
            args.Add("--ignore-srgb");
        args.Add(input);
        return args;
    }

    static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
