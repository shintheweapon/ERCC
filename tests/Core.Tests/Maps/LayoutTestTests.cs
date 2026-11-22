using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5a: the port of er_conventions' layout test. Expected numbers were printed with <c>repr</c> by numpy 2.4.6 in
/// er_conventions' venv, on the same arrays.
/// </summary>
public class LayoutTestTests
{
    [Fact]
    public void GradientMatchesNumpyBitForBit() =>
        Assert.Equal(new[] { 0.24999999999999997, 0.05, 0.275, 0.375, 0.04999999999999993 },
            LayoutTest.Gradient(new[] { 0.1, 0.35, 0.2, 0.9, 0.95 }));

    [Theory]
    [InlineData(new[] { 0.3, 0.1, 0.2, 0.9 }, 0.25)]
    [InlineData(new[] { 0.3, 0.1, 0.2, 0.9, 0.5 }, 0.3)]
    [InlineData(new[] { 0.7, 0.7, 0.2, 0.7 }, 0.7)]
    [InlineData(new[] { 0.1, 0.2 }, 0.15000000000000002)]
    [InlineData(new[] { 0.4 }, 0.4)]
    public void TheMedianMatchesNumpysLinearPercentileBitForBit(double[] values, double expected) =>
        Assert.Equal(expected, LayoutTest.Median((double[])values.Clone()));

    [Fact]
    public void CorrelationAndStdMatchNumpyWithinRounding()
    {
        double[] a = { 0.11, 0.52, 0.33, 0.94, 0.25, 0.66, 0.07 }, b = { 0.9, 0.4, 0.71, 0.12, 0.6, 0.3, 0.88 };
        Assert.Equal(-0.9730731033048864, LayoutTest.Correlation(a, b), 1e-12);
        Assert.Equal(0.29107822077964696, LayoutTest.Std(a), 1e-12);
    }

    [Fact]
    public void CorrelationIsNaNWhenAChannelDoesntVaryOrTooFewValues()
    {
        Assert.True(double.IsNaN(LayoutTest.Correlation(new[] { 0.5, 0.5, 0.5 }, new[] { 0.1, 0.2, 0.3 })));
        Assert.True(double.IsNaN(LayoutTest.Correlation(new[] { 0.5 }, new[] { 0.1 })));
        Assert.True(double.IsNaN(LayoutTest.Correlation(Array.Empty<double>(), Array.Empty<double>())));
    }

    /// <summary>A 300 x 200 map of integer patterns (partial edge tiles), against numpy's test and tiles.</summary>
    [Fact]
    public void AnIntegerPatternMapMatchesNumpy()
    {
        var pixels = Map8(300, 200, (x, y) => ((x * x * 3 + y * 7 + x * y) % 256, (y * y * 5 + x * 11 + 3 * x * y + 17) % 256));
        var (pairing, directx, swapped) = LayoutTest.Test(pixels, 0, 0, 300, 200);
        Assert.Equal(LayoutTest.DirectXPairing, pairing);
        Assert.Equal(-0.009602005066957587, directx, 1e-12);
        Assert.Equal(-0.007104606596836616, swapped, 1e-12);
        Assert.Equal(new Dictionary<string, int> { ["directx+"] = 0, ["directx-"] = 2, ["swapped+"] = 0, ["swapped-"] = 0, ["skipped"] = 0 },
            LayoutTest.Tiles(pixels));
    }

    /// <summary>A smooth map from an integer height field, its slopes by numpy's gradient, rounded half to even as numpy.</summary>
    [Fact]
    public void ASmoothMapMatchesNumpy()
    {
        const int w = 300, h = 200;
        double Height(int x, int y) => (x * x + 2 * y * y + x * y) / 600.0;
        double Slope(Func<int, double> f, int i, int n) => i == 0 ? f(1) - f(0) : i == n - 1 ? f(n - 1) - f(n - 2) : (f(i + 1) - f(i - 1)) / 2.0;
        int Byte(double slope) => (int)Math.Clamp(Math.Round(128 + 40 * slope, MidpointRounding.ToEven), 0, 255);
        var pixels = Map8(w, h, (x, y) => (Byte(Slope(i => Height(i, y), x, w)), Byte(Slope(j => Height(x, j), y, h))));
        var (pairing, directx, swapped) = LayoutTest.Test(pixels, 0, 0, w, h);
        Assert.Equal(LayoutTest.DirectXPairing, pairing);
        Assert.Equal(-0.40326427057197534, directx, 1e-12);
        Assert.Equal(-0.39047482253082566, swapped, 1e-12);
        Assert.Equal(new Dictionary<string, int> { ["directx+"] = 0, ["directx-"] = 1, ["swapped+"] = 0, ["swapped-"] = 1, ["skipped"] = 0 },
            LayoutTest.Tiles(pixels));
    }

    public static IEnumerable<object[]> Layouts() =>
        from layout in new[] { "directx+", "directx-", "swapped+", "swapped-" }
        from size in new[] { (512, 512), (512, 1024), (1024, 512), (320, 192), (64, 64) }
        from bits in new[] { 8, 16 }
        select new object[] { layout, size.Item1, size.Item2, bits };

    /// <summary>Each layout made from a known height field reads as itself, square or not, with partial tiles or one tile.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public void ASyntheticMapReadsAsItsOwnLayout(string layout, int width, int height, int bits)
    {
        var result = LayoutTest.TestMap(Synthetic.Map(layout, width, height, bits));
        Assert.Equal(layout, result.Outcome);
        Assert.Equal(0, result.Tiles[LayoutTest.Skipped]);
        Assert.Equal(((width + 255) / 256) * ((height + 255) / 256), result.Tested);
    }

    [Fact]
    public void FlatTilesAreSkippedAndTheRestStillRead()
    {
        var result = LayoutTest.TestMap(Synthetic.Map("directx+", 768, 512, 8, flatLeftHalf: true));
        Assert.Equal("directx+", result.Outcome);
        Assert.True(result.Tiles[LayoutTest.Skipped] >= 2, $"skipped {result.Tiles[LayoutTest.Skipped]}");
        Assert.True(result.Tested >= 2);
    }

    [Fact]
    public void AFlatMapIsUntestable()
    {
        var result = LayoutTest.TestMap(Map8(300, 300, (_, _) => (128, 128)));
        Assert.Equal(LayoutTest.Untestable, result.Outcome);
        Assert.True(double.IsNaN(result.DirectX));
        Assert.Equal(0, result.Tested);
    }

    /// <summary>numpy can't take a gradient across one pixel; the port skips such a tile, and such a map is untestable.</summary>
    [Fact]
    public void ATileOrMapOnePixelAcrossIsSkippedNotAnError()
    {
        var wide = Synthetic.Map("directx+", 257, 256, 8);
        var result = LayoutTest.TestMap(wide);
        Assert.Equal((1, 1), (result.Tested, result.Tiles[LayoutTest.Skipped]));
        Assert.Equal(LayoutTest.Untestable, LayoutTest.TestMap(Map8(1, 64, (_, y) => (y, 255 - y))).Outcome);
    }

    /// <summary>A map from 8-bit values, as texconv gives them (v x 257).</summary>
    internal static MapPixels Map8(int width, int height, Func<int, int, (int R, int G)> pixel)
    {
        var red = new ushort[width * height];
        var green = new ushort[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var (r, g) = pixel(x, y);
                red[y * width + x] = (ushort)(r * 257);
                green[y * width + x] = (ushort)(g * 257);
            }
        return new MapPixels(width, height, red, green);
    }
}

/// <summary>Normal maps made from a known height field, in each layout.</summary>
static class Synthetic
{
    /// <summary><see cref="Map"/> as texconv's 16-bit output file.</summary>
    public static byte[] R16Bytes(string layout, int width, int height, int bits = 8)
    {
        var map = Map(layout, width, height, bits);
        return DdsBytes.R16(width, height, (x, y) => (map.Red[y * width + x], map.Green[y * width + x]));
    }

    /// <summary>
    /// A map of the height field h(u, v) = sin(u / 17) cos(v / 23) + 0.6 sin((u + 2v) / 31), its slopes stored as
    /// 0.5 + 4 x slope (DirectX: red dh/du, green dh/dv; green inverted negates green; swapped exchanges them).
    /// </summary>
    public static MapPixels Map(string layout, int width, int height, int bits, bool flatLeftHalf = false)
    {
        double max = bits == 8 ? 255 : 65535, scale = bits == 8 ? 257 : 1;
        var red = new ushort[width * height];
        var green = new ushort[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double hu = Math.Cos(x / 17.0) * Math.Cos(y / 23.0) / 17 + 0.6 * Math.Cos((x + 2.0 * y) / 31) / 31;
                double hv = -Math.Sin(x / 17.0) * Math.Sin(y / 23.0) / 23 + 1.2 * Math.Cos((x + 2.0 * y) / 31) / 31;
                if (flatLeftHalf && x < width / 2)
                    hu = hv = 0;
                (double r, double g) = layout switch
                {
                    "directx+" => (hu, hv),
                    "directx-" => (hu, -hv),
                    "swapped+" => (hv, hu),
                    _ => (hv, -hu),
                };
                red[y * width + x] = (ushort)(Math.Round(max * (0.5 + 4 * r)) * scale);
                green[y * width + x] = (ushort)(Math.Round(max * (0.5 + 4 * g)) * scale);
            }
        return new MapPixels(width, height, red, green);
    }
}
