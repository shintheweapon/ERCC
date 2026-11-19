using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The main window's crash log: a run that fails unexpectedly, and files whose check or fix hit an unexpected error,
/// are logged and shown, and the window stays usable.
/// </summary>
internal partial class MainWindow
{
    ICrashLog? crashLog;

    /// <summary>Where the window's crash logs go. Tests give their own.</summary>
    internal ICrashLog CrashLog
    {
        get => crashLog ??= new CrashLog(settings.CrashLogFolder);
        set => crashLog = value;
    }

    /// <summary>A whole run (a check, a preview or a fix) failed unexpectedly: log it, say so, and say where the log is.</summary>
    void ShowCrash(string action, Exception error)
    {
        var written = CrashLog.Write(action, null, error);
        SetStatus(c => Strings.Get("gui.status.crash", c));
        ShowMessage(Strings.Fill(Strings.Get("gui.crash.window", culture), new Dictionary<string, object>
        {
            ["message"] = error.Message,
            ["details"] = Strings.LogDetails(written, culture),
        }));
    }

    /// <summary>Logs every checked file whose check hit an unexpected error, and lists them in one message.</summary>
    void ShowCrashedFiles(IEnumerable<(string Path, ResultsJson.FileOutcome Outcome)> files)
    {
        var lines = files.Where(f => f.Outcome.Error != null)
            .Select(f => Item(rows.LabelOf(f.Path), CrashLog.Write("check", f.Outcome.File, f.Outcome.Error!))).ToList();
        if (lines.Count > 0)
            ShowMessage(Strings.Fill(Strings.Get("gui.crash.files", culture), new Dictionary<string, object> { ["list"] = string.Join("\n", lines) }));
    }

    /// <summary>Logs a fix report's unexpected error; the details line for the not-fixed message, or null.</summary>
    string? CrashDetails(FileFixReport report) => report.Error is { } error
        ? Strings.LogDetails(CrashLog.Write("fix", System.IO.Path.GetFileName(report.Path), error), culture)
        : null;

    string Item(string file, LogWrite written) => Strings.Fill(Strings.Get("gui.fix.item", culture), new Dictionary<string, object>
    {
        ["check"] = file,
        ["text"] = Strings.LogDetails(written, culture),
    });
}
