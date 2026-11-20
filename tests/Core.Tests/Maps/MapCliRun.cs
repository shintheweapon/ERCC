using System.Globalization;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Settings;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Runs <c>ercc</c> through <see cref="CliApp.Run"/>, the path a user's command takes, with the fake codec in place of
/// texconv (<see cref="CliApp.TestTexconv"/>), on a temp folder of its own. The fake writes real image files, so the
/// image headers <c>ercc</c> reads are real. Records the time limits each texconv was built with.
/// </summary>
public abstract class MapCliRun : IDisposable
{
    protected readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapfixcli_{Guid.NewGuid():N}")).FullName;

    private protected FakeCodec Codec { get; set; } = new() { RealImages = true };

    /// <summary>The time limits of each texconv the runs built.</summary>
    protected List<TexconvTimes> Times { get; } = new();

    /// <summary>A file named as texconv, for the path checks; the fake does the work.</summary>
    protected string TexconvPath { get; }

    protected MapCliRun()
    {
        TexconvPath = Path.Combine(folder, "tools", "texconv.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(TexconvPath)!);
        File.WriteAllBytes(TexconvPath, new byte[] { 0 });
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    protected AppSettings Settings => new() { TexconvPath = TexconvPath, CrashLogFolder = Path.Combine(folder, "logs") };

    protected (int Code, string Out, string Err) Run(params string[] args) => RunWith(Settings, args);

    protected (int Code, string Out, string Err) RunWith(AppSettings settings, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        CliApp.TestTexconv.Value = (_, times) =>
        {
            Times.Add(times);
            return Codec;
        };
        try
        {
            int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), settings with { CrashLogFolder = Path.Combine(folder, "logs") });
            return (code, output.ToString(), error.ToString());
        }
        finally
        {
            CliApp.TestTexconv.Value = null;
        }
    }

    protected string Write(string relative, byte[] bytes)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    protected static MapImage Directx(int w = 512, int h = 256, int levels = 10) => MapTransformTests.Image("directx+", w, h, 8, levels);

    protected static MapImage Wrong(MapImage image) => MapTransform.InvertGreen(image);

    protected static byte[] Dds32(MapImage image)
    {
        using var stream = new MemoryStream();
        DdsWriter.WriteRgba32(stream, image);
        return stream.ToArray();
    }

    /// <summary>A real PNG of an image's top level: RGB (3 channels) or RGBA, at 8 or 16 bits.</summary>
    protected static byte[] Png(MapImage image, int channels = 3, int bits = 8)
    {
        var top = image.Levels[0];
        return ImageBytes.Png(top.Width, top.Height, channels, bits, (x, y, c) =>
        {
            ushort v = (c switch { 0 => top.Red, 1 => top.Green, 2 => top.Blue, _ => top.Alpha })[y * top.Width + x];
            return bits == 16 ? v : DdsWriter.To8(v);
        });
    }

    protected string[] Backups() => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Where(p => p.Contains(Path.DirectorySeparatorChar + "_backup" + Path.DirectorySeparatorChar)).ToArray();

    protected static List<string> Lines(string text) => text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
}
