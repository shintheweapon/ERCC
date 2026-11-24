using ERConventionChecker.Cli;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b part 3: <c>ercc to-dds</c>, through the command a user types, with the fake codec.</summary>
public sealed class ToDdsCliTests : MapCliRun
{
    [Fact]
    public void APassingImageIsSavedAsANewDds()
    {
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        var before = File.ReadAllBytes(image);
        var (code, output, _) = Run("to-dds", image);
        Assert.True(code == CliApp.AllPass, output);
        Assert.Contains("saved as a_n.dds", output);
        Assert.True(File.Exists(Path.Combine(folder, "a_n.dds")));
        Assert.Equal(before, File.ReadAllBytes(image));
        Assert.Empty(Backups());
        Assert.Contains("1 image(s): 1 saved as DDS, 0 not saved", output);
    }

    /// <summary>Same-named images from two folders are both saved, each named with its folder (2026-11-23 review, finding 2).</summary>
    [Fact]
    public void TwoSameNamedImagesAreBothSavedAndNamedByTheirFolders()
    {
        string a = Path.Combine(folder, "a"), b = Path.Combine(folder, "b");
        Write(@"a\a_n.png", Png(Directx(levels: 1)));
        Write(@"b\a_n.png", Png(Directx(levels: 1)));
        var (code, output, err) = Run("to-dds", a, b);
        Assert.True(code == CliApp.AllPass, output + err);
        var lines = Lines(output);
        Assert.Contains($"a_n.png ({a})", lines);
        Assert.Contains($"a_n.png ({b})", lines);
        Assert.Contains($"saved as a_n.dds ({a})", output);
        Assert.Contains($"saved as a_n.dds ({b})", output);
        Assert.True(File.Exists(Path.Combine(a, "a_n.dds")) && File.Exists(Path.Combine(b, "a_n.dds")));
        Assert.Contains("2 image(s): 2 saved as DDS, 0 not saved", output);
    }

    [Fact]
    public void AWrongImageWaitsForTheConfirmThenIsFixedInTheDdsOnly()
    {
        string image = Write("a_n.png", Png(Wrong(Directx(levels: 1))));
        var before = File.ReadAllBytes(image);
        var waiting = Run("to-dds", image);
        Assert.Equal(CliApp.Found, waiting.Code);
        Assert.Contains("would fix with --confirm-layout: flipped the green channel back to DirectX", waiting.Out);
        Assert.Single(Lines(waiting.Out), l => l.Contains("run the same command with --confirm-layout"));
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
        var (code, output, _) = Run("to-dds", image, "--confirm-layout");
        Assert.True(code == CliApp.AllPass, output);
        Assert.Contains("fixed: flipped the green channel back to DirectX", output);
        Assert.Equal(before, File.ReadAllBytes(image));
    }

    [Fact]
    public void AnExistingDdsIsBackedUpAndAReadOnlyOneIsRefused()
    {
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        string dds = Write("a_n.dds", new byte[] { 1, 2, 3 });
        var (code, output, _) = Run("to-dds", image);
        Assert.True(code == CliApp.AllPass, output);
        Assert.Contains("backup:", output);
        Assert.Single(Backups());
        File.SetAttributes(dds, FileAttributes.ReadOnly);
        var refused = Run("to-dds", image);
        Assert.Equal(CliApp.Error, refused.Code);
        Assert.Contains("the file is read-only", refused.Out);
    }

    [Theory]
    [InlineData("en", ": Not taken: to-dds saves PNG, TGA or TIF images as DDS.")]
    [InlineData("zh-CN", ": 未处理：to-dds 只把 PNG、TGA 或 TIF 图像另存为 DDS。")]
    public void FilesNamedThatAreNotImagesGetALineEachAndTheImageIsSaved(string language, string reason)
    {
        // Part 6: to-dds takes .png, .tga, .tif and .tiff only; a .dds or .flver named is not taken either.
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        string jpg = Write("b.jpg", CliTests.JpegStart), dds = Write("c.dds", new byte[] { 1 }), flver = Write("d.flver", new byte[] { 1 });
        var (code, output, err) = Run("to-dds", image, jpg, dds, flver, "--dry-run", "--lang", language);
        Assert.Equal(CliApp.Error, code);
        foreach (var name in new[] { "b.jpg", "c.dds", "d.flver" })
            Assert.Contains(name + reason, err);
        Assert.Contains(language == "en" ? "1 image(s): 1 would be saved as DDS" : "a_n.png", output);
        Assert.DoesNotContain("b.jpg", output);
    }

    [Fact]
    public void AJpgInAFolderGivesNoLine()
    {
        Write(@"p\x_n.png", Png(Directx(levels: 1)));
        Write(@"p\e.jpg", CliTests.JpegStart);
        var (code, output, err) = Run("to-dds", Path.Combine(folder, "p"), "--dry-run");
        Assert.True(code == CliApp.AllPass, output + err);
        Assert.DoesNotContain("e.jpg", err + output);
    }

    [Fact]
    public void ADryRunSavesNothing()
    {
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        var (code, output, _) = Run("to-dds", image, "--dry-run");
        Assert.True(code == CliApp.AllPass, output);
        Assert.Contains("1 image(s): 1 would be saved as DDS, 0 would not be saved", output);
        Assert.Contains("without --dry-run", output);
        Assert.False(File.Exists(Path.Combine(folder, "a_n.dds")));
    }

    [Fact]
    public void AFolderGivesItsImagesAndTwoNamingOneDdsRefuseTheSecond()
    {
        string png = Write(@"p\a_n.png", Png(Directx(levels: 1)));
        string tga = Write(@"p\a_n.tga", ImageBytes.Tga(512, 256, 3, (x, y, c) => 128));
        Write(@"p\b_a.png", Png(Directx(levels: 1)));
        var (code, output, _) = Run("to-dds", Path.Combine(folder, "p"));
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("saved as a_n.dds", output);
        Assert.Contains("another image in this run is saved as the same DDS", output);
        Assert.DoesNotContain("b_a", output);
        Assert.True(Lines(output).IndexOf("a_n.png") < Lines(output).IndexOf("a_n.tga"), output);
        _ = (png, tga);
    }

    [Fact]
    public void AMapThatMayNotBeANormalMapAsksFirst()
    {
        var top = Directx(256, 256, 1).Levels[0];
        string image = Write("a_n.png", Png(new MapImage(new[] { top with { Green = top.Red } })));
        var refused = Run("to-dds", image);
        Assert.Equal(CliApp.Error, refused.Code);
        Assert.Contains("--confirm-not-normal", refused.Out);
        Assert.Contains("saved as a_n.dds", Run("to-dds", image, "--confirm-not-normal").Out);
    }

    [Fact]
    public void TheLargeMapWarningIsForABc7Save()
    {
        string image = Write("a_n.png", Png(Directx(4096, 64, 1)));
        Assert.Contains("Large-map warning: a_n.png is 4,096 x 64", Run("to-dds", image, "--dry-run", "--dds-format", "bc7").Out);
        Assert.DoesNotContain("Large-map warning", Run("to-dds", image, "--dry-run").Out);
        Assert.DoesNotContain("Large-map warning", Run("to-dds", image, "--dry-run", "--dds-format", "bc7", "--no-large-map-warning").Out);
    }

    [Fact]
    public void NoImageOrNoTexconvIsAnError()
    {
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        var none = Run("to-dds", Path.Combine(folder, "empty"));
        Assert.Equal(CliApp.Error, none.Code);
        Assert.Contains("No PNG, TGA or TIF images found.", none.Err);
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        var (code, output, _) = RunWith(new AppSettings(), "to-dds", image);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("texconv is not set", output);
    }

    [Fact]
    public void BadArgumentsAreUsageErrors()
    {
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        foreach (var extra in new[] { new[] { "--dds-only" }, new[] { "--source", image, image }, new[] { "--dds-format" }, new[] { "--select", "all" } })
        {
            var (code, _, error) = Run(new[] { "to-dds", image }.Concat(extra).ToArray());
            Assert.True(code == CliApp.Error && error.Contains("Usage:"), string.Join(" ", extra));
        }
    }

    [Fact]
    public void TheTimeLimitsAndTheFormatComeFromTheSettingsAndTheOptions()
    {
        string image = Write("a_n.png", Png(Directx(levels: 1)));
        var settings = Settings with { DecodeTimeoutMinutes = 2, EncodeTimeoutMinutes = 30, FixedMapFormat = MapWriteOptions.Bc7 };
        RunWith(settings, "to-dds", image, "--dry-run");
        Assert.Contains(Codec.Calls, c => c.Target?.Format == "BC7_UNORM");
        RunWith(settings, "to-dds", image, "--dry-run", "--decode-timeout", "1", "--encode-timeout", "unlimited");
        Assert.Equal(new[]
        {
            new TexconvTimes(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(30)),
            new TexconvTimes(TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan),
        }, Times);
    }
}
