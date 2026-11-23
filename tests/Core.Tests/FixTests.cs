using System.Globalization;
using System.Numerics;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// The fixes on hand-built FLVER2s: each fix brings its check to Pass, changes only the fields it owns, survives a
/// write and read for every tangent layout, and copes with every kind of mesh.
/// </summary>
public class FixTests
{
    /// <summary>
    /// A FLVER2 with one mesh per view, built from the views' own data, so a test can start from
    /// <see cref="CheckTests.Quad"/>. Normals are stored as Float4 so that NormalW is kept.
    /// </summary>
    internal static FLVER2 ToFlver(FLVER.LayoutType tangentType, params MeshView[] views) => ToFlver(tangentType, false, views);

    /// <summary>
    /// As <see cref="ToFlver(FLVER.LayoutType, MeshView[])"/>; with <paramref name="secondTangent"/>, the layout has a
    /// second tangent member of the same type, and each vertex stores a copy of its first tangent there.
    /// </summary>
    internal static FLVER2 ToFlver(FLVER.LayoutType tangentType, bool secondTangent, params MeshView[] views)
    {
        var flver = new FLVER2();
        flver.Header.Version = 0x2001A;
        flver.Skeletons = new FLVER2.SkeletonSet();
        flver.BufferLayouts.Add(new FLVER2.BufferLayout
        {
            new FLVER.LayoutMember(FLVER.LayoutType.Float3, FLVER.LayoutSemantic.Position),
            new FLVER.LayoutMember(FLVER.LayoutType.Float4, FLVER.LayoutSemantic.Normal),
            new FLVER.LayoutMember(tangentType, FLVER.LayoutSemantic.Tangent),
            new FLVER.LayoutMember(FLVER.LayoutType.Float2, FLVER.LayoutSemantic.UV),
        });
        if (secondTangent)
            flver.BufferLayouts[0].Insert(3, new FLVER.LayoutMember(tangentType, FLVER.LayoutSemantic.Tangent, 1));
        foreach (var view in views)
        {
            flver.Materials.Add(new FLVER2.Material(view.Material, $@"data\Material\{view.MaterialFile}", 0));
            var mesh = new FLVER2.Mesh { MaterialIndex = flver.Materials.Count - 1, UseBoneWeights = view.UseBoneWeights };
            mesh.VertexBuffers.Add(new FLVER2.VertexBuffer(0));
            for (int i = 0; i < view.Positions.Count; i++)
            {
                var v = new FLVER.Vertex();
                v.Positions.Add(view.Positions[i]);
                v.Normals.Add(view.Normals[i]);
                v.NormalWs.Add(view.NormalW.Count > 0 ? view.NormalW[i] : 0);
                if (view.Tangents.Count > 0)
                    v.Tangents.Add(view.Tangents[i]);
                if (secondTangent && view.Tangents.Count > 0)
                    v.Tangents.Add(view.Tangents[i]);
                if (view.Uvs.Count > 0)
                    v.UVs.Add(new Vector3(view.Uvs[i], 0));
                mesh.Vertices.Add(v);
            }
            foreach (var faceSet in view.FaceSets)
            {
                uint flags = (faceSet.Kind.Lod == 2 ? FaceSetKind.Lod2 : faceSet.Kind.Lod == 1 ? FaceSetKind.Lod1 : 0)
                    | (faceSet.Kind.MotionBlur ? FaceSetKind.MotionBlurFlag : 0);
                mesh.FaceSets.Add(new FLVER2.FaceSet((FLVER2.FaceSet.FSFlags)flags, false, faceSet.CullBackfaces, 0, faceSet.Triangles.ToList()));
            }
            flver.Meshes.Add(mesh);
        }
        return flver;
    }

    static FLVER2 ToFlver(params MeshView[] views) => ToFlver(FLVER.LayoutType.Float4, views);

    /// <summary>The check's single result on the FLVER2's first mesh, as the window would show it.</summary>
    internal static CheckResult Checked(ICheck check, FLVER2 flver, int mesh = 0) =>
        Assert.Single(check.Run(FlverSource.FromFlver("test.flver", flver)), r => r.Mesh == mesh);

    /// <summary>
    /// Every value in the FLVER2 as text, bit-exact for floats, keyed by where it is. Two snapshots differ exactly where
    /// a field changed, so a test can assert which fields a fix touched.
    /// </summary>
    internal static Dictionary<string, string> Snapshot(FLVER2 flver)
    {
        static string F(float f) => BitConverter.SingleToInt32Bits(f).ToString("X8", CultureInfo.InvariantCulture);
        static string V(params float[] fs) => string.Join(",", fs.Select(F));
        var all = new Dictionary<string, string>();
        for (int m = 0; m < flver.Meshes.Count; m++)
        {
            var mesh = flver.Meshes[m];
            all[$"m{m}.ubw"] = mesh.UseBoneWeights.ToString();
            all[$"m{m}.material"] = mesh.MaterialIndex.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                var v = mesh.Vertices[i];
                string p = $"m{m}.v{i}";
                for (int k = 0; k < v.Positions.Count; k++) all[$"{p}.pos{k}"] = V(v.Positions[k].X, v.Positions[k].Y, v.Positions[k].Z);
                for (int k = 0; k < v.Normals.Count; k++) all[$"{p}.n{k}"] = V(v.Normals[k].X, v.Normals[k].Y, v.Normals[k].Z);
                for (int k = 0; k < v.NormalWs.Count; k++) all[$"{p}.nw{k}"] = v.NormalWs[k].ToString(CultureInfo.InvariantCulture);
                for (int k = 0; k < v.Tangents.Count; k++)
                {
                    all[$"{p}.t{k}.xyz"] = V(v.Tangents[k].X, v.Tangents[k].Y, v.Tangents[k].Z);
                    all[$"{p}.t{k}.w"] = V(v.Tangents[k].W);
                }
                for (int k = 0; k < v.UVs.Count; k++) all[$"{p}.uv{k}"] = V(v.UVs[k].X, v.UVs[k].Y, v.UVs[k].Z);
                for (int k = 0; k < v.Colors.Count; k++) all[$"{p}.c{k}"] = V(v.Colors[k].R, v.Colors[k].G, v.Colors[k].B, v.Colors[k].A);
                all[$"{p}.bt"] = V(v.Bitangent.X, v.Bitangent.Y, v.Bitangent.Z, v.Bitangent.W);
                all[$"{p}.bw"] = V(v.BoneWeights[0], v.BoneWeights[1], v.BoneWeights[2], v.BoneWeights[3]);
                all[$"{p}.bi"] = string.Join(",", Enumerable.Range(0, 4).Select(j => v.BoneIndices[j]));
            }
            for (int f = 0; f < mesh.FaceSets.Count; f++)
            {
                var fs = mesh.FaceSets[f];
                all[$"m{m}.fs{f}.head"] = $"{(uint)fs.Flags} {fs.TriangleStrip} {fs.CullBackfaces} {fs.Unk06}";
                all[$"m{m}.fs{f}.indices"] = string.Join(",", fs.Indices);
            }
        }
        return all;
    }

    /// <summary>The keys whose values differ between two snapshots.</summary>
    internal static List<string> Changed(Dictionary<string, string> before, Dictionary<string, string> after) =>
        before.Keys.Union(after.Keys).Where(k => !before.TryGetValue(k, out var a) || !after.TryGetValue(k, out var b) || a != b)
            .OrderBy(k => k, StringComparer.Ordinal).ToList();

    static MeshFixOutcome Fix(string checkId, FLVER2 flver, int mesh = 0) =>
        Assert.Single(FixRegistry.Apply(flver, new[] { (mesh, checkId) }));

    // ---- Winding order (front face) ----

    [Fact]
    public void WindingReversesAFaceSetWithTheNormalsAndTheCheckPasses()
    {
        var flver = ToFlver(CheckTests.Quad(reverse: true));
        Assert.Equal(Verdict.Fail, Checked(new WindingCheck(), flver).Verdict);
        var before = Snapshot(flver);
        var outcome = Fix("winding", flver);
        Assert.Equal(FixStatus.Changed, outcome.Status);
        Assert.Equal(Verdict.Pass, Checked(new WindingCheck(), flver).Verdict);
        // Only the face set's indices changed.
        Assert.Equal(new[] { "m0.fs0.indices" }, Changed(before, Snapshot(flver)));
    }

    [Fact]
    public void WindingLeavesAFaceSetAgainstTheNormalsAlone()
    {
        var flver = ToFlver(CheckTests.Quad());
        var before = Snapshot(flver);
        Assert.Equal(FixStatus.Unchanged, Fix("winding", flver).Status);
        Assert.Empty(Changed(before, Snapshot(flver)));
    }

    // One decision per mesh (2026-11-23 review, bug 6, the user's choice): the check's count over the most detailed
    // face sets without motion blur decides, and every face set of the mesh goes with it. The quad's vertices are
    // 0 1 2 3; (0, 1, 2) and (0, 2, 3) point against the -Z normals (the game's way), (0, 2, 1) and (0, 3, 2) with them.

    /// <summary>A quad's mesh with the given face sets: (level of detail, motion blur, indices).</summary>
    static MeshView QuadWith(params (int Lod, bool Blur, int[] Indices)[] sets) => CheckTests.Quad() with
    {
        FaceSets = sets.Select(s => new FaceSetView(new FaceSetKind(s.Lod, s.Blur), true, s.Indices)).ToArray(),
    };

    static string[] Indices(FLVER2 flver) => flver.Meshes[0].FaceSets.Select(f => string.Join(",", f.Indices)).ToArray();

    [Fact]
    public void WindingReversesEveryFaceSetOfAMeshWoundTheOtherWay()
    {
        var flver = ToFlver(QuadWith(
            (0, false, new[] { 0, 2, 1, 0, 3, 2 }),   // counted: both with the normals
            (1, false, new[] { 0, 2, 1, 0, 1, 2 }),   // tied
            (2, false, new[] { 0, 0, 1 }),            // a repeated corner: nothing countable
            (0, true, new[] { 0, 2, 1 })));           // motion blur
        var outcome = Fix("winding", flver);
        Assert.Equal((FixStatus.Changed, "winding.fix_reversed"), (outcome.Status, outcome.DetailKey));
        Assert.Equal(new[] { "0,1,2,0,2,3", "0,1,2,0,2,1", "0,1,0", "0,1,2" }, Indices(flver));
        Assert.Equal((4.0, 6.0), (outcome.Numbers["face_sets"], outcome.Numbers["triangles"]));
        Assert.Equal(Verdict.Pass, Checked(new WindingCheck(), flver).Verdict);
    }

    [Fact]
    public void WindingLeavesAMeshWhoseCountedTrianglesAreRightAlone()
    {
        // Replaces "each level of detail judged on its own": a lower set pointing the other way follows the mesh.
        var flver = ToFlver(QuadWith((0, false, new[] { 0, 1, 2, 0, 2, 3 }), (1, false, new[] { 0, 2, 1, 0, 3, 2 })));
        var before = Snapshot(flver);
        var outcome = Fix("winding", flver);
        Assert.Equal((FixStatus.Unchanged, "winding.fix_already"), (outcome.Status, outcome.DetailKey));
        Assert.Empty(Changed(before, Snapshot(flver)));
    }

    [Theory]
    [InlineData(new[] { 0, 2, 1, 0, 1, 2 })]   // one counted triangle each way
    [InlineData(new[] { 0, 0, 1, 1, 1, 2 })]   // every triangle with a repeated corner: nothing counted
    public void WindingOnAnUndecidedMeshReversesNothingAndSaysWhy(int[] counted)
    {
        var flver = ToFlver(QuadWith((0, false, counted), (1, false, new[] { 0, 2, 1, 0, 3, 2 })));
        var before = Snapshot(flver);
        var outcome = Fix("winding", flver);
        Assert.Equal((FixStatus.Unchanged, "winding.fix_undecided"), (outcome.Status, outcome.DetailKey));
        Assert.Empty(Changed(before, Snapshot(flver)));
    }

    [Fact]
    public void WindingOnAMeshWithAStripAnywhereIsNotFixable()
    {
        var flver = ToFlver(QuadWith((0, false, new[] { 0, 2, 1, 0, 3, 2 }), (1, false, new[] { 0, 1, 2, 0, 2, 3 })));
        // The lower set as a strip, 0 1 3 2: it unrolls into triangles against the normals, so on its own it needed
        // no reversing; reversing the mesh needs it reversed too.
        flver.Meshes[0].FaceSets[1].TriangleStrip = true;
        flver.Meshes[0].FaceSets[1].Indices = new List<int> { 0, 1, 3, 2 };
        var strip = FlverSource.MeshOf(flver, 0);
        var lower = strip.FaceSets[1].Triangles;
        Assert.All(Enumerable.Range(0, lower.Count / 3), t => Assert.Equal(-1, WindingCheck.TriangleWinding(strip, lower[3 * t], lower[3 * t + 1], lower[3 * t + 2])));
        var before = Snapshot(flver);
        var outcome = Fix("winding", flver);
        Assert.Equal((FixStatus.NotFixable, "winding.fix_strip"), (outcome.Status, outcome.DetailKey));
        Assert.Empty(Changed(before, Snapshot(flver)));
    }

    [Fact]
    public void WindingOnATriangleStripIsNotFixableAndChangesNothing()
    {
        var flver = ToFlver(CheckTests.Quad(reverse: true));
        // As a strip, 1 0 2 3 unrolls into (1, 0, 2) and, flipped, (3, 2, 0): both point with the -Z normals.
        flver.Meshes[0].FaceSets[0].TriangleStrip = true;
        flver.Meshes[0].FaceSets[0].Indices = new List<int> { 1, 0, 2, 3 };
        var before = Snapshot(flver);
        var outcome = Fix("winding", flver);
        Assert.Equal(FixStatus.NotFixable, outcome.Status);
        Assert.Equal("winding.fix_strip", outcome.DetailKey);
        Assert.Empty(Changed(before, Snapshot(flver)));
    }

    // ---- Tangent direction ----

    /// <summary>
    /// A control for the tangent fix's corrected summary (2026-11-23 review, bug 14): it counts only the first face set
    /// of the most detailed level without motion blur, as its check does, so a vertex only in a second such set keeps
    /// its tangent. It passed before the comment was corrected; nothing held this before.
    /// </summary>
    [Fact]
    public void TheTangentFixUsesOnlyTheFirstMostDetailedFaceSet()
    {
        // Two quads (vertices 0 to 3 and 4 to 7), T along +U with W -1, each quad in its own most detailed face set.
        var two = CheckTests.Quad(tangent: new Vector4(1, 0, 0, -1), copies: 2);
        var tris = two.FaceSets[0].Triangles;
        var flver = ToFlver(two with
        {
            FaceSets = new[]
            {
                new FaceSetView(new FaceSetKind(0, false), true, tris.Take(6).ToArray()),
                new FaceSetView(new FaceSetKind(0, false), true, tris.Skip(6).ToArray()),
            },
        });
        var outcome = Fix("tangent", flver);
        Assert.Equal((FixStatus.Changed, 4.0, 4.0), (outcome.Status, outcome.Numbers["vertices"], outcome.Numbers["kept"]));
        var tangents = flver.Meshes[0].Vertices.Select(v => v.Tangents[0]).ToList();
        // The first quad's tangents along +V with the W rule's +1; the second quad's as they were.
        Assert.All(tangents.Take(4), t => Assert.Equal(new Vector4(0, 1, 0, 1), t));
        Assert.All(tangents.Skip(4), t => Assert.Equal(new Vector4(1, 0, 0, -1), t));
    }

    [Fact]
    public void TangentsAlongUAreRebuiltAlongVWithTheWRule()
    {
        // T along +U with the wrong W: the tangent check and the W rule both fail.
        var flver = ToFlver(CheckTests.Quad(tangent: new Vector4(1, 0, 0, -1)));
        Assert.Equal(Verdict.Fail, Checked(new TangentDirectionCheck(), flver).Verdict);
        var before = Snapshot(flver);
        Assert.Equal(FixStatus.Changed, Fix("tangent", flver).Status);
        var view = FlverSource.FromFlver("test.flver", flver).Meshes[0];
        var cosines = FrameCorners.Of(view).Select(c => c.VCos!.Value).ToList();
        Assert.True(cosines.Min() >= 0.99, $"min cosine {cosines.Min()}");
        Assert.Equal(Verdict.Pass, Checked(new WRuleCheck(), flver).Verdict);
        foreach (var t in view.Tangents)
        {
            Assert.True(Math.Abs(t.X * 0 + t.Y * 0 + t.Z * -1) < 1e-6, "T is orthogonal to N");
            Assert.True(Math.Abs(new Vector3(t.X, t.Y, t.Z).Length() - 1) < 1e-6, "T has unit length");
            Assert.Equal(1, t.W);
        }
        // Only the tangents changed.
        Assert.All(Changed(before, Snapshot(flver)), k => Assert.Contains(".t0.", k));
    }

    [Fact]
    public void ARebuiltTangentOnAMirroredIslandGetsWPlusOneByTheRuleAndMinusOneOnCloth()
    {
        // V mirrored (v = 1 - v): N . (dp/du x dp/dv) flips sign, so the W rule asks for W = -1.
        var quad = CheckTests.Quad(tangent: new Vector4(1, 0, 0, 1));
        var mirrored = quad with { Uvs = quad.Uvs.Select(uv => new Vector2(uv.X, 1 - uv.Y)).ToList() };
        var flver = ToFlver(mirrored);
        Fix("tangent", flver);
        Assert.All(FlverSource.FromFlver("t", flver).Meshes[0].Tangents, t => Assert.Equal(-1, t.W));
        Assert.Equal(Verdict.Pass, Checked(new WRuleCheck(), flver).Verdict);
        Assert.Equal(Verdict.Pass, Checked(new TangentDirectionCheck(), flver).Verdict);

        var cloth = ToFlver(CheckTests.Quad("P[X]_Cape_Cloth.matxml", tangent: new Vector4(1, 0, 0, 1)));
        Fix("tangent", cloth);
        Assert.All(FlverSource.FromFlver("t", cloth).Meshes[0].Tangents, t => Assert.Equal(-1, t.W));
        Assert.Equal(Verdict.Pass, Checked(new ClothWCheck(), cloth).Verdict);
    }

    [Fact]
    public void AVertexInNoUsableTriangleKeepsItsTangent()
    {
        var quad = CheckTests.Quad(tangent: new Vector4(1, 0, 0, 1));
        // A fifth vertex that no triangle uses.
        var view = quad with
        {
            Positions = quad.Positions.Append(new Vector3(5, 5, 0)).ToList(),
            Normals = quad.Normals.Append(new Vector3(0, 0, -1)).ToList(),
            NormalW = quad.NormalW.Append(0).ToList(),
            Tangents = quad.Tangents.Append(new Vector4(0.6f, 0.8f, 0, 1)).ToList(),
            Uvs = quad.Uvs.Append(new Vector2(3, 3)).ToList(),
        };
        var flver = ToFlver(view);
        Fix("tangent", flver);
        Assert.Equal(new Vector4(0.6f, 0.8f, 0, 1), flver.Meshes[0].Vertices[4].Tangents[0]);
    }

    // ---- W rule, _cloth W, NormalW ----

    [Fact]
    public void WRuleRestoresAFlippedWAndMakesAHalfWWholeWithoutTouchingT()
    {
        var flver = ToFlver(CheckTests.Quad(tangent: new Vector4(0, 1, 0, -1)));
        flver.Meshes[0].Vertices[2].Tangents[0] = new Vector4(0, 1, 0, 0.5f);
        Assert.Equal(Verdict.Fail, Checked(new WRuleCheck(), flver).Verdict);
        var before = Snapshot(flver);
        Assert.Equal(FixStatus.Changed, Fix("w_rule", flver).Status);
        Assert.Equal(Verdict.Pass, Checked(new WRuleCheck(), flver).Verdict);
        Assert.All(Changed(before, Snapshot(flver)), k => Assert.EndsWith(".t0.w", k));
    }

    [Fact]
    public void WRuleOnAClothMeshIsNotFixable() =>
        Assert.Equal(FixStatus.NotFixable, Fix("w_rule", ToFlver(CheckTests.Quad("P[X]_Cape_Cloth.matxml"))).Status);

    [Fact]
    public void ClothWSetsMinusOneEverywhereAndOnlyW()
    {
        var flver = ToFlver(CheckTests.Quad("P[X]_Cape_Cloth.matxml", tangent: new Vector4(0, 1, 0, 1)));
        Assert.Equal(Verdict.Fail, Checked(new ClothWCheck(), flver).Verdict);
        var before = Snapshot(flver);
        Assert.Equal(FixStatus.Changed, Fix("cloth_w", flver).Status);
        Assert.Equal(Verdict.Pass, Checked(new ClothWCheck(), flver).Verdict);
        Assert.All(Changed(before, Snapshot(flver)), k => Assert.EndsWith(".t0.w", k));
        Assert.Equal(FixStatus.NotFixable, Fix("cloth_w", ToFlver(CheckTests.Quad())).Status);
    }

    [Fact]
    public void NormalWBecomesZeroWithBoneWeightsAndIsLeftAloneWithout()
    {
        var flver = ToFlver(CheckTests.Quad(normalW: 127));
        Assert.Equal(Verdict.Fail, Checked(new NormalWCheck(), flver).Verdict);
        var before = Snapshot(flver);
        Assert.Equal(FixStatus.Changed, Fix("normal_w", flver).Status);
        Assert.Equal(Verdict.Pass, Checked(new NormalWCheck(), flver).Verdict);
        Assert.All(Changed(before, Snapshot(flver)), k => Assert.EndsWith(".nw0", k));

        var unweighted = ToFlver(CheckTests.Quad(useBoneWeights: false, normalW: 127));
        before = Snapshot(unweighted);
        Assert.Equal(FixStatus.Unchanged, Fix("normal_w", unweighted).Status);
        Assert.Empty(Changed(before, Snapshot(unweighted)));
    }

    // ---- Written numbers, every tangent layout ----

    public static TheoryData<FLVER.LayoutType> TangentLayouts => new()
    {
        FLVER.LayoutType.Float4, FLVER.LayoutType.Color, FLVER.LayoutType.UByte4, FLVER.LayoutType.UByte4Norm,
        FLVER.LayoutType.Byte4Norm, FLVER.LayoutType.Short4Norm, FLVER.LayoutType.Byte4E,
    };

    [Theory]
    [MemberData(nameof(TangentLayouts))]
    public void FixedTangentsWrittenAndReadBackKeepWExactlyPlusOrMinusOne(FLVER.LayoutType layout)
    {
        var quad = CheckTests.Quad(tangent: new Vector4(1, 0, 0, -1));
        var mirrored = quad with { Uvs = quad.Uvs.Select(uv => new Vector2(uv.X, 1 - uv.Y)).ToList() };
        var flver = ToFlver(layout, quad, mirrored);
        FixRegistry.Apply(flver, new[] { (0, "tangent"), (1, "tangent") });
        var bytes = flver.Write();
        var back = FLVER2.Read(bytes);
        Assert.All(back.Meshes[0].Vertices, v => Assert.Equal(1f, v.Tangents[0].W));
        Assert.All(back.Meshes[1].Vertices, v => Assert.Equal(-1f, v.Tangents[0].W));
        // The checks pass on what was read back, and writing it again gives the same bytes.
        var view = FlverSource.FromFlver("t", back);
        Assert.All(new[] { 0, 1 }, m =>
        {
            Assert.Equal(Verdict.Pass, Assert.Single(new TangentDirectionCheck().Run(view), r => r.Mesh == m).Verdict);
            Assert.Equal(Verdict.Pass, Assert.Single(new WRuleCheck().Run(view), r => r.Mesh == m).Verdict);
        });
        Assert.Equal(bytes, back.Write());
    }

    // ---- Every kind of mesh ----

    [Fact]
    public void MeshesWithoutTangentsUvsOrTrianglesAreNotFixableAndUnchanged()
    {
        var quad = CheckTests.Quad(tangent: new Vector4(1, 0, 0, 1));
        var noTangents = quad with { Tangents = Array.Empty<Vector4>() };
        var noUvs = quad with { Uvs = Array.Empty<Vector2>() };
        var noTriangles = quad with { FaceSets = Array.Empty<FaceSetView>() };
        foreach (var (name, view) in new[] { ("no tangents", noTangents), ("no UVs", noUvs), ("no triangles", noTriangles) })
        {
            var flver = ToFlver(view);
            var before = Snapshot(flver);
            foreach (var id in new[] { "tangent", "w_rule" })
                Assert.True(Fix(id, flver).Status is FixStatus.NotFixable or FixStatus.Unchanged, $"{id} on {name}");
            Assert.True(Changed(before, Snapshot(flver)).Count == 0, $"{name} changed");
        }
    }

    [Fact]
    public void ADifferingSecondTangentIsLeftAsItIsWhereCopiesOnlyAreCopied()
    {
        var flver = ToFlver(CheckTests.Quad(tangent: new Vector4(1, 0, 0, -1)));
        foreach (var v in flver.Meshes[0].Vertices)
            v.Tangents.Add(new Vector4(0.25f, 0.5f, 0.75f, 1));
        FixRegistry.Apply(flver, new[] { (0, "tangent"), (0, "w_rule") }, new FixOptions(SecondTangent.CopyWhereMatched));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(new Vector4(0.25f, 0.5f, 0.75f, 1), v.Tangents[1]));
    }

    [Fact]
    public void AFixForACheckWithoutOneOrAMeshThatIsntThereIsNotFixable()
    {
        var flver = ToFlver(CheckTests.Quad());
        var before = Snapshot(flver);
        foreach (var (mesh, id) in new[] { (0, "culling"), (0, "use_bone_weights"), (0, "no_such_check"), (5, "winding") })
        {
            var outcome = Fix(id, flver, mesh);
            Assert.Equal(FixStatus.NotFixable, outcome.Status);
            Assert.False(string.IsNullOrEmpty(outcome.DetailKey));
        }
        Assert.Empty(Changed(before, Snapshot(flver)));
        Assert.Empty(FixRegistry.Apply(new FLVER2(), Array.Empty<(int, string)>()));
    }

    // ---- Idempotence and the registry ----

    [Fact]
    public void EachFixRunTwiceGivesTheSameResultAsOnce()
    {
        var views = new[]
        {
            ("winding", CheckTests.Quad(reverse: true)),
            ("tangent", CheckTests.Quad(tangent: new Vector4(1, 0, 0, -1))),
            ("w_rule", CheckTests.Quad(tangent: new Vector4(0, 1, 0, -1))),
            ("cloth_w", CheckTests.Quad("P[X]_Cape_Cloth.matxml", tangent: new Vector4(0, 1, 0, 1))),
            ("normal_w", CheckTests.Quad(normalW: 5)),
        };
        foreach (var (id, view) in views)
        {
            var flver = ToFlver(view);
            Fix(id, flver);
            var once = Snapshot(flver);
            Assert.Equal(FixStatus.Unchanged, Fix(id, flver).Status);
            Assert.Empty(Changed(once, Snapshot(flver)));
        }
    }

    [Fact]
    public void TheRegistryAppliesFixesInItsOwnOrderWhateverTheGivenOrder()
    {
        // Reversed winding and +U tangents together, asked for in either order, give the same file.
        var a = ToFlver(CheckTests.Quad(reverse: true, tangent: new Vector4(1, 0, 0, -1)));
        var b = ToFlver(CheckTests.Quad(reverse: true, tangent: new Vector4(1, 0, 0, -1)));
        var outcomesA = FixRegistry.Apply(a, new[] { (0, "tangent"), (0, "winding"), (0, "w_rule") });
        FixRegistry.Apply(b, new[] { (0, "w_rule"), (0, "winding"), (0, "tangent") });
        Assert.Equal(Snapshot(a), Snapshot(b));
        Assert.Equal(new[] { "winding", "tangent", "w_rule" }, outcomesA.Select(o => o.CheckId));
        Assert.Equal(new[] { "winding", "tangent", "w_rule", "cloth_w", "normal_w" }, FixRegistry.All.Select(f => f.CheckId));
    }
}
