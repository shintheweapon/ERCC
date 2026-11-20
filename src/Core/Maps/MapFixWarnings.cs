using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>Which warnings a map fix gets before it runs: the DDS warning, and the large-map warning.</summary>
public sealed record MapWarnings(bool DdsOnly, bool LargeBc7);

/// <summary>What the headers of a DDS and its source image say, read before any texconv call.</summary>
public sealed record MapHeaders((int Width, int Height) Dds, ImageChannelsInfo? SourceChannels = null, (int Width, int Height)? SourceSize = null);

/// <summary>
/// Decides, before any texconv call, which warnings apply to a map fix, so the command line's text and the window's
/// dialogs follow one rule:
/// <list type="bullet">
/// <item>the DDS warning, before a DDS's layout fix when the DDS is fixed by itself (DDS-only, or the DDS chosen over
/// its source);</item>
/// <item>the large-map warning, before a BC7 write of a DDS with a side over <see cref="LargeSide"/>.</item>
/// </list>
/// Neither applies when the runner would refuse the map from what is known before texconv runs (the headers, the rows,
/// the request's yeses). A failure only texconv can show (a time-out, a failed call, a verify failure) may still follow
/// a warning. The rule mirrors <see cref="MapFixRunner"/>'s routes; a test holds the two together.
/// </summary>
public static class MapFixWarnings
{
    /// <summary>The longest side a BC7 write takes without the large-map warning.</summary>
    public const int LargeSide = 2048;

    /// <summary>The warnings for a DDS fix, from the DDS's and its source's headers.</summary>
    public static MapWarnings Of(MapFixRequest request, MapWriteOptions options, MapHeaders headers)
    {
        var (alone, encodes) = Route(request, headers);
        return new(alone, encodes && options.Format == MapWriteOptions.Bc7 && Large(headers.Dds));
    }

    /// <summary>The large-map warning for <c>ercc to-dds</c>: BC7, a side over <see cref="LargeSide"/>, and no refusal known before texconv.</summary>
    public static bool LargeBc7ToDds(ToDdsRequest request, MapWriteOptions options, (int Width, int Height) imageSize) =>
        options.Format == MapWriteOptions.Bc7 && Large(imageSize)
        && (request.ConfirmNotNormal || NormalLike(request.Results))
        && (request.ConfirmLayout || MapToDds.FixOf(request) == null);

    static bool Large((int Width, int Height) size) => Math.Max(size.Width, size.Height) > LargeSide;

    static bool NormalLike(IReadOnlyList<CheckResult> rows) => MapFixRunner.Row(rows, NormalLikeCheck.Id) is not { Verdict: not Verdict.Pass };

    /// <summary>
    /// Which route the runner takes for a DDS, as far as the warnings need it: whether it fixes the DDS's layout by
    /// itself, and whether it writes the DDS again (decoded and encoded, not only relabelled). Both are false for an
    /// image named directly, and for every refusal known before texconv; this follows <see cref="MapFixRunner"/>'s
    /// <c>Prepare</c> step by step.
    /// </summary>
    internal static (bool DdsAlone, bool Encodes) Route(MapFixRequest request, MapHeaders headers)
    {
        var none = (false, false);
        if (MapFixRunner.IsImage(request.Path))
            return none;
        var source = request.Source;
        if (source != null && (string.Equals(Path.GetFullPath(source.Path), Path.GetFullPath(request.Path), StringComparison.OrdinalIgnoreCase)
            || !MapFixRunner.IsImage(source.Path)))
            return none;
        if (source != null && request.Use != MapSourceChoice.Dds)
        {
            var imageLayout = MapFixRunner.Row(source.Results, LayoutCheck.Id);
            bool differ = MapFixRunner.Row(request.Results, LayoutCheck.Id)?.DetailKey != imageLayout?.DetailKey
                || (headers.SourceSize is { } size && size != headers.Dds);
            if (differ && request.Use == MapSourceChoice.Ask)
                return none;
            bool imageNeedsFix = imageLayout != null && MapFixChoice.IsFixable(imageLayout);
            // The image is right and the two agree: the DDS is relabelled at most.
            if (!imageNeedsFix && !differ)
                return none;
            if (!request.ConfirmNotNormal && !NormalLike(source.Results))
                return none;
            if (imageNeedsFix && (!request.ConfirmLayout || MapFixRunner.ImageWrite(headers.SourceChannels, request.AcceptAlpha).Format == null))
                return none;
            return (false, true);
        }
        // The DDS by itself: a layout fix decodes and writes it again; an sRGB fix alone only relabels it.
        if (!request.Chosen.Contains(LayoutCheck.Id))
            return none;
        if (!request.DdsOnly && request.Use != MapSourceChoice.Dds)
            return none;
        if (!request.ConfirmNotNormal && !NormalLike(request.Results))
            return none;
        return (true, true);
    }
}
