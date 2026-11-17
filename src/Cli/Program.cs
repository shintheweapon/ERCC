// ercc: the ER Convention Checker command line (see CliApp).
using System.Globalization;
using System.Text;
using ERConventionChecker.Cli;

Console.OutputEncoding = Encoding.UTF8;
return CliApp.Run(args, Console.Out, Console.Error, CultureInfo.CurrentUICulture);
