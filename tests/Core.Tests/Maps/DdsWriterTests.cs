using System.Buffers.Binary;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5b: the DDS files Core writes.</summary>
public sealed class DdsWriterTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_ddswriter_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>A map whose levels hold 8-bit values (257 x b) in every channel.</summary>
    static MapImage Eight(int width, int height, int levels) =>
        new(Enumerable.Range(0, levels).Select(level =>
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            ushort[] Channel(int k) => Enumerable.Range(0, w * h).Select(i => (ushort)((i * (k + 3) + level * 11 + k * 50) % 256 * 257)).ToArray();
            return new MapLevel(w, h, Channel(0), Channel(1), Channel(2), Channel(3));
        }).ToList());

    /// <summary>A map whose levels hold any 16-bit values.</summary>
    static MapImage Sixteen(int width, int height, int levels) =>
        new(Enumerable.Range(0, levels).Select(level =>
        {
            int w = Math.Max(1, width >> level), h = Math.Max(1, height >> level);
            ushort[] Channel(int k) => Enumerable.Range(0, w * h).Select(i => (ushort)((i * 7919 + level * 104729 + k * 1237) % 65536)).ToArray();
            return new MapLevel(w, h, Channel(0), Channel(1), Channel(2), Channel(3));
        }).ToList());

    static byte[] Written(Action<Stream, MapImage> write, MapImage image)
    {
        using var stream = new MemoryStream();
        write(stream, image);
        return stream.ToArray();
    }

    static byte[] Hex(string hex) => Convert.FromHexString(hex);

    /// <summary>texconv's header of a 64 x 32 R8G8B8A8_UNORM file with 7 levels, as the 5b probe recorded it.</summary>
    [Fact]
    public void The32BppHeaderIsTexconvsByteForByte()
    {
        var expected = new byte[128];
        Hex("444453207c0000000f1002002000000040000000000100000100000007000000").CopyTo(expected, 0);
        Hex("20000000410000000000000020000000ff00000000ff00000000ff00000000ff08104000").CopyTo(expected, 76);
        Assert.Equal(expected, Written(DdsWriter.WriteRgba32, Eight(64, 32, 7))[..128]);
    }

    [Fact]
    public void OneLevelHasNoMipmapCaps()
    {
        var bytes = Written(DdsWriter.WriteRgba32, Eight(16, 16, 1));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(28)));
        Assert.Equal(0x1000u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(108)));
    }

    /// <summary>R16 reads back unchanged at every level: a full chain, one level, a partial chain, odd sizes.</summary>
    [Theory]
    [InlineData(64, 32, 7)]
    [InlineData(16, 16, 1)]
    [InlineData(64, 64, 3)]
    [InlineData(5, 3, 3)]
    [InlineData(7, 1, 2)]
    public void R16ReadsBackUnchanged(int width, int height, int levels)
    {
        var image = Sixteen(width, height, levels);
        string path = Path.Combine(folder, "r16.dds");
        File.WriteAllBytes(path, Written(DdsWriter.WriteR16, image));
        var info = DdsHeader.Read("r16.dds", File.ReadAllBytes(path));
        Assert.Equal(("R16G16B16A16_UNORM", levels, false), (info.Format.Name, info.Mips, info.Dx10));
        var read = MapImage.ReadDecoded("r16.dds", path, width, height, levels);
        for (int i = 0; i < levels; i++)
        {
            Assert.Equal(image.Levels[i].Red, read.Levels[i].Red);
            Assert.Equal(image.Levels[i].Green, read.Levels[i].Green);
            Assert.Equal(image.Levels[i].Blue, read.Levels[i].Blue);
            Assert.Equal(image.Levels[i].Alpha, read.Levels[i].Alpha);
        }
    }

    /// <summary>32 bpp holds each level's values as RGBA bytes, exactly b for values decoded from 8 bits.</summary>
    [Theory]
    [InlineData(64, 32, 7)]
    [InlineData(16, 16, 1)]
    [InlineData(64, 64, 3)]
    [InlineData(5, 3, 3)]
    public void Rgba32HoldsEachLevelsBytes(int width, int height, int levels)
    {
        var image = Eight(width, height, levels);
        var bytes = Written(DdsWriter.WriteRgba32, image);
        var info = DdsHeader.Read("a.dds", bytes);
        Assert.Equal(("R8G8B8A8_UNORM", levels, false), (info.Format.Name, info.Mips, info.Dx10));
        Assert.Equal(128 + DdsHeader.DataBytes(info.Format, width, height, levels), bytes.Length);
        int at = 128;
        foreach (var level in image.Levels)
            for (int p = 0; p < level.Width * level.Height; p++, at += 4)
                Assert.Equal(new[] { level.Red[p] / 257, level.Green[p] / 257, level.Blue[p] / 257, level.Alpha[p] / 257 },
                    new int[] { bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3] });
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(128, 0)]
    [InlineData(129, 1)]
    [InlineData(385, 1)]
    [InlineData(386, 2)]
    [InlineData(65535, 255)]
    [InlineData(65406, 254)]
    [InlineData(65407, 255)]
    public void A16BitValueRoundsToTheNearest8BitOne(int value, int expected) =>
        Assert.Equal(expected, DdsWriter.To8((ushort)value));

    [Fact]
    public void EveryValueDecodedFrom8BitsComesBackExactly()
    {
        for (int b = 0; b < 256; b++)
            Assert.Equal(b, DdsWriter.To8((ushort)(b * 257)));
    }
}
