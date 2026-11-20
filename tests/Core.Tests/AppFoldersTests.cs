using System.Diagnostics;
using System.Text;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Where the tool keeps its own files: by default the user's application data folders; with ERCC_SETTINGS_DIR set, that
/// folder, for the window and ercc alike, so tests and hand runs never touch the user's real settings or logs. The
/// expected folders are written out from Windows' own folders, not taken from the code under test.
/// </summary>
public sealed class AppFoldersTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_folders_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static Func<string, string?> Environment(string? value) => name => name == "ERCC_SETTINGS_DIR" ? value : null;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutTheVariableTheFilesStayInTheUsersFolders(string? value)
    {
        string roaming = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
        string local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(roaming, "ERConventionChecker", "settings.json"), AppFolders.SettingsFile(Environment(value)));
        Assert.Equal(Path.Combine(local, "ERConventionChecker", "logs"), AppFolders.LogsFolder(Environment(value)));
    }

    [Fact]
    public void WithTheVariableBothGoToItsFolder()
    {
        Assert.Equal(Path.Combine(folder, "settings.json"), AppFolders.SettingsFile(Environment(folder)));
        Assert.Equal(Path.Combine(folder, "logs"), AppFolders.LogsFolder(Environment(folder)));
    }

    /// <summary>
    /// The built ercc, run as its own process with the variable set: it reads the settings file in that folder, not the
    /// user's. The folder's file sets the language the user's own settings would not give on this machine, so the
    /// message's language tells which file was read.
    /// </summary>
    [Fact]
    public async Task ErccReadsTheSettingsInTheVariablesFolder()
    {
        var users = Core.Output.Text.ForSetting(AppSettings.Load(AppFolders.SettingsFile(_ => null)).Language,
            System.Globalization.CultureInfo.CurrentUICulture);
        bool chinese = users.Name != "zh-CN";
        File.WriteAllText(Path.Combine(folder, "settings.json"), $"{{ \"language\": \"{(chinese ? "zh-CN" : "en")}\" }}");
        string ercc = Path.Combine(AppContext.BaseDirectory, "ercc.dll");
        Assert.True(File.Exists(ercc), $"no {ercc}");
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(ercc);
        start.ArgumentList.Add("check");
        start.ArgumentList.Add(Path.Combine(folder, "missing.flver"));
        start.Environment["ERCC_SETTINGS_DIR"] = folder;
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x40000000";
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        string output = await process.StandardOutput.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(limit.Token);
        // "missing.flver: could not be read: not found", in the language of the settings file in that folder.
        Assert.Contains(chinese ? "missing.flver: 无法读取：not found" : "missing.flver: could not be read: not found", await error + output);
    }
}
