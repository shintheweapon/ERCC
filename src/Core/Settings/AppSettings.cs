using System.Security.Cryptography;
using System.Text.Json;

namespace ERConventionChecker.Core.Settings;

/// <summary>
/// The saved settings, shared by the GUI and the command line. A missing or unreadable file gives the defaults, and a
/// value the tool doesn't know (for example an unknown language) is read as its default.
/// </summary>
public sealed record AppSettings
{
    /// <summary>The language values: follow the system, English, or Simplified Chinese.</summary>
    public const string SystemLanguage = "system", EnglishLanguage = "en", ChineseLanguage = "zh-CN";

    static readonly string[] Languages = { SystemLanguage, EnglishLanguage, ChineseLanguage };

    /// <summary>The theme values: follow Windows' light or dark mode, or always light, or always dark.</summary>
    public const string SystemTheme = "system", LightTheme = "light", DarkTheme = "dark";

    static readonly string[] Themes = { SystemTheme, LightTheme, DarkTheme };

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>The display language: <see cref="SystemLanguage"/>, <see cref="EnglishLanguage"/> or <see cref="ChineseLanguage"/>.</summary>
    public string Language { get; init; } = SystemLanguage;

    /// <summary>The window's theme: <see cref="SystemTheme"/>, <see cref="LightTheme"/> or <see cref="DarkTheme"/>.</summary>
    public string Theme { get; init; } = SystemTheme;

    /// <summary>The path to the user's texconv.exe, or empty when none is set. texconv is never included.</summary>
    public string TexconvPath { get; init; } = "";

    /// <summary>Whether to warn before a normal map is fixed by re-encoding its DDS.</summary>
    public bool WarnBeforeDdsReencode { get; init; } = true;

    /// <summary>
    /// What fixes do with a second tangent: "always", "copy-where-matched" or "leave" (<c>FixOptions.FromName</c>).
    /// </summary>
    public string SecondTangent { get; init; } = "always";

    /// <summary>
    /// The memory limit in GB (<see cref="Diagnostics.MemoryLimit.Choices"/>: 2, 4, 8, 16 or 32, or 0 for no limit).
    /// </summary>
    public int MemoryLimitGb { get; init; } = Diagnostics.MemoryLimit.DefaultGb;

    /// <summary>
    /// The format a fixed normal map's DDS is written in: <see cref="Maps.MapWriteOptions.Rgba32"/> (32 bpp, exact) or
    /// <see cref="Maps.MapWriteOptions.Bc7"/>.
    /// </summary>
    public string FixedMapFormat { get; init; } = Maps.MapWriteOptions.Rgba32;

    /// <summary>texconv's BC7 encoder: <see cref="Maps.MapWriteOptions.Cpu"/> or <see cref="Maps.MapWriteOptions.Gpu"/>.</summary>
    public string Bc7Encoder { get; init; } = Maps.MapWriteOptions.Cpu;

    /// <summary>How long a texconv decode may take, in minutes (<see cref="Maps.TexconvLimits.DecodeChoices"/>; 0 for no limit).</summary>
    public int DecodeTimeoutMinutes { get; init; } = Maps.TexconvLimits.DefaultDecodeMinutes;

    /// <summary>How long a texconv encode may take, in minutes (<see cref="Maps.TexconvLimits.EncodeChoices"/>; 0 for no limit).</summary>
    public int EncodeTimeoutMinutes { get; init; } = Maps.TexconvLimits.DefaultEncodeMinutes;

    /// <summary>Whether to warn before a BC7 write of a map with a side over 2,048, which can take minutes.</summary>
    public bool WarnBeforeLargeBc7 { get; init; } = true;

    /// <summary>The write options these settings give. Not saved: it is made from the two settings above it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Maps.MapWriteOptions MapWrite => new(FixedMapFormat, Bc7Encoder);

    /// <summary>The texconv time limits these settings give. Not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Maps.TexconvTimes TexconvTimes => Maps.TexconvTimes.FromMinutes(DecodeTimeoutMinutes, EncodeTimeoutMinutes);

    /// <summary>
    /// Where crash logs go (<see cref="Diagnostics.CrashLog.DefaultFolder"/> unless a test sets its own). Never saved
    /// or read from the settings file.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string CrashLogFolder { get; init; } = Diagnostics.CrashLog.DefaultFolder;

    /// <summary>
    /// The settings file: ERConventionChecker\settings.json in the user's roaming application data folder, or in the
    /// folder <see cref="AppFolders.Variable"/> names.
    /// </summary>
    public static string DefaultPath => AppFolders.SettingsFile(Environment.GetEnvironmentVariable);

    /// <summary>The settings in a file, or the defaults when it is missing or can't be read.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppSettings();
            var read = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
            return read is null ? new AppSettings() : read.WithKnownValues();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// Writes the settings to a temporary file of their own next to <paramref name="path"/>, flushed to disk, which then
    /// replaces it. On a failure the temporary file this save made is deleted (a file another program made under its name
    /// in the meantime is left alone) and the error goes on to the caller.
    /// </summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp;
        if (TempNameForTests.Value is { } given)
            temp = given;
        else
            do
                temp = $"{path}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}.ercc-tmp";
            while (File.Exists(temp));
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(JsonSerializer.SerializeToUtf8Bytes(this, Json));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (created)
                try
                {
                    File.Delete(temp);
                }
                catch (Exception d) when (d is IOException or UnauthorizedAccessException)
                {
                }
            throw;
        }
    }

    /// <summary>
    /// For tests only: the temp name the next save in this flow uses, without the check that it is free, so a test can
    /// stand for another program making that name between the check and the write. Nothing else sets it.
    /// </summary>
    internal static readonly AsyncLocal<string?> TempNameForTests = new();

    AppSettings WithKnownValues() => this with
    {
        Language = Languages.Contains(Language) ? Language : SystemLanguage,
        Theme = Themes.Contains(Theme) ? Theme : SystemTheme,
        TexconvPath = TexconvPath ?? "",
        SecondTangent = Fixes.FixOptions.FromName(SecondTangent ?? "") != null ? SecondTangent! : "always",
        MemoryLimitGb = Diagnostics.MemoryLimit.Choices.Contains(MemoryLimitGb) ? MemoryLimitGb : Diagnostics.MemoryLimit.DefaultGb,
        FixedMapFormat = Maps.MapWriteOptions.Formats.Contains(FixedMapFormat) ? FixedMapFormat : Maps.MapWriteOptions.Rgba32,
        Bc7Encoder = Maps.MapWriteOptions.Encoders.Contains(Bc7Encoder) ? Bc7Encoder : Maps.MapWriteOptions.Cpu,
        DecodeTimeoutMinutes = Maps.TexconvLimits.DecodeChoices.Contains(DecodeTimeoutMinutes)
            ? DecodeTimeoutMinutes : Maps.TexconvLimits.DefaultDecodeMinutes,
        EncodeTimeoutMinutes = Maps.TexconvLimits.EncodeChoices.Contains(EncodeTimeoutMinutes)
            ? EncodeTimeoutMinutes : Maps.TexconvLimits.DefaultEncodeMinutes,
    };
}
