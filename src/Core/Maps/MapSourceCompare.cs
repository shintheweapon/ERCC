using System.Globalization;
using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// How a DDS and its source image differ: their layout readings (the layout rows' detail keys; a reading against an
/// Inconclusive one counts, confidence doesn't) and their sizes. Each difference is one line of system text.
/// </summary>
public static class MapSourceCompare
{
    /// <summary>Every difference, or none when the two agree.</summary>
    public static IReadOnlyList<string> Differences(CheckResult? ddsLayout, CheckResult? imageLayout, (int Width, int Height) dds, (int Width, int Height) image)
    {
        var differences = new List<string>();
        if (ddsLayout?.DetailKey != imageLayout?.DetailKey)
            differences.Add($"layout: the image reads as {Reading(imageLayout)}, the DDS as {Reading(ddsLayout)}");
        if (dds != image)
            differences.Add(string.Create(CultureInfo.InvariantCulture,
                $"size: the image is {image.Width:#,0} x {image.Height:#,0}, the DDS is {dds.Width:#,0} x {dds.Height:#,0}"));
        return differences;
    }

    static string Reading(CheckResult? row) => row?.DetailKey switch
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
