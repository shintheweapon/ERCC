using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The lit preview's zoom (5c part 5, commit 2; no window). The box is 200 × 100 DIPs, the size a picture is drawn at
/// 1x. Expected scales are powers of 1.25 and expected shifts are worked out here by hand from "the picture point under
/// the pointer stays under it" and "the picture covers its box".
/// </summary>
public sealed class PreviewZoomTests
{
    const double W = 200, H = 100;

    [Fact]
    public void ANotchZoomsAroundThePointerAndKeepsThePointUnderIt()
    {
        var zoom = new PreviewZoom();
        zoom.Wheel(100, 50, 1, W, H);
        // Scale 1.25; the shift keeps (100, 50) under the pointer: 100 - 100 x 1.25 = -25, 50 - 50 x 1.25 = -12.5.
        Assert.Equal((1.25, -25.0, -12.5), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
        Assert.Equal((100.0, 50.0), zoom.ToPicture(100, 50));
    }

    [Fact]
    public void AtTheTopLeftCornerTheShiftStaysNone()
    {
        var zoom = new PreviewZoom();
        zoom.Wheel(0, 0, 2, W, H);
        Assert.Equal((1.5625, 0.0, 0.0), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
    }

    [Fact]
    public void TheScaleIsKeptBetween1And8()
    {
        var zoom = new PreviewZoom();
        zoom.Wheel(100, 50, 20, W, H);
        Assert.Equal(8, zoom.Scale);
        zoom.Wheel(100, 50, -30, W, H);
        Assert.Equal((1.0, 0.0, 0.0), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
    }

    [Fact]
    public void ADragIsKeptSoThePictureCoversItsBox()
    {
        var zoom = new PreviewZoom();
        zoom.Wheel(0, 0, 4, W, H);
        // Scale 2.44140625: the picture is 488.28125 × 244.140625, so the shift runs from 200 - 488.28125 = -288.28125
        // to 0 across, and from 100 - 244.140625 = -144.140625 to 0 down.
        zoom.Drag(50, 50, W, H);
        Assert.Equal((0.0, 0.0), (zoom.ShiftX, zoom.ShiftY));
        zoom.Drag(-1000, -1000, W, H);
        Assert.Equal((-288.28125, -144.140625), (zoom.ShiftX, zoom.ShiftY));
        zoom.Drag(30, 20, W, H);
        Assert.Equal((-258.28125, -124.140625), (zoom.ShiftX, zoom.ShiftY));
    }

    [Fact]
    public void ZoomingOutKeepsThePictureCoveringItsBox()
    {
        var zoom = new PreviewZoom();
        zoom.Wheel(0, 0, 4, W, H);
        zoom.Drag(-1000, -1000, W, H);
        // One notch out at the top left: scale 1.953125, the shift scaled by 0.8 to (-230.625, -115.3125), which would
        // uncover the box's right and bottom, so it is kept at 200 - 390.625 = -190.625 and 100 - 195.3125 = -95.3125.
        zoom.Wheel(0, 0, -1, W, H);
        Assert.Equal((1.953125, -190.625, -95.3125), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
    }

    [Fact]
    public void At1xADragDoesNothingAndResetReturnsTo1x()
    {
        var zoom = new PreviewZoom();
        zoom.Drag(-40, -40, W, H);
        Assert.Equal((1.0, 0.0, 0.0), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
        zoom.Wheel(120, 30, 3, W, H);
        zoom.Reset();
        Assert.Equal((1.0, 0.0, 0.0), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
    }

    [Fact]
    public void ABoxThatChangesSizeKeepsTheSameSpotInView()
    {
        var zoom = new PreviewZoom();
        zoom.Wheel(0, 0, 4, W, H);
        zoom.Drag(-100, -40, W, H);
        // Twice the box: the shift doubles, (-200, -80), inside the new bounds 400 - 976.5625 and 200 - 488.28125.
        zoom.Resize(W, H, 2 * W, 2 * H);
        Assert.Equal((2.44140625, -200.0, -80.0), (zoom.Scale, zoom.ShiftX, zoom.ShiftY));
    }

    [Fact]
    public void EveryChangeIsAnnounced()
    {
        var zoom = new PreviewZoom();
        int changes = 0;
        zoom.Changed += () => changes++;
        zoom.Wheel(100, 50, 1, W, H);
        zoom.Drag(-10, 0, W, H);
        zoom.Reset();
        Assert.Equal(3, changes);
    }
}
