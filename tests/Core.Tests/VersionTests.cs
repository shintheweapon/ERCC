using System.Globalization;
using System.Numerics;
using System.Text.Json;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4b: a FLVER version other than the two in the game's own files (0x2001A, 0x20014) gets a Need User Review row
/// for the file, and its fixes ask first (<see cref="FixRequest.ConfirmVersion"/>, <c>ercc fix --confirm-version</c>).
/// </summary>
public sealed class VersionTests : IDisposable
{
    const int Unseen = 0x20010;
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_version_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>The small FLVER2 at a version, with W = +1 so that its _cloth W check fails and its fix changes it.</summary>
    static FLVER2 Flver(int version)
    {
        var flver = ReadingTests.SmallFlver();
        flver.Header.Version = version;
        foreach (var v in flver.Meshes[0].Vertices)
            v.Tangents[0] = new Vector4(0, 1, 0, 1);
        return flver;
    }

    string Write(int version, string name = "Odd.flver")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Flver(version).Write());
        return path;
    }

    (int Code, string Out) Run(params string[] args)
    {
        var output = new StringWriter();
        int code = CliApp.Run(args, output, new StringWriter(), CultureInfo.GetCultureInfo("en-GB"),
            new AppSettings { CrashLogFolder = Path.Combine(folder, "logs") });
        return (code, output.ToString());
    }

    [Fact]
    public void AnUnseenVersionGetsAFileRowFirstThatCantBeTicked()
    {
        var outcome = FileDiscovery.Check("Odd.flver", Flver(Unseen).Write());
        var row = outcome.Results[0];
        Assert.Equal(("version", -1, Verdict.Review), (row.CheckId, row.Mesh, row.Verdict));
        Assert.Equal(Unseen, row.Numbers["version"]);
        Assert.False(Selection.CanTick(row));
        Assert.Equal("0x20010: not a version seen in Elden Ring's own files (0x2001A, 0x20014); fixes ask first",
            Text.Detail(row, Text.English));
        Assert.Single(outcome.Results, r => r.CheckId == "version");
    }

    [Theory]
    [InlineData(0x2001A)]
    [InlineData(0x20014)]
    public void TheGamesOwnVersionsGetNoRow(int version)
    {
        var outcome = FileDiscovery.Check("Usual.flver", Flver(version).Write());
        Assert.DoesNotContain(outcome.Results, r => r.CheckId == "version");
        Assert.NotEmpty(outcome.Results);
    }

    [Fact]
    public void FillWritesHex() =>
        Assert.Equal("0x2001B and 12", Text.Fill("0x{version:X} and {n}", new Dictionary<string, object> { ["version"] = 131099.0, ["n"] = 12.0 }));

    [Fact]
    public void JsonGivesAFileRowNoMesh()
    {
        var json = JsonDocument.Parse(ResultsJson.Write(new[] { FileDiscovery.Check("Odd.flver", Flver(Unseen).Write()) }));
        var results = json.RootElement.GetProperty("files")[0].GetProperty("results");
        Assert.Equal(JsonValueKind.Null, results[0].GetProperty("mesh").ValueKind);
        Assert.Equal(0, results[1].GetProperty("mesh").GetInt32());
    }

    [Fact]
    public void AFixOfAnUnseenVersionIsRefusedUnlessConfirmed()
    {
        string path = Write(Unseen);
        var before = File.ReadAllBytes(path);
        var runner = new FixRunner(new DiskFileSystem(), new DateTime(2026, 11, 19, 12, 0, 0));
        var request = new FixRequest(path, ContentHash.Of(before), new[] { (0, "cloth_w") });
        foreach (var report in new[] { runner.Preview(request, Core.Fixes.FixOptions.Default), runner.FixFile(request, Core.Fixes.FixOptions.Default) })
        {
            Assert.Equal((FileFixStatus.Refused, FixKinds.UnseenVersion), (report.Status, report.Kind));
            Assert.Null(report.BackupPath);
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(folder, "_backup")));
        var confirmed = request with { ConfirmVersion = true };
        Assert.Equal(FileFixStatus.WouldWrite, runner.Preview(confirmed, Core.Fixes.FixOptions.Default).Status);
        Assert.Equal(FileFixStatus.Written, runner.FixFile(confirmed, Core.Fixes.FixOptions.Default).Status);
        Assert.NotEqual(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void ACheckOfTheUsualVersionsNeedsNoConfirmation()
    {
        string path = Write(0x2001A, "Usual.flver");
        var before = File.ReadAllBytes(path);
        var request = new FixRequest(path, ContentHash.Of(before), new[] { (0, "cloth_w") });
        Assert.Equal(FileFixStatus.Written, new FixRunner(new DiskFileSystem(), new DateTime(2026, 11, 19, 12, 0, 0)).FixFile(request, Core.Fixes.FixOptions.Default).Status);
    }

    [Fact]
    public void ErccCheckWritesTheFileRowAndKeepsItsExitCode()
    {
        string path = Write(Unseen);
        var flver = Flver(Unseen);
        foreach (var v in flver.Meshes[0].Vertices)
            v.Tangents[0] = new Vector4(0, 1, 0, -1);
        File.WriteAllBytes(path, flver.Write());
        var (code, output) = Run("check", path);
        Assert.Contains("  file  FLVER version  Need User Review  High  0x20010: not a version seen", output);
        // Need User Review alone gives 0, as for any check.
        Assert.Equal(CliApp.AllPass, code);
    }

    [Fact]
    public void ErccFixRefusesAnUnseenVersionWithAHintAndFixesItWithTheFlag()
    {
        string path = Write(Unseen);
        var before = File.ReadAllBytes(path);
        var (code, output) = Run("fix", path);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("--confirm-version", output);
        Assert.Equal(before, File.ReadAllBytes(path));
        var (fixedCode, fixedOutput) = Run("fix", path, "--confirm-version");
        Assert.NotEqual(before, File.ReadAllBytes(path));
        Assert.NotEqual(CliApp.Error, fixedCode);
        Assert.Contains("backup", fixedOutput);
    }
}
