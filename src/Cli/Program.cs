// ercc: the ER Convention Checker command line (see CliApp).
using System.Globalization;
using System.Text;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;

Console.OutputEncoding = Encoding.UTF8;
try
{
    var settings = AppSettings.Load(AppSettings.DefaultPath);
    // The memory limit first, before any file is read: --memory-limit, or else the saved setting.
    var (others, gb, bad) = CliApp.TakeMemoryLimit(args);
    if (bad)
        return CliApp.Usage(Console.Error, Text.ForSetting(settings.Language, CultureInfo.CurrentUICulture));
    MemoryLimit.Apply(gb ?? settings.MemoryLimitGb);
    return CliApp.Run(others, Console.Out, Console.Error, CultureInfo.CurrentUICulture, settings);
}
catch (Exception e) when (Guard.IsUnexpected(e))
{
    // The last guard, for anything that escapes CliApp.Run's own (for example while the settings are read).
    var written = new CrashLog(CrashLog.DefaultFolder).Write("ercc", null, e);
    Console.Error.WriteLine($"ercc stopped: something went wrong ({e.Message}). {written.Path ?? written.Failure}");
    return CliApp.Error;
}
