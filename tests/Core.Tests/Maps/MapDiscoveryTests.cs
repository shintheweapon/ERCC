using ERConventionChecker.Core.Input;
using Xunit;

namespace ERConventionChecker.Tests.Maps;

/// <summary>Phase 5a: which normal maps a run takes, and how named inputs split between FLVERs and maps.</summary>
public sealed class MapDiscoveryTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_mapfind_{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(folder, true);

    string Touch(string relative)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[] { 1 });
        return path;
    }

    [Fact]
    public void AFolderGivesItsNormalMapDdsFilesOnly()
    {
        string a = Touch(@"p\A_n.dds"), b = Touch(@"p\sub\B_N.DDS");
        Touch(@"p\A_a.dds");
        Touch(@"p\A_m.dds");
        Touch(@"p\C_n.png");
        Touch(@"p\D.flver");
        Touch(@"p\_backup\20261120-120000\A2_n.dds");
        Assert.Equal(new[] { a, b }, FileDiscovery.NormalMapFiles(new[] { Path.Combine(folder, "p") }));
    }

    /// <summary>
    /// A folder holding a subfolder Windows won't list stops the search with an error naming the folder as given and
    /// carrying the system's own error; before, the bare access error went on and was reported as a crash.
    /// </summary>
    [Fact]
    public void AFolderWithASubfolderThatCantBeOpenedStopsTheSearch()
    {
        using var locked = new LockedFolder();
        foreach (var search in new Func<IEnumerable<string>, List<string>>[] { FileDiscovery.NormalMapFiles, FileDiscovery.FlverFiles })
        {
            var e = Assert.Throws<FolderSearchException>(() => search(new[] { locked.Outer }));
            Assert.Equal(locked.Outer, e.Folder);
            Assert.Equal("outer", e.Name);
            Assert.Equal(locked.Denied, Assert.IsType<UnauthorizedAccessException>(e.InnerException).Message);
        }
    }

    [Theory]
    [InlineData("x_n.dds")]
    [InlineData("x.png")]
    [InlineData("x.TGA")]
    [InlineData("x.tif")]
    [InlineData("x.tiff")]
    public void AFileNamedDirectlyIsKept(string name)
    {
        string path = Touch(name);
        Assert.Equal(new[] { path }, FileDiscovery.NormalMapFiles(new[] { path }));
    }

    /// <summary>Every file, whatever its name (finding 2 of the 2026-11-23 code review): both maps, sorted by path.</summary>
    [Fact]
    public void TwoMapsSharingANameInTwoFoldersGiveBoth()
    {
        string first = Touch(@"a\Same_n.dds"), second = Touch(@"b\Same_n.dds");
        Assert.Equal(new[] { first, second }, FileDiscovery.NormalMapFiles(new[] { Path.Combine(folder, "b"), Path.Combine(folder, "a") }));
        Assert.Equal(new[] { first, second }, FileDiscovery.NormalMapFiles(new[] { second, first }));
    }

    [Fact]
    public void TheSameMapNamedTwiceOrInAnotherCaseIsKeptOnce()
    {
        string path = Touch(@"a\One_n.dds");
        Assert.Single(FileDiscovery.NormalMapFiles(new[] { path, path, path.ToUpperInvariant(), Path.Combine(folder, "a") }));
    }

    [Fact]
    public void AFolderGoesToBothListsAndAFileByItsExtension()
    {
        string dir = Directory.CreateDirectory(Path.Combine(folder, "p")).FullName;
        var (flver, maps, unsupported) = InputFiles.Split(new[] { dir, "a.flver", "b_n.dds", "c.PNG", "d.tga", "e.tif", "f.tiff", "g.txt" });
        Assert.Equal(new[] { dir, "a.flver" }, flver);
        Assert.Equal(new[] { dir, "b_n.dds", "c.PNG", "d.tga", "e.tif", "f.tiff" }, maps);
        Assert.Equal(new[] { "g.txt" }, unsupported);
    }

    [Fact]
    public void AFileOfAnotherTypeIsUnsupportedAndAFolderNeverIs()
    {
        // Part 6: the six types the tool checks, written out here: .flver, .dds, .png, .tga, .tif, .tiff, any case.
        string dir = Directory.CreateDirectory(Path.Combine(folder, "y.jpg")).FullName;
        var kinds = InputFiles.Split(new[] { "x.jpg", "noext", "a.flver.dcx", "A.FLVER", "C.PNG", "d.DDS", "e.TIFF", dir });
        Assert.Equal(new[] { "x.jpg", "noext", "a.flver.dcx" }, kinds.Unsupported);
        Assert.Equal(new[] { "A.FLVER", dir }, kinds.Flver);
        Assert.Equal(new[] { "C.PNG", "d.DDS", "e.TIFF", dir }, kinds.Maps);
        Assert.False(InputFiles.IsChecked("x.jpg"));
        Assert.True(InputFiles.IsChecked("A.FLVER"));
        Assert.True(InputFiles.IsChecked("b.tif"));
    }

    [Fact]
    public void AMapAndAFlverInOneFolderEachGoToTheirList()
    {
        string flver = Touch(@"p\Part.flver"), map = Touch(@"p\Part_n.dds");
        var (flvers, maps, _) = InputFiles.Split(new[] { Path.Combine(folder, "p") });
        Assert.Equal(new[] { flver }, FileDiscovery.FlverFiles(flvers));
        Assert.Equal(new[] { map }, FileDiscovery.NormalMapFiles(maps));
    }
}
