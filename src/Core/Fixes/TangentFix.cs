using System.Numerics;
using ERConventionChecker.Core.Flver;
using SoulsFormats;

namespace ERConventionChecker.Core.Fixes;

/// <summary>
/// Tangent direction: rebuilds each vertex's tangent along +V. T is the angle-weighted sum of the in-plane +V of the
/// triangles around the vertex (every face set without motion blur), made orthogonal to the normal and of unit
/// length; W comes from the W rule, or is -1 on a _cloth mesh. A vertex in no usable triangle keeps its tangent. Only
/// the first tangent, the one the checks read, changes.
/// </summary>
public sealed class TangentFix : IFix
{
    public string CheckId => "tangent";

    public MeshFixOutcome Apply(FLVER2 flver, int mesh)
    {
        var view = FlverSource.MeshOf(flver, mesh);
        if (view.Tangents.Count == 0)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "no_tangents");
        if (view.Uvs.Count == 0)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "no_uvs");
        var frames = VertexFrames.Of(view);
        if (frames.None)
            return MeshFixOutcome.Of(CheckId, mesh, FixStatus.NotFixable, "no_triangles");
        int changed = 0, kept = 0;
        var vertices = flver.Meshes[mesh].Vertices;
        for (int v = 0; v < vertices.Count; v++)
        {
            if (!frames.Used[v] || D3.From(view.Normals[v]).Unit() is not { } n)
            {
                kept++;
                continue;
            }
            var sum = frames.VSum[v];
            if ((sum - n * n.Dot(sum)).Unit() is not { } t)
            {
                kept++;
                continue;
            }
            float w = view.IsCloth ? -1 : frames.RuleW(v, vertices[v].Tangents[0].W);
            var rebuilt = new Vector4((float)t.X, (float)t.Y, (float)t.Z, w);
            if (rebuilt != vertices[v].Tangents[0])
            {
                vertices[v].Tangents[0] = rebuilt;
                changed++;
            }
        }
        return MeshFixOutcome.Of(CheckId, mesh, changed > 0 ? FixStatus.Changed : FixStatus.Unchanged,
            changed > 0 ? "rebuilt" : "already", ("vertices", changed), ("kept", kept));
    }
}
