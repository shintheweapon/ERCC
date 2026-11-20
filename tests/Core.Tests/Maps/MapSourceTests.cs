using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Maps;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>
/// Phase 5a: reading one map with a fake texconv. Each call's temporary folder is the one the fake was given, so a
/// test checks its own folder is gone, whatever other tests run alongside.
/// </summary>
public sealed class MapSourceTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapsrc_{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        Guard.TestHook.Value = null;
        Directory.Delete(folder, true);
    }

    string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static void TempGone(FakeTexconv texconv)
    {
        Assert.NotEmpty(texconv.Calls);
        foreach (var call in texconv.Calls)
            Assert.False(Directory.Exists(Path.GetDirectoryName(call.Input)), "the temporary folder is deleted");
    }

    static ReadErrorKind KindOf(Action read) => Assert.Throws<FlverReadException>(read).Kind;

    [Fact]
    public void ADdsIsDecodedFromACopyInAFolderOfItsOwn()
    {
        var bytes = DdsBytes.Dx10(4, 4);
        string path = Write("Part Ü_n.dds", bytes);
        var texconv = new FakeTexconv { Pixels = _ => DdsBytes.R16(4, 4, (x, y) => ((ushort)(x * 257), (ushort)(y * 257))) };
        var read = MapSource.Read(path, texconv);
        var (input, given, isImage) = Assert.Single(texconv.Calls);
        Assert.Equal("input.dds", Path.GetFileName(input));
        Assert.StartsWith(MapSource.TempPrefix, Path.GetFileName(Path.GetDirectoryName(input)));
        Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'), Path.GetDirectoryName(Path.GetDirectoryName(input)));
        Assert.Equal(bytes, given);
        Assert.False(isImage);
        Assert.Equal(("Part Ü_n.dds", false, "BC7_UNORM"), (read.FileName, read.IsImage, read.Format));
        Assert.Equal(ContentHash.Of(bytes), read.ContentHash);
        Assert.NotNull(read.Dds);
        Assert.Equal((4, 4), (read.Pixels!.Width, read.Pixels.Height));
        Assert.Equal((ushort)(3 * 257), read.Pixels.Red[3]);
        Assert.Equal((ushort)(2 * 257), read.Pixels.Green[2 * 4]);
        TempGone(texconv);
    }

    [Fact]
    public void AnSrgbDdsIsDecodedRelabelledAndHashedAsTheFileIs()
    {
        var bytes = DdsBytes.Dx10(4, 4, dxgi: 99);
        var texconv = new FakeTexconv();
        var read = MapSource.Read(Write("a_n.dds", bytes), texconv);
        Assert.Equal(98, BitConverter.ToInt32(Assert.Single(texconv.Calls).Bytes, 128));
        Assert.Equal(("BC7_UNORM_SRGB", ContentHash.Of(bytes)), (read.Format, read.ContentHash));
        TempGone(texconv);
    }

    [Theory]
    [InlineData("a_n.png")]
    [InlineData("a_n.TGA")]
    [InlineData("a_n.tif")]
    [InlineData("a_n.tiff")]
    public void AnImageIsDecodedWithoutHeaderGuardsAndItsFormatIsTexconvs(string name)
    {
        var texconv = new FakeTexconv { ImageFormat = "R16G16B16A16_UNORM" };
        var read = MapSource.Read(Write(name, new byte[] { 1, 2, 3 }), texconv);
        var call = Assert.Single(texconv.Calls);
        Assert.True(call.IsImage);
        Assert.Equal("input" + Path.GetExtension(name).ToLowerInvariant(), Path.GetFileName(call.Input));
        Assert.Equal((true, "R16G16B16A16_UNORM", (DdsInfo?)null), (read.IsImage, read.Format, read.Dds));
        Assert.NotNull(read.Pixels);
        TempGone(texconv);
    }

    /// <summary>
    /// An image with no alpha: texconv's reading line then carries its alpha word on the input's part too (probe 2a),
    /// and the image is still read, at the size the line gives.
    /// </summary>
    [Theory]
    [InlineData("a_n.png")]
    [InlineData("a_n.tga")]
    [InlineData("a_n.tif")]
    public void AnImageWithNoAlphaIsRead(string name)
    {
        var texconv = new FakeTexconv { ImageFormat = "R8G8B8A8_UNORM", ReadingWords = " α:Opaque" };
        var read = MapSource.Read(Write(name, new byte[] { 1, 2, 3 }), texconv);
        Assert.Equal((true, "R8G8B8A8_UNORM"), (read.IsImage, read.Format));
        Assert.Equal((4, 4), (read.Pixels!.Width, read.Pixels.Height));
        TempGone(texconv);
    }

    [Fact]
    public void ASignedDdsIsNotDecoded()
    {
        var texconv = new FakeTexconv();
        var read = MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4, dxgi: 84)), texconv);
        Assert.Empty(texconv.Calls);
        Assert.Equal(("BC5_SNORM", (MapPixels?)null), (read.Format, read.Pixels));
    }

    [Fact]
    public void AMissingFileIsNotFound() =>
        Assert.Equal(ReadErrorKind.NotFound, KindOf(() => MapSource.Read(Path.Combine(folder, "gone_n.dds"), new FakeTexconv())));

    [Fact]
    public void AFileOverTheLimitIsNotRead()
    {
        string path = Path.Combine(folder, "big_n.dds");
        using (var stream = File.Create(path))
            stream.SetLength(FlverSource.MaxFileBytes + 1);
        var texconv = new FakeTexconv();
        Assert.Equal(ReadErrorKind.TooLarge, KindOf(() => MapSource.Read(path, texconv)));
        Assert.Empty(texconv.Calls);
    }

    [Fact]
    public void AHeaderGuardStopsTheFileBeforeTexconv()
    {
        var texconv = new FakeTexconv();
        Assert.Equal(ReadErrorKind.Not2D, KindOf(() => MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4, caps2: 0xFE00)), texconv)));
        Assert.Empty(texconv.Calls);
    }

    [Theory]
    [InlineData("reading x FAILED [convert] (8007000E: x )", ReadErrorKind.OutOfMemory)]
    [InlineData("reading x FAILED (80070026: x )", ReadErrorKind.Truncated)]
    [InlineData("reading x FAILED (88982F50: x )", ReadErrorKind.NotImage)]
    [InlineData("reading x FAILED (80070032: x )", ReadErrorKind.TexconvFailed)]
    [InlineData("ERROR: Unknown option", ReadErrorKind.TexconvFailed)]
    public void TexconvsFailureGivesTheKind(string output, ReadErrorKind kind)
    {
        var texconv = new FakeTexconv { Fail = output };
        var e = Assert.Throws<FlverReadException>(() => MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4)), texconv));
        Assert.Equal(kind, e.Kind);
        if (kind == ReadErrorKind.TexconvFailed)
            Assert.Contains(TexconvOutput.FailCode(output) ?? "exit code 1", e.ReaderMessage);
        TempGone(texconv);
    }

    [Fact]
    public void ATimeoutIsTimedOut()
    {
        var texconv = new FakeTexconv { TimesOut = true };
        Assert.Equal(ReadErrorKind.TexconvTimedOut, KindOf(() => MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4)), texconv)));
        TempGone(texconv);
    }

    [Fact]
    public void OutputOfTheWrongSizeIsTexconvFailing()
    {
        var texconv = new FakeTexconv { Pixels = _ => DdsBytes.R16(4, 8, (_, _) => (0, 0)) };
        Assert.Equal(ReadErrorKind.TexconvFailed, KindOf(() => MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4)), texconv)));
        TempGone(texconv);
    }

    [Fact]
    public void NoOutputFileIsTexconvFailing()
    {
        var texconv = new NoOutput();
        Assert.Equal(ReadErrorKind.TexconvFailed, KindOf(() => MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4)), texconv)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(texconv.Input)));
    }

    [Fact]
    public void TheTemporaryFolderIsDeletedAfterAThrow()
    {
        Guard.TestHook.Value = (_, stage) =>
        {
            if (stage == "read")
                throw new OutOfMemoryException("test");
        };
        var texconv = new FakeTexconv();
        Assert.Throws<OutOfMemoryException>(() => MapSource.Read(Write("a_n.dds", DdsBytes.Dx10(4, 4)), texconv));
        TempGone(texconv);
    }

    /// <summary>A texconv that says it succeeded but writes nothing.</summary>
    sealed class NoOutput : ITexconv
    {
        public string Input { get; private set; } = "";

        public string? Version() => null;

        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels)
        {
            Input = input;
            return new TexconvResult(0, "", false);
        }

        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) =>
            throw new NotSupportedException("only decodes");
    }
}
