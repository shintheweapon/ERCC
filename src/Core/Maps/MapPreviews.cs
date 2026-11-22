using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// One map read for the lit preview (phase 5c part 5): the hash of its bytes, its pictures lit as the game reads them
/// and, when asked for, after its layout fix; or why it can't be shown.
/// </summary>
/// <param name="ContentHash">The SHA-256 of the bytes read; null when the file couldn't be read.</param>
/// <param name="Width">The pictures' width, after <see cref="MapShading.Thumbnail"/>.</param>
/// <param name="Height">The pictures' height.</param>
/// <param name="AsIs">The map lit as the game reads it (<see cref="MapShading.Light"/>), one grey byte per pixel.</param>
/// <param name="AsFixed">The map after its layout fix, lit the same way; null when no fix was asked for.</param>
/// <param name="Unread">Why the map can't be read, as a check's outcome gives it; null when it was read.</param>
/// <param name="SignedFormat">The format of a signed DDS, which isn't decoded (as the checks leave it); null otherwise.</param>
public sealed record MapPreview(string? ContentHash, int Width, int Height, byte[]? AsIs, byte[]? AsFixed,
    ResultsJson.FileOutcome? Unread, string? SignedFormat);

/// <summary>Reads a map for the lit preview, with the check's own read and guard.</summary>
public static class MapPreviews
{
    /// <summary>
    /// Reads the map at <paramref name="path"/> as the checks do (<see cref="MapSource.Read"/>, under the same guard as a
    /// check, so nothing about the file throws), shrinks it to <see cref="MapShading.ZoomSide"/> on its longer side
    /// (<see cref="MapShading.Thumbnail"/>; the zoom keeps that detail) and lights it; with a
    /// <paramref name="fixOutcome"/> from <see cref="MapTransform.Fixable"/>, also lights it after that fix. A null
    /// <paramref name="texconv"/> gives <see cref="Flver.ReadErrorKind.NoTexconv"/>.
    /// </summary>
    public static MapPreview Make(string path, ITexconv? texconv, string? fixOutcome, string noTexconv = MapFiles.NotSet)
    {
        if (fixOutcome != null && !MapTransform.Fixable.Contains(fixOutcome))
            throw new ArgumentException($"no fix undoes {fixOutcome}", nameof(fixOutcome));
        string name = Path.GetFileName(path);
        MapRead? read = null;
        var unread = Diagnostics.FileGuard.Guarded(name, null, () =>
        {
            if (texconv is null)
                throw new Flver.FlverReadException(name, Flver.ReadErrorKind.NoTexconv, noTexconv, null);
            read = MapSource.Read(path, texconv);
            return null;
        });
        if (unread != null || read is null)
            return new MapPreview(null, 0, 0, null, null, unread, null);
        if (read.Pixels is not { } pixels)
            return new MapPreview(read.ContentHash, 0, 0, null, null, null, read.Format);
        var small = MapShading.Thumbnail(pixels, MapShading.ZoomSide);
        var asFixed = fixOutcome != null ? MapShading.Light(MapShading.AsFixed(small, fixOutcome)) : null;
        return new MapPreview(read.ContentHash, small.Width, small.Height, MapShading.Light(small), asFixed, null, null);
    }
}
