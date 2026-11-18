using System.Numerics;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using SoulsFormats;

namespace ERConventionChecker.Core.Fixes;

/// <summary>
/// Winding order (front face): reverses every triangle of each face set (any level of detail, motion blur included)
/// whose triangles mostly point with the normals, by swapping each triangle's second and third index, as FLVER
/// Editor's Reverse Mesh does. A face set already against the normals is left alone. A triangle strip that would need
/// reversing makes the mesh not fixable, and then nothing changes.
/// </summary>
public sealed class WindingFix : IFix
{
    public string CheckId => "winding";

    public MeshFixOutcome Apply(FLVER2 flver, int mesh, FixOptions options)
    {
        var view = FlverSource.MeshOf(flver, mesh);
        var faceSets = flver.Meshes[mesh].FaceSets;
        var reverse = new List<int>();
        for (int f = 0; f < view.FaceSets.Count; f++)
        {
            var flat = view.FaceSets[f].Triangles;
            int with = 0, against = 0;
            for (int i = 0; i + 2 < flat.Count; i += 3)
            {
                switch (WindingCheck.TriangleWinding(view, flat[i], flat[i + 1], flat[i + 2]))
                {
                    case 1: with++; break;
                    case -1: against++; break;
                }
            }
            if (with > against)
                reverse.Add(f);
        }
        if (reverse.Count == 0)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.Unchanged, "already");
        if (reverse.Any(f => faceSets[f].TriangleStrip))
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "strip");
        int triangles = 0;
        foreach (int f in reverse)
        {
            var indices = faceSets[f].Indices;
            for (int i = 0; i + 2 < indices.Count; i += 3)
            {
                (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
                triangles++;
            }
        }
        return MeshFixOutcome.Of(CheckId, mesh, FixStatus.Changed, "reversed", ("face_sets", reverse.Count), ("triangles", triangles));
    }
}

/// <summary>
/// W rule, on meshes without "_cloth" in the material file name: each vertex's W becomes the W rule's majority over
/// its corners, counted one each as the check counts them, so the check's share can't fall (see
/// <see cref="VertexFrames.RuleW"/> for ties). A vertex in no usable triangle keeps its W, made ±1 when it isn't. T is
/// kept. The second tangent's W follows when <see cref="SecondTangents.Copies"/> says so.
/// </summary>
public sealed class WRuleFix : IFix
{
    public string CheckId => "w_rule";

    public MeshFixOutcome Apply(FLVER2 flver, int mesh, FixOptions options)
    {
        var view = FlverSource.MeshOf(flver, mesh);
        if (view.IsCloth)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "cloth");
        if (view.Tangents.Count == 0)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "no_tangents");
        var frames = VertexFrames.Of(view);
        if (frames.None)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "no_triangles");
        var target = flver.Meshes[mesh];
        var second = new SecondW(target, options);
        int changed = 0;
        var vertices = target.Vertices;
        for (int v = 0; v < vertices.Count; v++)
        {
            var t = vertices[v].Tangents[0];
            float w = frames.Used[v] ? frames.RuleW(v, t.W) : t.W > 0 ? 1 : -1;
            if (w != t.W)
            {
                vertices[v].Tangents[0] = new Vector4(t.X, t.Y, t.Z, w);
                changed++;
                second.Follow(vertices[v], w);
            }
        }
        return MeshFixOutcome.Of(CheckId, mesh, changed > 0 ? FixStatus.Changed : FixStatus.Unchanged,
            changed > 0 ? "set" : "already", ("vertices", changed), ("second", second.Changed), ("second_left", second.Left));
    }
}

/// <summary>
/// W on _cloth meshes (material file name contains "_cloth"): W = -1 on every vertex. T is kept. The second tangent's W
/// follows when <see cref="SecondTangents.Copies"/> says so.
/// </summary>
public sealed class ClothWFix : IFix
{
    public string CheckId => "cloth_w";

    public MeshFixOutcome Apply(FLVER2 flver, int mesh, FixOptions options)
    {
        var view = FlverSource.MeshOf(flver, mesh);
        if (!view.IsCloth)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "not_cloth");
        if (view.Tangents.Count == 0)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "no_tangents");
        var target = flver.Meshes[mesh];
        var second = new SecondW(target, options);
        int changed = 0;
        foreach (var vertex in target.Vertices)
        {
            var t = vertex.Tangents[0];
            if (t.W != -1)
            {
                vertex.Tangents[0] = new Vector4(t.X, t.Y, t.Z, -1);
                changed++;
                second.Follow(vertex, -1);
            }
        }
        return MeshFixOutcome.Of(CheckId, mesh, changed > 0 ? FixStatus.Changed : FixStatus.Unchanged,
            changed > 0 ? "set" : "already", ("vertices", changed), ("second", second.Changed), ("second_left", second.Left));
    }
}

/// <summary>NormalW: 0 on every vertex when UseBoneWeights is on. Without bone weights the check only lists NormalW.</summary>
public sealed class NormalWFix : IFix
{
    public string CheckId => "normal_w";

    public MeshFixOutcome Apply(FLVER2 flver, int mesh, FixOptions options)
    {
        var target = flver.Meshes[mesh];
        if (!target.UseBoneWeights)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.Unchanged, "unweighted");
        int changed = 0;
        foreach (var vertex in target.Vertices.Where(v => v.NormalWs.Count > 0 && v.NormalWs[0] != 0))
        {
            vertex.NormalWs[0] = 0;
            changed++;
        }
        return MeshFixOutcome.Of(CheckId, mesh, changed > 0 ? FixStatus.Changed : FixStatus.Unchanged,
            changed > 0 ? "zeroed" : "already", ("vertices", changed));
    }
}

/// <summary>
/// The second tangent's W for the W fixes: decided once per mesh, before the fix changes anything, then followed
/// vertex by vertex where the first tangent's W changes.
/// </summary>
sealed class SecondW(FLVER2.Mesh mesh, FixOptions options)
{
    readonly bool copy = SecondTangents.Copies(mesh, options);

    /// <summary>1 when the options left a differing second tangent alone (see <see cref="SecondTangents.Left"/>).</summary>
    public int Left { get; } = SecondTangents.Left(mesh, options);

    /// <summary>The vertices whose second tangent changed.</summary>
    public int Changed { get; private set; }

    public void Follow(FLVER.Vertex vertex, float w)
    {
        if (!copy || vertex.Tangents.Count < 2 || vertex.Tangents[1].W == w)
            return;
        var t = vertex.Tangents[1];
        vertex.Tangents[1] = new Vector4(t.X, t.Y, t.Z, w);
        Changed++;
    }
}
