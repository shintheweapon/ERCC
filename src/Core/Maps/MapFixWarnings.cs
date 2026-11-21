using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>Which warnings a map fix gets before it runs: the DDS warning, and the large-map warning.</summary>
public sealed record MapWarnings(bool DdsOnly, bool LargeBc7);

/// <summary>
/// What the headers of a map and its source image say, read before any texconv call: the DDS's size (an image's own
/// size when an image is named directly), an image named directly's channels, and the source image's channels and size.
/// </summary>
public sealed record MapHeaders((int Width, int Height) Dds, ImageChannelsInfo? SourceChannels = null, (int Width, int Height)? SourceSize = null)
{
    /// <summary>The channels of an image named directly (not a DDS's source).</summary>
    public ImageChannelsInfo? OwnChannels { get; init; }

    /// <summary>
    /// Reads the headers a request's files hold (moved from <c>ercc fix</c> in 5c part 4, so the window reads them the
    /// same way); null when the map's own header can't be read. The source image is read whole, since its header can
    /// sit anywhere in a TIF.
    /// </summary>
    public static MapHeaders? Read(MapFixRequest request)
    {
        try
        {
            if (MapFixRunner.IsImage(request.Path))
            {
                var bytes = File.ReadAllBytes(request.Path);
                return ImageChannels.Size(request.Path, bytes) is { } size
                    ? new MapHeaders(size) { OwnChannels = ImageChannels.Read(request.Path, bytes) }
                    : null;
            }
            using var stream = File.OpenRead(request.Path);
            var head = new byte[148];
            int got = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            var info = DdsHeader.Read(Path.GetFileName(request.Path), head[..got], stream.Length);
            if (request.Source == null)
                return new MapHeaders((info.Width, info.Height));
            var source = File.ReadAllBytes(request.Source.Path);
            return new MapHeaders((info.Width, info.Height), ImageChannels.Read(request.Source.Path, source), ImageChannels.Size(request.Source.Path, source));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Flver.FlverReadException)
        {
            return null;
        }
    }
}

/// <summary>
/// Decides, before any texconv call, which warnings apply to a map fix, so the command line's text and the window's
/// dialogs follow one rule:
/// <list type="bullet">
/// <item>the DDS warning, before a DDS's layout fix when the DDS is fixed by itself (DDS-only, or the DDS chosen over
/// its source);</item>
/// <item>the large-map warning, before a BC7 write of a DDS with a side over <see cref="LargeSide"/>.</item>
/// </list>
/// Neither applies when the runner would refuse the map from what is known before texconv runs. Both come from
/// <see cref="MapFixForecast"/>, which follows <see cref="MapFixRunner"/>'s routes; a test holds the two together.
/// </summary>
public static class MapFixWarnings
{
    /// <summary>The longest side a BC7 write takes without the large-map warning.</summary>
    public const int LargeSide = 2048;

    /// <summary>The warnings for a DDS fix, from the DDS's and its source's headers.</summary>
    public static MapWarnings Of(MapFixRequest request, MapWriteOptions options, MapHeaders headers) =>
        MapFixForecast.Of(request, options, headers).Warnings;

    /// <summary>The large-map warning for <c>ercc to-dds</c>: BC7, a side over <see cref="LargeSide"/>, and no refusal known before texconv.</summary>
    public static bool LargeBc7ToDds(ToDdsRequest request, MapWriteOptions options, (int Width, int Height) imageSize) =>
        options.Format == MapWriteOptions.Bc7 && Large(imageSize)
        && (request.ConfirmNotNormal || MapFixRunner.Row(request.Results, NormalLikeCheck.Id) is not { Verdict: not Verdict.Pass })
        && (request.ConfirmLayout || MapToDds.FixOf(request) == null);

    internal static bool Large((int Width, int Height) size) => Math.Max(size.Width, size.Height) > LargeSide;

    /// <summary>
    /// Which route the runner takes for a DDS, as far as the warnings need it: whether it fixes the DDS's layout by
    /// itself, and whether it writes the DDS again (decoded and encoded, not only relabelled). Both are false for an
    /// image named directly, and for every refusal known before texconv (<see cref="MapFixForecast"/>).
    /// </summary>
    internal static (bool DdsAlone, bool Encodes) Route(MapFixRequest request, MapHeaders headers)
    {
        var route = MapFixForecast.Route(request, headers);
        return (route.DdsAlone, route.Encodes);
    }
}
