using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Gui;

/// <summary>Checks files away from the window's thread. Tests and the screenshot harness give their own.</summary>
interface IResultSource
{
    /// <summary>
    /// Every file's outcome, in the order given. <paramref name="progress"/> gets the number of files checked so far;
    /// a cancelled run throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token);
}

/// <summary>
/// Checks normal maps with Core, one after another, on a worker thread, as <see cref="FlverResultSource"/> checks FLVER
/// files: texconv is found from the settings in force when each run starts (<see cref="Core.Maps.TexconvProcess.At"/>,
/// as ercc finds it); without it each map's outcome says why. <paramref name="make"/> builds texconv instead of the real
/// process (tests).
/// </summary>
sealed class MapResultSource(Func<Core.Settings.AppSettings> settings, Func<string, Core.Maps.TexconvTimes, Core.Maps.ITexconv>? make = null) : IResultSource
{
    public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token)
    {
        var now = settings();
        return Task.Run<IReadOnlyList<ResultsJson.FileOutcome>>(() =>
        {
            var (texconv, noTexconv) = Core.Maps.TexconvProcess.At(now.TexconvPath, now.TexconvTimes, make);
            var outcomes = new List<ResultsJson.FileOutcome>(files.Count);
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                outcomes.Add(Core.Maps.MapFiles.Check(file, texconv, noTexconv));
                progress.Report(outcomes.Count);
            }
            return outcomes;
        }, token);
    }
}

/// <summary>Checks the files with Core, one after another, on a worker thread.</summary>
sealed class FlverResultSource : IResultSource
{
    public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token) =>
        Task.Run<IReadOnlyList<ResultsJson.FileOutcome>>(() =>
        {
            var outcomes = new List<ResultsJson.FileOutcome>(files.Count);
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                outcomes.Add(FileDiscovery.Check(file));
                progress.Report(outcomes.Count);
            }
            return outcomes;
        }, token);
}
