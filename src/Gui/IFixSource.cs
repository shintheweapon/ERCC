using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Gui;

/// <summary>Previews and fixes files away from the window's thread. Tests give their own.</summary>
interface IFixSource
{
    /// <summary>
    /// What each file's fixes would do, in the order given, with nothing written. <paramref name="progress"/> gets the
    /// number of files done; a cancelled preview throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<IReadOnlyList<FileFixReport>> PreviewAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token);

    /// <summary>
    /// Fixes the files in order, with backups. A cancelled run stops between files and returns the reports so far.
    /// </summary>
    Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token);
}

/// <summary>Previews and fixes with Core's <see cref="FixRunner"/> on the disk, on a worker thread.</summary>
sealed class FlverFixSource : IFixSource
{
    public Task<IReadOnlyList<FileFixReport>> PreviewAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
        Task.Run<IReadOnlyList<FileFixReport>>(() =>
        {
            var runner = new FixRunner(new DiskFileSystem(), DateTime.Now);
            var reports = new List<FileFixReport>(requests.Count);
            foreach (var request in requests)
            {
                token.ThrowIfCancellationRequested();
                reports.Add(runner.Preview(request, options));
                progress.Report(reports.Count);
            }
            return reports;
        }, token);

    public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
        // One runner for the whole click, so every backup of it shares one time.
        Task.Run(() => new FixRunner(new DiskFileSystem(), DateTime.Now).FixAll(requests, options, progress, token));
}
