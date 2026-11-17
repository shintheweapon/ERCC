using System.Globalization;
using System.Windows;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Gui;

/// <summary>Starts the window with the saved settings. Each window sets its own theme (see <see cref="Theme"/>).</summary>
internal partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string path = AppSettings.DefaultPath;
        var window = new MainWindow(new FlverResultSource(), AppSettings.Load(path), path, CultureInfo.CurrentUICulture, SystemLook.Read);
        MainWindow = window;
        window.Show();
    }
}
