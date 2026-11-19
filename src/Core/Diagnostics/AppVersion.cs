using System.Reflection;

namespace ERConventionChecker.Core.Diagnostics;

/// <summary>
/// The app's version, set in src/Directory.Build.props, read in one place for the window title and the crash log.
/// </summary>
public static class AppVersion
{
    /// <summary>
    /// The informational version: the version, then "+" and the commit the build came from (the SDK adds it); for the
    /// crash log.
    /// </summary>
    public static string Full { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(AppVersion).Assembly.GetName().Version?.ToString() ?? "unknown";

    /// <summary>The version without the commit, as the user sees it (for example 0.1.0).</summary>
    public static string Short { get; } = Full.Split('+')[0];
}
