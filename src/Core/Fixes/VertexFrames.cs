using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Fixes;

/// <summary>
/// Per vertex, what the triangles around it ask for: the in-plane +V direction (for the tangent) and the W rule's sign
/// (for W), each summed over the vertex's triangle corners and weighted by the corner's angle. The triangles are the
/// ones the checks count (<see cref="MeshView.FrameTriangles"/>, the first LOD0 face set without motion blur), so a
/// fix and its check can't disagree; the geometry is the checks' own (<see cref="Geometry.UvDerivatives"/>, and the W
/// rule as <c>FrameCorners.Of</c> computes it).
/// </summary>
internal sealed class VertexFrames
{
    /// <summary>The summed in-plane +V directions, per vertex.</summary>
    public D3[] VSum { get; }

    /// <summary>The summed W rule signs (+1 or -1 per corner), per vertex, weighted by the corner's angle.</summary>
    public double[] RuleSum { get; }

    /// <summary>
    /// The W rule's votes, per vertex: +1 or -1 per corner, unweighted, because the W rule check counts corners one
    /// each. W follows the majority of these, so a fix can't lower the check's share.
    /// </summary>
    public int[] RuleVotes { get; }

    /// <summary>Whether a vertex has at least one usable corner.</summary>
    public bool[] Used { get; }

    /// <summary>
    /// The summed corner angles, per vertex. When the absolute rule sum is below it, the vertex's corners disagree on W:
    /// a mirror seam whose vertices weren't split.
    /// </summary>
    public double[] TotalAngle { get; }

    VertexFrames(int count)
    {
        VSum = new D3[count];
        RuleSum = new double[count];
        RuleVotes = new int[count];
        Used = new bool[count];
        TotalAngle = new double[count];
    }

    /// <summary>True when no vertex has a usable corner (no triangles, no UVs or no normals to use).</summary>
    public bool None => !Used.Any(u => u);

    /// <summary>
    /// The W the rule asks for at a used vertex: the majority of its corners' votes. On a tie the current W stays when it
    /// is ±1 (either holds as many corners); otherwise the angle-weighted sum decides, and a tie there gives -1
    /// (unmirrored).
    /// </summary>
    public int RuleW(int vertex, float current) =>
        RuleVotes[vertex] > 0 ? 1 : RuleVotes[vertex] < 0 ? -1
        : current is 1 or -1 ? (int)current
        : RuleSum[vertex] > 0 ? 1 : -1;

    public static VertexFrames Of(MeshView mesh)
    {
        var frames = new VertexFrames(mesh.Positions.Count);
        if (mesh.Uvs.Count == 0 || mesh.Normals.Count == 0)
            return frames;
        var flat = mesh.FrameTriangles;
        for (int i = 0; i + 2 < flat.Count; i += 3)
        {
            int a = flat[i], b = flat[i + 1], c = flat[i + 2];
            if (a == b || b == c || a == c)
                continue;
            var solved = Geometry.UvDerivatives(P(mesh, a), P(mesh, b), P(mesh, c), Uv(mesh, a), Uv(mesh, b), Uv(mesh, c));
            if (solved is not { } s)
                continue;
            frames.Add(mesh, s.DpDu, s.DpDv, a, b, c);
            frames.Add(mesh, s.DpDu, s.DpDv, b, c, a);
            frames.Add(mesh, s.DpDu, s.DpDv, c, a, b);
        }
        return frames;
    }

    /// <summary>Adds one corner: vertex <paramref name="v"/>, between edges to <paramref name="o1"/> and <paramref name="o2"/>.</summary>
    void Add(MeshView mesh, D3 dpDu, D3 dpDv, int v, int o1, int o2)
    {
        if (D3.From(mesh.Normals[v]).Unit() is not { } n)
            return;
        var pv = P(mesh, v);
        if ((P(mesh, o1) - pv).Unit() is not { } e1 || (P(mesh, o2) - pv).Unit() is not { } e2)
            return;
        double angle = Math.Acos(Math.Clamp(e1.Dot(e2), -1, 1));
        if (angle <= 0)
            return;
        if ((dpDv - n * n.Dot(dpDv)).Unit() is { } inPlaneV)
            VSum[v] += inPlaneV * angle;
        int rule = n.Dot(dpDu.Cross(dpDv)) > 0 ? -1 : 1;
        RuleSum[v] += rule * angle;
        RuleVotes[v] += rule;
        TotalAngle[v] += angle;
        Used[v] = true;
    }

    static D3 P(MeshView mesh, int i) => D3.From(mesh.Positions[i]);

    static (double, double) Uv(MeshView mesh, int i) => (mesh.Uvs[i].X, mesh.Uvs[i].Y);
}
