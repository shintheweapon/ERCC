using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// Every check's rows for one map read, all at mesh 0: layout, DDS format, looks like a normal map; the format row alone
/// when the format isn't supported (signed), since nothing was decoded.
/// </summary>
public static class MapChecks
{
    public static IReadOnlyList<CheckResult> Run(MapRead read)
    {
        var format = DdsFormatCheck.Run(read);
        if (read.Pixels is null)
            return new[] { format };
        return new[] { LayoutCheck.Run(read.FileName, LayoutTest.TestMap(read.Pixels)), format, NormalLikeCheck.Run(read.FileName, read.Pixels) };
    }
}
