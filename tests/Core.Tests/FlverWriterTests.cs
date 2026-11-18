using System.Buffers.Binary;
using ERConventionChecker.Core.Writing;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// The writer's face count: SoulsFormatsNEXT counts every face of a triangle list at 0x40, the game's files leave out
/// motion-blur face sets (and degenerate faces), so the writer sets it by the game's rule.
/// </summary>
public class FlverWriterTests
{
    static int CountAt0x40(byte[] bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x40));

    [Fact]
    public void TheTrueFaceCountLeavesOutMotionBlurAndDegenerateFaces()
    {
        var flver = ReadingTests.SmallFlver();
        var mesh = flver.Meshes[0];
        // LOD0: the triangle, a degenerate one (two corners the same) and the triangle again.
        mesh.FaceSets[0].Indices = new List<int> { 0, 1, 2, 0, 0, 1, 2, 1, 0 };
        // A motion-blur face set with two triangles.
        mesh.FaceSets.Add(new FLVER2.FaceSet(FLVER2.FaceSet.FSFlags.MotionBlur, false, true, 0, new List<int> { 0, 1, 2, 2, 1, 0 }));
        var bytes = FlverWriter.Write(flver);
        Assert.Equal(2, CountAt0x40(bytes));
        // The library alone counts all five.
        Assert.Equal(5, CountAt0x40(flver.Write()));
        // Only those four bytes differ from the library's output, and the file still reads.
        var library = flver.Write();
        Assert.Equal(library.Length, bytes.Length);
        Assert.All(Enumerable.Range(0, bytes.Length).Where(i => bytes[i] != library[i]), i => Assert.InRange(i, 0x40, 0x43));
        Assert.Single(FLVER2.Read(bytes).Meshes);
    }

    [Fact]
    public void AFileWithNoMeshesCountsZero() =>
        Assert.Equal(0, CountAt0x40(FlverWriter.Write(new FLVER2 { Header = { Version = 0x2001A }, Skeletons = new FLVER2.SkeletonSet() })));
}
