using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// What the lit preview's light mark draws, read from its pixels at four times its size:
/// - amber pixels: at least half opaque, red above blue by more than 60;
/// - grey pixels: at least half opaque, red, green and blue within 20 of each other;
/// - a part: amber pixels that touch, side by side or corner to corner.
/// Centres are in pixels of the picture; the luminance is the grey pixels' mean, from 0 (black) to 1 (white).
/// </summary>
internal sealed record MarkReading(int Amber, int Grey, int AmberParts, Point AmberCentre, Point GreyCentre, double GreyLuminance)
{
    const int Scale = 4;

    /// <summary>The element drawn at four times its size, as un-premultiplied BGRA bytes, from its own top left.</summary>
    internal static (byte[] Pixels, int Width, int Height) Pixels(FrameworkElement element)
    {
        double width = element.ActualWidth, height = element.ActualHeight;
        // An absolute viewbox of the element's own size, so the brush neither moves it nor stretches it to its
        // children's bounds.
        var brush = new VisualBrush(element)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, width, height),
            Stretch = Stretch.Fill,
        };
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
            context.DrawRectangle(brush, null, new Rect(0, 0, width, height));
        int w = (int)Math.Ceiling(width * Scale), h = (int)Math.Ceiling(height * Scale);
        var bitmap = new RenderTargetBitmap(w, h, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[w * h * 4];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, w * 4, 0);
        return (pixels, w, h);
    }

    internal static MarkReading Read(FrameworkElement mark)
    {
        var (pixels, w, h) = Pixels(mark);
        var amber = new bool[w * h];
        int amberCount = 0, greyCount = 0;
        double ax = 0, ay = 0, gx = 0, gy = 0, luminance = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2], alpha = pixels[i + 3];
                if (alpha < 128)
                    continue;
                if (r - b > 60)
                {
                    amber[y * w + x] = true;
                    amberCount++;
                    ax += x;
                    ay += y;
                }
                else if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 20)
                {
                    greyCount++;
                    gx += x;
                    gy += y;
                    luminance += (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
                }
            }
        return new MarkReading(amberCount, greyCount, Parts(amber, w, h),
            amberCount > 0 ? new Point(ax / amberCount, ay / amberCount) : default,
            greyCount > 0 ? new Point(gx / greyCount, gy / greyCount) : default,
            greyCount > 0 ? luminance / greyCount : double.NaN);
    }

    /// <summary>The number of groups of set pixels that touch, corners included (a flood fill).</summary>
    static int Parts(bool[] set, int w, int h)
    {
        int parts = 0;
        var seen = new bool[w * h];
        var stack = new Stack<int>();
        for (int start = 0; start < w * h; start++)
        {
            if (!set[start] || seen[start])
                continue;
            parts++;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int at = stack.Pop(), x0 = at % w, y0 = at / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = x0 + dx, y = y0 + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h || seen[y * w + x] || !set[y * w + x])
                            continue;
                        seen[y * w + x] = true;
                        stack.Push(y * w + x);
                    }
            }
        }
        return parts;
    }
}
