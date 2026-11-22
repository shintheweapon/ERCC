using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// Whether the map looks like a normal map (check id <c>normal_like</c>): Need User Review, Low when it is tilted
/// enough to tell (<see cref="Thresholds.NormalLikeTilt"/>) and red and green move together
/// (<see cref="Thresholds.NormalLikeCorrelation"/>), or one of them doesn't vary, as in a colour map or a mask; Pass
/// otherwise. The layout row is given either way.
/// </summary>
public static class NormalLikeCheck
{
    public const string Id = "normal_like";

    public static CheckResult Run(string fileName, MapPixels pixels)
    {
        var (correlation, tilt) = Measure(pixels);
        var numbers = new Dictionary<string, double> { ["tilt"] = tilt };
        if (!double.IsNaN(correlation))
            numbers["correlation"] = correlation;
        return LooksLikeColour(correlation, tilt)
            ? new CheckResult(fileName, 0, Id, Verdict.Review, Confidence.Low, double.IsNaN(correlation) ? "normal_like.one_flat" : "normal_like.colour", numbers)
            : new CheckResult(fileName, 0, Id, Verdict.Pass, Confidence.High, double.IsNaN(correlation) ? "normal_like.flat" : "normal_like.yes", numbers);
    }

    /// <summary>
    /// The correlation of red and green over every pixel (NaN when a channel doesn't vary), and the mean tilt: the mean
    /// length of (2r - 1, 2g - 1), from 0 for a flat map.
    /// </summary>
    internal static (double Correlation, double Tilt) Measure(MapPixels pixels)
    {
        var pearson = new LayoutTest.Pearson();
        double tilt = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < pixels.Red.Length; i++)
            {
                double r = pixels.Red[i] / 65535.0, g = pixels.Green[i] / 65535.0;
                pearson.Add(pass, r, g);
                if (pass == 0)
                {
                    double x = 2 * r - 1, y = 2 * g - 1;
                    tilt += Math.Sqrt(x * x + y * y);
                }
            }
            pearson.EndPass(pass);
        }
        return (pearson.Value, tilt / pixels.Red.Length);
    }

    /// <summary>Whether the measures read as a colour map or a mask: tilted enough, and red and green together (or one flat).</summary>
    internal static bool LooksLikeColour(double correlation, double tilt) =>
        tilt >= Thresholds.NormalLikeTilt && (double.IsNaN(correlation) || correlation >= Thresholds.NormalLikeCorrelation);
}
