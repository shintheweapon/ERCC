using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Tests.Malformed;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5b part 3, opt-in: <c>ercc fix</c> and <c>ercc to-dds</c> with the real texconv (ERCC_TEXCONV), the fake codec's
/// images against the real texconv's reading of them, and damaged copies of a game map (ERCC_PARTS as well) through
/// <c>ercc fix</c>.
/// </summary>
public sealed class RealMapCliTests(ITestOutputHelper log) : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_realcli_{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    AppSettings Settings => new() { TexconvPath = TexconvFactAttribute.Path, CrashLogFolder = Path.Combine(folder, "logs") };

    (int Code, string Out) Run(params string[] args)
    {
        var output = new StringWriter();
        int code = CliApp.Run(args, output, new StringWriter(), CultureInfo.GetCultureInfo("en-GB"), Settings);
        return (code, output.ToString());
    }

    string Write(string relative, byte[] bytes)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    static MapImage Directx(int levels = 10) => MapTransformTests.Image("directx+", 512, 256, 8, levels);

    /// <summary>The fake codec reads the hand-made images as texconv does: the same values in every channel and the same format.</summary>
    [TexconvFact]
    public void TheFakeReadsEveryHandMadeImageAsTexconvDoes()
    {
        var texconv = new TexconvProcess(TexconvFactAttribute.Path);
        var fake = new FakeCodec();
        foreach (var (name, bytes) in RealTexconvTests.ImageKinds())
        {
            string path = Write(name, bytes);
            (MapLevel Top, string Format) Decode(ITexconv codec, string sub)
            {
                string output = Directory.CreateDirectory(Path.Combine(folder, sub, Path.GetFileNameWithoutExtension(name))).FullName;
                var result = codec.Decode(path, output, true, 1);
                Assert.True(result.ExitCode == 0, $"{name}: {result.Output}");
                var reading = TexconvOutput.Reading(result.Output)!.Value;
                var image = MapImage.ReadDecoded(name, Path.Combine(output, Path.GetFileNameWithoutExtension(name) + ".dds"), reading.Width, reading.Height, 1);
                return (image.Levels[0], reading.Format);
            }
            var (real, realFormat) = Decode(texconv, "real");
            var (faked, fakeFormat) = Decode(fake, "fake");
            Assert.True(realFormat == fakeFormat, $"{name}: texconv reads {realFormat}, the fake {fakeFormat}");
            Assert.True(real.Red.SequenceEqual(faked.Red) && real.Green.SequenceEqual(faked.Green)
                && real.Blue.SequenceEqual(faked.Blue) && real.Alpha.SequenceEqual(faked.Alpha), name);
        }
    }

    [TexconvFact]
    public void ErccFixesAMapDdsOnlyAt32BppAndBc7AndThroughItsSource()
    {
        string map = Write(@"a\a_n.dds", Dds32(MapTransform.InvertGreen(Directx())));
        var (code, output) = Run("fix", map, "--select", "all", "--confirm-layout", "--dds-only");
        Assert.True(code == CliApp.AllPass, output);
        Assert.Equal(Dds32(Directx()), File.ReadAllBytes(map));
        string bc7 = Write(@"b\b_n.dds", Dds32(MapTransform.InvertGreen(Directx())));
        (code, output) = Run("fix", bc7, "--select", "all", "--confirm-layout", "--dds-only", "--dds-format", "bc7");
        Assert.True(code == CliApp.AllPass, output);
        Assert.Contains("written as BC7", output);
        var top = MapTransform.InvertGreen(Directx(1)).Levels[0];
        string dds = Write(@"c\c_n.dds", Dds32(MapTransform.InvertGreen(Directx())));
        string image = Write(@"c\c_n.png", ImageBytes.Png(512, 256, 3, 8, (x, y, c) => DdsWriter.To8((c switch { 0 => top.Red, 1 => top.Green, _ => top.Blue })[y * 512 + x])));
        (code, output) = Run("fix", dds, "--source", dds, image, "--select", "all", "--confirm-layout");
        Assert.True(code == CliApp.AllPass, output);
        foreach (var fixedFile in new[] { map, bc7, dds, image })
            Assert.True(Run("check", fixedFile).Code == CliApp.AllPass, fixedFile);
    }

    [TexconvFact]
    public void ErccSavesEveryHandMadeKindAsADds()
    {
        foreach (var (name, bytes) in RealTexconvTests.ImageKinds())
        {
            string image = Write(Path.Combine("kinds", name), bytes);
            var (code, output) = Run("to-dds", image, "--confirm-not-normal");
            log.WriteLine(output);
            Assert.True(code != CliApp.Error, output);
            Assert.True(File.Exists(MapToDds.OutputOf(image)), name);
            Assert.Equal(bytes, File.ReadAllBytes(image));
            File.Delete(MapToDds.OutputOf(image));
        }
    }

    /// <summary>Opt-in (ERCC_PARTS as well): damaged copies of a game map through ercc fix give a result or a reason, never a crash, and change nothing.</summary>
    [TexconvFact]
    public void DamagedCopiesOfAGameMapThroughErccFixChangeNothing()
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS") ?? "";
        if (!Directory.Exists(parts))
            return;
        string source = Directory.EnumerateFiles(parts, "*_n.dds", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).First();
        var original = File.ReadAllBytes(source);
        string damaged = Directory.CreateDirectory(Path.Combine(folder, "damaged")).FullName;
        var cases = Damage.Sample("game", original).DistinctBy(c => c.Name).ToList();
        foreach (var c in cases)
            File.WriteAllBytes(Path.Combine(damaged, Path.ChangeExtension(c.Name, null) + "_n.dds"), c.Bytes);
        var (code, output) = Run("fix", damaged, "--select", "all", "--confirm-layout", "--dds-only");
        log.WriteLine(output);
        Assert.DoesNotContain("ercc stopped", output);
        Assert.Contains($"{cases.Count} file(s):", output);
        foreach (var c in cases)
            Assert.Equal(c.Bytes, File.ReadAllBytes(Path.Combine(damaged, Path.ChangeExtension(c.Name, null) + "_n.dds")));
        Assert.False(Directory.Exists(Path.Combine(folder, "logs")), "a crash log was written");
        Assert.False(Directory.Exists(Path.Combine(damaged, "_backup")), "a damaged copy was fixed");
        _ = code;
    }
}
