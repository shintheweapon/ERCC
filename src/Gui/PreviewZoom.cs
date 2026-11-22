namespace ERConventionChecker.Gui;

/// <summary>
/// The lit preview's zoom (5c part 5, commit 2), the same for every picture so before and after move in step. A
/// picture is drawn in a box (its size at 1x); the zoom scales it from the box's top left by <see cref="Scale"/> and
/// shifts it by (<see cref="ShiftX"/>, <see cref="ShiftY"/>), always so the picture covers its box. It knows no WPF:
/// the window applies it.
/// </summary>
sealed class PreviewZoom
{
    /// <summary>How much one wheel notch zooms.</summary>
    public const double Step = 1.25;

    /// <summary>The closest the zoom goes.</summary>
    public const double Most = 8;

    /// <summary>The scale: 1 shows the whole map.</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>The shift right, in the box's DIPs, after scaling (0 or less).</summary>
    public double ShiftX { get; private set; }

    /// <summary>The shift down (0 or less).</summary>
    public double ShiftY { get; private set; }

    /// <summary>Raised after every change.</summary>
    public event Action? Changed;

    /// <summary>The picture point (in unzoomed box DIPs) under a box point.</summary>
    public (double X, double Y) ToPicture(double x, double y) => ((x - ShiftX) / Scale, (y - ShiftY) / Scale);

    /// <summary>
    /// Zooms by <see cref="Step"/> a notch (positive in, negative out), kept between 1 and <see cref="Most"/>, so the
    /// picture point under (<paramref name="x"/>, <paramref name="y"/>) stays under it.
    /// </summary>
    public void Wheel(double x, double y, int notches, double width, double height)
    {
        double scale = Math.Clamp(Scale * Math.Pow(Step, notches), 1, Most);
        var (px, py) = ToPicture(x, y);
        Set(scale, x - px * scale, y - py * scale, width, height);
    }

    /// <summary>Moves the picture by (<paramref name="dx"/>, <paramref name="dy"/>), kept covering its box.</summary>
    public void Drag(double dx, double dy, double width, double height) => Set(Scale, ShiftX + dx, ShiftY + dy, width, height);

    /// <summary>
    /// Keeps the same spot in view when the box changes size: the shift scales with the box, then is kept covering it.
    /// </summary>
    public void Resize(double oldWidth, double oldHeight, double width, double height)
    {
        if (oldWidth <= 0 || oldHeight <= 0)
            return;
        Set(Scale, ShiftX * width / oldWidth, ShiftY * height / oldHeight, width, height);
    }

    /// <summary>Back to the whole map.</summary>
    public void Reset()
    {
        (Scale, ShiftX, ShiftY) = (1, 0, 0);
        Changed?.Invoke();
    }

    void Set(double scale, double shiftX, double shiftY, double width, double height)
    {
        // The picture is width x scale across: its left edge may go back to width - width x scale, no further.
        Scale = scale;
        ShiftX = Math.Clamp(shiftX, width - width * scale, 0);
        ShiftY = Math.Clamp(shiftY, height - height * scale, 0);
        Changed?.Invoke();
    }
}
