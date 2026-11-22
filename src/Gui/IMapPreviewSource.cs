using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Gui;

/// <summary>Reads a map for the lit preview away from the window's thread. Tests give their own.</summary>
interface IMapPreviewSource
{
    /// <summary>The map at <paramref name="path"/> read and lit (<see cref="MapPreviews.Make"/>), after <paramref name="fixOutcome"/>'s fix too when given.</summary>
    Task<MapPreview> ReadAsync(string path, string? fixOutcome);
}

/// <summary>
/// Reads maps for the lit preview on a worker thread with Core's <see cref="MapPreviews"/>, with texconv found from the
/// settings in force at each read, as <see cref="MapResultSource"/> finds it for a check. <paramref name="make"/> builds
/// texconv instead of the real process (tests).
/// </summary>
sealed class DiskMapPreview(Func<AppSettings> settings, Func<string, TexconvTimes, ITexconv>? make = null) : IMapPreviewSource
{
    public Task<MapPreview> ReadAsync(string path, string? fixOutcome)
    {
        var now = settings();
        return Task.Run(() =>
        {
            var (texconv, noTexconv) = TexconvProcess.At(now.TexconvPath, now.TexconvTimes, make);
            return MapPreviews.Make(path, texconv, fixOutcome, noTexconv);
        });
    }
}
