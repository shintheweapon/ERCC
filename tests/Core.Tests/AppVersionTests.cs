using ERConventionChecker.Core.Diagnostics;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4b: the app version comes from one file (src/Directory.Build.props) and is read in one place
/// (<see cref="AppVersion"/>), for the window title and the crash log.
/// </summary>
public class AppVersionTests
{
    [Fact]
    public void TheShortVersionIsTheSetOneWithoutTheCommit()
    {
        var assembly = typeof(AppVersion).Assembly.GetName().Version!;
        Assert.Equal($"{assembly.Major}.{assembly.Minor}.{assembly.Build}", AppVersion.Short);
        Assert.DoesNotContain("+", AppVersion.Short);
        // 1.0.0 is the SDK's default: it means no version was set.
        Assert.NotEqual("1.0.0", AppVersion.Short);
        Assert.StartsWith(AppVersion.Short, AppVersion.Full);
    }

    [Fact]
    public void TheCrashLogNamesTheFullVersion()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"ercc_version_log_{Guid.NewGuid():N}");
        try
        {
            var written = new CrashLog(folder).Write("check", "A.flver", new InvalidOperationException("x"));
            Assert.Contains($"Version: {AppVersion.Full}", File.ReadAllText(written.Path!));
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }
}
