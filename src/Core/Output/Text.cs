using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Output;

/// <summary>
/// The user-facing text, from Strings.resx (English) and Strings.zh-CN.resx (Simplified Chinese).
/// Templates name their values in braces: {name} for a number or text, {name%} for a share shown as a percentage,
/// {name:X} for a whole number in upper-case hex, {name:acos} and {name:asin} for the angle in degrees (one decimal)
/// whose cosine or sine the value is.
/// </summary>
public static partial class Text
{
    static readonly ResourceManager Resources = new("ERConventionChecker.Core.Strings", typeof(Text).Assembly);

    /// <summary>The languages the tool has text for.</summary>
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en"),
        Chinese = CultureInfo.GetCultureInfo("zh-CN");

    /// <summary>The language for a system culture: Chinese for any zh-* culture, English otherwise.</summary>
    public static CultureInfo ForSystem(CultureInfo system) =>
        system.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? Chinese : English;

    /// <summary>The language for a saved setting ("en", "zh-CN", or anything else for the system language).</summary>
    public static CultureInfo ForSetting(string language, CultureInfo system) => language switch
    {
        Settings.AppSettings.EnglishLanguage => English,
        Settings.AppSettings.ChineseLanguage => Chinese,
        _ => ForSystem(system),
    };

    /// <summary>The string for a key, or the key itself when it has none.</summary>
    public static string Get(string key, CultureInfo culture) => Resources.GetString(key, culture) ?? key;

    /// <summary>A template with its placeholders filled in (the forms are in the class's summary).</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, object> values) =>
        Placeholder().Replace(template, m =>
        {
            string name = m.Groups[1].Value, form = m.Groups[2].Value;
            bool percent = form == "%", hex = form == ":X";
            if (!values.TryGetValue(name, out var value))
                return m.Value;
            return value switch
            {
                // A value rounded just past 1 is clamped, so it gives 0 or 90 degrees, not NaN.
                double d when form == ":acos" => Degrees(Math.Acos(Math.Clamp(d, -1, 1))),
                double d when form == ":asin" => Degrees(Math.Asin(Math.Clamp(d, -1, 1))),
                double d when hex => ((long)d).ToString("X", CultureInfo.InvariantCulture),
                double d when percent => (d * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => d.ToString("#,0", CultureInfo.InvariantCulture),
                double d => d.ToString("0.###", CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "",
            };
        });

    static string Degrees(double radians) => (radians * 180 / Math.PI).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>A result's detail in a language, with its numbers and its words (<see cref="CheckResult.Words"/>).</summary>
    public static string Detail(CheckResult result, CultureInfo culture) =>
        Fill(Get(result.DetailKey, culture), result.Numbers.Select(n => KeyValuePair.Create(n.Key, (object)n.Value))
            .Concat(result.Words.Select(w => KeyValuePair.Create(w.Key, (object)w.Value)))
            .ToDictionary(p => p.Key, p => p.Value));

    public static string CheckName(string checkId, CultureInfo culture) => Get($"check.{checkId}", culture);

    public static string VerdictName(Verdict verdict, CultureInfo culture) =>
        Get($"verdict.{verdict.ToString().ToLowerInvariant()}", culture);

    public static string ConfidenceName(Confidence? confidence, CultureInfo culture) =>
        confidence is { } c ? Get($"confidence.{c.ToString().ToLowerInvariant()}", culture) : "";

    /// <summary>"details: &lt;log&gt;" for a crash log, or why it couldn't be written.</summary>
    public static string LogDetails(Diagnostics.LogWrite written, CultureInfo culture) => written.Path != null
        ? Fill(Get("cli.log", culture), new Dictionary<string, object> { ["log"] = written.Path })
        : Fill(Get("cli.log_failed", culture), new Dictionary<string, object> { ["message"] = written.Failure ?? "" });

    [GeneratedRegex(@"\{([a-z_][a-z0-9_]*)(%|:X|:acos|:asin)?\}")]
    private static partial Regex Placeholder();
}
