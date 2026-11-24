using ERConventionChecker.Cli;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b part 3: <c>ercc fix</c> with normal maps, through the command a user types, with the fake codec.</summary>
public sealed class MapFixCliTests : MapCliRun
{
    string Flver(string relative)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        return path;
    }

    string WrongDds(string relative = "a_n.dds") => Write(relative, Dds32(Wrong(Directx())));

    // Inputs, and maps without texconv.

    [Fact]
    public void WithoutTexconvTheFlverIsFixedAndTheMapIsReported()
    {
        Flver(@"p\x.flver");
        string map = WrongDds(@"p\x_n.dds");
        var before = File.ReadAllBytes(map);
        var (code, output, _) = RunWith(new AppSettings(), "fix", Path.Combine(folder, "p"));
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("texconv is not set", output);
        Assert.Single(Backups(), b => b.EndsWith("x.flver"));
        Assert.Equal(before, File.ReadAllBytes(map));
        Assert.Contains("2 file(s):", output);
    }

    [Theory]
    [InlineData("winding", true, false)]
    [InlineData("layout", false, true)]
    [InlineData("winding,dds_format", true, true)]
    public void ChecksTakeTheFlverFilesTheMapsOrBoth(string checks, bool flver, bool map)
    {
        Flver(@"p\x.flver");
        WrongDds(@"p\x_n.dds");
        var (_, output, error) = Run("fix", Path.Combine(folder, "p"), "--checks", checks, "--dry-run");
        Assert.True(error.Length == 0, error);
        Assert.Equal(flver, Lines(output).Contains("x.flver"));
        Assert.Equal(map, Lines(output).Contains("x_n.dds"));
    }

    // A DDS by itself, and the confirm.

    [Fact]
    public void ALayoutFixNotConfirmedIsListedNothingIsWrittenAndTheHintComesOnce()
    {
        string a = WrongDds("a_n.dds"), b = WrongDds("b_n.dds");
        var before = File.ReadAllBytes(a);
        var (code, output, _) = Run("fix", folder, "--select", "all");
        var lines = Lines(output);
        Assert.Equal(2, lines.Count(l => l.Contains("would fix with --confirm-layout and either --source <dds> <image> or --dds-only: flipped the green channel back to DirectX")));
        Assert.Single(lines, l => l.Contains("run the same command with --confirm-layout"));
        Assert.DoesNotContain("  nothing to change", lines);
        Assert.Equal(before, File.ReadAllBytes(a));
        Assert.Empty(Backups());
        Assert.NotEqual(CliApp.Error, code);
    }

    [Fact]
    public void ADdsLayoutFixNeedsItsSourceOrDdsOnly()
    {
        string map = WrongDds();
        var refused = Run("fix", map, "--select", "all", "--confirm-layout");
        Assert.Equal(CliApp.Error, refused.Code);
        Assert.Contains("needs its source image (--source <dds> <image>), or the DDS-only fix (--dds-only)", refused.Out);
        var (code, output, _) = Run("fix", map, "--select", "all", "--confirm-layout", "--dds-only");
        Assert.True(code != CliApp.Error, output);
        Assert.Contains("fixed: flipped the green channel back to DirectX", output);
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(map));
        Assert.Single(Backups());
        Assert.Contains("after the fix:", output);
        Assert.DoesNotContain("mesh 0", output);
    }

    [Fact]
    public void ADryRunSaysWhatItWouldFixWithTheWarningAndWritesNothing()
    {
        string map = WrongDds();
        var before = File.ReadAllBytes(map);
        var (_, output, _) = Run("fix", map, "--select", "all", "--confirm-layout", "--dds-only", "--dry-run");
        Assert.Contains("would fix: flipped the green channel back to DirectX", output);
        Assert.Contains("DDS warning:", output);
        Assert.Equal(before, File.ReadAllBytes(map));
        Assert.Empty(Backups());
    }

    [Fact]
    public void AnSrgbDdsIsRelabelledWithNoConfirmAndNoWarning()
    {
        string map = Write("a_n.dds", FakeCodec.Srgb32(Directx()));
        var (code, output, _) = Run("fix", map);
        Assert.True(code != CliApp.Error, output);
        Assert.Contains("fixed: now stored as UNORM, not sRGB", output);
        Assert.DoesNotContain("warning", output, StringComparison.OrdinalIgnoreCase);
    }

    // The warnings.

    [Fact]
    public void TheDdsWarningPrintsOnceInFullThenALinePerMap()
    {
        WrongDds("a_n.dds");
        WrongDds("b_n.dds");
        var (_, output, _) = Run("fix", folder, "--select", "all", "--confirm-layout", "--dds-only");
        Assert.Single(Lines(output), l => l.StartsWith("DDS warning: a_n.dds"));
        Assert.Single(Lines(output), l => l.Contains("b_n.dds: fixed by itself, as the DDS warning above says"));
    }

    [Fact]
    public void TheDdsWarningIsLeftOutByItsSettingOrOptionAndDdsOnlyIsStillNeeded()
    {
        string map = WrongDds();
        var bySetting = RunWith(Settings with { WarnBeforeDdsReencode = false }, "fix", map, "--select", "all", "--confirm-layout", "--dds-only", "--dry-run");
        var byOption = Run("fix", map, "--select", "all", "--confirm-layout", "--dds-only", "--dry-run", "--no-dds-warning");
        Assert.DoesNotContain("DDS warning", bySetting.Out);
        Assert.DoesNotContain("DDS warning", byOption.Out);
        var refused = RunWith(Settings with { WarnBeforeDdsReencode = false }, "fix", map, "--select", "all", "--confirm-layout", "--no-dds-warning");
        Assert.Contains("needs its source image", refused.Out);
    }

    [Fact]
    public void TheLargeMapWarningIsForABc7WriteOverTheLargeSide()
    {
        string large = Write("large_n.dds", Dds32(Wrong(Directx(4096, 64, 1))));
        string[] Fix(params string[] more) => new[] { "fix", large, "--select", "all", "--confirm-layout", "--dds-only", "--dry-run" }.Concat(more).ToArray();
        Assert.Contains("Large-map warning: large_n.dds is 4,096 x 64", Run(Fix("--dds-format", "bc7")).Out);
        Assert.DoesNotContain("Large-map warning", Run(Fix("--dds-format", "r8g8b8a8")).Out);
        Assert.DoesNotContain("Large-map warning", Run(Fix("--dds-format", "bc7", "--no-large-map-warning")).Out);
        Assert.DoesNotContain("Large-map warning", RunWith(Settings with { WarnBeforeLargeBc7 = false }, Fix("--dds-format", "bc7")).Out);
        string small = WrongDds("small_n.dds");
        Assert.DoesNotContain("Large-map warning", Run("fix", small, "--select", "all", "--confirm-layout", "--dds-only", "--dry-run", "--dds-format", "bc7").Out);
    }

    // A DDS and its source image.

    (string Dds, string Image) Pair(MapImage dds, MapImage image, string sub = "pair", int channels = 3, int bits = 8) =>
        (Write($@"{sub}\a_n.dds", Dds32(dds)), Write($@"{sub}\a_n.png", Png(image, channels, bits)));

    /// <summary>Same-named maps from two folders are both fixed, each named with its folder (2026-11-23 review, finding 2).</summary>
    [Fact]
    public void TwoSameNamedMapsInTwoFoldersAreBothNamedByTheirFolders()
    {
        string first = WrongDds(@"q1\a_n.dds"), second = WrongDds(@"q2\a_n.dds");
        var (_, output, err) = Run("fix", Path.Combine(folder, "q1"), Path.Combine(folder, "q2"), "--select", "all", "--confirm-layout", "--dds-only", "--dry-run");
        var lines = Lines(output);
        Assert.True(lines.Contains($"a_n.dds ({Path.Combine(folder, "q1")})") && lines.Contains($"a_n.dds ({Path.Combine(folder, "q2")})"), output + err);
        Assert.Equal(2, lines.Count(l => l.Contains("would fix: flipped the green channel back to DirectX")));
        Assert.True(File.Exists(first) && File.Exists(second));
    }

    [Fact]
    public void TwoSameNamedPairsAreNamedByTheirFoldersSourcesToo()
    {
        var (dds1, image1) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)), sub: "p1");
        var (dds2, image2) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)), sub: "p2");
        var (_, output, err) = Run("fix", dds1, dds2, "--source", dds1, image1, "--source", dds2, image2, "--select", "all", "--confirm-layout", "--dry-run");
        var lines = Lines(output);
        foreach (var path in new[] { dds1, dds2, image1, image2 })
            Assert.True(lines.Contains($"{Path.GetFileName(path)} ({Path.GetDirectoryName(path)})"), path + Environment.NewLine + output + err);
    }

    [Fact]
    public void APairThatAgreesIsFixedBoth()
    {
        var (dds, image) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)));
        var (code, output, _) = Run("fix", dds, "--source", dds, image, "--select", "all", "--confirm-layout");
        Assert.True(code != CliApp.Error, output);
        Assert.Equal(2, Backups().Length);
        var lines = Lines(output);
        Assert.True(lines.IndexOf("a_n.png") >= 0 && lines.IndexOf("a_n.png") < lines.IndexOf("a_n.dds"), output);
    }

    /// <summary>
    /// A source image that can't be used gets its line with the reason, and the DDS its own line naming it; both are
    /// counted as not fixed (2026-11-23 review, bug 8). Before, the DDS had no line.
    /// </summary>
    [Fact]
    public void ADdsWhoseSourceCantBeUsedHasItsOwnLine()
    {
        var (dds, image) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)));
        File.SetAttributes(image, FileAttributes.ReadOnly);
        try
        {
            var (code, output, _) = Run("fix", dds, "--source", dds, image, "--select", "all", "--confirm-layout");
            Assert.Equal(CliApp.Error, code);
            var lines = Lines(output);
            Assert.Equal("  not fixed: the file is read-only (the file is read-only)", lines[lines.IndexOf("a_n.png") + 1]);
            Assert.Equal("  not fixed: its source image can't be used (a_n.png)", lines[lines.IndexOf("a_n.dds") + 1]);
            Assert.Contains("2 file(s): 0 fixed, 0 with nothing to change, 2 not fixed", output);
            Assert.Empty(Backups());
        }
        finally
        {
            File.SetAttributes(image, FileAttributes.Normal);
        }
    }

    [Fact]
    public void APairThatDiffersIsRefusedWithEveryDifferenceAndTheChoice()
    {
        var (dds, image) = Pair(Wrong(Directx()), Directx(levels: 1));
        byte[] ddsBefore = File.ReadAllBytes(dds), imageBefore = File.ReadAllBytes(image);
        var (code, output, _) = Run("fix", dds, "--source", dds, image, "--select", "all", "--confirm-layout");
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("layout: the image reads as DirectX, the DDS as green inverted", output);
        Assert.Contains($"choose which to use with --use-source {dds} or --use-dds {dds}", output);
        Assert.Equal(ddsBefore, File.ReadAllBytes(dds));
        Assert.Equal(imageBefore, File.ReadAllBytes(image));
    }

    [Fact]
    public void UsingTheSourceRebuildsTheDdsAndUsingTheDdsLeavesTheImage()
    {
        var (dds, image) = Pair(Wrong(Directx()), Directx(levels: 1));
        var imageBytes = File.ReadAllBytes(image);
        var useDds = Run("fix", dds, "--source", dds, image, "--use-dds", dds, "--select", "all", "--confirm-layout", "--dry-run");
        Assert.Contains("would fix: flipped the green channel back to DirectX", useDds.Out);
        Assert.Contains("DDS warning:", useDds.Out);
        var useSource = Run("fix", dds, "--source", dds, image, "--use-source", dds, "--select", "all", "--confirm-layout");
        Assert.True(useSource.Code != CliApp.Error, useSource.Out);
        Assert.Equal(imageBytes, File.ReadAllBytes(image));
        // The image reads DirectX, so it is left as it is; the DDS is rebuilt from it, undoing the DDS's own reading.
        var lines = Lines(useSource.Out);
        Assert.Equal("  nothing to change", lines[lines.IndexOf("a_n.png") + 1]);
        Assert.Contains("fixed: flipped the green channel back to DirectX", lines[lines.IndexOf("a_n.dds") + 1]);
    }

    /// <summary>
    /// Using the DDS fixes it when its source image is read-only: the image isn't written (2026-11-23 review, bug 1).
    /// Before, the run refused the pair because the image was read-only.
    /// </summary>
    [Fact]
    public void UsingTheDdsFixesItWhenTheSourceIsReadOnly()
    {
        var (dds, image) = Pair(Wrong(Directx()), Directx(levels: 1));
        File.SetAttributes(image, FileAttributes.ReadOnly);
        try
        {
            var (code, output, _) = Run("fix", dds, "--source", dds, image, "--use-dds", dds, "--select", "all", "--confirm-layout");
            Assert.True(code != CliApp.Error, output);
            Assert.DoesNotContain("read-only", output);
            var lines = Lines(output);
            Assert.Contains("fixed: flipped the green channel back to DirectX", lines[lines.IndexOf("a_n.dds") + 1]);
        }
        finally
        {
            File.SetAttributes(image, FileAttributes.Normal);
        }
    }

    [Fact]
    public void A16BitRgbSourceAsksBeforeItGainsAnAlpha()
    {
        var (dds, image) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)), bits: 16);
        var refused = Run("fix", dds, "--source", dds, image, "--select", "all", "--confirm-layout");
        Assert.Equal(CliApp.Error, refused.Code);
        Assert.Contains("--accept-alpha", refused.Out);
        Assert.Empty(Backups());
        var accepted = Run("fix", dds, "--source", dds, image, "--select", "all", "--confirm-layout", "--accept-alpha");
        Assert.True(accepted.Code != CliApp.Error, accepted.Out);
        Assert.Equal(2, Backups().Length);
    }

    [Fact]
    public void AnImageNamedDirectlyIsFixedInPlace()
    {
        string image = Write("a_n.png", Png(Wrong(Directx(levels: 1))));
        var (code, output, _) = Run("fix", image, "--select", "all", "--confirm-layout");
        Assert.True(code != CliApp.Error, output);
        Assert.Contains("fixed: flipped the green channel back to DirectX", output);
        Assert.Single(Backups());
        Assert.DoesNotContain("DDS warning", output);
    }

    [Fact]
    public void AMapThatMayNotBeANormalMapAsksFirst()
    {
        // Red equal to green: a tie (no layout fix) that may not be a normal map, stored as sRGB so a fix is chosen.
        var top = Directx(256, 256, 1).Levels[0];
        string map = Write("a_n.dds", FakeCodec.Srgb32(new MapImage(new[] { top with { Green = top.Red } })));
        var refused = Run("fix", map);
        Assert.Equal(CliApp.Error, refused.Code);
        Assert.Contains("--confirm-not-normal", refused.Out);
        var (code, output, _) = Run("fix", map, "--confirm-not-normal");
        Assert.True(code != CliApp.Error, output);
        Assert.Contains("fixed: now stored as UNORM, not sRGB", output);
    }

    // Duplicates and bad arguments.

    [Fact]
    public void ASourceDdsOutsideTheInputsIsAddedAndASourceNamedDirectlyIsFixedOnce()
    {
        var (dds, image) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)), sub: "other");
        string elsewhere = Directory.CreateDirectory(Path.Combine(folder, "empty")).FullName;
        var (code, output, _) = Run("fix", elsewhere, image, "--source", dds, image, "--select", "all", "--confirm-layout");
        Assert.True(code != CliApp.Error, output);
        Assert.Single(Lines(output), l => l == "a_n.png");
        Assert.Single(Lines(output), l => l == "a_n.dds");
        Assert.Equal(2, Backups().Length);
    }

    [Fact]
    public void OneNameInTwoFoldersFixesBoth()
    {
        // Since the 2026-11-23 review (finding 2): every file is fixed, whatever its name; before, only the first.
        string first = WrongDds(@"r\a\x_n.dds"), second = WrongDds(@"r\b\x_n.dds");
        Run("fix", Path.Combine(folder, "r"), "--select", "all", "--confirm-layout", "--dds-only");
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(first));
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(second));
    }

    [Fact]
    public void PairsAndChoicesThatContradictAreUsageErrors()
    {
        var (dds, image) = Pair(Wrong(Directx()), Wrong(Directx(levels: 1)));
        string other = WrongDds(@"x\b_n.dds");
        string image2 = Write(@"x\b_n.png", Png(Directx(levels: 1)));
        var cases = new[]
        {
            new[] { "--source", dds, image, "--source", dds, image2 },
            new[] { "--source", dds, image, "--source", other, image },
            new[] { "--source", dds, dds },
            new[] { "--source", dds, image, "--use-dds", other },
            new[] { "--source", dds, image, "--use-dds", dds, "--use-source", dds },
            new[] { "--source", dds },
            new[] { "--dds-format", "bc6" },
            new[] { "--bc7-encoder", "fast" },
            new[] { "--decode-timeout", "3" },
            new[] { "--encode-timeout", "0" },
        };
        foreach (var extra in cases)
        {
            var (code, _, error) = Run(new[] { "fix", dds }.Concat(extra).ToArray());
            Assert.True(code == CliApp.Error && error.Contains("Usage:"), string.Join(" ", extra));
        }
    }

    [Fact]
    public void TheUsageNamesTheNewOptionsAndToDds()
    {
        foreach (var culture in new[] { Core.Output.Text.English, Core.Output.Text.Chinese })
        {
            string usage = Core.Output.Text.Get("cli.usage", culture);
            foreach (var option in new[] { "--source <dds> <", "--use-source <dds>", "--use-dds <dds>", "--dds-only", "--confirm-layout",
                "--confirm-not-normal", "--accept-alpha", "--dds-format r8g8b8a8|bc7", "--bc7-encoder cpu|gpu", "--decode-timeout",
                "--encode-timeout", "--no-dds-warning", "--no-large-map-warning", "ercc to-dds", "layout,dds_format" })
                Assert.True(usage.Contains(option), $"{culture.Name}: {option}");
        }
    }

    // The settings and options reach the run.

    [Fact]
    public void TheTimeLimitsComeFromTheSettingsAndTheOptions()
    {
        string map = WrongDds();
        var settings = Settings with { DecodeTimeoutMinutes = 10, EncodeTimeoutMinutes = 60 };
        RunWith(settings, "check", map);
        RunWith(settings, "check", map, "--decode-timeout", "30");
        RunWith(settings, "fix", map, "--dry-run");
        RunWith(settings, "fix", map, "--dry-run", "--decode-timeout", "unlimited", "--encode-timeout", "5");
        Assert.Equal(new[]
        {
            new TexconvTimes(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(60)),
            new TexconvTimes(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)),
            new TexconvTimes(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(60)),
            new TexconvTimes(Timeout.InfiniteTimeSpan, TimeSpan.FromMinutes(5)),
        }, Times);
    }

    [Fact]
    public void TheFormatAndEncoderComeFromTheSettingsAndTheOptions()
    {
        string map = WrongDds();
        string[] Fix(params string[] more) => new[] { "fix", map, "--select", "all", "--confirm-layout", "--dds-only", "--dry-run" }.Concat(more).ToArray();
        TexconvTarget? Encoded()
        {
            var target = Codec.Calls.LastOrDefault(c => c.Call == "encode").Target;
            Codec = new FakeCodec { RealImages = true };
            return target;
        }
        var bc7Gpu = Settings with { FixedMapFormat = MapWriteOptions.Bc7, Bc7Encoder = MapWriteOptions.Gpu };
        RunWith(bc7Gpu, Fix());
        Assert.Equal(TexconvTarget.Bc7(10, useGpu: true), Encoded());
        RunWith(bc7Gpu, Fix("--bc7-encoder", "cpu"));
        Assert.Equal(TexconvTarget.Bc7(10, useGpu: false), Encoded());
        RunWith(bc7Gpu, Fix("--dds-format", "r8g8b8a8"));
        Assert.Null(Encoded());
        RunWith(Settings, Fix("--dds-format", "bc7"));
        Assert.Equal(TexconvTarget.Bc7(10, useGpu: false), Encoded());
    }
}
