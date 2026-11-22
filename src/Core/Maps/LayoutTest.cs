namespace ERConventionChecker.Core.Maps;

/// <summary>The whole-map layout test and the tile counts of one map (er_conventions' <c>test_map</c>).</summary>
/// <param name="DirectX">The DirectX pairing's correlation (dR/dv with dG/du); NaN when undefined.</param>
/// <param name="Swapped">The swapped pairing's correlation (dR/du with dG/dv); NaN when undefined.</param>
/// <param name="Outcome">One of <see cref="LayoutTest.Outcomes"/>, or <see cref="LayoutTest.Untestable"/>.</param>
/// <param name="Tiles">Count per outcome in <see cref="LayoutTest.Outcomes"/>, and <c>skipped</c>.</param>
public sealed record LayoutResult(double DirectX, double Swapped, string Outcome, IReadOnlyDictionary<string, int> Tiles)
{
    /// <summary>The tiles tested: every tile not skipped.</summary>
    public int Tested => LayoutTest.Outcomes.Sum(o => Tiles[o]);
}

/// <summary>
/// A port of er_conventions' <c>checks/layout.py</c> (<c>test</c>, <c>tiles</c>, <c>test_map</c>): for a height field
/// the mixed partial derivatives are equal, so in the right layout dR/dv matches dG/du. Element by element it is
/// exact (numpy's <c>gradient</c>, the detail sum in its order, the linear median); the correlations and standard
/// deviations are summed in two passes, so they agree with numpy's within rounding, not bit for bit. The channels stay
/// 16-bit; the only large arrays are the detail and one copy of it for the median.
/// </summary>
public static class LayoutTest
{
    /// <summary>Tile width and height in pixels (TILE).</summary>
    public const int Tile = 256;

    /// <summary>A tile is skipped when both channels' standard deviation is below this (FLAT).</summary>
    public const double Flat = 0.03;

    public const string DirectXPairing = "directx", SwappedPairing = "swapped", Untestable = "untestable", Skipped = "skipped";

    /// <summary>The outcomes, in er_conventions' order.</summary>
    public static readonly IReadOnlyList<string> Outcomes = new[] { "directx+", "directx-", "swapped+", "swapped-" };

    /// <summary>The test on the whole map, then tile by tile (<c>test_map</c>; the correlations are not rounded here).</summary>
    public static LayoutResult TestMap(MapPixels pixels)
    {
        var (pairing, directx, swapped) = Test(pixels, 0, 0, pixels.Width, pixels.Height);
        var counts = Tiles(pixels);
        bool defined = !double.IsNaN(directx) && !double.IsNaN(swapped);
        bool tested = Outcomes.Sum(o => counts[o]) > 0;
        return new LayoutResult(directx, swapped, defined && tested ? Outcome(pairing, directx, swapped) : Untestable, counts);
    }

    /// <summary>The outcome name: the winning pairing and the sign of its correlation (<c>outcome</c>; NaN gives "-").</summary>
    static string Outcome(string pairing, double directx, double swapped) =>
        pairing + ((pairing == DirectXPairing ? directx : swapped) > 0 ? "+" : "-");

    /// <summary>
    /// The test on one region (<c>test</c>): the winning pairing, and each pairing's correlation over the pixels whose
    /// detail (the sum of the four partial derivatives' sizes) is above its median. A region under 2 pixels across has
    /// no gradient (numpy raises there); both correlations are then NaN.
    /// </summary>
    internal static (string Pairing, double DirectX, double Swapped) Test(MapPixels pixels, int left, int top, int width, int height)
    {
        if (width < 2 || height < 2)
            return (SwappedPairing, double.NaN, double.NaN);
        var region = new Region(pixels, left, top, width, height);
        var detail = new double[(long)width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var d = region.Derivatives(x, y);
                detail[y * width + x] = Math.Abs(d.Ru) + Math.Abs(d.Rv) + Math.Abs(d.Gu) + Math.Abs(d.Gv);
            }
        double median = Median((double[])detail.Clone());
        var directx = new Pearson();
        var swapped = new Pearson();
        // Two passes over the kept pixels: the means, then the sums of products.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (!(detail[y * width + x] > median))
                        continue;
                    var d = region.Derivatives(x, y);
                    directx.Add(pass, d.Rv, d.Gu);
                    swapped.Add(pass, d.Ru, d.Gv);
                }
            directx.EndPass(pass);
            swapped.EndPass(pass);
        }
        double dx = directx.Value, sw = swapped.Value;
        return (Math.Abs(dx) > Math.Abs(sw) ? DirectXPairing : SwappedPairing, dx, sw);
    }

    /// <summary>
    /// The tile counts (<c>tiles</c>): tiles from the top left; a tile whose channels are both flat is skipped, and so is
    /// one under 2 pixels across, where numpy would raise. A tile with an undefined correlation counts as its outcome
    /// name says, as in er_conventions.
    /// </summary>
    internal static Dictionary<string, int> Tiles(MapPixels pixels)
    {
        var counts = Outcomes.ToDictionary(o => o, _ => 0);
        counts[Skipped] = 0;
        for (int top = 0; top < pixels.Height; top += Tile)
            for (int left = 0; left < pixels.Width; left += Tile)
            {
                int w = Math.Min(Tile, pixels.Width - left), h = Math.Min(Tile, pixels.Height - top);
                var region = new Region(pixels, left, top, w, h);
                if ((region.Std(pixels.Red) < Flat && region.Std(pixels.Green) < Flat) || w < 2 || h < 2)
                {
                    counts[Skipped]++;
                    continue;
                }
                var (pairing, directx, swapped) = Test(pixels, left, top, w, h);
                counts[Outcome(pairing, directx, swapped)]++;
            }
        return counts;
    }

    /// <summary>numpy's <c>gradient</c> of a row, with one-sided differences at the ends (two values at least).</summary>
    internal static double[] Gradient(double[] values)
    {
        int n = values.Length;
        var g = new double[n];
        for (int i = 0; i < n; i++)
            g[i] = i == 0 ? values[1] - values[0] : i == n - 1 ? values[n - 1] - values[n - 2] : (values[i + 1] - values[i - 1]) / 2.0;
        return g;
    }

    /// <summary>
    /// numpy's <c>percentile(values, 50)</c> with the linear method: index (n - 1) x 0.5, the two values around it
    /// interpolated as numpy's <c>_lerp</c> (from the upper value when the weight is 0.5 or more). Reorders
    /// <paramref name="values"/>.
    /// </summary>
    internal static double Median(double[] values)
    {
        int n = values.Length;
        int lo = (n - 1) / 2;
        double weight = (n - 1) * 0.5 - lo;
        double a = Select(values, lo);
        if (weight == 0 || lo + 1 >= n)
            return a;
        // After Select, every value above index lo is at least a; the next order statistic is their smallest.
        double b = double.PositiveInfinity;
        for (int i = lo + 1; i < n; i++)
            b = Math.Min(b, values[i]);
        double diff = b - a;
        return weight >= 0.5 ? b - diff * (1 - weight) : a + diff * weight;
    }

    /// <summary>The k-th smallest value of <paramref name="v"/>, reordering it so that no larger value comes before index k.</summary>
    static double Select(double[] v, int k)
    {
        int lo = 0, hi = v.Length - 1;
        while (lo < hi)
        {
            double pivot = MedianOfThree(v[lo], v[(lo + hi) >>> 1], v[hi]);
            int i = lo, j = hi;
            while (i <= j)
            {
                while (v[i] < pivot)
                    i++;
                while (v[j] > pivot)
                    j--;
                if (i <= j)
                {
                    (v[i], v[j]) = (v[j], v[i]);
                    i++;
                    j--;
                }
            }
            if (k <= j)
                hi = j;
            else if (k >= i)
                lo = i;
            else
                return v[k];
        }
        return v[k];
    }

    static double MedianOfThree(double a, double b, double c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));

    /// <summary>numpy's <c>corrcoef(a, b)[0, 1]</c>, NaN when it is undefined.</summary>
    internal static double Correlation(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var p = new Pearson();
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < a.Count; i++)
                p.Add(pass, a[i], b[i]);
            p.EndPass(pass);
        }
        return p.Value;
    }

    /// <summary>numpy's population standard deviation (<c>std</c>).</summary>
    internal static double Std(IReadOnlyList<double> values)
    {
        double sum = 0;
        foreach (var v in values)
            sum += v;
        double mean = sum / values.Count, squares = 0;
        foreach (var v in values)
            squares += (v - mean) * (v - mean);
        return Math.Sqrt(squares / values.Count);
    }

    /// <summary>
    /// Pearson's correlation in two passes, divided as numpy's <c>corrcoef</c> does (cov / sqrt(var a) / sqrt(var b),
    /// clipped to [-1, 1]); NaN under 2 values or when a value set doesn't vary.
    /// </summary>
    internal sealed class Pearson
    {
        long n;
        double sumA, sumB, meanA, meanB, ab, aa, bb;

        public void Add(int pass, double a, double b)
        {
            if (pass == 0)
            {
                n++;
                sumA += a;
                sumB += b;
                return;
            }
            double da = a - meanA, db = b - meanB;
            ab += da * db;
            aa += da * da;
            bb += db * db;
        }

        public void EndPass(int pass)
        {
            if (pass == 0)
                (meanA, meanB) = (sumA / n, sumB / n);
        }

        public double Value
        {
            get
            {
                if (n < 2)
                    return double.NaN;
                double r = ab / (n - 1) / Math.Sqrt(aa / (n - 1)) / Math.Sqrt(bb / (n - 1));
                return double.IsNaN(r) ? r : Math.Clamp(r, -1, 1);
            }
        }
    }

    /// <summary>A region of a map with numpy's gradient taken inside it, and values as v / 65535.0.</summary>
    readonly struct Region(MapPixels pixels, int left, int top, int width, int height)
    {
        double At(ushort[] channel, int x, int y) => channel[(top + y) * pixels.Width + left + x] / 65535.0;

        double AlongU(ushort[] c, int x, int y) =>
            x == 0 ? At(c, 1, y) - At(c, 0, y) : x == width - 1 ? At(c, x, y) - At(c, x - 1, y) : (At(c, x + 1, y) - At(c, x - 1, y)) / 2.0;

        double AlongV(ushort[] c, int x, int y) =>
            y == 0 ? At(c, x, 1) - At(c, x, 0) : y == height - 1 ? At(c, x, y) - At(c, x, y - 1) : (At(c, x, y + 1) - At(c, x, y - 1)) / 2.0;

        public (double Ru, double Rv, double Gu, double Gv) Derivatives(int x, int y) =>
            (AlongU(pixels.Red, x, y), AlongV(pixels.Red, x, y), AlongU(pixels.Green, x, y), AlongV(pixels.Green, x, y));

        /// <summary>The population standard deviation of one channel over the region, in two passes.</summary>
        public double Std(ushort[] channel)
        {
            long n = (long)width * height;
            double sum = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    sum += At(channel, x, y);
            double mean = sum / n, squares = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double d = At(channel, x, y) - mean;
                    squares += d * d;
                }
            return Math.Sqrt(squares / n);
        }
    }
}
