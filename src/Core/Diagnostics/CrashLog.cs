using System.Globalization;
using System.Reflection;
using System.Text;

namespace ERConventionChecker.Core.Diagnostics;

/// <summary>Where a crash log went: its path, or why it couldn't be written.</summary>
public sealed record LogWrite(string? Path, string? Failure);

/// <summary>Writes one log per unexpected error. Writing never throws; a failure comes back in the result.</summary>
public interface ICrashLog
{
    /// <summary>Logs <paramref name="error"/>, raised while doing <paramref name="action"/> to <paramref name="file"/>.</summary>
    LogWrite Write(string action, string? file, Exception error);
}

/// <summary>
/// Crash logs in one folder: <c>&lt;yyyyMMdd-HHmmss-fff&gt;.log</c> per incident, with <c>-2</c>, <c>-3</c> and so on when
/// a name is taken. Every log is kept; nothing here deletes a file.
/// </summary>
public sealed class CrashLog(string folder, Func<DateTime>? clock = null) : ICrashLog
{
    const int MaxSameName = 1000;

    /// <summary>%LOCALAPPDATA%\ERConventionChecker\logs: the logs are about this machine, so they don't roam.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ERConventionChecker", "logs");

    /// <summary>The folder the logs go to.</summary>
    public string Folder => folder;

    public LogWrite Write(string action, string? file, Exception error)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var now = clock?.Invoke() ?? DateTime.Now;
            string stem = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string text = Content(now, action, file, error);
            for (int n = 1; n <= MaxSameName; n++)
            {
                string path = Path.Combine(folder, n == 1 ? $"{stem}.log" : $"{stem}-{n}.log");
                try
                {
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                    writer.Write(text);
                    return new(path, null);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // The name is taken (another incident in the same millisecond): try the next one.
                }
            }
            return new(null, $"{MaxSameName} logs already have the name {stem}");
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return new(null, e.Message);
        }
    }

    static string Content(DateTime now, string action, string? file, Exception error)
    {
        string version = typeof(CrashLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(CrashLog).Assembly.GetName().Version?.ToString() ?? "unknown";
        var text = new StringBuilder();
        text.AppendLine("ER Convention Checker crash log");
        text.AppendLine($"Time: {now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} (UTC {now.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)})");
        text.AppendLine($"Version: {version}");
        text.AppendLine($"Action: {action}");
        text.AppendLine($"File: {file ?? "(none)"}");
        text.AppendLine();
        text.AppendLine(error.ToString());
        return text.ToString();
    }
}
