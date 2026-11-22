using System.Globalization;
using System.Windows;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Gui;

/// <summary>
/// Starts the window with the saved settings, and attaches the last-resort handlers (<see cref="CrashHandler"/>). Each
/// window sets its own theme (see <see cref="Theme"/>).
/// </summary>
internal partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string path = AppSettings.DefaultPath;
        var settings = AppSettings.Load(path);
        // Before any file is read, so one file can't take the computer's memory.
        MemoryLimit.Apply(settings.MemoryLimitGb);
        var log = new CrashLog(settings.CrashLogFolder);
        MainWindow? window = null;
        CultureInfo Culture() => window?.Culture ?? Text.ForSetting(settings.Language, CultureInfo.CurrentUICulture);
        CrashHandler.AttachProcess(log, Culture);
        window = new MainWindow(new FlverResultSource(), settings, path, CultureInfo.CurrentUICulture, SystemLook.Read) { CrashLog = log, ApplyMemoryLimit = MemoryLimit.Apply, PreviewOpensItself = true };
        CrashHandler.AttachDispatcher(Dispatcher, log, Culture, text => window.ShowMessage(text));
        MainWindow = window;
        window.Show();
    }
}
