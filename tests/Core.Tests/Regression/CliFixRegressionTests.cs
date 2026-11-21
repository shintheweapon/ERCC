using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Settings;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Regression;

/// <summary><c>ercc fix --dry-run</c> over every vanilla part (ERCC_PARTS): every file is reported, and none changes.</summary>
public class CliFixRegressionTests(ITestOutputHelper log)
{
    [RegressionFact]
    public void ADryRunOverEveryPartReportsEveryFileAndChangesNone()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        var found = FileDiscovery.FlverFiles(new[] { parts });
        static Dictionary<string, (long, DateTime)> Stamps(string folder) =>
            Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
                .ToDictionary(p => p, p => File.Exists(p) ? (new FileInfo(p).Length, File.GetLastWriteTimeUtc(p)) : (-1L, Directory.GetLastWriteTimeUtc(p)));
        var before = Stamps(parts);

        var output = new StringWriter();
        var error = new StringWriter();
        // The FLVER checks only: since phase 5b part 3, ercc fix also takes the folder's normal maps, which have their own regression.
        int code = CliApp.Run(new[] { "fix", parts, "--dry-run", "--select", "all", "--confirm-inconclusive", "--checks", "winding,tangent,w_rule,cloth_w,normal_w" },
            output, error, CultureInfo.GetCultureInfo("en-GB"), new AppSettings());
        var lines = output.ToString().Split(Environment.NewLine);

        // Each file's report starts with its name, unindented.
        var reported = lines.Where(l => l.EndsWith(".flver", StringComparison.OrdinalIgnoreCase) && !l.StartsWith(' ')).ToList();
        log.WriteLine($"{found.Count} files found, {reported.Count} reported, exit {code}; {lines.FirstOrDefault(l => l.Contains(" file(s): "))}");
        Assert.Equal(found.Select(Path.GetFileName), reported);
        // Counts are written with thousands separators, as Text.Fill writes them.
        static string N(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);
        Assert.Contains(lines, l => l == $"{N(found.Count)} file(s): {N(found.Count - 21)} would be fixed, 21 with nothing to change, 0 would not be fixed");
        Assert.Equal("", error.ToString());
        Assert.Equal(before, Stamps(parts));
    }
}
