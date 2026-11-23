using System.Numerics;
using ERConventionChecker.Core.Flver;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

public class ReadingTests
{
    [Fact]
    public void UvDerivativesSolveTheEdges()
    {
        // A right triangle with U along +X and V along +Y over one unit.
        var solved = Geometry.UvDerivatives(new D3(0, 0, 0), new D3(2, 0, 0), new D3(0, 3, 0), (0, 0), (1, 0), (0, 1));
        Assert.NotNull(solved);
        var (d, dpDu, dpDv) = solved.Value;
        Assert.Equal(1, d);
        Assert.Equal(new D3(2, 0, 0), dpDu);
        Assert.Equal(new D3(0, 3, 0), dpDv);
    }

    [Fact]
    public void UvDerivativesSkipATriangleWithoutUvArea() =>
        Assert.Null(Geometry.UvDerivatives(new D3(0, 0, 0), new D3(1, 0, 0), new D3(0, 1, 0), (0, 0), (1, 1), (2, 2)));

    [Theory]
    [InlineData(0u, 0, false)]
    [InlineData(FaceSetKind.Lod1, 1, false)]
    [InlineData(FaceSetKind.Lod2, 2, false)]
    [InlineData(FaceSetKind.MotionBlurFlag, 0, true)]
    [InlineData(FaceSetKind.MotionBlurFlag | FaceSetKind.Lod1, 1, true)]
    public void FaceSetKindFromFlags(uint flags, int lod, bool blur) =>
        Assert.Equal(new FaceSetKind(lod, blur), FaceSetKind.FromFlags(flags));

    [Theory]
    [InlineData("P[X]_Skirt.matxml", false)]
    [InlineData("Cloth.matxml", false)]
    [InlineData("P[X]_Cloth.matxml", true)]
    [InlineData("x_cloth_2side.matxml", true)]
    public void ClothByMaterialFileName(string materialFile, bool cloth) =>
        Assert.Equal(cloth, MeshView.IsClothMaterialFile(materialFile));

    [Theory]
    [InlineData(@"data\Material\P[X]_Cloth.matxml", "P[X]_Cloth.matxml")]
    [InlineData("a/b/c.mtd", "c.mtd")]
    [InlineData("plain.matxml", "plain.matxml")]
    public void MaterialFileNameIsTheLastPart(string path, string name) =>
        Assert.Equal(name, FlverSource.MaterialFileName(path));

    [Fact]
    public void AFlverWrittenToDiskReadsBackAsAView()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        try
        {
            SmallFlver().Write(path);
            var view = FlverSource.Load(path);
            Assert.Equal(Path.GetFileName(path), view.FileName);
            var mesh = Assert.Single(view.Meshes);
            Assert.Equal("Fabric", mesh.Material);
            Assert.Equal("P[X]_Fabric_Cloth.matxml", mesh.MaterialFile);
            Assert.True(mesh.IsCloth);
            Assert.Equal(3, mesh.Positions.Count);
            Assert.Equal(new Vector3(1, 0, 0), mesh.Positions[1]);
            Assert.Equal(new Vector4(0, 1, 0, -1), mesh.Tangents[2]);
            Assert.Equal(new Vector2(0, 1), mesh.Uvs[2]);
            Assert.Equal(new[] { 0, 1, 2 }, mesh.FrameTriangles);
            Assert.True(mesh.FaceSets[0].CullBackfaces);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AnUnreadableFileGivesAReadError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        try
        {
            var error = Assert.Throws<FlverReadException>(() => FlverSource.Load(path));
            Assert.Equal(Path.GetFileName(path), error.FileName);
            Assert.Equal(ReadErrorKind.NotFlver2, error.Kind);
            Assert.False(string.IsNullOrEmpty(error.ReaderMessage));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ACheckKeepsTheFilesContentHash()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        try
        {
            SmallFlver().Write(path);
            var bytes = File.ReadAllBytes(path);
            var first = ERConventionChecker.Core.Input.FileDiscovery.Check(path);
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), first.ContentHash);
            Assert.Equal(first.ContentHash, ERConventionChecker.Core.Input.FileDiscovery.Check(path).ContentHash);
            // One byte changed (the bounding box, so the file still reads) gives another hash.
            bytes[0x30] ^= 1;
            File.WriteAllBytes(path, bytes);
            var changed = ERConventionChecker.Core.Input.FileDiscovery.Check(path);
            Assert.Null(changed.ReadError);
            Assert.NotEqual(first.ContentHash, changed.ContentHash);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AMissingFileHasNoHashAndAnUnreadableOneHasItsBytesHash()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        Assert.Null(ERConventionChecker.Core.Input.FileDiscovery.Check(missing).ContentHash);
        var bad = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        File.WriteAllBytes(bad, new byte[] { 1, 2, 3, 4 });
        try
        {
            var outcome = ERConventionChecker.Core.Input.FileDiscovery.Check(bad);
            Assert.Equal(ReadErrorKind.NotFlver2, outcome.ReadErrorKind);
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3, 4 })), outcome.ContentHash);
        }
        finally
        {
            File.Delete(bad);
        }
    }

    [Fact]
    public void AMissingFileIsNotFound()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        Assert.Equal(ReadErrorKind.NotFound, Assert.Throws<FlverReadException>(() => FlverSource.Load(path)).Kind);
    }

    [Fact]
    public void AFlver2WithABrokenBodyIsUnreadable()
    {
        // A real FLVER2 cut short: the header still says FLVER2, the rest is missing.
        var path = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        SmallFlver().Write(path);
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 3)]);
        try
        {
            var error = Assert.Throws<FlverReadException>(() => FlverSource.Load(path));
            Assert.Equal(ReadErrorKind.Unreadable, error.Kind);
            var outcome = ERConventionChecker.Core.Input.FileDiscovery.Check(path);
            Assert.Equal(ReadErrorKind.Unreadable, outcome.ReadErrorKind);
            Assert.Equal(error.ReaderMessage, outcome.ReadError);
            using var json = System.Text.Json.JsonDocument.Parse(ERConventionChecker.Core.Output.ResultsJson.Write(new[] { outcome }));
            var file = json.RootElement.GetProperty("files")[0];
            Assert.Equal("unreadable", file.GetProperty("read_error_kind").GetString());
            Assert.Equal(error.ReaderMessage, file.GetProperty("read_error").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A FLVER another program holds open can't be opened, and says so, with the reader's message (2026-11-23 review,
    /// bug 4); before, it was "not a FLVER2 file".
    /// </summary>
    [Fact]
    public void AFlverHeldByAnotherProgramCantBeOpened()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver");
        SmallFlver().Write(path);
        try
        {
            ERConventionChecker.Core.Output.ResultsJson.FileOutcome outcome;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                outcome = ERConventionChecker.Core.Input.FileDiscovery.Check(path);
            Assert.Equal((ReadErrorKind?)ReadErrorKind.CantOpen, outcome.ReadErrorKind);
            Assert.Contains("being used by another process", outcome.ReadError);
            using var json = System.Text.Json.JsonDocument.Parse(ERConventionChecker.Core.Output.ResultsJson.Write(new[] { outcome }));
            var file = json.RootElement.GetProperty("files")[0];
            Assert.Equal("cant_open", file.GetProperty("read_error_kind").GetString());
            Assert.Equal(outcome.ReadError, file.GetProperty("read_error").GetString());
            Assert.Equal("could not be read: the file could not be opened (another program may be using it, or access is denied)",
                ERConventionChecker.Core.Output.Text.Get("read.cant_open", ERConventionChecker.Core.Output.Text.English));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- A mesh with no NormalW stored (2026-11-23 review, bug 11) ----

    /// <summary>The NormalW row's English text for a mesh that stores no NormalW, written out.</summary>
    internal const string NormalWNotStored =
        "NormalW is not stored: the vertex layout has no fourth value for the normal, so there is nothing to check";

    /// <summary>
    /// <see cref="SmallFlver"/> written to disk with UseBoneWeights set, its normal stored as Float3 (which keeps no
    /// fourth value), as Float4 (which keeps NormalW) or not at all.
    /// </summary>
    internal static string WriteWithNormal(string path, FLVER.LayoutType? normal, bool useBoneWeights)
    {
        var flver = SmallFlver();
        flver.Meshes[0].UseBoneWeights = useBoneWeights;
        int at = flver.BufferLayouts[0].FindIndex(m => m.Semantic == FLVER.LayoutSemantic.Normal);
        if (normal is { } type)
            flver.BufferLayouts[0][at] = new FLVER.LayoutMember(type, FLVER.LayoutSemantic.Normal);
        else
        {
            flver.BufferLayouts[0].RemoveAt(at);
            foreach (var v in flver.Meshes[0].Vertices)
            {
                v.Normals.Clear();
                v.NormalWs.Clear();
            }
        }
        flver.Write(path);
        return path;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AMeshWithNoNormalWStoredIsInfo(bool float3Normal, bool useBoneWeights)
    {
        var path = WriteWithNormal(Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver"),
            float3Normal ? FLVER.LayoutType.Float3 : null, useBoneWeights);
        try
        {
            var outcome = ERConventionChecker.Core.Input.FileDiscovery.Check(path);
            Assert.Null(outcome.ReadError);
            var row = Assert.Single(outcome.Results, r => r.CheckId == "normal_w");
            Assert.Equal((Core.Checks.Verdict.Info, (Core.Checks.Confidence?)null, "normal_w.not_stored"),
                (row.Verdict, row.Confidence, row.DetailKey));
            Assert.Equal(NormalWNotStored, ERConventionChecker.Core.Output.Text.Detail(row, ERConventionChecker.Core.Output.Text.English));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A control: the same mesh with NormalW stored (a Float4 normal) passes as before.</summary>
    [Fact]
    public void AMeshWithNormalWStoredStillPasses()
    {
        var path = WriteWithNormal(Path.Combine(Path.GetTempPath(), $"ercc_{Guid.NewGuid():N}.flver"), FLVER.LayoutType.Float4, true);
        try
        {
            var row = Assert.Single(ERConventionChecker.Core.Input.FileDiscovery.Check(path).Results, r => r.CheckId == "normal_w");
            Assert.Equal((Core.Checks.Verdict.Pass, "normal_w.zero"), (row.Verdict, row.DetailKey));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A one-triangle FLVER2 with positions, normals, one tangent and one UV set per vertex.</summary>
    internal static FLVER2 SmallFlver()
    {
        var flver = new FLVER2();
        flver.Header.Version = 0x2001A;
        flver.Skeletons = new FLVER2.SkeletonSet(); // written from version 0x20017 on; null in a new FLVER2
        flver.Materials.Add(new FLVER2.Material("Fabric", @"data\Material\P[X]_Fabric_Cloth.matxml", 0));
        flver.BufferLayouts.Add(new FLVER2.BufferLayout
        {
            new FLVER.LayoutMember(FLVER.LayoutType.Float3, FLVER.LayoutSemantic.Position),
            new FLVER.LayoutMember(FLVER.LayoutType.Float3, FLVER.LayoutSemantic.Normal),
            new FLVER.LayoutMember(FLVER.LayoutType.Float4, FLVER.LayoutSemantic.Tangent),
            new FLVER.LayoutMember(FLVER.LayoutType.Float2, FLVER.LayoutSemantic.UV),
        });
        var mesh = new FLVER2.Mesh { MaterialIndex = 0 };
        mesh.VertexBuffers.Add(new FLVER2.VertexBuffer(0));
        foreach (var (p, uv) in new[] { (new Vector3(0, 0, 0), new Vector2(0, 0)), (new Vector3(1, 0, 0), new Vector2(1, 0)),
                                        (new Vector3(0, 1, 0), new Vector2(0, 1)) })
        {
            var v = new FLVER.Vertex();
            v.Positions.Add(p);
            v.Normals.Add(new Vector3(0, 0, -1));
            v.NormalWs.Add(0);
            v.Tangents.Add(new Vector4(0, 1, 0, -1));
            v.UVs.Add(new Vector3(uv, 0));
            mesh.Vertices.Add(v);
        }
        mesh.FaceSets.Add(new FLVER2.FaceSet(FLVER2.FaceSet.FSFlags.None, false, true, 0, new List<int> { 0, 1, 2 }));
        flver.Meshes.Add(mesh);
        return flver;
    }
}
