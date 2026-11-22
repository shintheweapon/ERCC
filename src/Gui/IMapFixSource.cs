using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Gui;

/// <summary>Reads map headers, fixes maps and saves images as DDS files away from the window's thread. Tests give their own.</summary>
interface IMapFixSource
{
    /// <summary>Each request's headers (<see cref="MapHeaders.Read"/>), in order; null for one whose header can't be read.</summary>
    Task<IReadOnlyList<MapHeaders?>> HeadersAsync(IReadOnlyList<MapFixRequest> requests);

    /// <summary>
    /// Fixes the maps in order, with backups: every file's report (a pair's image first). <paramref name="progress"/>
    /// gets the number of requests done. Cancel stops between maps (a map is never stopped halfway) and the reports so
    /// far are returned.
    /// </summary>
    Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<MapFixRequest> requests, IProgress<int> progress, CancellationToken token);

    /// <summary>Each image's size from its header (<see cref="ImageChannels.SizeOf"/>), in order; null when it can't be read.</summary>
    Task<IReadOnlyList<(int Width, int Height)?>> SizesAsync(IReadOnlyList<string> images);

    /// <summary>
    /// Saves the images as DDS files in order (<see cref="MapToDds.Save"/>), one report each. Cancel stops between images
    /// and the reports so far are returned.
    /// </summary>
    Task<IReadOnlyList<FileFixReport>> SaveAsync(IReadOnlyList<ToDdsRequest> requests, IProgress<int> progress, CancellationToken token);
}

/// <summary>
/// Fixes maps with Core's <see cref="MapFixRunner"/>, and saves images with <see cref="MapToDds"/>, on the disk, on a
/// worker thread, with texconv and the output format from the settings in force when each run starts (as
/// <see cref="MapResultSource"/> checks them). Without texconv each file is reported as not fixed or not saved
/// (<see cref="NoTexconv"/>). <paramref name="make"/> builds texconv instead of the real process (tests).
/// </summary>
sealed class DiskMapFixes(Func<AppSettings> settings, Func<string, TexconvTimes, ITexconv>? make = null) : IMapFixSource
{
    /// <summary>The kind a file gets when texconv isn't there at fix time; the window words it (<c>gui.mapfix.no_texconv</c>).</summary>
    public const string NoTexconv = "no_texconv";

    public Task<IReadOnlyList<MapHeaders?>> HeadersAsync(IReadOnlyList<MapFixRequest> requests) =>
        Task.Run<IReadOnlyList<MapHeaders?>>(() => requests.Select(MapHeaders.Read).ToList());

    public Task<IReadOnlyList<(int Width, int Height)?>> SizesAsync(IReadOnlyList<string> images) =>
        Task.Run<IReadOnlyList<(int Width, int Height)?>>(() => images.Select(ImageChannels.SizeOf).ToList());

    public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<MapFixRequest> requests, IProgress<int> progress, CancellationToken token) =>
        // One runner for the whole click, so every backup of it shares one time.
        Run(requests.Select(r => r.Path).ToList(), progress, token, (texconv, now) =>
        {
            var runner = new MapFixRunner(new DiskFileSystem(), texconv, DateTime.Now);
            return i => runner.FixFile(requests[i], now.MapWrite);
        });

    public Task<IReadOnlyList<FileFixReport>> SaveAsync(IReadOnlyList<ToDdsRequest> requests, IProgress<int> progress, CancellationToken token) =>
        Run(requests.Select(r => r.Path).ToList(), progress, token, (texconv, now) =>
        {
            var saver = new MapToDds(new DiskFileSystem(), texconv, DateTime.Now);
            return i => new[] { saver.Save(requests[i], now.MapWrite) };
        });

    /// <summary>
    /// One run over the files in order, with the settings in force when it starts: texconv found once, the work made
    /// once (so a run's backups share one time), Cancel checked between files.
    /// </summary>
    Task<IReadOnlyList<FileFixReport>> Run(IReadOnlyList<string> paths, IProgress<int> progress, CancellationToken token,
        Func<ITexconv, AppSettings, Func<int, IReadOnlyList<FileFixReport>>> work)
    {
        var now = settings();
        return Task.Run<IReadOnlyList<FileFixReport>>(() =>
        {
            var (texconv, _) = TexconvProcess.At(now.TexconvPath, now.TexconvTimes, make);
            if (texconv == null)
                return paths.Select(p => new FileFixReport(p, FileFixStatus.Refused, NoTexconv, null,
                    Array.Empty<Core.Fixes.MeshFixOutcome>(), null, null, Array.Empty<string>())).ToList();
            var one = work(texconv, now);
            var reports = new List<FileFixReport>();
            for (int i = 0; i < paths.Count && !token.IsCancellationRequested; i++)
            {
                reports.AddRange(one(i));
                progress.Report(i + 1);
            }
            return reports;
        });
    }
}
