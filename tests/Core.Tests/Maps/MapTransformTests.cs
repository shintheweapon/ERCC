using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b: the layout fixes.</summary>
public class MapTransformTests
{
    /// <summary>A map of three levels: each level the synthetic height field's map at that size, blue and alpha patterned.</summary>
    internal static MapImage Image(string layout, int width, int height, int bits, int levels = 3) =>
        new(Enumerable.Range(0, levels).Select(level =>
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            var map = Synthetic.Map(layout, w, h, bits);
            int scale = bits == 8 ? 257 : 1;
            return new MapLevel(w, h, map.Red, map.Green,
                Enumerable.Range(0, w * h).Select(i => (ushort)(i % 256 * scale)).ToArray(),
                Enumerable.Range(0, w * h).Select(i => (ushort)((255 - i % 200) * scale)).ToArray());
        }).ToList());

    static MapPixels Top(MapImage image) => new(image.Width, image.Height, image.Levels[0].Red, image.Levels[0].Green);

    static void Same(MapImage expected, MapImage actual)
    {
        Assert.Equal(expected.Levels.Count, actual.Levels.Count);
        for (int i = 0; i < expected.Levels.Count; i++)
        {
            var (e, a) = (expected.Levels[i], actual.Levels[i]);
            Assert.Equal((e.Width, e.Height), (a.Width, a.Height));
            Assert.Equal(e.Red, a.Red);
            Assert.Equal(e.Green, a.Green);
            Assert.Equal(e.Blue, a.Blue);
            Assert.Equal(e.Alpha, a.Alpha);
        }
    }

    static MapImage Hand() => new(new[] { new MapLevel(2, 1, new ushort[] { 0, 1000 }, new ushort[] { 257, 65535 }, new ushort[] { 7, 8 }, new ushort[] { 9, 10 }) });

    [Fact]
    public void InvertGreenTakesEachGreenFrom65535()
    {
        var level = MapTransform.InvertGreen(Hand()).Levels[0];
        Assert.Equal(new ushort[] { 0, 1000 }, level.Red);
        Assert.Equal(new ushort[] { 65278, 0 }, level.Green);
        Assert.Equal(new ushort[] { 7, 8 }, level.Blue);
        Assert.Equal(new ushort[] { 9, 10 }, level.Alpha);
    }

    [Fact]
    public void SwapExchangesRedAndGreen()
    {
        var level = MapTransform.Swap(Hand()).Levels[0];
        Assert.Equal(new ushort[] { 257, 65535 }, level.Red);
        Assert.Equal(new ushort[] { 0, 1000 }, level.Green);
        Assert.Equal(new ushort[] { 7, 8 }, level.Blue);
    }

    [Fact]
    public void TheInputIsNotChanged()
    {
        var image = Hand();
        MapTransform.Undo("swapped-", image);
        Same(Hand(), image);
    }

    /// <summary>
    /// Each wrong layout made from a DirectX map (green inverted; swapped; turned 90 degrees, (a, b) to (b, -a)) reads as
    /// that layout, and its fix gives the DirectX map back bit for bit, which reads DirectX.
    /// </summary>
    [Theory]
    [InlineData("directx-", 8)]
    [InlineData("swapped+", 8)]
    [InlineData("swapped-", 8)]
    [InlineData("directx-", 16)]
    [InlineData("swapped+", 16)]
    [InlineData("swapped-", 16)]
    public void EachFixUndoesItsLayoutBitForBit(string outcome, int bits)
    {
        var directx = Image("directx+", 512, 256, bits);
        var wrong = outcome switch
        {
            "directx-" => MapTransform.InvertGreen(directx),
            "swapped+" => MapTransform.Swap(directx),
            _ => MapTransform.InvertGreen(MapTransform.Swap(directx)),
        };
        Assert.Equal(outcome, LayoutTest.TestMap(Top(wrong)).Outcome);
        var fixedMap = MapTransform.Undo(outcome, wrong);
        Same(directx, fixedMap);
        Assert.Equal("directx+", LayoutTest.TestMap(Top(fixedMap)).Outcome);
    }

    /// <summary>The limit: both channels inverted (a 180 degree turn) still reads DirectX, so no fix is offered for it.</summary>
    [Fact]
    public void ATurnOf180DegreesReadsDirectX()
    {
        var turned = MapTransform.InvertGreen(Image("directx+", 512, 256, 8));
        turned = new MapImage(turned.Levels.Select(l => l with { Red = l.Red.Select(v => (ushort)(65535 - v)).ToArray() }).ToList());
        Assert.Equal("directx+", LayoutTest.TestMap(Top(turned)).Outcome);
    }

    [Theory]
    [InlineData("directx+")]
    [InlineData("untestable")]
    [InlineData("")]
    public void AnOutcomeNoFixUndoesIsRefused(string outcome) =>
        Assert.Throws<ArgumentException>(() => MapTransform.Undo(outcome, Hand()));

    [Fact]
    public void TheFixableOutcomesAreTheLayoutTestsWrongOnes() =>
        Assert.Equal(LayoutTest.Outcomes.Where(o => o != "directx+"), MapTransform.Fixable);
}
