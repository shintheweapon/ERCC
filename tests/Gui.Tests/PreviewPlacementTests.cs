using System.Windows;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Where the lit preview goes (5c part 5 follow-up, no window): beside the main window inside the work area of the main
/// window's own screen. The work area is this machine's main screen as WPF reads it (1707 × 920 DIPs), and each expected
/// place is worked out here from the rectangles. The last case is the hand run's: a main window near the screen's right
/// edge, where the window used to land half on the next screen.
/// </summary>
public sealed class PreviewPlacementTests
{
    static readonly Rect Work = new(0, 0, 1707, 920);
    static readonly Size Preview = new(420, 700);

    [Fact]
    public void WithRoomOnTheRightItGoesThere() =>
        // The main window ends at 40 + 800 = 840; 840 + 420 = 1260 fits.
        Assert.Equal(new Rect(840, 40, 420, 700), PreviewPlacement.Beside(new Rect(40, 40, 800, 600), Preview, Work));

    [Fact]
    public void WithRoomOnlyOnTheLeftItGoesThere() =>
        // Right: 1600 + 420 = 2020 > 1707. Left: 1000 - 420 = 580 >= 0.
        Assert.Equal(new Rect(580, 40, 420, 700), PreviewPlacement.Beside(new Rect(1000, 40, 600, 600), Preview, Work));

    [Fact]
    public void WithRoomOnNeitherSideItGoesOverTheMainWindowsRightSide() =>
        // Right: 1600 + 420 > 1707; left: 100 - 420 < 0. Over the right side: 1600 - 420 = 1180.
        Assert.Equal(new Rect(1180, 40, 420, 700), PreviewPlacement.Beside(new Rect(100, 40, 1500, 600), Preview, Work));

    [Fact]
    public void AMainWindowPartlyOffItsScreenStillGivesAPlaceInside() =>
        // Right of it: 400 fits; its top, -50, is moved down to the work area's top.
        Assert.Equal(new Rect(400, 0, 420, 700), PreviewPlacement.Beside(new Rect(-200, -50, 600, 400), Preview, Work));

    [Fact]
    public void AWindowThatWouldRunOffTheBottomMovesUp() =>
        // Top 500 + 700 = 1200 > 920, so the top is 920 - 700 = 220.
        Assert.Equal(new Rect(840, 220, 420, 700), PreviewPlacement.Beside(new Rect(40, 500, 800, 400), Preview, Work));

    [Fact]
    public void APreviewTallerThanTheWorkAreaIsCutToIt() =>
        Assert.Equal(new Rect(840, 0, 420, 920), PreviewPlacement.Beside(new Rect(40, 300, 800, 600), new Size(420, 1000), Work));

    [Fact]
    public void NearTheScreensRightEdgeItStaysOnThatScreen()
    {
        // The hand run's case: the main window ends at 1700, 7 DIPs from the edge; to its left: 900 - 420 = 480.
        var place = PreviewPlacement.Beside(new Rect(900, 100, 800, 600), Preview, Work);
        Assert.Equal(new Rect(480, 100, 420, 700), place);
        Assert.True(Work.Contains(place), $"{place} is not inside the work area");
    }
}
