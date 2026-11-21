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
    public void FoldersAreSearchedRecursivelyOnePerName()
    {
        WriteFlver("a/X.flver");
        WriteFlver("b/x.flver");
        WriteFlver("b/c/Y.flver");
        var names = FileDiscovery.FlverFiles(new[] { folder }).Select(p => Path.GetRelativePath(folder, p).Replace('\\', '/'));
        Assert.Equal(new[] { "a/X.flver", "b/c/Y.flver" }, names);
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
