using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5c part 5: the lit preview's maths. Expected values are worked out by hand from the game's layout (red = tilt
/// towards +U, right; green = tilt towards +V, down the image) and a light from the top left, L = (-1, -1, 1) / sqrt(3),
/// brightness 0.15 + 0.85 max(0, N . L); or from geometry (a raised dome is bright on the side facing the light).
/// </summary>
public class MapShadingTests
{
    static MapPixels Uniform(int width, int height, ushort red, ushort green) =>
        new(width, height, Enumerable.Repeat(red, width * height).ToArray(), Enumerable.Repeat(green, width * height).ToArray());

    static double Mean(byte[] lit, int side, int x0, int y0, int x1, int y1)
    {
        double sum = 0;
        int count = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                sum += lit[y * side + x];
                count++;
            }
        return sum / count;
    }

    // ---- Light ----

    [Fact]
    public void AFlatMapLightsToTheFlatBrightness()
    {
        // N = (0, 0, 1): N . L = 1 / sqrt(3) = 0.57735; 0.15 + 0.85 x 0.57735 = 0.64075; x 255 = 163.4.
        var lit = MapShading.Light(Uniform(3, 2, 32768, 32768));
        Assert.Equal(Enumerable.Repeat((byte)163, 6), lit);
    }

    [Fact]
    public void APixelFacingTheLightIsWhiteAndOneFacingAwayIsTheAmbient()
    {
        // Facing the light: N = L, x = y = -0.57735, so red = green = (1 - 0.57735) / 2 x 65535 = 13849.
        Assert.Equal(new byte[] { 255 }, MapShading.Light(Uniform(1, 1, 13849, 13849)));
        // Facing away: x = y = +0.57735 (51686), N . L = (-x - y + z) / sqrt(3) = -1/3, so only the ambient,
        // 0.15 x 255 = 38.25.
        Assert.Equal(new byte[] { 38 }, MapShading.Light(Uniform(1, 1, 51686, 51686)));
    }

    // ---- The bump ----

    [Fact]
    public void TheBumpIsBrightOnItsTopLeftAndFlatOutside()
    {
        const int side = 128;
        var bump = MapShading.Bump(side);
        Assert.Equal((side, side), (bump.Width, bump.Height));
        var lit = MapShading.Light(bump);
        double topLeft = Mean(lit, side, 0, 0, side / 2, side / 2), bottomRight = Mean(lit, side, side / 2, side / 2, side, side);
        Assert.True(topLeft > bottomRight + 20, $"top left {topLeft:F1}, bottom right {bottomRight:F1}");
        // The corners lie outside the dome's circle: flat.
        foreach (int i in new[] { 0, side - 1, (side - 1) * side, side * side - 1 })
            Assert.Equal(163, lit[i]);
        // The dome's centre is flat too (its top).
        Assert.InRange(lit[(side / 2) * side + side / 2], 160, 166);
    }

    [Fact]
    public void TheBumpWithGreenInvertedIsDarkerTopLeftThanBottomLeft()
    {
        const int side = 128;
        var bump = MapShading.Bump(side);
        var inverted = new MapPixels(side, side, bump.Red, Array.ConvertAll(bump.Green, g => (ushort)(65535 - g)));
        var lit = MapShading.Light(inverted);
        double topLeft = Mean(lit, side, 0, 0, side / 2, side / 2), bottomLeft = Mean(lit, side, 0, side / 2, side / 2, side);
        Assert.True(topLeft + 20 < bottomLeft, $"top left {topLeft:F1}, bottom left {bottomLeft:F1}");
    }

    // ---- As fixed ----

    [Fact]
    public void EachLayoutFixGivesTheBumpsOwnLightingBack()
    {
        const int side = 64;
        var bump = MapShading.Bump(side);
        var want = MapShading.Light(bump);
        ushort[] Invert(ushort[] c) => Array.ConvertAll(c, v => (ushort)(65535 - v));
        // Made by the test, as each wrong layout would store the bump.
        var greenInverted = new MapPixels(side, side, bump.Red, Invert(bump.Green));
        var swapped = new MapPixels(side, side, bump.Green, bump.Red);
        // Turned by 90 degrees, (a, b) to (b, -a): red holds the bump's green, green the bump's red inverted.
        var turned = new MapPixels(side, side, bump.Green, Invert(bump.Red));
        Assert.NotEqual(want, MapShading.Light(greenInverted));
        Assert.Equal(want, MapShading.Light(MapShading.AsFixed(greenInverted, "directx-")));
        Assert.Equal(want, MapShading.Light(MapShading.AsFixed(swapped, "swapped+")));
        Assert.Equal(want, MapShading.Light(MapShading.AsFixed(turned, "swapped-")));
    }

    [Fact]
    public void AnOutcomeNoFixUndoesIsRefused()
    {
        var bump = MapShading.Bump(8);
        Assert.Throws<ArgumentException>(() => MapShading.AsFixed(bump, "directx+"));
        Assert.Throws<ArgumentException>(() => MapShading.AsFixed(bump, "tie"));
    }

    // ---- Thumbnail ----

    [Fact]
    public void TheThumbnailAveragesBlocks()
    {
        // Red 0, 100, ..., 1500 row by row; blocks of 2 x 2: (0 + 100 + 400 + 500) / 4 = 250, then 450, 1050, 1250.
        var red = Enumerable.Range(0, 16).Select(i => (ushort)(i * 100)).ToArray();
        var thumb = MapShading.Thumbnail(new MapPixels(4, 4, red, Enumerable.Repeat((ushort)7, 16).ToArray()), maxSide: 2);
        Assert.Equal((2, 2), (thumb.Width, thumb.Height));
        Assert.Equal(new ushort[] { 250, 450, 1050, 1250 }, thumb.Red);
        Assert.Equal(new ushort[] { 7, 7, 7, 7 }, thumb.Green);
    }

    [Fact]
    public void TheThumbnailFitsEverySizeAndKeepsSmallMaps()
    {
        // 8192 wide: blocks of 16, 512 x 1 (8 rows into one).
        var wide = MapShading.Thumbnail(Uniform(8192, 8, 1000, 2000));
        Assert.Equal((512, 1), (wide.Width, wide.Height));
        Assert.All(wide.Red, v => Assert.Equal(1000, v));
        // 1000 x 3: blocks of 2, 500 x 2; the last row of blocks holds only row 2.
        var red = new ushort[3000];
        for (int x = 0; x < 1000; x++)
        {
            red[x] = 10;
            red[1000 + x] = 30;
            red[2000 + x] = 90;
        }
        var odd = MapShading.Thumbnail(new MapPixels(1000, 3, red, new ushort[3000]));
        Assert.Equal((500, 2), (odd.Width, odd.Height));
        Assert.Equal(20, odd.Red[0]);
        Assert.Equal(90, odd.Red[500]);
        // Smaller than 512: kept as it is.
        foreach (var (w, h) in new[] { (300, 200), (1, 1), (512, 512) })
        {
            var small = Uniform(w, h, 5, 6);
            var kept = MapShading.Thumbnail(small);
            Assert.Equal((w, h), (kept.Width, kept.Height));
            Assert.Equal(small.Red, kept.Red);
        }
    }

    [Fact]
    public void TheThumbnailRoundsSixteenBitValues()
    {
        // (65535 + 65534) / 2 = 65534.5, rounded half up to 65535; never past 65535.
        var thumb = MapShading.Thumbnail(new MapPixels(2, 1, new ushort[] { 65535, 65534 }, new ushort[] { 65535, 65535 }), maxSide: 1);
        Assert.Equal(new ushort[] { 65535 }, thumb.Red);
        Assert.Equal(new ushort[] { 65535 }, thumb.Green);
    }
}
