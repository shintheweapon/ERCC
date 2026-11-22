using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The lit preview's zoom (5c part 5, commit 2): the wheel over a picture zooms around the pointer, a drag moves the
/// picture, a double-click returns to the whole map. Every picture shares one transform from one
/// <see cref="PreviewZoom"/>, so before and after show the same spot; each picture's box clips it. The level shows after
/// the first caption above 1x. The bump never zooms.
/// </summary>
internal partial class MapPreviewWindow
{
    readonly PreviewZoom zoom = new();
    // One transform for every picture: before and after move in step.
    readonly MatrixTransform zoomTransform = new();
    List<string> captionTexts = new();
    Point? dragFrom;

    /// <summary>The zoom's scale (1 shows the whole map).</summary>
    internal double ZoomScale => zoom.Scale;

    /// <summary>Each picture's transform, by column (one shared transform).</summary>
    internal IReadOnlyList<Transform> PictureTransforms => Images.Select(i => i.RenderTransform).ToList();

    /// <summary>The boxes the pictures are drawn in, by column: what the mouse acts on.</summary>
    internal IReadOnlyList<FrameworkElement> PictureBoxes => Boxes;

    /// <summary>The zoom level shown after the first caption ("2.4x"), or null at 1x.</summary>
    internal string? ZoomLabelShown => zoom.Scale > 1
        ? Strings.Fill(Strings.Get("gui.preview.zoom", culture), new Dictionary<string, object>
        {
            // Rounded for display only; nothing reads it back.
            ["zoom"] = Math.Round(zoom.Scale, 1).ToString("0.#", CultureInfo.InvariantCulture),
        })
        : null;

    /// <summary>Zooms by <paramref name="notches"/> around a point of picture <paramref name="column"/>'s box (the wheel's handler).</summary>
    internal void ZoomAt(int column, Point point, int notches)
    {
        var box = Boxes[column];
        zoom.Wheel(point.X, point.Y, notches, box.ActualWidth, box.ActualHeight);
    }

    /// <summary>Moves the zoomed pictures (a drag's handler).</summary>
    internal void DragBy(Vector delta)
    {
        if (Boxes.FirstOrDefault() is { } box)
            zoom.Drag(delta.X, delta.Y, box.ActualWidth, box.ActualHeight);
    }

    /// <summary>Back to the whole map (a double-click's handler).</summary>
    internal void ResetZoom() => zoom.Reset();

    /// <summary>A picture's box: it clips the zoomed picture and takes the mouse; the first box's size is the zoom's.</summary>
    Border Box(BitmapSource source, int column)
    {
        var image = new Image { Source = source, Stretch = Stretch.Uniform, RenderTransform = zoomTransform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        // Sized to the picture (not the column), so its edge is the picture's and the clip shows only the picture.
        var box = new Border
        {
            Child = image, ClipToBounds = true, Margin = new Thickness(3, 0, 3, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        box.MouseWheel += (_, e) =>
        {
            int notches = e.Delta / Mouse.MouseWheelDeltaForOneLine;
            ZoomAt(column, e.GetPosition(box), notches != 0 ? notches : Math.Sign(e.Delta));
            e.Handled = true;
        };
        box.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2)
                ResetZoom();
            else if (box.CaptureMouse())
                dragFrom = e.GetPosition(box);
            e.Handled = true;
        };
        box.MouseMove += (_, e) =>
        {
            if (dragFrom is not { } from || !box.IsMouseCaptured)
                return;
            var to = e.GetPosition(box);
            DragBy(to - from);
            dragFrom = to;
        };
        box.MouseLeftButtonUp += (_, _) => box.ReleaseMouseCapture();
        box.LostMouseCapture += (_, _) => dragFrom = null;
        if (column == 0)
            box.SizeChanged += (_, e) => zoom.Resize(e.PreviousSize.Width, e.PreviousSize.Height, e.NewSize.Width, e.NewSize.Height);
        return box;
    }

    /// <summary>Applies the zoom to the shared transform and the first caption.</summary>
    void ShowZoom()
    {
        zoomTransform.Matrix = new Matrix(zoom.Scale, 0, 0, zoom.Scale, zoom.ShiftX, zoom.ShiftY);
        var captions = Captions;
        if (captions.Count > 0)
            captions[0].Text = ZoomLabelShown is { } label ? $"{captionTexts[0]}  ·  {label}" : captionTexts[0];
    }
}
