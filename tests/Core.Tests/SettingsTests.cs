using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests;

public sealed class SettingsTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), $"ercc_settings_{Guid.NewGuid():N}");

    string SettingsFile => Path.Combine(folder, "sub", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    [Fact]
    public void EveryFieldReadsBackExactly()
    {
        var saved = new AppSettings { Language = "zh-CN", Theme = "dark", TexconvPath = @"tools\texconv 中文.exe", WarnBeforeDdsReencode = false, SecondTangent = "copy-where-matched", MemoryLimitGb = 8,
            FixedMapFormat = "bc7", Bc7Encoder = "gpu", DecodeTimeoutMinutes = 0, EncodeTimeoutMinutes = 60, WarnBeforeLargeBc7 = false };
        saved.Save(SettingsFile);
        Assert.Equal(saved, AppSettings.Load(SettingsFile));
        Assert.False(File.Exists(SettingsFile + ".tmp"));
    }

    /// <summary>
    /// Finding 12 of the 2026-11-23 review: the save went through one fixed temporary name, so another program holding
    /// that name (here held open with no sharing) stopped it.
    /// </summary>
    [Fact]
    public void ASaveGoesAheadWhileAnotherProgramHoldsTheOldTempName()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        var saved = new AppSettings { Language = "en", MemoryLimitGb = 8 };
        using (new FileStream(SettingsFile + ".tmp", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            saved.Save(SettingsFile);
        Assert.Equal(saved, AppSettings.Load(SettingsFile));
    }

    /// <summary>A save that fails (here the settings file is read-only) still throws, and leaves no temporary file.</summary>
    [Fact]
    public void AFailedSaveLeavesNoTempFileBehind()
    {
        new AppSettings().Save(SettingsFile);
        File.SetAttributes(SettingsFile, FileAttributes.ReadOnly);
        try
        {
            var error = Record.Exception(() => new AppSettings { Language = "en" }.Save(SettingsFile));
            Assert.True(error is UnauthorizedAccessException or IOException, $"got {error?.GetType().Name ?? "no error"}");
            Assert.Equal(new[] { "settings.json" }, Directory.GetFiles(Path.GetDirectoryName(SettingsFile)!).Select(Path.GetFileName));
        }
        finally
        {
            File.SetAttributes(SettingsFile, FileAttributes.Normal);
        }
    }

    /// <summary>
    /// Another program makes a file under the save's temp name between the check that it is free and the write: the save
    /// fails (and is reported by the callers), and that file is left as it is. Before, the clean-up deleted it.
    /// </summary>
    [Fact]
    public void ASaveDoesntDeleteAnotherProgramsFileAtItsTempName()
    {
        var first = new AppSettings { Language = "en" };
        first.Save(SettingsFile);
        string taken = SettingsFile + ".taken.ercc-tmp";
        File.WriteAllBytes(taken, new byte[] { 9, 9 });
        AppSettings.TempNameForTests.Value = taken;
        try
        {
            Assert.IsType<IOException>(Record.Exception(() => new AppSettings { Language = "zh-CN" }.Save(SettingsFile)));
        }
        finally
        {
            AppSettings.TempNameForTests.Value = null;
        }
        Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(taken));
        Assert.Equal(first, AppSettings.Load(SettingsFile));
    }

    [Fact]
    public void AMissingFileGivesTheDefaults()
    {
        var read = AppSettings.Load(SettingsFile);
        Assert.Equal(new AppSettings(), read);
        Assert.Equal("system", read.Language);
        Assert.Equal("system", read.Theme);
        Assert.Equal("", read.TexconvPath);
        Assert.True(read.WarnBeforeDdsReencode);
        Assert.Equal("always", read.SecondTangent);
        Assert.Equal(2, read.MemoryLimitGb);
        Assert.Equal("r8g8b8a8", read.FixedMapFormat);
        Assert.Equal("cpu", read.Bc7Encoder);
        Assert.Equal(5, read.DecodeTimeoutMinutes);
        Assert.Equal(20, read.EncodeTimeoutMinutes);
        Assert.True(read.WarnBeforeLargeBc7);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"language\": 5}")]
    [InlineData("null")]
    public void ABrokenFileGivesTheDefaults(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, content);
        Assert.Equal(new AppSettings(), AppSettings.Load(SettingsFile));
    }

    [Fact]
    public void UnknownValuesReadAsTheirDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, "{\"language\": \"fr\", \"theme\": \"blue\", \"texconvPath\": null, \"warnBeforeDdsReencode\": false, \"secondTangent\": \"sideways\", \"memoryLimitGb\": 3}");
        Assert.Equal(new AppSettings { WarnBeforeDdsReencode = false }, AppSettings.Load(SettingsFile));
        Assert.Equal("always", AppSettings.Load(SettingsFile).SecondTangent);
    }

    /// <summary>Phase 5b: an unknown or missing value of each map setting reads as its default.</summary>
    [Theory]
    [InlineData("{\"fixedMapFormat\": \"png\", \"bc7Encoder\": \"npu\", \"decodeTimeoutMinutes\": 3, \"encodeTimeoutMinutes\": 1}")]
    [InlineData("{\"fixedMapFormat\": null, \"bc7Encoder\": null, \"decodeTimeoutMinutes\": -1, \"encodeTimeoutMinutes\": 61}")]
    [InlineData("{\"fixedMapFormat\": \"BC7\", \"bc7Encoder\": \"GPU\"}")]
    public void UnknownMapSettingsReadAsTheirDefaults(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, content);
        Assert.Equal(new AppSettings(), AppSettings.Load(SettingsFile));
    }

    [Fact]
    public void TheMapSettingsGiveTheWriteOptionsAndTimeLimits()
    {
        var settings = new AppSettings { FixedMapFormat = "bc7", Bc7Encoder = "gpu", DecodeTimeoutMinutes = 1, EncodeTimeoutMinutes = 0 };
        Assert.Equal(new Core.Maps.MapWriteOptions("bc7", "gpu"), settings.MapWrite);
        Assert.Equal(new Core.Maps.TexconvTimes(TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan), settings.TexconvTimes);
    }

    [Fact]
    public void TheWriteOptionsAndTimeLimitsAreNotSaved()
    {
        new AppSettings().Save(SettingsFile);
        string json = File.ReadAllText(SettingsFile);
        Assert.DoesNotContain("mapWrite", json);
        Assert.DoesNotContain("texconvTimes", json);
        Assert.Contains("\"warnBeforeLargeBc7\": true", json);
    }

    [Theory]
    [InlineData("always", "always")]
    [InlineData("copy-where-matched", "copy-where-matched")]
    [InlineData("leave", "leave")]
    [InlineData("copy-where-copy", "always")]
    public void TheSecondTangentSettingKeepsOnlyKnownNames(string saved, string read)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, $"{{\"secondTangent\": \"{saved}\"}}");
        Assert.Equal(read, AppSettings.Load(SettingsFile).SecondTangent);
    }

    [Theory]
    [InlineData("system", "de-DE", "en")]
    [InlineData("system", "zh-TW", "zh-CN")]
    [InlineData("en", "zh-CN", "en")]
    [InlineData("zh-CN", "en-GB", "zh-CN")]
    public void TheSavedLanguageGivesTheCulture(string language, string system, string expected) =>
        Assert.Equal(expected, Text.ForSetting(language, CultureInfo.GetCultureInfo(system)).Name);

    [Theory]
    [InlineData("zh-CN", new string[0], "用法")]
    [InlineData("zh-CN", new[] { "--lang", "en" }, "Usage")]
    [InlineData("system", new string[0], "Usage")]
    public void TheCliFollowsTheSavedLanguageUnlessLangIsGiven(string language, string[] extra, string expected)
    {
        var error = new StringWriter();
        // An unknown option after --lang: the usage text comes out in the language chosen so far.
        CliApp.Run(new[] { "check" }.Concat(extra).Append("--bad").ToArray(), TextWriter.Null, error, CultureInfo.GetCultureInfo("en-GB"),
            new AppSettings { Language = language });
        Assert.StartsWith(expected, error.ToString());
    }
}

public class SelectionTests
{
    static CheckResult R(Verdict verdict, Confidence? confidence) =>
        new("t.flver", 0, "winding", verdict, confidence, "winding.share", new Dictionary<string, double>());

    static readonly CheckResult[] Mixed =
    {
        R(Verdict.Fail, Confidence.High), R(Verdict.Fail, Confidence.Medium), R(Verdict.Fail, Confidence.Low),
        R(Verdict.Pass, Confidence.High), R(Verdict.Pass, Confidence.Low), R(Verdict.Inconclusive, null),
        R(Verdict.Info, null),
    };

    [Theory]
    [InlineData("all", new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData("failing", new[] { 0, 1, 2 })]
    [InlineData("failing_high", new[] { 0 })]
    [InlineData("failing_high_medium", new[] { 0, 1 })]
    [InlineData("low_or_inconclusive", new[] { 2, 5 })]
    [InlineData("clear", new int[0])]
    public void EachButtonTicksItsResults(string id, int[] expected)
    {
        var rule = Selection.Rules.Single(r => r.Id == id);
        Assert.Equal(expected, Enumerable.Range(0, Mixed.Length).Where(i => rule.Ticks(Mixed[i])));
    }

    [Fact]
    public void NoButtonTicksInfo() =>
        Assert.All(Selection.Rules, r => Assert.False(r.Ticks(R(Verdict.Info, null)), r.Id));
}
