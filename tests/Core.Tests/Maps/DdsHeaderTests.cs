using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: the DDS header guards, run before texconv sees a file.</summary>
public class DdsHeaderTests
{
    static ReadErrorKind KindOf(byte[] bytes) =>
        Assert.Throws<FlverReadException>(() => DdsHeader.Read("x_n.dds", bytes)).Kind;

    [Fact]
    public void AGameStyleMapIsRead()
    {
        var info = DdsHeader.Read("x_n.dds", DdsBytes.Dx10(2048, 1024, 12));
        Assert.Equal((2048, 1024, 12, true, 98, "BC7_UNORM"), (info.Width, info.Height, info.Mips, info.Dx10, info.Dxgi, info.Format.Name));
    }

    [Fact]
    public void AnEmptyFileOrAnotherMagicIsNotADds()
    {
        Assert.Equal(ReadErrorKind.NotDds, KindOf(Array.Empty<byte>()));
        Assert.Equal(ReadErrorKind.NotDds, KindOf("PNG\0"u8.ToArray()));
        var bytes = DdsBytes.Dx10(4, 4);
        bytes[0] = (byte)'X';
        Assert.Equal(ReadErrorKind.NotDds, KindOf(bytes));
    }

    [Fact]
    public void AWrongHeaderSizeIsNotADds()
    {
        var bytes = DdsBytes.Dx10(4, 4);
        bytes[4] = 100;
        Assert.Equal(ReadErrorKind.NotDds, KindOf(bytes));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(140)]
    public void AHeaderCutShortIsTruncated(int length) =>
        Assert.Equal(ReadErrorKind.Truncated, KindOf(DdsBytes.Dx10(4, 4)[..length]));

    [Theory]
    [InlineData(16384, 16384, null)]
    [InlineData(16385, 4, ReadErrorKind.TooLarge)]
    [InlineData(4, 16385, ReadErrorKind.TooLarge)]
    [InlineData(0, 4, ReadErrorKind.NotDds)]
    [InlineData(4, 0, ReadErrorKind.NotDds)]
    [InlineData(int.MaxValue, 4, ReadErrorKind.TooLarge)]
    public void SidesAreFrom1To16384(int width, int height, ReadErrorKind? expected)
    {
        // The data for 16,384 x 16,384 isn't built: the header is guarded on its own, then the size.
        var bytes = DdsBytes.Dx10(Math.Min(width, 4), Math.Min(height, 4));
        BitConverter.GetBytes(height).CopyTo(bytes, 12);
        BitConverter.GetBytes(width).CopyTo(bytes, 16);
        var kind = KindOf(bytes);
        Assert.Equal(expected ?? ReadErrorKind.Truncated, kind);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(12, 12)]
    public void AMipCountUpToAFullChainIsRead(int mips, int read) =>
        Assert.Equal(read, DdsHeader.Read("x_n.dds", DdsBytes.Dx10(2048, 1024, mips)).Mips);

    [Fact]
    public void MoreMipsThanAFullChainIsNotADds()
    {
        var bytes = DdsBytes.Dx10(2048, 1024, 12);
        BitConverter.GetBytes(13).CopyTo(bytes, 28);
        Assert.Equal(ReadErrorKind.NotDds, KindOf(bytes));
    }

    [Theory]
    [InlineData(0u, 3, 1, 0, null)]
    [InlineData(0u, 3, 0, 0, null)]
    [InlineData(0x200u | 0xFC00u, 3, 1, 0, ReadErrorKind.Not2D)]
    [InlineData(0x200000u, 3, 1, 0, ReadErrorKind.Not2D)]
    [InlineData(0u, 2, 1, 0, ReadErrorKind.Not2D)]
    [InlineData(0u, 4, 1, 0, ReadErrorKind.Not2D)]
    [InlineData(0u, 3, 2, 0, ReadErrorKind.Not2D)]
    [InlineData(0u, 3, int.MaxValue, 0, ReadErrorKind.Not2D)]
    [InlineData(0u, 3, 1, 4, ReadErrorKind.Not2D)]
    public void OnlyOne2DTextureIsRead(uint caps2, int dimension, int arraySize, int misc, ReadErrorKind? expected)
    {
        var bytes = DdsBytes.Dx10(4, 4, dimension: dimension, arraySize: arraySize, misc: misc, caps2: caps2);
        if (expected is null)
            Assert.Equal(4, DdsHeader.Read("x_n.dds", bytes).Width);
        else
            Assert.Equal(expected, KindOf(bytes));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, ReadErrorKind.Truncated)]
    public void EveryLevelTheHeaderAnnouncesMustBeThere(int shortBy, ReadErrorKind? expected)
    {
        // texconv refuses a file missing only its smallest level (HRESULT 80070026), so the guard counts every level.
        var bytes = DdsBytes.Dx10(256, 128, 9, shortBy: shortBy);
        if (expected is null)
            DdsHeader.Read("x_n.dds", bytes);
        else
            Assert.Equal(expected, KindOf(bytes));
    }

    [Fact]
    public void DataBytesCountsBlocksAndPixelsPerLevel()
    {
        Assert.Equal(16L * 4 * 2 + 16 * 2 + 16, DdsHeader.DataBytes(DdsFormats.Dxgi[98], 16, 8, 3));
        Assert.Equal(8L, DdsHeader.DataBytes(DdsFormats.Dxgi[71], 1, 1, 1));
        Assert.Equal(5L * 3 * 4 + 2 * 1 * 4 + 1 * 4, DdsHeader.DataBytes(DdsFormats.Dxgi[28], 5, 3, 3));
        Assert.Null(DdsHeader.DataBytes(new DdsFormat("DXGI 200", false, false, 0, 0), 4, 4, 1));
    }

    [Fact]
    public void AnUnknownDxgiIsLeftForTexconvWithItsNumber()
    {
        var info = DdsHeader.Read("x_n.dds", DdsBytes.Dx10(4, 4, dxgi: 200));
        Assert.Equal(("DXGI 200", (int?)200), (info.Format.Name, info.Dxgi));
    }

    [Fact]
    public void EveryFormatInTheTableIsRead()
    {
        foreach (var (dxgi, format) in DdsFormats.Dxgi)
        {
            var info = DdsHeader.Read("x_n.dds", DdsBytes.Dx10(8, 4, 2, dxgi));
            Assert.Equal(format.Name, info.Format.Name);
        }
    }

    [Theory]
    [InlineData("DXT1", "BC1_UNORM")]
    [InlineData("DXT5", "BC3_UNORM")]
    [InlineData("ATI1", "BC4_UNORM")]
    [InlineData("ATI2", "BC5_UNORM")]
    [InlineData("BC5S", "BC5_SNORM")]
    public void LegacyFourCCsMapToTheirFormats(string letters, string name)
    {
        uint code = DdsFormats.Code(letters);
        var format = DdsFormats.Dxgi[DdsFormats.FourCC[code]];
        var bytes = DdsBytes.LegacyFourCC(8, 8, code, 1, DdsHeader.DataBytes(format, 8, 8, 1)!.Value);
        Assert.Equal(name, DdsHeader.Read("x_n.dds", bytes).Format.Name);
    }

    [Fact]
    public void TexconvsOwnOutputHeadersAreRead()
    {
        Assert.Equal("R16G16B16A16_UNORM", DdsHeader.Read("x.dds", DdsBytes.R16(3, 2, (_, _) => (0, 0))).Format.Name);
        Assert.Equal("R8G8B8A8_UNORM", DdsHeader.Read("x.dds", DdsBytes.LegacyMasks(3, 2, 0xFF, 0xFF00, 0xFF0000, 0xFF000000)).Format.Name);
        Assert.Equal("B8G8R8A8_UNORM", DdsHeader.Read("x.dds", DdsBytes.LegacyMasks(3, 2, 0xFF0000, 0xFF00, 0xFF, 0xFF000000)).Format.Name);
    }

    [Fact]
    public void SrgbIsRelabelledAsItsUnormCounterpartInACopy()
    {
        var bytes = DdsBytes.Dx10(4, 4, dxgi: 99);
        var info = DdsHeader.Read("x_n.dds", bytes);
        Assert.True(info.Format.Srgb);
        var copy = DdsHeader.AsUnorm(bytes, info);
        Assert.Equal(98, BitConverter.ToInt32(copy, 128));
        Assert.Equal(99, BitConverter.ToInt32(bytes, 128));
        Assert.Equal(bytes.Length, copy.Length);
        var plain = DdsBytes.Dx10(4, 4, dxgi: 98);
        Assert.Same(plain, DdsHeader.AsUnorm(plain, DdsHeader.Read("x_n.dds", plain)));
    }

    [Fact]
    public void EverySrgbFormatHasAnUnormCounterpartThatIsNotSrgb()
    {
        foreach (var format in DdsFormats.Dxgi.Values.Where(f => f.Srgb))
            Assert.False(DdsFormats.Dxgi[format.UnormDxgi!.Value].Srgb, format.Name);
    }
}
