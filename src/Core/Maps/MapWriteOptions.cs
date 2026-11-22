namespace ERConventionChecker.Core.Maps;

/// <summary>
/// How a fixed map's DDS is written: its format (<see cref="Rgba32"/>, exact, or <see cref="Bc7"/>, smaller and a
/// little lossy) and, for BC7, texconv's encoder (<see cref="Cpu"/> or <see cref="Gpu"/>). From the settings, or
/// <c>--dds-format</c> and <c>--bc7-encoder</c> for one run.
/// </summary>
public sealed record MapWriteOptions(string Format, string Bc7Encoder)
{
    /// <summary>The format values: 32 bpp R8G8B8A8_UNORM, or BC7_UNORM.</summary>
    public const string Rgba32 = "r8g8b8a8", Bc7 = "bc7";

    /// <summary>The encoder values: texconv's CPU encoder (<c>-nogpu</c>) or its GPU one.</summary>
    public const string Cpu = "cpu", Gpu = "gpu";

    /// <summary>The formats, the default first.</summary>
    public static readonly IReadOnlyList<string> Formats = new[] { Rgba32, Bc7 };

    /// <summary>The encoders, the default first.</summary>
    public static readonly IReadOnlyList<string> Encoders = new[] { Cpu, Gpu };

    /// <summary>The defaults: 32 bpp, and the CPU encoder when BC7 is chosen.</summary>
    public static readonly MapWriteOptions Default = new(Rgba32, Cpu);

    /// <summary>Whether texconv may use the GPU encoder for BC7.</summary>
    public bool UseGpu => Bc7Encoder == Gpu;
}
