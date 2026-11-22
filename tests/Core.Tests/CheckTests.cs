using System.Numerics;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>The checks on hand-built meshes, mirroring er_conventions' test_winding.py and test_frames.py cases.</summary>
public class CheckTests
{
    /// <summary>
    /// A quad split into two triangles lying in z = 0 with normals toward -Z, U along +X and V along +Y: wound the
    /// game's way (cross product toward +Z, against the normals), T along +V and W from the W rule unless told
    /// otherwise.
    /// </summary>
    internal static MeshView Quad(string materialFile = "P[X]_Fabric.matxml", Vector4? tangent = null, bool reverse = false,
        bool useBoneWeights = true, int normalW = 0, int copies = 1)
    {
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int q = 0; q < copies; q++)
        {
            int o = positions.Count;
            float x = q * 2;
            positions.AddRange(new[] { new Vector3(x, 0, 0), new Vector3(x + 1, 0, 0), new Vector3(x + 1, 1, 0), new Vector3(x, 1, 0) });
            uvs.AddRange(new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            // (p1 - p0) x (p2 - p0) = +Z, against the -Z normals: the game's winding.
            int[] t = { o, o + 1, o + 2, o, o + 2, o + 3 };
            if (reverse)
                t = new[] { o, o + 2, o + 1, o, o + 3, o + 2 };
            tris.AddRange(t);
        }
        int n = positions.Count;
        // N = -Z; dp/du = +X, dp/dv = +Y, so N . (dp/du x dp/dv) = -1 < 0 and the W rule asks for W = +1.
        var tan = tangent ?? new Vector4(0, 1, 0, 1);
        return new MeshView(0, "Fabric", materialFile, useBoneWeights, positions,
            Enumerable.Repeat(new Vector3(0, 0, -1), n).ToList(), Enumerable.Repeat(normalW, n).ToList(),
            Enumerable.Repeat(tan, n).ToList(), uvs, new[] { new FaceSetView(new FaceSetKind(0, false), true, tris) });
    }

    static CheckResult Single(ICheck check, MeshView mesh) =>
        Assert.Single(check.Run(new FlverView("test.flver", 0x2001A, new[] { mesh })));

    [Fact]
    public void TriangleWindingWithAgainstAndSkipped()
    {
        var mesh = Quad();
        Assert.Equal(-1, WindingCheck.TriangleWinding(mesh, 0, 1, 2));
        Assert.Equal(1, WindingCheck.TriangleWinding(mesh, 0, 2, 1));
        Assert.Null(WindingCheck.TriangleWinding(mesh, 0, 0, 1));          // repeated corner
        Assert.Null(WindingCheck.TriangleWinding(mesh, 0, 1, 1));
    }

    [Fact]
    public void GameWindingPassesAndReversedFails()
    {
        Assert.Equal(Verdict.Pass, Single(new WindingCheck(), Quad()).Verdict);
        Assert.Equal(Verdict.Fail, Single(new WindingCheck(), Quad(reverse: true)).Verdict);
    }

    [Fact]
    public void LowerLodsAndMotionBlurAreNotCounted()
    {
        var mesh = Quad();
        var blur = new FaceSetView(new FaceSetKind(0, true), true, mesh.FaceSets[0].Triangles.Reverse().ToList());
        var lod1 = new FaceSetView(new FaceSetKind(1, false), true, mesh.FaceSets[0].Triangles.Reverse().ToList());
        var counted = WindingCheck.Count(mesh with { FaceSets = new[] { mesh.FaceSets[0], blur, lod1 } });
        Assert.Equal((0, 2, 0), counted);
    }

    [Fact]
    public void FlverLikeFramePassesTangentAndWRule()
    {
        var mesh = Quad(copies: 100);
        var tangent = Single(new TangentDirectionCheck(), mesh);
        Assert.Equal(Verdict.Pass, tangent.Verdict);
        Assert.Equal(1, tangent.Numbers["median"], 6);
        var wRule = Single(new WRuleCheck(), mesh);
        Assert.Equal(Verdict.Pass, wRule.Verdict);
        Assert.Equal(Confidence.High, wRule.Confidence);
    }

    [Fact]
    public void TangentAlongPlusUFailsTangentDirection() =>
        Assert.Equal(Verdict.Fail, Single(new TangentDirectionCheck(), Quad(tangent: new Vector4(1, 0, 0, 1))).Verdict);

    [Fact]
    public void FlippedWFailsTheWRule() =>
        Assert.Equal(Verdict.Fail, Single(new WRuleCheck(), Quad(tangent: new Vector4(0, 1, 0, -1))).Verdict);

    [Fact]
    public void WThatIsNotASignFailsTheWRule()
    {
        var result = Single(new WRuleCheck(), Quad(tangent: new Vector4(0, 1, 0, 0.5f)));
        Assert.Equal(Verdict.Fail, result.Verdict);
        Assert.Equal("w_rule.not_unit", result.DetailKey);
    }

    [Fact]
    public void ClothMeshesGetClothWNotTheWRule()
    {
        var cloth = Quad(materialFile: "P[X]_Fabric_Cloth.matxml", tangent: new Vector4(0, 1, 0, 1));
        Assert.Empty(new WRuleCheck().Run(new FlverView("t", 0, new[] { cloth })));
        var result = Single(new ClothWCheck(), cloth);
        Assert.Equal(Verdict.Fail, result.Verdict);                     // W = +1 where cloth keeps -1
        var kept = Single(new ClothWCheck(), Quad(materialFile: "P[X]_Cloth.matxml", tangent: new Vector4(0, 1, 0, -1), copies: 100));
        Assert.Equal(Verdict.Pass, kept.Verdict);
        Assert.Equal(Confidence.Medium, kept.Confidence);               // the reliability cap for _cloth W
        Assert.Empty(new ClothWCheck().Run(new FlverView("t", 0, new[] { Quad() })));
    }

    [Fact]
    public void NormalW()
    {
        Assert.Equal(Verdict.Pass, Single(new NormalWCheck(), Quad()).Verdict);
        Assert.Equal(Verdict.Fail, Single(new NormalWCheck(), Quad(normalW: 3)).Verdict);
        var unweighted = Single(new NormalWCheck(), Quad(useBoneWeights: false, normalW: 3));
        Assert.Equal(Verdict.Info, unweighted.Verdict);
        Assert.Null(unweighted.Confidence);
    }

    [Fact]
    public void NoTangentsOrNoTrianglesIsInconclusive()
    {
        var bare = Quad() with { Tangents = Array.Empty<Vector4>() };
        Assert.Equal(Verdict.Inconclusive, Single(new TangentDirectionCheck(), bare).Verdict);
        var none = Quad() with { FaceSets = Array.Empty<FaceSetView>() };
        var winding = Single(new WindingCheck(), none);
        Assert.Equal(Verdict.Inconclusive, winding.Verdict);
        Assert.Null(winding.Confidence);
    }

    [Theory]
    [InlineData(95, 100, Verdict.Pass)]
    [InlineData(94, 100, Verdict.Review)]
    [InlineData(1900, 2000, Verdict.Pass)]
    [InlineData(1899, 2000, Verdict.Review)]
    [InlineData(50, 100, Verdict.Review)]
    [InlineData(49, 100, Verdict.Fail)]
    [InlineData(1000, 2000, Verdict.Review)]
    [InlineData(999, 2000, Verdict.Fail)]
    public void ShareThresholdEdges(int held, int counted, Verdict expected)
    {
        var mesh = Quad(copies: counted);
        // counted triangles: 2 per quad; make `held` of them against the normals by reversing the others.
        var flat = mesh.FaceSets[0].Triangles.ToList();
        int triangles = flat.Count / 3, reversed = triangles - held * triangles / counted;
        for (int t = 0; t < reversed; t++)
            (flat[t * 3 + 1], flat[t * 3 + 2]) = (flat[t * 3 + 2], flat[t * 3 + 1]);
        var result = Single(new WindingCheck(), mesh with { FaceSets = new[] { mesh.FaceSets[0] with { Triangles = flat } } });
        Assert.Equal(expected, result.Verdict);
    }

    [Theory]
    [InlineData(29, Confidence.Low)]
    [InlineData(30, Confidence.Medium)]
    [InlineData(299, Confidence.Medium)]
    [InlineData(300, Confidence.High)]
    public void ConfidenceFromCount(int counted, Confidence expected) =>
        Assert.Equal(expected, ConfidenceRules.FromCount(counted));

    [Theory]
    [InlineData(0.9501, Confidence.Low)]       // 0.01 points
    [InlineData(0.9599, Confidence.Low)]       // 0.99 points
    [InlineData(0.96, Confidence.Medium)]      // 1 point
    [InlineData(0.94, Confidence.Medium)]
    [InlineData(0.9899, Confidence.Medium)]
    [InlineData(0.99, Confidence.High)]        // 4 points
    [InlineData(0.91, Confidence.High)]
    public void ConfidenceFromShareMargin(double share, Confidence expected) =>
        Assert.Equal(expected, ConfidenceRules.FromShareMargin(share, Thresholds.Share));

    [Theory]
    [InlineData(0.4901, Confidence.Low)]       // 0.99 points under 50%
    [InlineData(0.49, Confidence.Medium)]      // 1 point
    [InlineData(0.46, Confidence.High)]        // 4 points
    [InlineData(0.0, Confidence.High)]
    public void AFailsConfidenceIsMeasuredFromTheFailLimit(double share, Confidence expected) =>
        Assert.Equal(expected, ConfidenceRules.FromShareMargin(share, Thresholds.ShareFail));

    [Theory]
    [InlineData(0.919, Confidence.Low)]
    [InlineData(0.92, Confidence.Medium)]
    [InlineData(0.88, Confidence.Medium)]
    [InlineData(0.9499, Confidence.Medium)]
    [InlineData(0.95, Confidence.High)]
    [InlineData(0.85, Confidence.High)]
    public void ConfidenceFromCosMargin(double cos, Confidence expected) =>
        Assert.Equal(expected, ConfidenceRules.FromCosMargin(cos, Thresholds.TangentCos));

    [Theory]
    [InlineData(1.0f, Verdict.Pass)]
    [InlineData(0.6f, Verdict.Review)]
    [InlineData(0.0f, Verdict.Fail)]
    public void TangentDirectionHasThreeLevels(float alongV, Verdict expected)
    {
        // T in the surface plane at an angle whose cosine with +V is alongV.
        float alongU = MathF.Sqrt(1 - alongV * alongV);
        var result = Single(new TangentDirectionCheck(), Quad(tangent: new Vector4(alongU, alongV, 0, -1)));
        Assert.Equal(expected, result.Verdict);
    }

    [Fact]
    public void ConfidenceIsTheLowestCap() =>
        Assert.Equal(Confidence.Low, ConfidenceRules.Lowest(Confidence.High, Confidence.Low, Confidence.Medium));

    [Fact]
    public void SmallMeshesGetLowConfidence()
    {
        var result = Single(new WindingCheck(), Quad());       // 2 triangles
        Assert.Equal(Verdict.Pass, result.Verdict);
        Assert.Equal(Confidence.Low, result.Confidence);
    }

    [Fact]
    public void RegistryRunsEveryCheck()
    {
        var results = CheckRegistry.Run(new FlverView("t.flver", 0x2001A, new[] { Quad() })).ToList();
        Assert.Equal(new[] { "tangent", "w_rule", "winding", "culling", "use_bone_weights", "normal_w" },
            results.Select(r => r.CheckId).ToArray());
    }

    [Fact]
    public void TheChecksFollowTheConventionTable()
    {
        // The guard rails' row first (phase 4b), then the rows of er_conventions' table (docs/er_conventions/README.md)
        // that the tool checks, in the table's order.
        string[] guardRows = { "FLVER version", "Data left out" };
        string[] tableRows = { "Tangent direction", "W rule", "W on _cloth meshes", "Winding order (front face)",
            "Backface culling", "UseBoneWeights", "NormalW" };
        Assert.Equal(guardRows.Concat(tableRows), CheckRegistry.All.Select(c => ERConventionChecker.Core.Output.Text.CheckName(c.Id,
            ERConventionChecker.Core.Output.Text.English)));
    }

    [Fact]
    public void ResultsComeMeshByMeshInTheTableOrder()
    {
        var results = CheckRegistry.Run(new FlverView("t.flver", 0x2001A, new[] { Quad(), Quad() with { Index = 1 } })).ToList();
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1 }, results.Select(r => r.Mesh));
        Assert.Equal(results.Take(6).Select(r => r.CheckId), results.Skip(6).Select(r => r.CheckId));
        Assert.Equal("tangent", results[0].CheckId);
    }
}
