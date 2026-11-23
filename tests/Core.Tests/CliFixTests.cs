using System.Globalization;
using System.Numerics;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Settings;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary><c>ercc fix</c> through <see cref="CliApp.Run"/>, the path a user's command takes, on real temp folders.</summary>
public sealed class CliFixTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_clifix_{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    (int Code, string Out, string Err) Run(params string[] args) => RunWith(new AppSettings(), args);

    static (int Code, string Out, string Err) RunWith(AppSettings settings, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), settings);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>The small FLVER2 on disk; reversed, its winding fails.</summary>
    string WriteFlver(string name = "X.flver", bool reverse = true)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var flver = ReadingTests.SmallFlver();
        if (reverse)
            flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        return path;
    }

    string Write(FLVER2 flver, string name)
    {
        var path = Path.Combine(folder, name);
        flver.Write(path);
        return path;
    }

    string[] Backups() => Directory.Exists(Path.Combine(folder, "_backup"))
        ? Directory.GetFiles(Path.Combine(folder, "_backup"), "*", SearchOption.AllDirectories)
        : Array.Empty<string>();

    // ---- Part 6: a file of a type the tool doesn't check ----

    [Fact]
    public void AJpgNamedWithAFlverGetsOneLineAndTheFlverIsPreviewed()
    {
        string jpg = Path.Combine(folder, "img.jpg");
        File.WriteAllBytes(jpg, CliTests.JpegStart);
        var path = WriteFlver();
        var (code, output, err) = Run("fix", jpg, path, "--dry-run");
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("img.jpg: Not supported: the tool checks .flver files and normal maps in DDS, PNG, TGA or TIF format.", err);
        Assert.DoesNotContain("img.jpg", output);
        Assert.Contains("X.flver", output);
        Assert.Contains("1 file(s): 1 would be fixed", output);
    }

    // ---- A fix, and a second run ----

    [Fact]
    public void AFailingFileIsFixedBackedUpAndCheckedAgain()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var (code, output, _) = Run("fix", path);
        Assert.Equal(CliApp.AllPass, code);
        Assert.Contains("X.flver", output);
        Assert.Contains("Winding order (front face)  fixed: ", output);
        Assert.Contains(@"backup: _backup\", output);
        Assert.Contains("after the fix: ", output);
        var backup = Assert.Single(Backups());
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.NotEqual(original, File.ReadAllBytes(path));
        Assert.Contains("1 file(s): 1 fixed, 0 with nothing to change, 0 not fixed", output);
    }

    [Fact]
    public void ASecondRunHasNothingToChangeAndMakesNoSecondBackup()
    {
        WriteFlver();
        Assert.Equal(CliApp.AllPass, Run("fix", folder).Code);
        var (code, output, _) = Run("fix", folder);
        Assert.Equal(CliApp.AllPass, code);
        Assert.Contains("nothing to change", output);
        // The backup folder is skipped, so the backup isn't fixed or listed.
        Assert.Single(Backups());
        Assert.Contains("1 file(s): 0 fixed, 1 with nothing to change, 0 not fixed", output);
    }

    // ---- The dry run ----

    [Fact]
    public void ADryRunWritesNothingAndSaysWhatWouldChange()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        var (code, output, _) = Run("fix", path, "--dry-run");
        Assert.Equal(File.ReadAllBytes(path), original);
        Assert.Empty(Backups());
        Assert.Contains("Winding order (front face)  would fix: ", output);
        Assert.DoesNotContain("backup:", output);
        Assert.Contains("1 file(s): 1 would be fixed, 0 with nothing to change, 0 would not be fixed", output);
        Assert.EndsWith("Nothing was written. To fix these files, run the same command without --dry-run." + Environment.NewLine, output);
        // The exit code is check's on the file as it is.
        Assert.Equal(Run("check", path).Code, code);
        Assert.Equal(CliApp.Found, code);
    }

    // ---- What is chosen ----

    [Theory]
    [InlineData("all")]
    [InlineData("failing")]
    [InlineData("failing-high")]
    [InlineData("failing-high-medium")]
    [InlineData("low-or-inconclusive")]
    public void EverySelectRuleIsAccepted(string rule)
    {
        var path = WriteFlver();
        Assert.NotEqual(CliApp.Error, Run("fix", path, "--select", rule, "--dry-run").Code);
    }

    [Fact]
    public void ChecksNarrowWhatIsFixed()
    {
        var path = WriteFlver();
        var (_, output, _) = Run("fix", path, "--checks", "tangent,w_rule", "--dry-run");
        Assert.DoesNotContain("Winding order", output);
        Assert.Contains("nothing to change", output);
    }

    [Theory]
    [InlineData("--select", "nope")]
    [InlineData("--select", "clear")]
    [InlineData("--select", "failing_high")]
    [InlineData("--checks", "culling")]
    [InlineData("--checks", "winding,nope")]
    [InlineData("--second-tangent", "sideways")]
    [InlineData("--second-tangent", "copy-where-copy")]
    [InlineData("--select")]
    public void AnUnknownValueIsAUsageError(params string[] option)
    {
        var path = WriteFlver();
        var (code, _, err) = Run(new[] { "fix", path }.Concat(option).ToArray());
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("ercc fix", err);
        Assert.Empty(Backups());
    }

    [Fact]
    public void AnInconclusiveItemIsSkippedUnlessConfirmed()
    {
        // No UVs: the tangent check can't count anything.
        var flver = ReadingTests.SmallFlver();
        flver.BufferLayouts[0].RemoveAll(m => m.Semantic == FLVER.LayoutSemantic.UV);
        foreach (var v in flver.Meshes[0].Vertices)
            v.UVs.Clear();
        var path = Write(flver, "NoUv.flver");
        var (_, skipped, _) = Run("fix", path, "--select", "low-or-inconclusive", "--checks", "tangent");
        Assert.Contains("Tangent direction  skipped: Inconclusive; add --confirm-inconclusive to fix it", skipped);
        Assert.Empty(Backups());
        var (_, confirmed, _) = Run("fix", path, "--select", "low-or-inconclusive", "--checks", "tangent", "--confirm-inconclusive");
        Assert.Contains("Tangent direction  not fixable: the mesh has no UVs", confirmed);
        Assert.Empty(Backups());
    }

    [Fact]
    public void ANeedUserReviewItemIsFixedWhenSelected()
    {
        // One vertex's W against the W rule: 2 of 6 corners off, so the W rule needs user review.
        var flver = FixTests.ToFlver(FLVER.LayoutType.Float4, CheckTests.Quad());
        var t = flver.Meshes[0].Vertices[0].Tangents[0];
        flver.Meshes[0].Vertices[0].Tangents[0] = t with { W = -t.W };
        var path = Write(flver, "Review.flver");
        Assert.Contains("W rule  Need User Review", Run("check", path).Out);
        Assert.Contains("nothing to change", Run("fix", path).Out);
        var (code, output, _) = Run("fix", path, "--select", "all", "--checks", "w_rule");
        Assert.Contains("W rule  fixed: ", output);
        Assert.Equal(CliApp.AllPass, code);
        Assert.Contains("W rule  Pass", Run("check", path).Out);
    }

    [Fact]
    public void AFileWithNoMeshesHasNothingToChange()
    {
        var path = Write(new FLVER2 { Header = { Version = 0x2001A }, Skeletons = new FLVER2.SkeletonSet() }, "Empty.flver");
        var (code, output, _) = Run("fix", path, "--select", "all");
        Assert.Equal(CliApp.AllPass, code);
        Assert.Contains("nothing to change", output);
        Assert.Empty(Backups());
    }

    // ---- The second tangent ----

    FLVER2 Read(string path) => FLVER2.Read(path);

    [Fact]
    public void TheSecondTangentFollowsTheOptionOrTheSavedSetting()
    {
        var along = new Vector4(1, 0, 0, -1);
        string Make(string name) => Write(FixTests.ToFlver(FLVER.LayoutType.Float4, true, CheckTests.Quad(tangent: along)), name);

        var copied = Make("Copied.flver");
        Assert.Equal(CliApp.AllPass, Run("fix", copied, "--checks", "tangent").Code);
        // The first tangent was rebuilt along +V, and the second followed it.
        Assert.All(Read(copied).Meshes[0].Vertices, v => Assert.NotEqual(along, v.Tangents[0]));
        Assert.All(Read(copied).Meshes[0].Vertices, v => Assert.Equal(v.Tangents[0], v.Tangents[1]));

        var left = Make("Left.flver");
        Run("fix", left, "--checks", "tangent", "--second-tangent", "leave");
        Assert.All(Read(left).Meshes[0].Vertices, v => Assert.Equal(along, v.Tangents[1]));

        var bySetting = Make("BySetting.flver");
        RunWith(new AppSettings { SecondTangent = "leave" }, "fix", bySetting, "--checks", "tangent");
        Assert.All(Read(bySetting).Meshes[0].Vertices, v => Assert.Equal(along, v.Tangents[1]));

        var flagWins = Make("FlagWins.flver");
        RunWith(new AppSettings { SecondTangent = "leave" }, "fix", flagWins, "--checks", "tangent", "--second-tangent", "always");
        Assert.All(Read(flagWins).Meshes[0].Vertices, v => Assert.NotEqual(along, v.Tangents[0]));
        Assert.All(Read(flagWins).Meshes[0].Vertices, v => Assert.Equal(v.Tangents[0], v.Tangents[1]));
        // Leaving it: the first tangent was still rebuilt.
        Assert.All(Read(left).Meshes[0].Vertices, v => Assert.NotEqual(along, v.Tangents[0]));
    }

    // ---- Files that aren't fixed ----

    [Fact]
    public void AReadOnlyFileIsNotFixedAndExitsTwo()
    {
        var path = WriteFlver();
        var original = File.ReadAllBytes(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var (code, output, _) = Run("fix", path);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("not fixed: the file is read-only", output);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Contains("1 file(s): 0 fixed, 0 with nothing to change, 1 not fixed", output);
    }

    [Fact]
    public void AnUnreadableFileExitsTwo()
    {
        var path = Path.Combine(folder, "bad.flver");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        var (code, output, _) = Run("fix", path);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("could not be read", output);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
    }

    [Fact]
    public void LeftoversAreListedAndKept()
    {
        var path = WriteFlver();
        var leftover = path + ".0a1b2c3d.ercc-tmp";
        File.WriteAllText(leftover, "tmp");
        var (_, output, _) = Run("fix", path);
        Assert.Contains("left as it is: X.flver.0a1b2c3d.ercc-tmp (from an earlier run)", output);
        Assert.Equal("tmp", File.ReadAllText(leftover));
    }

    // ---- Language ----

    [Fact]
    public void LangPicksTheChineseReport()
    {
        var path = WriteFlver();
        var (_, output, _) = Run("fix", path, "--lang", "zh-CN", "--dry-run");
        Assert.Contains("将修复：", output);
        Assert.Contains("预演：未写入任何文件。", output);
    }

    // ---- The check after the fix can't read the file (2026-11-23 review, bug 5) ----

    /// <summary>The re-check of a file written but not read back: no results, the read error and its kind.</summary>
    static Core.Output.ResultsJson.FileOutcome Unread(string name) =>
        new(name, null, Array.Empty<Core.Checks.CheckResult>(), "the fixed file is held by another program")
        {
            ReadErrorKind = Core.Flver.ReadErrorKind.Unreadable,
        };

    [Fact]
    public void AFlverWhoseRecheckCantReadItSaysSoAndExitsTwo()
    {
        var path = WriteFlver();
        var check = Core.Input.FileDiscovery.Check(path);
        var choice = Core.Fixes.FixChoice.Choose(check.Results, "all", null, false);
        var written = new Core.Writing.FileFixReport(path, Core.Writing.FileFixStatus.Written, null, null,
            Array.Empty<Core.Fixes.MeshFixOutcome>(), null, Unread("X.flver"), Array.Empty<string>());
        var output = new StringWriter();
        var report = new FixReport(output, CultureInfo.GetCultureInfo("en-GB"), dryRun: false);
        report.File(path, check, choice, written, null);
        report.Summary();
        Assert.Contains("  after the fix: the file could not be checked again: the fixed file is held by another program", output.ToString());
        Assert.DoesNotContain("after the fix: 0 pass", output.ToString());
        Assert.Equal(CliApp.Error, report.ExitCode);
    }

    [Fact]
    public void AMapWhoseRecheckCantReadItSaysSoAndExitsTwo()
    {
        var written = new Core.Writing.FileFixReport(Path.Combine(folder, "a_n.dds"), Core.Writing.FileFixStatus.Written, null, null,
            Array.Empty<Core.Fixes.MeshFixOutcome>(), null, Unread("a_n.dds"), Array.Empty<string>());
        var output = new StringWriter();
        var report = new FixReport(output, CultureInfo.GetCultureInfo("en-GB"), dryRun: false);
        report.Map(written, Array.Empty<Core.Checks.CheckResult>(), Array.Empty<string>(), null);
        report.Summary();
        Assert.Contains("  after the fix: the file could not be checked again: the fixed file is held by another program", output.ToString());
        Assert.DoesNotContain("after the fix: 0 pass", output.ToString());
        Assert.Equal(CliApp.Error, report.ExitCode);
    }

    // ---- A version another program saved during the fix, set aside by the swap (2026-11-23 review, bug N) ----

    [Fact]
    public void AVersionSetAsideDuringTheFixIsNamedAndTheFixStands()
    {
        var path = WriteFlver(reverse: false);
        var check = Core.Input.FileDiscovery.Check(path);
        var choice = Core.Fixes.FixChoice.Choose(check.Results, "all", null, false);
        string setAside = path + ".1a2b3c4d.ercc-old";
        var written = new Core.Writing.FileFixReport(path, Core.Writing.FileFixStatus.Written, null, null,
            Array.Empty<Core.Fixes.MeshFixOutcome>(), null, check, Array.Empty<string>()) { SetAside = setAside };
        var output = new StringWriter();
        var report = new FixReport(output, CultureInfo.GetCultureInfo("en-GB"), dryRun: false);
        report.File(path, check, choice, written, null);
        report.Summary();
        Assert.Contains("  set aside: X.flver.1a2b3c4d.ercc-old (another program saved this version during the fix)", output.ToString());
        Assert.Contains("1 file(s): 1 fixed, 0 with nothing to change, 0 not fixed", output.ToString());
        Assert.Equal(CliApp.AllPass, report.ExitCode);
    }
}
