using System.Buffers.Binary;
using ERConventionChecker.Core.Maps;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// A stand-in for texconv for the map fixes, acting as texconv does where the runner depends on it: a decode gives the
/// levels it is asked for, an encode keeps the levels it is given (or makes a full chain, scaled when asked), images
/// keep their file type, and a missing output folder fails (80070003). It is new rather than an extension of
/// <see cref="FakeTexconv"/>, whose decode ignores levels and formats; changing that fake would change 5a's tests.
/// <list type="bullet">
/// <item>DDS files it reads: R16G16B16A16 and R8G8B8A8 (legacy or DX10), and "BC7": a DX10 header with DXGI 98 over
/// R16 data, decoded with <see cref="Bc7Noise"/> added, so verify's BC7 limits can be tested.</item>
/// <item>Images: an image file here holds R16 DDS bytes under the image's extension; its reading line gives
/// <see cref="ImageFormat"/>. Its channels come from the runner's <c>Channels</c>, which the tests set.</item>
/// </list>
/// </summary>
sealed class FakeCodec : ITexconv
{
    /// <summary>The format the reading line gives for an image.</summary>
    public string ImageFormat { get; init; } = "R8G8B8A8_UNORM";

    /// <summary>The error, in 8-bit steps, a "BC7" decode adds at (level, pixel index); none by default.</summary>
    public Func<int, int, int> Bc7Noise { get; init; } = (_, _) => 0;

    /// <summary>A result to give instead of the call's own, by the call ("decode" or "encode") and the input's name; null goes on.</summary>
    public Func<string, string, TexconvResult?> Interfere { get; init; } = (_, _) => null;

    /// <summary>
    /// Whether an image encode writes a real image file (<see cref="FakeImages.Write"/>), as texconv does, rather than R16
    /// DDS bytes under the image's extension; real image files are read either way. Off for part 2's tests, which
    /// compare the R16 bytes.
    /// </summary>
    public bool RealImages { get; init; }

    /// <summary>Changes the top level of a chain an encode makes (a texconv that doesn't keep the image's values); none by default.</summary>
    public Func<MapLevel, MapLevel> AlterChainTop { get; init; } = top => top;

    /// <summary>Each call: "decode" or "encode", the input's full path, the target of an encode, and the levels of a decode.</summary>
    public List<(string Call, string Input, TexconvTarget? Target, int Levels)> Calls { get; } = new();

    public string? Version() => "fake";

    public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels)
    {
        Calls.Add(("decode", input, null, levels));
        if (Interfere("decode", Path.GetFileName(input)) is { } interfered)
            return interfered;
        if (!Directory.Exists(outputFolder))
            return new TexconvResult(1, $"reading {input} FAILED (80070003: x)", false);
        var (image, format) = Load(input, isImage);
        var kept = new MapImage(image.Levels.Take(levels).ToList());
        Save(Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(input) + ".dds"), kept);
        string mips = image.Levels.Count > 1 ? $",{image.Levels.Count}" : "";
        return new TexconvResult(0, $"reading {input} ({image.Width}x{image.Height}{mips} {format} 2D) as ({image.Width}x{image.Height} R16G16B16A16_UNORM 2D)\r\n", false);
    }

    public TexconvResult Encode(string input, string outputFolder, TexconvTarget target)
    {
        Calls.Add(("encode", input, target, 0));
        if (Interfere("encode", Path.GetFileName(input)) is { } interfered)
            return interfered;
        if (!Directory.Exists(outputFolder))
            return new TexconvResult(1, $"reading {input} FAILED (80070003: x)", false);
        bool isImage = !input.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
        var (image, _) = Load(input, isImage);
        string output = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(input) + "." + target.FileType);
        if (target.Format == "BC7_UNORM")
            File.WriteAllBytes(output, FakeBc7(new MapImage(image.Levels.Take(target.Levels).ToList())));
        else if (target.FileType != "dds")
        {
            if (RealImages && FakeImages.Write(target.FileType, target.Format, image.Levels[0]) is { } real)
                File.WriteAllBytes(output, real);
            else
                Save(output, new MapImage(new[] { image.Levels[0] }));
        }
        else
        {
            var chain = Chain(image.Levels[0], target.Width ?? image.Width, target.Height ?? image.Height);
            Save(output, new MapImage(chain.Levels.Skip(1).Prepend(AlterChainTop(chain.Levels[0])).ToList()));
        }
        return new TexconvResult(0, $"writing {output}\r\n", false);
    }

    /// <summary>A "BC7" DDS: a DX10 header naming BC7_UNORM, over the image's R16 data.</summary>
    public static byte[] FakeBc7(MapImage image)
    {
        var header = DdsBytes.Dx10(image.Width, image.Height, image.Levels.Count, dxgi: 98)[..148];
        using var r16 = new MemoryStream();
        DdsWriter.WriteR16(r16, image);
        return header.Concat(r16.ToArray()[128..]).ToArray();
    }

    /// <summary>A DX10 R8G8B8A8_UNORM_SRGB DDS (DXGI 29) of the image's values, as 8 bits.</summary>
    public static byte[] Srgb32(MapImage image)
    {
        var header = DdsBytes.Dx10(image.Width, image.Height, image.Levels.Count, dxgi: 29)[..148];
        using var rgba = new MemoryStream();
        DdsWriter.WriteRgba32(rgba, image);
        return header.Concat(rgba.ToArray()[128..]).ToArray();
    }

    /// <summary>An R16 DDS of the image's values, as the fake's image files hold them.</summary>
    public static byte[] R16(MapImage image)
    {
        using var r16 = new MemoryStream();
        DdsWriter.WriteR16(r16, image);
        return r16.ToArray();
    }

    static void Save(string path, MapImage image) => File.WriteAllBytes(path, R16(image));

    (MapImage Image, string Format) Load(string path, bool isImage)
    {
        var bytes = File.ReadAllBytes(path);
        if (!bytes.AsSpan().StartsWith("DDS "u8) && FakeImages.Read(path, bytes) is { } real)
            return real;
        var info = DdsHeader.Read(Path.GetFileName(path), bytes);
        int at = info.Dx10 ? 148 : 128;
        var levels = new List<MapLevel>();
        for (int level = 0; level < info.Mips; level++)
        {
            int w = Math.Max(1, info.Width >> level), h = Math.Max(1, info.Height >> level), n = w * h;
            var channels = Enumerable.Range(0, 4).Select(_ => new ushort[n]).ToArray();
            for (int p = 0; p < n; p++)
                for (int c = 0; c < 4; c++)
                {
                    int v = info.Dxgi switch
                    {
                        11 or 98 => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + (p * 4 + c) * 2)),
                        28 or 29 => bytes[at + p * 4 + c] * 257,
                        _ => throw new NotSupportedException($"the fake can't read {info.Format.Name}"),
                    };
                    if (info.Dxgi == 98)
                    {
                        int noise = Bc7Noise(level, p) * 257 * (p % 2 == 0 ? 1 : -1);
                        v = Math.Clamp(v + noise, 0, 65535);
                    }
                    channels[c][p] = (ushort)v;
                }
            at += n * (info.Dxgi is 11 or 98 ? 8 : 4);
            levels.Add(new MapLevel(w, h, channels[0], channels[1], channels[2], channels[3]));
        }
        return (new MapImage(levels), isImage ? ImageFormat : info.Format.Name);
    }

    /// <summary>A full chain from a top level, scaled to the size asked by nearest sampling, each smaller level by 2 x 2 averages.</summary>
    internal static MapImage Chain(MapLevel top, int width, int height)
    {
        ushort[] Scale(ushort[] c) => Enumerable.Range(0, width * height)
            .Select(i => c[(i / width) * top.Height / height * top.Width + (i % width) * top.Width / width]).ToArray();
        var levels = new List<MapLevel> { new(width, height, Scale(top.Red), Scale(top.Green), Scale(top.Blue), Scale(top.Alpha)) };
        while (levels[^1].Width > 1 || levels[^1].Height > 1)
        {
            var l = levels[^1];
            int w = Math.Max(1, l.Width / 2), h = Math.Max(1, l.Height / 2);
            ushort[] Half(ushort[] c) => Enumerable.Range(0, w * h).Select(i =>
            {
                int x = i % w * 2, y = i / w * 2, sum = 0, count = 0;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                        if (x + dx < l.Width && y + dy < l.Height)
                        {
                            sum += c[(y + dy) * l.Width + x + dx];
                            count++;
                        }
                return (ushort)(sum / count);
            }).ToArray();
            levels.Add(new MapLevel(w, h, Half(l.Red), Half(l.Green), Half(l.Blue), Half(l.Alpha)));
        }
        return new MapImage(levels);
    }
}
