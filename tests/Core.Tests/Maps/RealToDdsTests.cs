using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Writing;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5b part 3, opt-in: saving images as DDS files with the real texconv (ERCC_TEXCONV), on every kind of image
/// written by hand, and an image's size from its header against texconv's.
/// </summary>
public sealed class RealToDdsTests(ITestOutputHelper log) : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_realtodds_{Guid.NewGuid():N}")).FullName;
    static readonly DateTime Started = new(2026, 11, 20, 12, 0, 0);

    public void Dispose() => Directory.Delete(folder, true);

    static TexconvProcess Texconv => new(TexconvFactAttribute.Path);

    string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static ToDdsRequest Request(string path, bool confirm = true)
    {
        var outcome = MapFiles.Check(path, Texconv);
        Assert.True(outcome.ReadError == null, outcome.ReadError);
        return new ToDdsRequest(path, outcome.ContentHash!, outcome.Results) { ConfirmLayout = confirm };
    }

    /// <summary>The warnings read an image's size from its header; the runner compares sizes by texconv's reading line.</summary>
    [TexconvFact]
    public void AnImagesHeaderSizeIsTheSizeTexconvReads()
    {
        foreach (var (name, bytes) in RealTexconvTests.ImageKinds())
        {
            var read = MapSource.Read(Write(name, bytes), Texconv);
            Assert.True(ImageChannels.Size(name, bytes) == (read.Pixels!.Width, read.Pixels.Height), name);
        }
    }

    /// <summary>
    /// Every kind of image saved as a 32 bpp DDS: the chain's top level equals the image in every channel (the check
    /// MapToDds makes), the result reads DirectX, and the image is unchanged. The grey kinds read as a tie (red equals
    /// green) and may not be normal maps, so they are refused until confirmed. As a first run gave them (2026-11-20).
    /// </summary>
    [TexconvFact]
    public void EveryKindOfImageIsSavedAsADds()
    {
        var expected = new Dictionary<string, string>();
        foreach (var (name, _) in RealTexconvTests.ImageKinds())
            expected.Add(name, name.StartsWith("grey") ? "Refused not_normal; after -" : "Written ; after Pass layout.directx");
        var actual = new Dictionary<string, string>();
        foreach (var (name, bytes) in RealTexconvTests.ImageKinds())
        {
            string path = Write(name, bytes);
            var report = new MapToDds(new DiskFileSystem(), Texconv, Started).Save(Request(path), MapWriteOptions.Default);
            string after = report.After?.Results.SingleOrDefault(r => r.CheckId == LayoutCheck.Id) is { } row ? $"{row.Verdict} {row.DetailKey}" : "-";
            actual.Add(name, $"{report.Status} {report.Kind}; after {after}");
            Assert.Equal(bytes, File.ReadAllBytes(path));
            log.WriteLine($"{name}: {report.Status} {report.Kind} {report.Message}");
        }
        Assert.Equal(expected, actual);
    }

    /// <summary>A grey image, confirmed, is converted with red, green and blue equal, as texconv reads it.</summary>
    [TexconvFact]
    public void AConfirmedGreyImageIsConverted()
    {
        var (name, bytes) = RealTexconvTests.ImageKinds().First(k => k.Name == "grey8_n.png");
        string path = Write(name, bytes);
        var report = new MapToDds(new DiskFileSystem(), Texconv, Started).Save(Request(path) with { ConfirmNotNormal = true }, MapWriteOptions.Default);
        Assert.True(report.Status == FileFixStatus.Written, $"{report.Status} {report.Kind} {report.Message}");
        Assert.Equal("layout.tie", report.After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
    }

    /// <summary>A wrong layout is fixed in the new DDS, at 32 bpp and in BC7 (CPU), and the image is unchanged.</summary>
    [TexconvFact]
    public void AWrongImageIsFixedInTheNewDds()
    {
        const int w = 300, h = 200;
        var map = Synthetic.Map("directx-", w, h, 8);
        var bytes = ImageBytes.Png(w, h, 3, 8, (x, y, c) => c switch { 0 => map.Red[y * w + x] / 257, 1 => map.Green[y * w + x] / 257, _ => 255 });
        string path = Write("wrong_n.png", bytes);
        foreach (var options in new[] { MapWriteOptions.Default, new MapWriteOptions(MapWriteOptions.Bc7, MapWriteOptions.Cpu) })
        {
            var report = new MapToDds(new DiskFileSystem(), Texconv, Started).Save(Request(path), options);
            Assert.True(report.Status == FileFixStatus.Written, $"{options.Format}: {report.Status} {report.Kind} {report.Message}");
            Assert.Contains(report.Outcomes, o => o.DetailKey == "layout.fix_green_inverted");
            Assert.Equal("layout.directx", report.After!.Results.Single(r => r.CheckId == LayoutCheck.Id).DetailKey);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }
}
