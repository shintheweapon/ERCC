using System.Numerics;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Phase 4b: data the checks can't use (a face index past the vertex list, a value that isn't a finite number) is left
/// out of the checks, counted in an Info row, and skipped by the fixes. The damage is that of the phase 4 probe, on the
/// small FLVER2 (one _cloth mesh, one triangle).
/// </summary>
public class DataGuardTests
{
    static ResultsJson.FileOutcome Check(FLVER2 flver) => FileDiscovery.Check("Damaged.flver", flver.Write());

    static CheckResult Result(ResultsJson.FileOutcome outcome, string checkId, int mesh = 0) =>
        Assert.Single(outcome.Results, r => r.CheckId == checkId && r.Mesh == mesh);

    static void AssertLeftOut(ResultsJson.FileOutcome outcome, int faceSets, int triangles, int vertices)
    {
        Assert.Null(outcome.ReadError);
        var row = Result(outcome, "data_left_out");
        Assert.Equal(Verdict.Info, row.Verdict);
        Assert.Equal((faceSets, triangles, vertices),
            ((int)row.Numbers["face_sets"], (int)row.Numbers["triangles"], (int)row.Numbers["vertices"]));
    }

    static void AssertNoVerdict(ResultsJson.FileOutcome outcome)
    {
        foreach (var id in new[] { "tangent", "cloth_w", "winding" })
            Assert.Equal(Verdict.Inconclusive, Result(outcome, id).Verdict);
    }

    /// <summary>The small FLVER2 with a second triangle (1, 3, 2) on a fourth vertex, wound as the first.</summary>
    static FLVER2 TwoTriangles()
    {
        var flver = ReadingTests.SmallFlver();
        var mesh = flver.Meshes[0];
        var v = new FLVER.Vertex();
        v.Positions.Add(new Vector3(1, 1, 0));
        v.Normals.Add(new Vector3(0, 0, -1));
        v.NormalWs.Add(0);
        v.Tangents.Add(new Vector4(0, 1, 0, -1));
        v.UVs.Add(new Vector3(1, 1, 0));
        mesh.Vertices.Add(v);
        mesh.FaceSets[0].Indices.AddRange(new[] { 1, 3, 2 });
        return flver;
    }

    [Fact]
    public void AFaceIndexPastTheVertexListLeavesItsFaceSetOut()
    {
        var flver = ReadingTests.SmallFlver();
        flver.Meshes[0].FaceSets[0].Indices[0] = 99;
        var outcome = Check(flver);
        AssertLeftOut(outcome, faceSets: 1, triangles: 1, vertices: 0);
        AssertNoVerdict(outcome);
    }

    [Fact]
    public void NaNNormalsAreLeftOut()
    {
        var flver = ReadingTests.SmallFlver();
        foreach (var v in flver.Meshes[0].Vertices)
            v.Normals[0] = new Vector3(float.NaN);
        var outcome = Check(flver);
        AssertLeftOut(outcome, faceSets: 0, triangles: 1, vertices: 3);
        AssertNoVerdict(outcome);
    }

    [Fact]
    public void NaNPositionsAreLeftOut()
    {
        var flver = ReadingTests.SmallFlver();
        foreach (var v in flver.Meshes[0].Vertices)
            v.Positions[0] = v.Positions[0] with { X = float.NaN };
        var outcome = Check(flver);
        AssertLeftOut(outcome, faceSets: 0, triangles: 1, vertices: 3);
        AssertNoVerdict(outcome);
    }

    [Fact]
    public void NaNTangentsAreLeftOut()
    {
        var flver = ReadingTests.SmallFlver();
        foreach (var v in flver.Meshes[0].Vertices)
            v.Tangents[0] = new Vector4(float.NaN);
        var outcome = Check(flver);
        AssertLeftOut(outcome, faceSets: 0, triangles: 1, vertices: 3);
        AssertNoVerdict(outcome);
    }

    [Fact]
    public void OneBadVertexLeavesOutOnlyItsTriangles()
    {
        var flver = TwoTriangles();
        flver.Meshes[0].Vertices[3].UVs[0] = new Vector3(float.PositiveInfinity, 0, 0);
        var outcome = Check(flver);
        AssertLeftOut(outcome, faceSets: 0, triangles: 1, vertices: 1);
        var winding = Result(outcome, "winding");
        Assert.Equal(Verdict.Pass, winding.Verdict);
        Assert.Equal(1, winding.Numbers["counted"]);
    }

    [Fact]
    public void GoodDataGivesNoInfoRow()
    {
        var outcome = Check(TwoTriangles());
        Assert.DoesNotContain(outcome.Results, r => r.CheckId == "data_left_out");
        Assert.Equal(Verdict.Pass, Result(outcome, "winding").Verdict);
    }

    [Fact]
    public void HugeFiniteValuesGiveOnlyFiniteNumbers()
    {
        var flver = TwoTriangles();
        foreach (var v in flver.Meshes[0].Vertices)
        {
            v.Positions[0] *= float.MaxValue;
            v.UVs[0] *= float.MaxValue;
        }
        var outcome = Check(flver);
        Assert.Null(outcome.ReadError);
        Assert.DoesNotContain(outcome.Results, r => r.CheckId == "data_left_out");
        Assert.All(outcome.Results, r => Assert.All(r.Numbers.Values, n => Assert.True(double.IsFinite(n), $"{r.CheckId}: {n}")));
    }

    [Fact]
    public void FixesSkipAMeshWithDataLeftOutAndFixTheOthers()
    {
        var flver = ReadingTests.SmallFlver();
        var good = new FLVER2.Mesh { MaterialIndex = 0 };
        good.VertexBuffers.Add(new FLVER2.VertexBuffer(0));
        foreach (var v in flver.Meshes[0].Vertices)
        {
            var copy = new FLVER.Vertex();
            copy.Positions.Add(v.Positions[0]);
            copy.Normals.Add(v.Normals[0]);
            copy.NormalWs.Add(0);
            copy.Tangents.Add(v.Tangents[0] with { W = 1 });
            copy.UVs.Add(v.UVs[0]);
            good.Vertices.Add(copy);
        }
        good.FaceSets.Add(new FLVER2.FaceSet(FLVER2.FaceSet.FSFlags.None, false, true, 0, new List<int> { 0, 1, 2 }));
        flver.Meshes.Add(good);
        flver.Meshes[0].FaceSets[0].Indices[0] = 99;
        var outcomes = FixRegistry.Apply(flver, new[] { (0, "winding"), (0, "tangent"), (0, "cloth_w"), (1, "cloth_w") });
        foreach (var id in new[] { "winding", "tangent", "cloth_w" })
        {
            var skipped = Assert.Single(outcomes, o => o.Mesh == 0 && o.CheckId == id);
            Assert.Equal((FixStatus.NotFixable, "fix.data_left_out"), (skipped.Status, skipped.DetailKey));
        }
        Assert.Equal(FixStatus.Changed, Assert.Single(outcomes, o => o.Mesh == 1).Status);
        Assert.Equal(99, flver.Meshes[0].FaceSets[0].Indices[0]);
    }
}
