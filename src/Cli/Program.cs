// ercc: the ER Convention Checker command line (see CliApp).
using System.Globalization;
using System.Text;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Settings;

Console.OutputEncoding = Encoding.UTF8;
try
{
    return CliApp.Run(args, Console.Out, Console.Error, CultureInfo.CurrentUICulture, AppSettings.Load(AppSettings.DefaultPath));
}
catch (Exception e) when (Guard.IsUnexpected(e))
{
    // The last guard, for anything that escapes CliApp.Run's own (for example while the settings are read).
    var written = new CrashLog(CrashLog.DefaultFolder).Write("ercc", null, e);
    Console.Error.WriteLine($"ercc stopped: something went wrong ({e.Message}). {written.Path ?? written.Failure}");
    return CliApp.Error;
}
