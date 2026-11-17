using System.IO;
using System.Globalization;
using System.Windows;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>The main window's check run: in the background, with a status line and a Cancel button.</summary>
internal partial class MainWindow
{
    // One outcome per checked file, by full path; checking a file again replaces its outcome.
    readonly List<(string Path, ResultsJson.FileOutcome Outcome)> checkedFiles = new();
    CancellationTokenSource? running;
    Func<CultureInfo, string>? statusText;

    /// <summary>Whether a check is running.</summary>
    internal bool IsChecking => running != null;

    /// <summary>
    /// Checks the .flver files named or found under the folders named, and adds them to the list. Other files are
    /// left out. While a check runs, a new one isn't started.
    /// </summary>
    internal async Task CheckAsync(IEnumerable<string> inputs)
    {
        if (running != null)
            return;
        var named = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        var files = (await Task.Run(() => FileDiscovery.FlverFiles(named)))
            .Where(p => p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0)
        {
            SetStatus(c => Strings.Get("cli.no_files", c));
            return;
        }
        running = new CancellationTokenSource();
        var token = running.Token;
        CancelButton.Visibility = Visibility.Visible;
        SetStatus(c => Checked(c, 0, files.Count));
        var progress = new Progress<int>(done =>
        {
            if (running != null && !token.IsCancellationRequested)
                SetStatus(c => Checked(c, done, files.Count));
        });
        try
        {
            var outcomes = await source.CheckAsync(files, progress, token);
            Merge(files, outcomes);
            rows.Show(checkedFiles.Select(f => f.Outcome));
            ResultGrid.ItemsSource = rows.Items;
            SetStatus(Summary);
        }
        catch (OperationCanceledException)
        {
            SetStatus(c => Strings.Get("gui.status.cancelled", c));
        }
        finally
        {
            running.Dispose();
            running = null;
            CancelButton.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Stops the running check; the list keeps what it showed before.</summary>
    internal void CancelCheck() => running?.Cancel();

    void Merge(IReadOnlyList<string> files, IReadOnlyList<ResultsJson.FileOutcome> outcomes)
    {
        for (int i = 0; i < files.Count; i++)
        {
            string path = Path.GetFullPath(files[i]);
            int at = checkedFiles.FindIndex(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
                checkedFiles[at] = (path, outcomes[i]);
            else
                checkedFiles.Add((path, outcomes[i]));
        }
    }

    static string Checked(CultureInfo c, int done, int files) =>
        Strings.Fill(Strings.Get("gui.status.checking", c), new Dictionary<string, object> { ["done"] = (double)done, ["files"] = (double)files });

    string Summary(CultureInfo c)
    {
        var all = checkedFiles.SelectMany(f => f.Outcome.Results).ToList();
        return Strings.Fill(Strings.Get("cli.summary", c), new Dictionary<string, object>
        {
            ["files"] = (double)checkedFiles.Count,
            ["pass"] = (double)all.Count(r => r.Verdict == Verdict.Pass),
            ["fail"] = (double)all.Count(r => r.Verdict == Verdict.Fail),
            ["inconclusive"] = (double)all.Count(r => r.Verdict == Verdict.Inconclusive),
            ["errors"] = (double)checkedFiles.Count(f => f.Outcome.ReadError != null),
        });
    }

    void SetStatus(Func<CultureInfo, string> text)
    {
        statusText = text;
        ShowStatus();
    }

    void ShowStatus() => StatusLine.Text = statusText?.Invoke(culture) ?? "";
}
