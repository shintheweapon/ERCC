using ERConventionChecker.Tests.Regression;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4c6: the regression reports all reach the ERCC_REPORT file. The first report of a run replaces the file;
/// later ones, from tests running in parallel too, are added after it.
/// </summary>
public sealed class RegressionReportTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_report_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void TwoReportsInARunAreBothKeptInOrder()
    {
        string path = Path.Combine(folder, "report.txt");
        RegressionReport.Write(path, "First regression: one.\n");
        RegressionReport.Write(path, "Second regression: two.");
        Assert.Equal(new[] { "First regression: one.", "Second regression: two." }, File.ReadAllLines(path));
    }

    [Fact]
    public void TheFirstReportOfARunReplacesAFileFromAnEarlierRun()
    {
        string path = Path.Combine(folder, "earlier.txt");
        File.WriteAllText(path, "An earlier run's report.\n");
        RegressionReport.Write(path, "This run's report.\n");
        Assert.Equal(new[] { "This run's report." }, File.ReadAllLines(path));
    }

    [Fact]
    public void ReportsWrittenAtOnceFromManyThreadsAreAllKeptWhole()
    {
        string path = Path.Combine(folder, "parallel.txt");
        // An exception on a thread of its own would end the test process, so each thread keeps what it met.
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        var threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            try
            {
                for (int i = 0; i < 25; i++)
                    RegressionReport.Write(path, $"Report {t:D2}-{i:D2}: one line.\n");
            }
            catch (Exception e)
            {
                errors.Add(e);
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.True(errors.IsEmpty, string.Join("\n", errors.Select(e => $"{e.GetType().Name}: {e.Message}").Distinct()));
        var lines = File.ReadAllLines(path);
        var expected = Enumerable.Range(0, 8).SelectMany(t => Enumerable.Range(0, 25).Select(i => $"Report {t:D2}-{i:D2}: one line.")).ToHashSet();
        Assert.Equal(200, lines.Length);
        Assert.True(expected.SetEquals(lines), "every report, each whole on its own line");
    }
}
