namespace ERConventionChecker.Core.Maps;

/// <summary>
/// How long one texconv call may take before it is stopped, in minutes: a decode (reading a map) and an encode
/// (writing one). The window's sliders offer the choices in their order; 0 means no limit.
/// </summary>
public static class TexconvLimits
{
    /// <summary>The default decode limit in minutes.</summary>
    public const int DefaultDecodeMinutes = 5;

    /// <summary>The default encode limit in minutes.</summary>
    public const int DefaultEncodeMinutes = 20;

    /// <summary>The decode limits offered, in minutes; 0 means no limit.</summary>
    public static readonly IReadOnlyList<int> DecodeChoices = new[] { 1, 2, 5, 10, 30, 0 };

    /// <summary>The encode limits offered, in minutes; 0 means no limit.</summary>
    public static readonly IReadOnlyList<int> EncodeChoices = new[] { 5, 10, 20, 30, 60, 0 };

    /// <summary>The default decode limit.</summary>
    public static readonly TimeSpan DefaultDecode = TimeSpan.FromMinutes(DefaultDecodeMinutes);

    /// <summary>The default encode limit.</summary>
    public static readonly TimeSpan DefaultEncode = TimeSpan.FromMinutes(DefaultEncodeMinutes);

    /// <summary>A choice as a time: 0 is <see cref="Timeout.InfiniteTimeSpan"/>, which the process wait accepts.</summary>
    public static TimeSpan Time(int minutes) => minutes == 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(minutes);
}

/// <summary>The two texconv time limits in force for a run.</summary>
public sealed record TexconvTimes(TimeSpan Decode, TimeSpan Encode)
{
    /// <summary>The defaults: <see cref="TexconvLimits.DefaultDecode"/> and <see cref="TexconvLimits.DefaultEncode"/>.</summary>
    public static readonly TexconvTimes Default = new(TexconvLimits.DefaultDecode, TexconvLimits.DefaultEncode);

    /// <summary>The limits for two choices in minutes; a value that isn't among its choices gives that limit's default.</summary>
    public static TexconvTimes FromMinutes(int decodeMinutes, int encodeMinutes) => new(
        TexconvLimits.DecodeChoices.Contains(decodeMinutes) ? TexconvLimits.Time(decodeMinutes) : TexconvLimits.DefaultDecode,
        TexconvLimits.EncodeChoices.Contains(encodeMinutes) ? TexconvLimits.Time(encodeMinutes) : TexconvLimits.DefaultEncode);
}
