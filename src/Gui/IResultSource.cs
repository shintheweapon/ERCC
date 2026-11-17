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
