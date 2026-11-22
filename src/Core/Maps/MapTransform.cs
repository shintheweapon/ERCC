namespace ERConventionChecker.Core.Maps;

/// <summary>
/// The layout fixes: each undoes one wrong layout the layout test reads (<see cref="LayoutTest.Outcomes"/>) on every
/// level, and leaves blue and alpha as they are. The input is never changed; channels a fix doesn't touch are shared
/// with the result.
/// </summary>
public static class MapTransform
{
    /// <summary>The layout test's outcomes that a fix undoes: green inverted, swapped, and swapped with green inverted.</summary>
    public static readonly IReadOnlyList<string> Fixable = new[] { "directx-", "swapped+", "swapped-" };

    /// <summary>Green inverted: g becomes 65535 - g (exact for values decoded from 8 bits, which are 257 x b).</summary>
    public static MapImage InvertGreen(MapImage image) =>
        new(image.Levels.Select(l => l with { Green = Array.ConvertAll(l.Green, g => (ushort)(65535 - g)) }).ToList());

    /// <summary>Red and green exchanged.</summary>
    public static MapImage Swap(MapImage image) =>
        new(image.Levels.Select(l => l with { Red = l.Green, Green = l.Red }).ToList());

    /// <summary>
    /// The fix for a layout test outcome: green inverted for <c>directx-</c>; exchanged for <c>swapped+</c>; for
    /// <c>swapped-</c>, green inverted and then exchanged, which undoes the 90 degree turn (a, b) to (b, -a).
    /// </summary>
    /// <exception cref="ArgumentException">For an outcome no fix undoes (<c>directx+</c> or an unknown one).</exception>
    public static MapImage Undo(string outcome, MapImage image) => outcome switch
    {
        "directx-" => InvertGreen(image),
        "swapped+" => Swap(image),
        "swapped-" => Swap(InvertGreen(image)),
        _ => throw new ArgumentException($"no fix undoes the layout test outcome \"{outcome}\"", nameof(outcome)),
    };
}
