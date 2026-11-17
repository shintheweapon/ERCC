namespace ERConventionChecker.Core.Checks;

/// <summary>
/// The thresholds of the checks and the caps of the confidence rules, each with its source in er_conventions.
/// </summary>
public static class Thresholds
{
    /// <summary>
    /// The share a mesh must reach to pass a share-based check: er_conventions' CLOTH_RULE_SHARE (0.95,
    /// checks/frame_survey.py), the share that decides how a mesh stores W.
    /// </summary>
    public const double Share = 0.95;

    /// <summary>
    /// The median cosine between T and +V a mesh must reach to pass tangent direction. Every vanilla part has a
    /// median of at least 0.92 (the er_conventions table, Tangent direction row).
    /// </summary>
    public const double TangentCos = 0.9;

    /// <summary>Counted items below which confidence is at most Low: er_conventions' SMALL_MESH (30).</summary>
    public const int SmallSample = 30;

    /// <summary>Counted items below which confidence is at most Medium: er_conventions' LARGE_MESH (300).</summary>
    public const int LargeSample = 300;

    /// <summary>Share margins in percentage points: under the first, Low; under the second, Medium.</summary>
    public const double ShareMarginLow = 1.0, ShareMarginMedium = 4.0;

    /// <summary>Margins of the tangent median cosine: under the first, Low; under the second, Medium.</summary>
    public const double CosMarginLow = 0.02, CosMarginMedium = 0.05;
}

/// <summary>The confidence rules: the lowest of the check's reliability, the sample-size cap and the margin cap.</summary>
public static class ConfidenceRules
{
    /// <summary>The cap from how many triangles, corners or vertices were counted.</summary>
    public static Confidence FromCount(int counted) =>
        counted < Thresholds.SmallSample ? Confidence.Low
        : counted < Thresholds.LargeSample ? Confidence.Medium
        : Confidence.High;

    /// <summary>The cap from a share's distance to <see cref="Thresholds.Share"/>, in percentage points.</summary>
    public static Confidence FromShareMargin(double share)
    {
        // Rounded so that binary floating point doesn't move an exact boundary (0.99 - 0.95 is not exactly 0.04).
        double points = Math.Round(Math.Abs(share - Thresholds.Share) * 100, 9);
        return points < Thresholds.ShareMarginLow ? Confidence.Low
            : points < Thresholds.ShareMarginMedium ? Confidence.Medium
            : Confidence.High;
    }

    /// <summary>The cap from the median cosine's distance to <see cref="Thresholds.TangentCos"/>.</summary>
    public static Confidence FromCosMargin(double medianCos)
    {
        double margin = Math.Round(Math.Abs(medianCos - Thresholds.TangentCos), 9);
        return margin < Thresholds.CosMarginLow ? Confidence.Low
            : margin < Thresholds.CosMarginMedium ? Confidence.Medium
            : Confidence.High;
    }

    /// <summary>The lowest of the given levels.</summary>
    public static Confidence Lowest(params Confidence[] levels) => levels.Min();
}
