namespace ERConventionChecker.Core.Settings;

/// <summary>
/// Where the tool keeps its own files: the settings file and the crash logs. By default the settings roam with the
/// user (%APPDATA%) and the logs stay on this machine (%LOCALAPPDATA%). When <see cref="Variable"/> names a folder, both
/// go there instead (the settings file in it, the logs in its <c>logs</c> folder), so a test or a hand run never
/// touches the user's real files.
/// </summary>
public static class AppFolders
{
    /// <summary>The environment variable that moves the tool's own files to another folder.</summary>
    public const string Variable = "ERCC_SETTINGS_DIR";

    /// <summary>The settings file, with the environment read through <paramref name="environment"/>.</summary>
    internal static string SettingsFile(Func<string, string?> environment) =>
        Path.Combine(Root(environment) ?? Mine(Environment.SpecialFolder.ApplicationData), "settings.json");

    /// <summary>The crash logs' folder, with the environment read through <paramref name="environment"/>.</summary>
    internal static string LogsFolder(Func<string, string?> environment) =>
        Path.Combine(Root(environment) ?? Mine(Environment.SpecialFolder.LocalApplicationData), "logs");

    /// <summary>The folder <see cref="Variable"/> names, or null when it is unset or blank.</summary>
    static string? Root(Func<string, string?> environment) =>
        environment(Variable) is { } folder && !string.IsNullOrWhiteSpace(folder) ? folder : null;

    /// <summary>The tool's own folder in one of the user's application data folders.</summary>
    static string Mine(Environment.SpecialFolder folder) => Path.Combine(Environment.GetFolderPath(folder), "ERConventionChecker");
}
