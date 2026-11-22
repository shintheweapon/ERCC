using System.Text.RegularExpressions;
using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// The format row (check id <c>dds_format</c>): Info naming a DDS's format, or an image's file type and bit depth; an
/// sRGB-typed DDS is Fail at most Medium (the game likely reads it through a gamma curve; not verified in game); a
/// signed one is Inconclusive, and the other checks aren't run. The other checks read the stored values in every case.
/// </summary>
public static partial class DdsFormatCheck
{
    public const string Id = "dds_format";

    public static CheckResult Run(MapRead read)
    {
        var words = new Dictionary<string, string> { ["format"] = read.Format };
        var none = new Dictionary<string, double>();
        if (read.IsImage)
        {
            words["type"] = Path.GetExtension(read.FileName).TrimStart('.').ToUpperInvariant();
            var bits = FirstBits().Match(read.Format);
            if (!bits.Success)
                return new CheckResult(read.FileName, 0, Id, Verdict.Info, null, "dds_format.image_format", none) { Words = words };
            var numbers = new Dictionary<string, double>
            {
                ["bits"] = int.Parse(bits.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
            };
            return new CheckResult(read.FileName, 0, Id, Verdict.Info, null, "dds_format.image", numbers) { Words = words };
        }
        var format = read.Dds!.Format;
        if (format.Signed)
            return new CheckResult(read.FileName, 0, Id, Verdict.Inconclusive, null, "dds_format.signed", none) { Words = words };
        if (format.Srgb)
            return new CheckResult(read.FileName, 0, Id, Verdict.Fail, Confidence.Medium, "dds_format.srgb", none) { Words = words };
        return new CheckResult(read.FileName, 0, Id, Verdict.Info, null, "dds_format.dds", none) { Words = words };
    }

    /// <summary>The bits of a format's first channel, as in R16G16B16A16_UNORM or B8G8R8A8_UNORM.</summary>
    [GeneratedRegex(@"^[RGBA](\d+)")]
    private static partial Regex FirstBits();
}
