using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// The layout row (check id <c>layout</c>): DirectX is Pass; another layout read strongly is Fail at most Medium, read
/// weakly is Need User Review, Low; a map too flat to test is Inconclusive. Confidence is the lowest of three caps: tiles
/// tested, the margin between the pairings, and the share of tested tiles agreeing with the whole map.
/// </summary>
public static class LayoutCheck
{
    public const string Id = "layout";

    public static CheckResult Run(string fileName, LayoutResult reading)
    {
        if (reading.Outcome == LayoutTest.Untestable)
            return new CheckResult(fileName, 0, Id, Verdict.Inconclusive, null, "layout.untestable", new Dictionary<string, double>
            {
                ["tiles"] = reading.Tested,
            });
        int tested = reading.Tested;
        if (Math.Abs(Math.Abs(reading.DirectX) - Math.Abs(reading.Swapped)) < Thresholds.LayoutTie)
            // Red and green alike make both pairings the same correlation: only rounding would pick one (user, 2026-11-20).
            return new CheckResult(fileName, 0, Id, Verdict.Inconclusive, null, "layout.tie", new Dictionary<string, double>
            {
                ["directx"] = reading.DirectX,
                ["swapped"] = reading.Swapped,
                ["tiles"] = tested,
            });
        // Rounded so that binary floating point doesn't move an exact boundary, as ConfidenceRules does.
        double margin = Math.Round(Math.Abs(Math.Abs(reading.DirectX) - Math.Abs(reading.Swapped)), 9);
        double agree = Math.Round((double)reading.Tiles[reading.Outcome] / tested, 9);
        var numbers = new Dictionary<string, double>
        {
            ["directx"] = reading.DirectX,
            ["swapped"] = reading.Swapped,
            ["tiles"] = tested,
            ["agree"] = agree,
        };
        var confidence = ConfidenceRules.Lowest(
            tested < Thresholds.LayoutTilesLow ? Confidence.Low : tested < Thresholds.LayoutTilesMedium ? Confidence.Medium : Confidence.High,
            margin < Thresholds.LayoutMarginLow ? Confidence.Low : margin < Thresholds.LayoutMarginMedium ? Confidence.Medium : Confidence.High,
            agree < Thresholds.LayoutAgreeLow ? Confidence.Low : agree < Thresholds.LayoutAgreeMedium ? Confidence.Medium : Confidence.High);
        string key = reading.Outcome switch
        {
            "directx+" => "layout.directx",
            "directx-" => "layout.green_inverted",
            "swapped+" => "layout.swapped",
            _ => "layout.swapped_inverted",
        };
        if (reading.Outcome == "directx+")
            return new CheckResult(fileName, 0, Id, Verdict.Pass, confidence, key, numbers);
        bool strong = margin >= Thresholds.LayoutStrongMargin && agree >= Thresholds.LayoutStrongAgree;
        return strong
            ? new CheckResult(fileName, 0, Id, Verdict.Fail, ConfidenceRules.Lowest(confidence, Confidence.Medium), key, numbers)
            : new CheckResult(fileName, 0, Id, Verdict.Review, Confidence.Low, key, numbers);
    }
}
