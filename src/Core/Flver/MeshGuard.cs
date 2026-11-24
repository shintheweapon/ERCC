using System.Numerics;

namespace ERConventionChecker.Core.Flver;

/// <summary>
/// Leaves out of a mesh's checks the data they can't use, and counts it:
/// <list type="bullet">
/// <item>a face set with an index below 0 or at or past the vertex count keeps its place with no triangles, so the
/// face set the frame checks use stays the same one;</item>
/// <item>in the other face sets, a triangle with a bad vertex is removed. A vertex is bad when a value the checks read
/// (the first position, normal, tangent or UV, where the mesh stores it) isn't a finite number.</item>
/// </list>
/// The checks that count a share or a cosine (winding, tangent direction, the W rules) reach vertices through the
/// triangles left in, so they count good vertices alone. NormalW is counted on every vertex; a vertex is bad by the
/// values above alone.
/// </summary>
public static class MeshGuard
{
    /// <summary>The face sets with what is left out removed, and the counts.</summary>
    public static (IReadOnlyList<FaceSetView> FaceSets, DataLeftOut LeftOut) Apply(IReadOnlyList<FaceSetView> faceSets,
        IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3> normals, IReadOnlyList<Vector4> tangents, IReadOnlyList<Vector2> uvs)
    {
        int count = positions.Count;
        var bad = new bool[count];
        int badVertices = 0;
        for (int v = 0; v < count; v++)
        {
            bad[v] = !Finite(positions[v]) || (v < normals.Count && !Finite(normals[v]))
                || (v < tangents.Count && !Finite(tangents[v])) || (v < uvs.Count && !Finite(uvs[v]));
            if (bad[v])
                badVertices++;
        }
        int leftOutSets = 0, leftOutTriangles = 0;
        var kept = new List<FaceSetView>(faceSets.Count);
        foreach (var faceSet in faceSets)
        {
            var flat = faceSet.Triangles;
            if (flat.Any(i => i < 0 || i >= count))
            {
                leftOutSets++;
                leftOutTriangles += flat.Count / 3;
                kept.Add(faceSet with { Triangles = Array.Empty<int>() });
                continue;
            }
            if (badVertices == 0)
            {
                kept.Add(faceSet);
                continue;
            }
            var triangles = new List<int>(flat.Count);
            for (int i = 0; i + 2 < flat.Count; i += 3)
            {
                if (bad[flat[i]] || bad[flat[i + 1]] || bad[flat[i + 2]])
                {
                    leftOutTriangles++;
                    continue;
                }
                triangles.AddRange(new[] { flat[i], flat[i + 1], flat[i + 2] });
            }
            kept.Add(faceSet with { Triangles = triangles });
        }
        return (kept, new DataLeftOut(leftOutSets, leftOutTriangles, badVertices));
    }

    static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    static bool Finite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);
}
