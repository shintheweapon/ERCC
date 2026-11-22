using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4a: an unexpected error in one file becomes that file's error, with a crash log, and the run goes on. The
/// bad file is the small FLVER2 under the test fault's name (<see cref="Guard.FaultFile"/>), whose check and fix throw:
/// since phase 4b the data guards leave no real data that does (it was a face index past the vertex list).
/// </summary>
public sealed class GuardTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_guard_{Guid.NewGuid():N}")).FullName;

    const string BadName = "Bad.flver";

    string Logs => Path.Combine(folder, "logs");

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    /// <summary>The small FLVER2's bytes; under <see cref="BadName"/> with the fault set, its check and fix throw.</summary>
    static byte[] BadBytes() => ReadingTests.SmallFlver().Write();

    /// <summary>Sets the test fault for <see cref="BadName"/> in this test's flow.</summary>
    static void Fault() => Guard.FaultFile.Value = BadName;

    string WriteBad(string name = BadName)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, BadBytes());
        return path;
    }

    string WriteGood(string name = "Good.flver")
    {
        var path = Path.Combine(folder, name);
        ReadingTests.SmallFlver().Write(path);
        return path;
    }

    (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), new AppSettings { CrashLogFolder = Logs });
        return (code, output.ToString(), error.ToString());
    }

    string[] LogFiles() => Directory.Exists(Logs) ? Directory.GetFiles(Logs) : Array.Empty<string>();

    // ---- Reading and checking ----

    [Fact]
    public void AnUnexpectedErrorIsThatFilesErrorNotAnException()
    {
        Fault();
        var bytes = BadBytes();
        var outcome = FileDiscovery.Check(BadName, bytes);
        Assert.Equal(ReadErrorKind.Internal, outcome.ReadErrorKind);
        Assert.Empty(outcome.Results);
        Assert.NotNull(outcome.ReadError);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.Equal(ContentHash.Of(bytes), outcome.ContentHash);
    }

    [Fact]
    public void CheckGoesOnAfterABadFileAndNamesItsLog()
    {
        Fault();
        var bad = WriteBad();
        var good = WriteGood();
        var (code, output, _) = Run("check", folder);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("Bad.flver", output);
        Assert.Contains("Good.flver", output);
        Assert.Contains("Winding order", output);
        var log = Assert.Single(LogFiles());
        Assert.Contains(log, output);
        Assert.Contains("InvalidOperationException", File.ReadAllText(log));
        Assert.True(File.Exists(bad) && File.Exists(good));
    }

    // ---- Fixing ----

    [Theory]
    [InlineData("winding")]
    [InlineData("tangent")]
    public void AFixThatThrowsIsRefusedAndTheFileIsUnchanged(string check)
    {
        Fault();
        var path = WriteBad();
        var before = File.ReadAllBytes(path);
        var request = new FixRequest(path, ContentHash.Of(before), new[] { (0, check) });
        var runner = new FixRunner(new DiskFileSystem(), new DateTime(2026, 11, 19, 12, 0, 0));
        foreach (var report in new[] { runner.Preview(request, FixOptions.Default), runner.FixFile(request, FixOptions.Default) })
        {
            Assert.Equal(FileFixStatus.Refused, report.Status);
            Assert.Equal(FixKinds.Internal, report.Kind);
            Assert.IsType<InvalidOperationException>(report.Error);
            Assert.Null(report.BackupPath);
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(folder, "_backup")));
    }

    [Fact]
    public void AnUnexpectedErrorAfterTheBackupLeavesTheOriginalInPlaceAndInTheBackup()
    {
        var path = WriteGood();
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        var before = File.ReadAllBytes(path);
        var files = new FailingFileSystem { ReplaceInstead = (_, _, _) => throw new InvalidOperationException("boom") };
        var request = new FixRequest(path, ContentHash.Of(before), new[] { (0, "winding") });
        var report = new FixRunner(files, new DateTime(2026, 11, 19, 12, 0, 0)).FixFile(request, FixOptions.Default);
        Assert.Equal(FileFixStatus.Failed, report.Status);
        Assert.Equal(FixKinds.InternalAfterBackup, report.Kind);
        Assert.IsType<InvalidOperationException>(report.Error);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(before, File.ReadAllBytes(report.BackupPath!));
    }

    [Fact]
    public void FixReportsABadFileWithItsLogAndLeavesItUnchanged()
    {
        Fault();
        var path = WriteBad();
        var before = File.ReadAllBytes(path);
        var (code, output, _) = Run("fix", path);
        Assert.Equal(CliApp.Error, code);
        var log = Assert.Single(LogFiles());
        Assert.Contains(log, output);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    // ---- The crash log ----

    [Fact]
    public void TwoLogsInTheSameMillisecondGetTwoFilesAndOldOnesStay()
    {
        Directory.CreateDirectory(Logs);
        string old = Path.Combine(Logs, "20200101-000000-000.log");
        File.WriteAllText(old, "old");
        var clock = new DateTime(2026, 11, 19, 12, 34, 56, 789);
        var log = new CrashLog(Logs, () => clock);
        var first = log.Write("check", "A.flver", new InvalidOperationException("first"));
        var second = log.Write("fix", "B.flver", new InvalidOperationException("second"));
        Assert.Equal(Path.Combine(Logs, "20261119-123456-789.log"), first.Path);
        Assert.Equal(Path.Combine(Logs, "20261119-123456-789-2.log"), second.Path);
        Assert.Equal("old", File.ReadAllText(old));
        var text = File.ReadAllText(first.Path!);
        Assert.Contains("check", text);
        Assert.Contains("A.flver", text);
        Assert.Contains("InvalidOperationException", text);
    }

    /// <summary>An exception with a stack trace, for the log's content.</summary>
    sealed class StackTraceProbe
    {
        public Exception Thrown()
        {
            try
            {
                throw new InvalidOperationException("probe");
            }
            catch (InvalidOperationException e)
            {
                return e;
            }
        }
    }

    [Fact]
    public void TheLogHoldsTheStackTrace()
    {
        var error = new StackTraceProbe().Thrown();
        var written = new CrashLog(Logs).Write("check", "A.flver", error);
        Assert.Contains(nameof(StackTraceProbe.Thrown), File.ReadAllText(written.Path!));
    }

    [Fact]
    public void ALogThatCantBeWrittenSaysWhyAndDoesNotThrow()
    {
        string blocked = Path.Combine(folder, "blocked");
        File.WriteAllText(blocked, "a file where the folder should be");
        var written = new CrashLog(blocked).Write("check", "A.flver", new InvalidOperationException("x"));
        Assert.Null(written.Path);
        Assert.False(string.IsNullOrEmpty(written.Failure));
    }

    // ---- The command line's last guard ----

    [Fact]
    public void AnUnexpectedErrorInTheCommandLineExitsTwoWithALog()
    {
        var error = new StringWriter();
        int code = CliApp.Guarded(() => throw new InvalidOperationException("boom"), error, CultureInfo.GetCultureInfo("en-GB"),
            new CrashLog(Logs));
        Assert.Equal(CliApp.Error, code);
        var log = Assert.Single(LogFiles());
        Assert.Contains("boom", error.ToString());
        Assert.Contains(log, error.ToString());
    }

    // ---- Settings ----

    [Fact]
    public void TheLogFolderIsNeitherSavedNorRead()
    {
        string path = Path.Combine(folder, "settings.json");
        new AppSettings { CrashLogFolder = Path.Combine(folder, "elsewhere") }.Save(path);
        Assert.DoesNotContain("elsewhere", File.ReadAllText(path));
        File.WriteAllText(path, "{\"crashLogFolder\": \"nowhere\"}");
        Assert.Equal(CrashLog.DefaultFolder, AppSettings.Load(path).CrashLogFolder);
    }
}
