using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Checks;

/// <summary>
/// The comparison at one triangle corner, a port of er_conventions' frame_checks.Corner: the stored W, whether T
/// follows +V (VCos, null when the in-plane +V has no length), whether W follows the W rule, and the sign of the
/// triangle's UV determinant d.
/// </summary>
public readonly record struct Corner(double W, double? VCos, bool WRule, int UvSign);

/// <summary>Port of er_conventions' checks/frame_checks.py (frame_checks) and frame_survey.mesh_corners.</summary>
public static class FrameCorners
{
    /// <summary>
    /// Every corner of the mesh's frame triangles. Empty when the mesh has no triangles, tangents or UVs. Triangles
    /// with a repeated corner or no UV area are skipped, and so are corners whose tangent or normal has no length.
    /// </summary>
    public static List<Corner> Of(MeshView mesh)
    {
        var corners = new List<Corner>();
        var flat = mesh.FrameTriangles;
        if (mesh.Positions.Count == 0 || flat.Count == 0 || mesh.Tangents.Count == 0 || mesh.Uvs.Count == 0)
            return corners;
        for (int i = 0; i + 2 < flat.Count; i += 3)
        {
            int a = flat[i], b = flat[i + 1], c = flat[i + 2];
            if (a == b || b == c || a == c)
                continue;
            var solved = Geometry.UvDerivatives(P(mesh, a), P(mesh, b), P(mesh, c), Uv(mesh, a), Uv(mesh, b), Uv(mesh, c));
            if (solved is not { } s)
                continue;
            foreach (int v in new[] { a, b, c })
            {
                var t4 = mesh.Tangents[v];
                var t = new D3(t4.X, t4.Y, t4.Z);
                double w = t4.W;
                if (t.Unit() is not { } tUnit || D3.From(mesh.Normals[v]).Unit() is not { } nUnit)
                    continue;
                var inPlane = s.DpDv - nUnit * nUnit.Dot(s.DpDv);
                double? vCos = inPlane.Unit() is { } vUnit ? tUnit.Dot(vUnit) : null;
                int rule = nUnit.Dot(s.DpDu.Cross(s.DpDv)) > 0 ? -1 : 1;
                corners.Add(new Corner(w, vCos, (w > 0 ? 1 : -1) == rule, s.D > 0 ? 1 : -1));
            }
        }
        return corners;
    }

    static D3 P(MeshView mesh, int i) => D3.From(mesh.Positions[i]);

    static (double, double) Uv(MeshView mesh, int i) => (mesh.Uvs[i].X, mesh.Uvs[i].Y);
}
