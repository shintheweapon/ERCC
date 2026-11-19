using System.Globalization;
using System.Numerics;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4b: a file over <see cref="FlverSource.MaxFileBytes"/> is refused before it is read, and a fixed file's bytes
/// must read back as the fixed FLVER (<see cref="FlverWriter.ReadsBack"/>) before they replace the original.
/// </summary>
public sealed class SizeAndVerifyTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_size_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    static readonly DateTime Started = new(2026, 11, 19, 12, 0, 0);

    /// <summary>A file one MiB over the limit, made sparse by its length alone: nothing is written, and it is never read.</summary>
    string WriteHuge()
    {
        string path = Path.Combine(folder, "Huge.flver");
        using var stream = new FileStream(path, FileMode.CreateNew);
        stream.SetLength(FlverSource.MaxFileBytes + (1 << 20));
        return path;
    }

    /// <summary>The small FLVER2 with W = +1, so its _cloth W fix changes it.</summary>
    static FLVER2 Fixable()
    {
        var flver = ReadingTests.SmallFlver();
        foreach (var v in flver.Meshes[0].Vertices)
            v.Tangents[0] = new Vector4(0, 1, 0, 1);
        return flver;
    }

    string WriteFixable()
    {
        string path = Path.Combine(folder, "Fixable.flver");
        File.WriteAllBytes(path, Fixable().Write());
        return path;
    }

    [Fact]
    public void AFileOverTheLimitIsRefusedBeforeItIsRead()
    {
        Assert.Equal(512L * 1024 * 1024, FlverSource.MaxFileBytes);
        string path = WriteHuge();
        var outcome = FileDiscovery.Check(path);
        Assert.Equal(ReadErrorKind.TooLarge, outcome.ReadErrorKind);
        Assert.Contains("537,919,488 bytes", outcome.ReadError);
        Assert.Null(outcome.ContentHash);
        Assert.Equal("too_large", Core.Output.ResultsJson.KindKey(ReadErrorKind.TooLarge));

        var output = new StringWriter();
        int code = CliApp.Run(new[] { "check", path }, output, new StringWriter(), CultureInfo.GetCultureInfo("en-GB"),
            new AppSettings { CrashLogFolder = Path.Combine(folder, "logs") });
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("537,919,488 bytes", output.ToString());
        Assert.False(Directory.Exists(Path.Combine(folder, "logs")));
    }

    [Fact]
    public void EveryReadErrorKindHasTextInBothLanguages()
    {
        foreach (var kind in Enum.GetValues<ReadErrorKind>())
        {
            string key = $"read.{Core.Output.ResultsJson.KindKey(kind)}";
            foreach (var culture in new[] { Core.Output.Text.English, Core.Output.Text.Chinese })
                Assert.NotEqual(key, Core.Output.Text.Get(key, culture));
        }
    }

    [Fact]
    public void AFixOfAFileThatGrewPastTheLimitIsRefusedWithoutReadingIt()
    {
        string path = WriteFixable();
        var bytes = File.ReadAllBytes(path);
        var files = new FailingFileSystem { LengthInstead = _ => FlverSource.MaxFileBytes + 1 };
        var report = new FixRunner(files, Started).FixFile(new FixRequest(path, ContentHash.Of(bytes), new[] { (0, "cloth_w") }), FixOptions.Default);
        Assert.Equal((FileFixStatus.Refused, FixKinds.TooLarge), (report.Status, report.Kind));
        Assert.DoesNotContain(nameof(IFileSystem.ReadAllBytes), files.Calls);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void ReadsBackPassesOnTheWritersOwnBytes()
    {
        var flver = Fixable();
        FixRegistry.Apply(flver, new[] { (0, "cloth_w") });
        Assert.Null(FlverWriter.ReadsBack(flver, FlverWriter.Write(flver)));
    }

    [Fact]
    public void ReadsBackFailsOnBytesThatDontMatch()
    {
        var flver = Fixable();
        var bytes = FlverWriter.Write(flver);
        Assert.NotNull(FlverWriter.ReadsBack(flver, bytes.AsSpan(0, bytes.Length / 2).ToArray()));

        var fewer = Fixable();
        fewer.Meshes[0].Vertices.RemoveAt(2);
        fewer.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 1, 1 };
        Assert.Contains("vertices", FlverWriter.ReadsBack(flver, FlverWriter.Write(fewer)));

        var turned = Fixable();
        turned.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        Assert.Contains("face", FlverWriter.ReadsBack(flver, FlverWriter.Write(turned)));
    }

    [Fact]
    public void BytesThatDontReadBackAreRefusedAndNothingIsWritten()
    {
        string path = WriteFixable();
        var bytes = File.ReadAllBytes(path);
        var runner = new FixRunner(new DiskFileSystem(), Started) { Write = f => FlverWriter.Write(f)[..200] };
        var request = new FixRequest(path, ContentHash.Of(bytes), new[] { (0, "cloth_w") });
        foreach (var report in new[] { runner.Preview(request, FixOptions.Default), runner.FixFile(request, FixOptions.Default) })
        {
            Assert.Equal((FileFixStatus.Refused, FixKinds.VerifyFailed), (report.Status, report.Kind));
            Assert.False(string.IsNullOrEmpty(report.Message));
            Assert.Null(report.BackupPath);
        }
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(folder, "_backup")));
        Assert.Empty(Directory.GetFiles(folder, "*.ercc-*"));
    }
}
