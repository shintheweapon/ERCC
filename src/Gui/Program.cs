// ER Convention Checker, the window (see MainForm).
using System.Globalization;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Gui;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        string path = AppSettings.DefaultPath;
        Application.Run(new MainForm(new FlverResultSource(), AppSettings.Load(path), path, CultureInfo.CurrentUICulture));
    }
}
