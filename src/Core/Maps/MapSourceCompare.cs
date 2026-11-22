using System.Globalization;
using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// How a DDS and its source image differ, as values the window words in its own language: the two layout rows' detail
/// keys (null for no row) and the two sizes (the image's null when its header doesn't give it, which counts as one that
/// may differ).
/// </summary>
public sealed record MapDifference(string? DdsLayout, string? ImageLayout, (int Width, int Height) Dds, (int Width, int Height)? Image)
{
    /// <summary>Whether the layout readings differ (a reading against an Inconclusive one counts; confidence doesn't).</summary>
    public bool Layout => DdsLayout != ImageLayout;

    /// <summary>Whether the sizes differ, or the image's size isn't known.</summary>
    public bool Size => Image != Dds;

    /// <summary>Whether the two differ in anything.</summary>
    public bool Any => Layout || Size;
}

/// <summary>
/// How a DDS and its source image differ: their layout readings (the layout rows' detail keys; a reading against an
/// Inconclusive one counts, confidence doesn't) and their sizes. <see cref="Differences"/> words each difference as one
/// line of system text (the runner's message).
/// </summary>
public static class MapSourceCompare
{
    /// <summary>The differences as values.</summary>
    public static MapDifference Of(CheckResult? ddsLayout, CheckResult? imageLayout, (int Width, int Height) dds, (int Width, int Height)? image) =>
        new(ddsLayout?.DetailKey, imageLayout?.DetailKey, dds, image);

    /// <summary>Every difference, or none when the two agree.</summary>
    public static IReadOnlyList<string> Differences(CheckResult? ddsLayout, CheckResult? imageLayout, (int Width, int Height) dds, (int Width, int Height) image)
    {
        var of = Of(ddsLayout, imageLayout, dds, image);
        var differences = new List<string>();
        if (of.Layout)
            differences.Add($"layout: the image reads as {Reading(of.ImageLayout)}, the DDS as {Reading(of.DdsLayout)}");
        if (of.Size)
            differences.Add(string.Create(CultureInfo.InvariantCulture,
                $"size: the image is {image.Width:#,0} x {image.Height:#,0}, the DDS is {dds.Width:#,0} x {dds.Height:#,0}"));
        return differences;
    }

    static string Reading(string? detailKey) => detailKey switch
    {
        "layout.directx" => "DirectX",
        "layout.green_inverted" => "green inverted",
        "layout.swapped" => "red and green swapped",
        "layout.swapped_inverted" => "red and green swapped and inverted",
        "layout.tie" => "a tie (red equals green)",
        "layout.untestable" => "too flat to test",
        null => "nothing (no layout row)",
        var key => key,
    };
}
