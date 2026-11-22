using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Core.Maps;

/// <summary>A yes a map fix may need before it is made.</summary>
public enum MapYes
{
    /// <summary>The layout fix confirmed; for a DDS without its source, fixing the DDS by itself.</summary>
    Layout,
    /// <summary>A map that may not be a normal map, fixed anyway.</summary>
    NotNormal,
    /// <summary>For a DDS and source that differ (or may differ), which one to use.</summary>
    Choice,
    /// <summary>A 16-bit RGB image written back with a solid alpha channel added.</summary>
    Alpha,
}

/// <summary>
/// What the runner will do with a map fix request, known before any texconv call: whether it writes, has nothing to
/// change, or refuses (and why); the yeses still missing that stand between the request and a write; the warnings; and,
/// for a pair, how the DDS and its source differ.
/// </summary>
public sealed record MapForecast(FileFixStatus Status, string? Kind, IReadOnlySet<MapYes> Needs, MapWarnings Warnings, MapDifference? Differences);

/// <summary>
/// Forecasts <see cref="MapFixRunner"/> from a request and the files' headers, following its <c>Prepare</c> step by
/// step, so the window's dialog and the warnings (<see cref="MapFixWarnings"/>) follow one rule. A source image whose
/// size its header doesn't give counts as one that may differ, so the choice is asked. What only texconv can show (a
/// time-out, a failed call, a failed verify, a changed or locked file) is not forecast. A test holds the forecast to the
/// runner on every route.
/// </summary>
public static class MapFixForecast
{
    /// <summary>The forecast for a request as it stands.</summary>
    public static MapForecast Of(MapFixRequest request, MapWriteOptions options, MapHeaders headers)
    {
        var now = Route(request, headers);
        var needs = new HashSet<MapYes>();
        var all = WithYeses(request, Enum.GetValues<MapYes>());
        if (Route(all, headers).Status == FileFixStatus.WouldWrite)
            foreach (var yes in Enum.GetValues<MapYes>().Where(y => !Given(request, y)))
                if (Route(WithYeses(request, Enum.GetValues<MapYes>().Where(y => y != yes)), headers).Status != FileFixStatus.WouldWrite)
                    needs.Add(yes);
        var warnings = new MapWarnings(now.DdsAlone, now.Encodes && options.Format == MapWriteOptions.Bc7 && MapFixWarnings.Large(headers.Dds));
        return new(now.Status, now.Kind, needs, warnings, Difference(request, headers));
    }

    /// <summary>Whether the request already carries a yes.</summary>
    public static bool Given(MapFixRequest request, MapYes yes) => yes switch
    {
        MapYes.Layout => request.ConfirmLayout && request.DdsOnly,
        MapYes.NotNormal => request.ConfirmNotNormal,
        MapYes.Choice => request.Use != MapSourceChoice.Ask,
        _ => request.AcceptAlpha,
    };

    /// <summary>The request with these yeses given (the choice as the source image); the others as they were.</summary>
    public static MapFixRequest WithYeses(MapFixRequest request, IEnumerable<MapYes> yeses)
    {
        foreach (var yes in yeses)
            request = yes switch
            {
                MapYes.Layout => request with { ConfirmLayout = true, DdsOnly = true },
                MapYes.NotNormal => request with { ConfirmNotNormal = true },
                MapYes.Choice => request.Use == MapSourceChoice.Ask ? request with { Use = MapSourceChoice.Source } : request,
                _ => request with { AcceptAlpha = true },
            };
        return request;
    }

    /// <summary>How a pair differs, from the rows and headers; null without a source image.</summary>
    static MapDifference? Difference(MapFixRequest request, MapHeaders headers) =>
        request.Source == null ? null
            : MapSourceCompare.Of(MapFixRunner.Row(request.Results, LayoutCheck.Id), MapFixRunner.Row(request.Source.Results, LayoutCheck.Id), headers.Dds, headers.SourceSize);

    static bool NormalLike(IReadOnlyList<CheckResult> rows) => MapFixRunner.Row(rows, NormalLikeCheck.Id) is not { Verdict: not Verdict.Pass };

    /// <summary>
    /// The runner's route, step by step as <c>MapFixRunner.Prepare</c> takes it: the status and refusal kind, whether it
    /// fixes a DDS's layout by itself, and whether it writes the DDS again (decoded and encoded, not only relabelled).
    /// </summary>
    internal static (FileFixStatus Status, string? Kind, bool DdsAlone, bool Encodes) Route(MapFixRequest request, MapHeaders headers)
    {
        (FileFixStatus, string?, bool, bool) Refused(string kind) => (FileFixStatus.Refused, kind, false, false);
        (FileFixStatus, string?, bool, bool) Nothing = (FileFixStatus.NothingToChange, null, false, false);
        var source = request.Source;
        if (source != null && (string.Equals(Path.GetFullPath(source.Path), Path.GetFullPath(request.Path), StringComparison.OrdinalIgnoreCase)
            || !MapFixRunner.IsImage(source.Path) || MapFixRunner.IsImage(request.Path)))
            return Refused(FixKinds.BadSource);
        if (MapFixRunner.IsImage(request.Path))
        {
            if (!request.Chosen.Contains(LayoutCheck.Id) || MapFixChoice.Outcome(MapFixRunner.Row(request.Results, LayoutCheck.Id)?.DetailKey ?? "") is not { } outcome
                || !MapTransform.Fixable.Contains(outcome))
                return Nothing;
            if (!request.ConfirmNotNormal && !NormalLike(request.Results))
                return Refused(FixKinds.NotNormal);
            var (kind, _, format) = MapFixRunner.ImageWrite(headers.OwnChannels, request.AcceptAlpha);
            return format == null ? Refused(kind!) : (FileFixStatus.WouldWrite, null, false, false);
        }
        if (source != null && request.Use != MapSourceChoice.Dds)
        {
            var imageLayout = MapFixRunner.Row(source.Results, LayoutCheck.Id);
            // A size the image's header doesn't give may differ: the runner reads it through texconv.
            bool differ = MapSourceCompare.Of(MapFixRunner.Row(request.Results, LayoutCheck.Id), imageLayout, headers.Dds, headers.SourceSize).Any;
            if (differ && request.Use == MapSourceChoice.Ask)
                return Refused(FixKinds.SourceDiffers);
            bool imageNeedsFix = imageLayout != null && MapFixChoice.IsFixable(imageLayout);
            if (!imageNeedsFix && !differ)
            {
                // The image is right as it is: the DDS is relabelled at most.
                if (!request.Chosen.Contains(DdsFormatCheck.Id))
                    return Nothing;
                if (!request.ConfirmNotNormal && !NormalLike(request.Results))
                    return Refused(FixKinds.NotNormal);
                return (FileFixStatus.WouldWrite, null, false, false);
            }
            if (!request.ConfirmNotNormal && !NormalLike(source.Results))
                return Refused(FixKinds.NotNormal);
            if (imageNeedsFix)
            {
                if (!request.ConfirmLayout)
                    return Refused(FixKinds.LayoutUnconfirmed);
                var (kind, _, format) = MapFixRunner.ImageWrite(headers.SourceChannels, request.AcceptAlpha);
                if (format == null)
                    return Refused(kind!);
            }
            return (FileFixStatus.WouldWrite, null, false, true);
        }
        // The DDS by itself: a layout fix decodes and writes it again; an sRGB fix alone only relabels it.
        bool layout = request.Chosen.Contains(LayoutCheck.Id), srgb = request.Chosen.Contains(DdsFormatCheck.Id);
        if (!layout && !srgb)
            return Nothing;
        if (layout && !request.DdsOnly && request.Use != MapSourceChoice.Dds)
            return Refused(FixKinds.NeedsSource);
        if (!request.ConfirmNotNormal && !NormalLike(request.Results))
            return Refused(FixKinds.NotNormal);
        return (FileFixStatus.WouldWrite, null, layout, layout);
    }
}
