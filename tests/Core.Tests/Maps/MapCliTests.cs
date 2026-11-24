using System.Globalization;
using System.Text.Json;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: maps in the JSON and text reports, and in <c>ercc check</c>.</summary>
public sealed class MapCliTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapcli_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    (int Code, string Out, string Err) Run(AppSettings settings, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), settings with { CrashLogFolder = Path.Combine(folder, "logs") });
        return (code, output.ToString(), error.ToString());
    }

    (int Code, string Out, string Err) Run(params string[] args) => Run(new AppSettings(), args);

    string Write(string relative, byte[] bytes)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    string WriteFlver(string relative) => Write(relative, ReadingTests.SmallFlver().Write());

    ResultsJson.FileOutcome MapOutcome() =>
        MapFiles.Check(Write("m_n.dds", DdsBytes.Dx10(1024, 1024)), new FakeTexconv { Pixels = _ => Synthetic.R16Bytes("directx+", 1024, 1024) });

    [Fact]
    public void TheJsonGivesEveryFileItsKindAndMapsNoMesh()
    {
        var flver = FileDiscovery.Check(WriteFlver("f.flver"));
        var files = JsonDocument.Parse(ResultsJson.Write(new[] { flver, MapOutcome() })).RootElement.GetProperty("files").EnumerateArray().ToList();
        Assert.Equal(new[] { "flver", "normal_map" }, files.Select(f => f.GetProperty("kind").GetString()));
        Assert.All(files[0].GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Number, r.GetProperty("mesh").ValueKind));
        Assert.All(files[1].GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("mesh").ValueKind));
        Assert.Equal(new[] { "layout", "dds_format", "normal_like" },
            files[1].GetProperty("results").EnumerateArray().Select(r => r.GetProperty("check").GetString()));
    }

    /// <summary>numbers-between-programs: a value whose shortest form has more digits than a float's reads back exactly.</summary>
    [Fact]
    public void ACorrelationReadsBackBitForBit()
    {
        double value = 0.1 + 0.2;
        var row = new CheckResult("m_n.dds", 0, LayoutCheck.Id, Verdict.Pass, Confidence.High, "layout.directx",
            new Dictionary<string, double> { ["directx"] = value, ["swapped"] = 0.7314453125, ["tiles"] = 4, ["agree"] = 1 });
        var outcome = new ResultsJson.FileOutcome("m_n.dds", null, new[] { row }, null) { Kind = ResultsJson.NormalMapKind };
        var numbers = JsonDocument.Parse(ResultsJson.Write(new[] { outcome })).RootElement.GetProperty("files")[0].GetProperty("results")[0].GetProperty("numbers");
        Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(numbers.GetProperty("directx").GetDouble()));
        Assert.Equal(0.7314453125, numbers.GetProperty("swapped").GetDouble());
    }

    [Fact]
    public void TheTextGivesAMapsRowsWithoutAMesh()
    {
        var text = new StringWriter();
        ResultsText.Write(new[] { MapOutcome() }, new Dictionary<ResultsJson.FileOutcome, LogWrite>(), text, Text.English);
        var lines = text.ToString().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("m_n.dds", lines[0]);
        Assert.StartsWith("  Normal-map layout  Pass  High  reads as DirectX", lines[1]);
        Assert.StartsWith("  Texture format  Info  BC7_UNORM", lines[2]);
        Assert.StartsWith("  Looks like a normal map  Pass  High  red-green correlation", lines[3]);
        Assert.DoesNotContain("mesh", text.ToString());
    }

    [Theory]
    [InlineData("en-GB", "could not be checked: texconv is not set, or not found where it is set (Settings, or ercc --texconv) (texconv is not set)")]
    [InlineData("zh-CN", "无法检查：未设置 texconv，或在所设路径找不到它（在设置中设置，或用 ercc --texconv）（texconv is not set）")]
    public void AMapsReadErrorIsItsKindsTextWithTheDetail(string culture, string expected)
    {
        var outcome = MapFiles.Check(Write("m_n.dds", DdsBytes.Dx10(4, 4)), null);
        var text = new StringWriter();
        ResultsText.Write(new[] { outcome }, new Dictionary<ResultsJson.FileOutcome, LogWrite>(), text, culture == "zh-CN" ? Text.Chinese : Text.English);
        Assert.Equal("  " + expected, text.ToString().Split('\n')[1].TrimEnd('\r'));
    }

    [Fact]
    public void WithoutTexconvAFolderOfAFlverAndItsMapExitsTwoAndTheFlverIsUnchanged()
    {
        string part = Path.Combine(folder, "part");
        WriteFlver(@"part\p.flver");
        Write(@"part\p_n.dds", DdsBytes.Dx10(4, 4));
        var alone = Run("check", Path.Combine(part, "p.flver"));
        var (code, output, _) = Run("check", part);
        Assert.Equal(CliApp.Error, code);
        var lines = output.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int map = lines.IndexOf("p_n.dds");
        Assert.True(map > 0, output);
        Assert.Contains("texconv is not set", lines[map + 1]);
        Assert.Equal(alone.Out.Split('\n').Select(l => l.TrimEnd('\r')).TakeWhile(l => !l.Contains("file(s):")), lines.Take(map));
        Assert.Contains("1 not read", output);
    }

    // A --texconv that names no file (2026-11-23 review, bug 13, the user's choice): an error only when the run has
    // maps. Before, it stopped every check and fix, FLVER-only ones too, with exit code 2.

    /// <summary>A control: with a map among the inputs, the missing texconv stops the run before anything is checked or fixed.</summary>
    [Theory]
    [InlineData("check")]
    [InlineData("fix")]
    public void ATexconvOptionNamingNoFileIsAnErrorWhenThereAreMaps(string command)
    {
        string map = Write("m_n.dds", DdsBytes.Dx10(4, 4));
        var args = command == "fix"
            ? new[] { "fix", "--dry-run", "--texconv", Path.Combine(folder, "none.exe"), WriteFlver("f.flver"), map }
            : new[] { "check", "--texconv", Path.Combine(folder, "none.exe"), WriteFlver("f.flver"), map };
        var (code, output, error) = Run(args);
        Assert.Equal(CliApp.Error, code);
        Assert.Equal("", output);
        Assert.Contains("texconv not found", error);
    }

    /// <summary>A run with FLVER files only doesn't use texconv, so a --texconv that names no file changes nothing.</summary>
    [Theory]
    [InlineData("check")]
    [InlineData("fix")]
    public void AFlverOnlyRunIgnoresATexconvOptionNamingNoFile(string command)
    {
        string flver = WriteFlver("f.flver");
        var plain = command == "fix" ? new[] { "fix", "--dry-run", flver } : new[] { "check", flver };
        var without = Run(plain);
        var with = Run(plain.Concat(new[] { "--texconv", Path.Combine(folder, "none.exe") }).ToArray());
        Assert.DoesNotContain("texconv not found", with.Err);
        Assert.Equal((without.Code, without.Out), (with.Code, with.Out));
        Assert.NotEqual("", with.Out);
    }

    [Fact]
    public void ASavedTexconvPathThatIsGoneGivesEachMapItsPath()
    {
        string gone = Path.Combine(folder, "gone", "texconv.exe");
        string map = Write("m_n.dds", DdsBytes.Dx10(4, 4));
        var (code, output, _) = Run(new AppSettings { TexconvPath = gone }, "check", map);
        Assert.Equal(CliApp.Error, code);
        Assert.Contains($"texconv not found at {gone}", output);
    }

    [Fact]
    public void NoFlverAndNoMapFoundSaysSo()
    {
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        var (code, _, error) = Run("check", Path.Combine(folder, "empty"));
        Assert.Equal(CliApp.Error, code);
        Assert.Contains("No .flver files or normal maps found.", error);
    }

    [Fact]
    public void TheUsageNamesTheNewOptionAndInputs()
    {
        foreach (var culture in new[] { Text.English, Text.Chinese })
        {
            string usage = Text.Get("cli.usage", culture);
            Assert.Contains("[--texconv <", usage);
            Assert.Contains("_n.dds", usage);
        }
    }

    /// <summary>Opt-in: 8-bit and 16-bit PNGs (written by texconv from a known map) through <c>ercc check</c>.</summary>
    [TexconvFact]
    public void PngsOf8And16BitsAreChecked()
    {
        string source = Write(@"src\m_n.dds", Synthetic.R16Bytes("directx+", 1024, 1024, 16));
        foreach (var (format, bits) in new[] { ("R8G8B8A8_UNORM", 8), ("R16G16B16A16_UNORM", 16) })
        {
            string out_ = Directory.CreateDirectory(Path.Combine(folder, $"png{bits}")).FullName;
            var made = ProcessRun.Run(TexconvFactAttribute.Path, new[] { "-nologo", "-f", format, "-ft", "png", "-y", "-o", out_, source }, TexconvLimits.DefaultDecode, 1L << 30);
            Assert.Equal(0, made.ExitCode);
            string png = Path.Combine(out_, "m_n.png");
            var (code, output, error) = Run("check", "--texconv", TexconvFactAttribute.Path, png);
            Assert.True(code == CliApp.AllPass, output + error);
            Assert.Contains("Normal-map layout  Pass  High", output);
            Assert.Contains($"PNG image, {bits} bits per channel", output);
        }
    }
}
