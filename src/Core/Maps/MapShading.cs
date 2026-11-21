namespace ERConventionChecker.Core.Maps;

/// <summary>
/// The lit preview's maths (phase 5c part 5): a map shrunk for showing, lit as the game reads it, a raised bump made
/// in the game's layout to compare it with, and the map after its layout fix. Red is the tilt towards +U (right) and
/// green the tilt towards +V (down the image); the light comes from the top left.
/// </summary>
public static class MapShading
{
    /// <summary>The longest side of a preview: larger maps are averaged down to it.</summary>
    public const int PreviewSide = 512;

    /// <summary>
    /// The longest side the lit preview reads a map at, so its zoom shows detail: every game map but one 4096 × 128
    /// strip is at most 2048 on its longer side.
    /// </summary>
    public const int ZoomSide = 2048;

    /// <summary>The share of brightness every pixel gets, so a side facing away isn't black.</summary>
    public const double Ambient = 0.15;

    /// <summary>The light's direction, towards the light: from the top left and above, (-1, -1, 1) / sqrt(3).</summary>
    static readonly double LightComponent = 1 / Math.Sqrt(3);

    /// <summary>
    /// The map averaged over square blocks so its longer side is at most <paramref name="maxSide"/>; a map that already
    /// fits is returned as it is. Blocks at the right and bottom edges average the pixels they hold.
    /// </summary>
    public static MapPixels Thumbnail(MapPixels pixels, int maxSide = PreviewSide)
    {
        int block = (Math.Max(pixels.Width, pixels.Height) + maxSide - 1) / maxSide;
        if (block <= 1)
            return pixels;
        int width = (pixels.Width + block - 1) / block, height = (pixels.Height + block - 1) / block;
        var red = new ushort[width * height];
        var green = new ushort[width * height];
        for (int by = 0; by < height; by++)
            for (int bx = 0; bx < width; bx++)
            {
                long r = 0, g = 0, count = 0;
                for (int y = by * block; y < Math.Min(pixels.Height, (by + 1) * block); y++)
                    for (int x = bx * block; x < Math.Min(pixels.Width, (bx + 1) * block); x++)
                    {
                        r += pixels.Red[(long)y * pixels.Width + x];
                        g += pixels.Green[(long)y * pixels.Width + x];
                        count++;
                    }
                red[by * width + bx] = (ushort)((r + count / 2) / count);
                green[by * width + bx] = (ushort)((g + count / 2) / count);
            }
        return new MapPixels(width, height, red, green);
    }

    /// <summary>
    /// One grey byte per pixel: the normal (2r - 1, 2g - 1, z), with z making it unit length where it can, lit by
    /// <see cref="Ambient"/> + (1 - <see cref="Ambient"/>) x max(0, N . L).
    /// </summary>
    public static byte[] Light(MapPixels pixels)
    {
        var lit = new byte[pixels.Red.Length];
        for (int i = 0; i < lit.Length; i++)
        {
            double x = 2.0 * pixels.Red[i] / 65535 - 1, y = 2.0 * pixels.Green[i] / 65535 - 1;
            double z = Math.Sqrt(Math.Max(0, 1 - x * x - y * y));
            double length = Math.Sqrt(x * x + y * y + z * z);
            double facing = (-x - y + z) * LightComponent / length;
            lit[i] = (byte)Math.Round(255 * (Ambient + (1 - Ambient) * Math.Max(0, facing)));
        }
        return lit;
    }

    /// <summary>
    /// A raised dome, <paramref name="side"/> pixels square, in the game's layout: inside a circle of 0.8 of the half
    /// side its height is 0.6 x sqrt(R^2 - d^2), so its normal leans along (0.6 dx, 0.6 dy, sqrt(R^2 - d^2)) with dx
    /// to the right and dy down; outside the circle it is flat.
    /// </summary>
    public static MapPixels Bump(int side)
    {
        const double slope = 0.6;
        double centre = (side - 1) / 2.0, radius = 0.8 * side / 2;
        var red = new ushort[side * side];
        var green = new ushort[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                double dx = x - centre, dy = y - centre, rest = radius * radius - dx * dx - dy * dy;
                double nx = 0, ny = 0;
                if (rest > 0)
                {
                    double length = Math.Sqrt(slope * slope * (dx * dx + dy * dy) + rest);
                    nx = slope * dx / length;
                    ny = slope * dy / length;
                }
                red[y * side + x] = (ushort)Math.Round((nx + 1) / 2 * 65535);
                green[y * side + x] = (ushort)Math.Round((ny + 1) / 2 * 65535);
            }
        return new MapPixels(side, side, red, green);
    }

    /// <summary>
    /// The map after the layout fix for <paramref name="outcome"/>, by the fixes' own <see cref="MapTransform.Undo"/>.
    /// </summary>
    /// <exception cref="ArgumentException">For an outcome no fix undoes, as <see cref="MapTransform.Undo"/> throws.</exception>
    public static MapPixels AsFixed(MapPixels pixels, string outcome)
    {
        var level = new MapLevel(pixels.Width, pixels.Height, pixels.Red, pixels.Green,
            new ushort[pixels.Red.Length], new ushort[pixels.Red.Length]);
        var fixedLevel = MapTransform.Undo(outcome, new MapImage(new[] { level })).Levels[0];
        return new MapPixels(fixedLevel.Width, fixedLevel.Height, fixedLevel.Red, fixedLevel.Green);
    }
}
