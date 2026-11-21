using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Gui;

/// <summary>Reads map headers and fixes maps away from the window's thread. Tests give their own.</summary>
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
}

/// <summary>
/// Fixes maps with Core's <see cref="MapFixRunner"/> on the disk, on a worker thread, with texconv and the output format
/// from the settings in force when each run starts (as <see cref="MapResultSource"/> checks them). Without texconv each
/// map is reported as not fixed (<see cref="NoTexconv"/>). <paramref name="make"/> builds texconv instead of the real
/// process (tests).
/// </summary>
sealed class DiskMapFixes(Func<AppSettings> settings, Func<string, TexconvTimes, ITexconv>? make = null) : IMapFixSource
{
    /// <summary>The kind a map gets when texconv isn't there at fix time; the window words it (<c>gui.mapfix.no_texconv</c>).</summary>
    public const string NoTexconv = "no_texconv";

    public Task<IReadOnlyList<MapHeaders?>> HeadersAsync(IReadOnlyList<MapFixRequest> requests) =>
        Task.Run<IReadOnlyList<MapHeaders?>>(() => requests.Select(MapHeaders.Read).ToList());

    public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<MapFixRequest> requests, IProgress<int> progress, CancellationToken token)
    {
        var now = settings();
        return Task.Run<IReadOnlyList<FileFixReport>>(() =>
        {
            var (texconv, _) = TexconvProcess.At(now.TexconvPath, now.TexconvTimes, make);
            var reports = new List<FileFixReport>();
            if (texconv == null)
                return requests.Select(r => new FileFixReport(r.Path, FileFixStatus.Refused, NoTexconv, null,
                    Array.Empty<Core.Fixes.MeshFixOutcome>(), null, null, Array.Empty<string>())).ToList();
            // One runner for the whole click, so every backup of it shares one time.
            var runner = new MapFixRunner(new DiskFileSystem(), texconv, DateTime.Now);
            int done = 0;
            foreach (var request in requests)
            {
                if (token.IsCancellationRequested)
                    break;
                reports.AddRange(runner.FixFile(request, now.MapWrite));
                progress.Report(++done);
            }
            return reports;
        });
    }
}
