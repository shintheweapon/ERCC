using System.Globalization;
using System.Text.Json;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests;

public sealed class CliTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), $"ercc_cli_{Guid.NewGuid():N}");

    public CliTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), new AppSettings());
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>Runs a command with its crash logs in a folder of the test's own, which it returns.</summary>
    (int Code, string Out, string Err, string Logs) RunLogged(params string[] args)
    {
        string logs = Path.Combine(folder, "logs");
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), new AppSettings { CrashLogFolder = logs });
        return (code, output.ToString(), error.ToString(), logs);
    }

    static string[] LogsIn(string logs) => Directory.Exists(logs) ? Directory.GetFiles(logs) : Array.Empty<string>();

    /// <summary>
    /// A folder that can't be searched stops <c>check</c> with one plain line and exit 2, and writes no crash log;
    /// before, it was "ercc stopped: something went wrong" with a log.
    /// </summary>
    [Fact]
    public void CheckOnAFolderThatCantBeSearchedSaysSoWithNoCrashLog()
    {
        using var locked = new LockedFolder();
        var (code, output, error, logs) = RunLogged("check", locked.Outer);
        Assert.Equal("The folder outer could not be searched: " + locked.Denied + Environment.NewLine, error);
        Assert.Equal(2, code);
        Assert.Equal("", output);
        Assert.Empty(LogsIn(logs));
    }

    /// <summary><c>fix</c> and <c>to-dds</c> search the same way, and say the same.</summary>
    [Fact]
    public void FixAndToDdsOnAFolderThatCantBeSearchedSayTheSame()
    {
        using var locked = new LockedFolder();
        foreach (var command in new[] { "fix", "to-dds" })
        {
            var (code, output, error, logs) = RunLogged(command, locked.Outer);
            Assert.Equal((command, "The folder outer could not be searched: " + locked.Denied + Environment.NewLine), (command, error));
            Assert.Equal((command, 2), (command, code));
            Assert.Equal((command, ""), (command, output));
            Assert.Empty(LogsIn(logs));
        }
    }

    string WriteFlver(string relative, bool reverse = false)
    {
        var path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var flver = ReadingTests.SmallFlver();
        if (reverse)
            flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        return path;
    }

    /// <summary>
    /// ercc check on a mesh with bone weights whose normal is stored as Float3, so with no NormalW: its NormalW line
    /// says so (2026-11-23 review, bug 11). Before, it said NormalW is 0 on all 3 vertices.
    /// </summary>
    [Fact]
    public void CheckSaysNormalWIsNotStored()
    {
        var path = ReadingTests.WriteWithNormal(Path.Combine(folder, "w.flver"), SoulsFormats.FLVER.LayoutType.Float3, true);
        var (code, output, _) = Run("check", path);
        Assert.Contains("  mesh 0  NormalW  Info  " + ReadingTests.NormalWNotStored + Environment.NewLine, output);
        Assert.DoesNotContain("is 0 on 3 of 3 vertices", output);
        Assert.Equal(CliApp.AllPass, code);
    }

    // ---- Part 6: a file of a type the tool doesn't check ----

    /// <summary>The start of a JPEG file (its SOI and JFIF marker), enough to be one by its name and its first bytes.</summary>
    internal static readonly byte[] JpegStart = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1 };

    [Theory]
    [InlineData("en", "img.jpg: Not supported: the tool checks .flver files and normal maps in DDS, PNG, TGA or TIF format.")]
    [InlineData("zh-CN", "img.jpg: 不支持：本工具检查 .flver 文件，以及 DDS、PNG、TGA 或 TIF 格式的法线贴图。")]
    public void AJpgNamedWithAFlverGetsOneLineAndTheFlverIsChecked(string language, string line)
    {
        string jpg = Path.Combine(folder, "img.jpg");
        File.WriteAllBytes(jpg, JpegStart);
        var (code, output, err) = Run("check", jpg, WriteFlver("t.flver"), "--lang", language);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains(line, err);
        // Today's wrong reason for exit code 2: the JPG read as a broken FLVER.
        Assert.DoesNotContain("img.jpg", output);
        Assert.Contains("t.flver", output);

        var json = Run("check", jpg, WriteFlver("t.flver"), "--json", "--lang", language);
        Assert.Equal(CliApp.Error, json.Code);
        using var doc = JsonDocument.Parse(json.Out);
        Assert.Equal(new[] { "t.flver" }, doc.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("file").GetString()));
        Assert.Contains(line, json.Err);
    }

    [Fact]
    public void AJpgAloneGetsItsLineThenNoFilesFound()
    {
        string jpg = Path.Combine(folder, "img.jpg");
        File.WriteAllBytes(jpg, JpegStart);
        var (code, output, err) = Run("check", jpg);
        Assert.Equal(CliApp.Error, code);
        var lines = err.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(new[]
        {
            "img.jpg: Not supported: the tool checks .flver files and normal maps in DDS, PNG, TGA or TIF format.",
            "No .flver files or normal maps found.",
        }, lines);
        Assert.Equal("", output);
    }

    [Fact]
    public void AConventionalFileExitsZero()
    {
        var (code, output, _) = Run("check", WriteFlver("t.flver"));
        Assert.Equal(CliApp.AllPass, code);
        Assert.Contains("Winding order (front face)  Pass  Low", output);
    }

    [Theory]
    [InlineData()]
    [InlineData("lint")]
    [InlineData("check")]
    [InlineData("check", "--bad")]
    [InlineData("fix")]
    [InlineData("fix", "--bad")]
    [InlineData("fix", "--dry-run")]
    public void BadArgumentsGiveUsageAndExitTwo(params string[] args)
    {
        var (code, _, err) = Run(args);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("Usage: ercc check", err);
    }

    [Fact]
    public void AMissingPathExitsTwo() => Assert.Equal(CliApp.Error, Run("check", Path.Combine(folder, "none.flver")).Code);

    [Fact]
    public void AFolderWithoutFlversExitsTwo() => Assert.Equal(CliApp.Error, Run("check", folder).Code);

    [Fact]
    public void FoldersAreSearchedRecursivelyForEveryFile()
    {
        WriteFlver("a/X.flver");
        WriteFlver("b/x.flver");
        WriteFlver("b/c/Y.flver");
        var names = FileDiscovery.FlverFiles(new[] { folder }).Select(p => Path.GetRelativePath(folder, p).Replace('\\', '/'));
        Assert.Equal(new[] { "a/X.flver", "b/c/Y.flver", "b/x.flver" }, names);
    }

    [Fact]
    public void BackupFoldersInsideASearchedFolderAreSkipped()
    {
        WriteFlver("X.flver");
        WriteFlver("_backup/20261118-120000/X.flver");
        WriteFlver("_backup/20261118-120000/Gone.flver");
        WriteFlver("sub/_BACKUP/20261118-120000/Y.flver");
        WriteFlver("sub/not_backup/Z.flver");
        var names = FileDiscovery.FlverFiles(new[] { folder }).Select(p => Path.GetRelativePath(folder, p).Replace('\\', '/'));
        Assert.Equal(new[] { "sub/not_backup/Z.flver", "X.flver" }, names);
    }

    [Fact]
    public void ABackupNamedDirectlyIsChecked()
    {
        var backup = Path.GetFullPath(WriteFlver("_backup/20261118-120000/Gone.flver"));
        Assert.Equal(new[] { backup }, FileDiscovery.FlverFiles(new[] { backup }));
        Assert.Equal(new[] { backup }, FileDiscovery.FlverFiles(new[] { Path.GetDirectoryName(backup)! }));
    }

    [Fact]
    public void FindingsExitOneAndTheTextNamesThem()
    {
        // The small FLVER's one triangle reversed: wound along its normals, a finding with low confidence (1 triangle).
        var (code, output, _) = Run("check", WriteFlver("t.flver", reverse: true));
        Assert.Equal(CliApp.Found, code);
        Assert.Contains("t.flver", output);
        Assert.Contains("Winding order (front face)  Fail  Low", output);
        Assert.Contains("1 file(s):", output);
    }

    [Fact]
    public void LangPicksChinese()
    {
        var (_, output, _) = Run("check", WriteFlver("t.flver", reverse: true), "--lang", "zh-CN");
        Assert.Contains("环绕顺序（正面）  未通过  低", output);
    }

    [Fact]
    public void JsonIsParsableAndHoldsFileNamesOnly()
    {
        var (_, output, _) = Run("check", WriteFlver("sub/t.flver"), "--json");
        using var doc = JsonDocument.Parse(output);
        var file = doc.RootElement.GetProperty("files")[0];
        Assert.Equal("t.flver", file.GetProperty("file").GetString());
        Assert.DoesNotContain(folder, output);
        Assert.True(file.GetProperty("results").GetArrayLength() > 0);
    }

    [Fact]
    public void AnUnreadableFileExitsTwoAndIsReported()
    {
        var bad = Path.Combine(folder, "bad.flver");
        File.WriteAllBytes(bad, new byte[] { 1, 2, 3 });
        var (code, output, _) = Run("check", bad);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("could not be read", output);
    }
}
