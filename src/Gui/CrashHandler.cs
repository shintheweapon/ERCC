using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using ERConventionChecker.Core.Diagnostics;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// The window's last-resort handlers, for errors that escape every run's own guard. Each logs the error and shows a
/// short message with the log's path.
/// </summary>
static class CrashHandler
{
    /// <summary>
    /// Errors on the window's thread: logged, shown, and handled, so the window stays open. The dispatcher's own event
    /// is used, so a test can attach it without an <see cref="Application"/>.
    /// </summary>
    public static void AttachDispatcher(Dispatcher dispatcher, ICrashLog log, Func<CultureInfo> culture, Action<string> show) =>
        dispatcher.UnhandledException += (_, e) =>
        {
            if (!Guard.IsUnexpected(e.Exception))
                return;
            show(Message(log.Write("window", null, e.Exception), e.Exception, culture()));
            e.Handled = true;
        };

    /// <summary>
    /// Errors on other threads: an unhandled one is logged and shown, then the runtime ends the process; an unobserved
    /// task's is logged and marked observed.
    /// </summary>
    public static void AttachProcess(ICrashLog log, Func<CultureInfo> culture)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is not Exception error)
                return;
            var text = Message(log.Write("window", null, error), error, culture());
            MessageBox.Show(text, "ER Convention Checker", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Write("background task", null, e.Exception);
            e.SetObserved();
        };
    }

    static string Message(LogWrite written, Exception error, CultureInfo culture) =>
        Strings.Fill(Strings.Get("gui.crash.window", culture), new Dictionary<string, object>
        {
            ["message"] = error.Message,
            ["details"] = Strings.LogDetails(written, culture),
        });
}
