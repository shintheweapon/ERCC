using System.Globalization;
using System.Text.Json;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4d1: running out of memory in one file is that file's error, with advice that a higher memory limit may
/// help, and the other files go on. Here the test hook (<see cref="Guard.TestHook"/>) throws
/// <see cref="OutOfMemoryException"/> for one file at one stage; <see cref="MemoryLimitTests"/> runs out of memory for
/// real under a lowered limit.
/// </summary>
public sealed class OutOfMemoryTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_oom_{Guid.NewGuid():N}")).FullName;

    const string Big = "B.flver";

    string Logs => Path.Combine(folder, "logs");

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>Makes the test hook run out of memory for <see cref="Big"/> at <paramref name="stage"/>.</summary>
    static void OutOfMemoryAt(string stage) => Guard.TestHook.Value = (file, at) =>
    {
        if (at == stage && string.Equals(file, Big, StringComparison.OrdinalIgnoreCase))
            throw new OutOfMemoryException("test: out of memory");
    };

    /// <summary>A.flver, B.flver and C.flver: the small FLVER with its winding reversed, so each has a fix to make.</summary>
    string[] ThreeFiles()
    {
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        return new[] { "A.flver", Big, "C.flver" }.Select(name =>
        {
            var path = Path.Combine(folder, name);
            flver.Write(path);
            return path;
        }).ToArray();
    }

    (int Code, string Out, string Err) Run(string culture, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo(culture), new AppSettings { CrashLogFolder = Logs });
        return (code, output.ToString(), error.ToString());
    }

    void NoCrashLog() => Assert.False(Directory.Exists(Logs) && Directory.EnumerateFiles(Logs).Any(), "no crash log for running out of memory");

    [Theory]
    [InlineData("check")]
    [InlineData("read")]
    public void OutOfMemoryIsThatFilesErrorAndTheOtherFilesGoOn(string stage)
    {
        OutOfMemoryAt(stage);
        var outcomes = ThreeFiles().Select(FileDiscovery.Check).ToList();
        var big = outcomes[1];
        Assert.Equal(ReadErrorKind.OutOfMemory, big.ReadErrorKind);
        Assert.Empty(big.Results);
        Assert.Null(big.Error);
        Assert.NotNull(big.ContentHash);
        Assert.Equal("out_of_memory", ResultsJson.KindKey(ReadErrorKind.OutOfMemory));
        foreach (var other in new[] { outcomes[0], outcomes[2] })
        {
            Assert.Null(other.ReadError);
            Assert.NotEmpty(other.Results);
        }
    }

    [Theory]
    [InlineData("en-GB", "it needs more memory than the memory limit")]
    [InlineData("zh-CN", "所需内存超出内存上限")]
    public void CheckSaysWhyAndThatAHigherLimitMayHelp(string culture, string expected)
    {
        OutOfMemoryAt("check");
        ThreeFiles();
        var (code, output, _) = Run(culture, "check", folder);
        Assert.Equal(CliApp.Error, code);
        var lines = output.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int at = lines.IndexOf(Big);
        Assert.True(at >= 0, output);
        Assert.Contains(expected, lines[at + 1]);
        Assert.Contains("--memory-limit", lines[at + 1]);
        Assert.Contains("C.flver", output);
        NoCrashLog();
    }

    [Fact]
    public void JsonGivesTheOutOfMemoryKind()
    {
        OutOfMemoryAt("check");
        ThreeFiles();
        var (code, output, error) = Run("en-GB", "check", "--json", folder);
        Assert.Equal(CliApp.Error, code);
        Assert.Equal("", error);
        var files = JsonDocument.Parse(output).RootElement.GetProperty("files").EnumerateArray().ToList();
        Assert.Equal(new[] { null, "out_of_memory", null }, files.Select(f => f.GetProperty("read_error_kind").GetString()));
        NoCrashLog();
    }

    [Fact]
    public void AFixThatRunsOutOfMemoryIsRefusedAndTheFileIsUnchanged()
    {
        OutOfMemoryAt("fix");
        var path = ThreeFiles()[1];
        var before = File.ReadAllBytes(path);
        var request = new FixRequest(path, ContentHash.Of(before), new[] { (0, "winding") });
        var runner = new FixRunner(new DiskFileSystem(), new DateTime(2026, 11, 19, 12, 0, 0));
        foreach (var report in new[] { runner.Preview(request, FixOptions.Default), runner.FixFile(request, FixOptions.Default) })
        {
            Assert.Equal((FileFixStatus.Refused, FixKinds.OutOfMemory), (report.Status, report.Kind));
            Assert.Null(report.Error);
            Assert.Null(report.BackupPath);
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(folder, "_backup")));
    }

    [Fact]
    public void OutOfMemoryAfterTheBackupLeavesTheOriginalInPlaceAndInTheBackup()
    {
        var path = ThreeFiles()[1];
        var before = File.ReadAllBytes(path);
        var files = new FailingFileSystem { ReplaceInstead = (_, _, _) => throw new OutOfMemoryException("test: out of memory") };
        var request = new FixRequest(path, ContentHash.Of(before), new[] { (0, "winding") });
        var report = new FixRunner(files, new DateTime(2026, 11, 19, 12, 0, 0)).FixFile(request, FixOptions.Default);
        Assert.Equal((FileFixStatus.Failed, FixKinds.InternalAfterBackup), (report.Status, report.Kind));
        Assert.IsType<OutOfMemoryException>(report.Error);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(before, File.ReadAllBytes(report.BackupPath!));
    }

    [Theory]
    [InlineData("en-GB", "it needs more memory than the memory limit")]
    [InlineData("zh-CN", "所需内存超出内存上限")]
    public void FixGoesOnAfterAFileThatRunsOutOfMemory(string culture, string expected)
    {
        OutOfMemoryAt("fix");
        var paths = ThreeFiles();
        var big = File.ReadAllBytes(paths[1]);
        var (code, output, _) = Run(culture, "fix", "--select", "all", folder);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains(expected, output);
        Assert.Equal(big, File.ReadAllBytes(paths[1]));
        Assert.NotEqual(big, File.ReadAllBytes(paths[0]));
        Assert.NotEqual(big, File.ReadAllBytes(paths[2]));
        NoCrashLog();
    }
}
