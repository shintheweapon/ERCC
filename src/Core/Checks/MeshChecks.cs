using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Checks;

/// <summary>Shared helpers for checks that give one result per mesh.</summary>
public abstract class MeshCheck : ICheck
{
    public abstract string Id { get; }

    /// <summary>How reliable the check itself is, the first confidence cap.</summary>
    protected virtual Confidence Reliability => Confidence.High;

    public IEnumerable<CheckResult> Run(FlverView flver) =>
        flver.Meshes.Select(m => Check(flver.FileName, m)).Where(r => r != null).Select(r => r!);

    /// <summary>The result for one mesh, or null when the check doesn't apply to it.</summary>
    protected abstract CheckResult? Check(string file, MeshView mesh);

    protected CheckResult Result(string file, MeshView mesh, Verdict verdict, Confidence? confidence, string detail,
        params (string Name, double Value)[] numbers) =>
        new(file, mesh.Index, Id, verdict, confidence, $"{Id}.{detail}", numbers.ToDictionary(n => n.Name, n => n.Value))
        {
            Material = mesh.Material,
        };

    /// <summary>
    /// Pass at <see cref="Thresholds.Share"/> or more, Fail under <see cref="Thresholds.ShareFail"/>, and Need User
    /// Review between them, with all three confidence caps.
    /// </summary>
    protected CheckResult ByShare(string file, MeshView mesh, int held, int counted, string detail,
        params (string, double)[] extra)
    {
        double share = (double)held / counted;
        var verdict = share >= Thresholds.Share ? Verdict.Pass : share >= Thresholds.ShareFail ? Verdict.Review : Verdict.Fail;
        var confidence = ConfidenceRules.Lowest(Reliability, ConfidenceRules.FromCount(counted),
            ConfidenceRules.FromShareMargin(share, verdict == Verdict.Fail ? Thresholds.ShareFail : Thresholds.Share));
        return Result(file, mesh, verdict, confidence, detail,
            new[] { ("held", (double)held), ("counted", (double)counted), ("share", share) }.Concat(extra).ToArray());
    }
}

/// <summary>
/// Winding order (front face): over every LOD0 face set without motion blur, the share of counted triangles whose
/// (p1 - p0) x (p2 - p0) points against the sum of the corner normals (er_conventions' winding.triangle_winding).
/// </summary>
public sealed class WindingCheck : MeshCheck
{
    public override string Id => "winding";

    /// <summary>+1 along the normals, -1 against, null for a skipped triangle (repeated corner, no area or no normal sum).</summary>
    public static int? TriangleWinding(MeshView mesh, int a, int b, int c)
    {
        if (a == b || b == c || a == c)
            return null;
        var pa = D3.From(mesh.Positions[a]);
        var face = (D3.From(mesh.Positions[b]) - pa).Cross(D3.From(mesh.Positions[c]) - pa);
        var total = D3.From(mesh.Normals[a]) + D3.From(mesh.Normals[b]) + D3.From(mesh.Normals[c]);
        if (face.Dot(face) < 1e-24 || total.Dot(total) < 1e-12)
            return null;
        double side = face.Dot(total);
        return side == 0 ? null : side > 0 ? 1 : -1;
    }

    /// <summary>(with, against, skipped) over the mesh's LOD0 face sets without motion blur.</summary>
    public static (int With, int Against, int Skipped) Count(MeshView mesh)
    {
        int with = 0, against = 0, skipped = 0;
        foreach (var faceSet in mesh.FaceSets.Where(f => f.Kind.IsLod0))
        {
            var flat = faceSet.Triangles;
            for (int i = 0; i + 2 < flat.Count; i += 3)
            {
                switch (TriangleWinding(mesh, flat[i], flat[i + 1], flat[i + 2]))
                {
                    case 1: with++; break;
                    case -1: against++; break;
                    default: skipped++; break;
                }
            }
        }
        return (with, against, skipped);
    }

    protected override CheckResult? Check(string file, MeshView mesh)
    {
        if (mesh.Positions.Count == 0)
            return null;
        var (with, against, skipped) = Count(mesh);
        if (with + against == 0)
            return Result(file, mesh, Verdict.Inconclusive, null, "none", ("skipped", skipped));
        return ByShare(file, mesh, against, with + against, "share", ("skipped", skipped));
    }
}

/// <summary>Tangent direction: the median cosine between T and +V over the frame corners (er_conventions' v_cos).</summary>
public sealed class TangentDirectionCheck : MeshCheck
{
    public override string Id => "tangent";

    protected override CheckResult? Check(string file, MeshView mesh)
    {
        if (mesh.Positions.Count == 0)
            return null;
        var cosines = FrameCorners.Of(mesh).Where(c => c.VCos.HasValue).Select(c => c.VCos!.Value).OrderBy(x => x).ToList();
        if (cosines.Count == 0)
            return Result(file, mesh, Verdict.Inconclusive, null, "none");
        int middle = cosines.Count / 2;
        double median = cosines.Count % 2 == 1 ? cosines[middle] : (cosines[middle - 1] + cosines[middle]) / 2;
        var verdict = median >= Thresholds.TangentCos ? Verdict.Pass
            : median >= Thresholds.TangentCosFail ? Verdict.Review : Verdict.Fail;
        var confidence = ConfidenceRules.Lowest(Reliability, ConfidenceRules.FromCount(cosines.Count),
            ConfidenceRules.FromCosMargin(median, verdict == Verdict.Fail ? Thresholds.TangentCosFail : Thresholds.TangentCos));
        return Result(file, mesh, verdict, confidence, "median", ("median", median), ("counted", cosines.Count));
    }
}

/// <summary>W rule, on meshes without "_cloth" in the material file name: W = -sign(N . (dp/du x dp/dv)), and W is ±1.</summary>
public sealed class WRuleCheck : MeshCheck
{
    public override string Id => "w_rule";

    protected override CheckResult? Check(string file, MeshView mesh)
    {
        if (mesh.IsCloth || mesh.Positions.Count == 0)
            return null;
        var corners = FrameCorners.Of(mesh);
        if (corners.Count == 0)
            return Result(file, mesh, Verdict.Inconclusive, null, "none");
        int notUnit = corners.Count(c => Math.Abs(c.W) != 1);
        if (notUnit > 0)
            return Result(file, mesh, Verdict.Fail, ConfidenceRules.Lowest(Reliability, ConfidenceRules.FromCount(corners.Count)),
                "not_unit", ("not_unit", notUnit), ("counted", corners.Count));
        return ByShare(file, mesh, corners.Count(c => c.WRule), corners.Count, "share");
    }
}

/// <summary>W on _cloth meshes (material file name contains "_cloth"): W = -1 on every corner.</summary>
public sealed class ClothWCheck : MeshCheck
{
    public override string Id => "cloth_w";

    // Medium: vanilla has _cloth-file meshes that follow the W rule instead (FC_M_0105_cloth among them).
    protected override Confidence Reliability => Confidence.Medium;

    protected override CheckResult? Check(string file, MeshView mesh)
    {
        if (!mesh.IsCloth || mesh.Positions.Count == 0)
            return null;
        var corners = FrameCorners.Of(mesh);
        if (corners.Count == 0)
            return Result(file, mesh, Verdict.Inconclusive, null, "none");
        return ByShare(file, mesh, corners.Count(c => c.W == -1), corners.Count, "share");
    }
}

/// <summary>
/// NormalW: 0 on every vertex when UseBoneWeights is on; listed as Info otherwise, and as Info when the mesh stores no
/// NormalW (a Float3 normal, or none).
/// </summary>
public sealed class NormalWCheck : MeshCheck
{
    public override string Id => "normal_w";

    protected override CheckResult? Check(string file, MeshView mesh)
    {
        if (mesh.Positions.Count == 0)
            return null;
        if (mesh.NormalW.Count == 0)
            return Result(file, mesh, Verdict.Info, null, "not_stored");
        if (!mesh.UseBoneWeights)
            return Result(file, mesh, Verdict.Info, null, "unweighted",
                ("min", mesh.NormalW.Min()), ("max", mesh.NormalW.Max()), ("values", mesh.NormalW.Distinct().Count()));
        return ByShare(file, mesh, mesh.NormalW.Count(w => w == 0), mesh.NormalW.Count, "zero");
    }
}

/// <summary>
/// The data <see cref="MeshGuard"/> left out of a mesh's checks, listed as Info; only for a mesh where something was
/// left out. The fixes skip such a mesh.
/// </summary>
public sealed class DataLeftOutInfo : MeshCheck
{
    public override string Id => "data_left_out";

    protected override CheckResult? Check(string file, MeshView mesh) => mesh.LeftOut.Any
        ? Result(file, mesh, Verdict.Info, null, "counts", ("face_sets", mesh.LeftOut.FaceSets),
            ("triangles", mesh.LeftOut.Triangles), ("vertices", mesh.LeftOut.Vertices))
        : null;
}

/// <summary>UseBoneWeights, listed as Info.</summary>
public sealed class UseBoneWeightsInfo : MeshCheck
{
    public override string Id => "use_bone_weights";

    protected override CheckResult? Check(string file, MeshView mesh) =>
        Result(file, mesh, Verdict.Info, null, mesh.UseBoneWeights ? "on" : "off");
}

/// <summary>Backface culling over all of a mesh's face sets, listed as Info: on, off, or mixed (as er_conventions' to_csv).</summary>
public sealed class CullingInfo : MeshCheck
{
    public override string Id => "culling";

    protected override CheckResult? Check(string file, MeshView mesh)
    {
        var culls = mesh.FaceSets.Select(f => f.CullBackfaces).Distinct().ToList();
        if (culls.Count == 0)
            return null;
        return Result(file, mesh, Verdict.Info, null, culls.Count > 1 ? "mixed" : culls[0] ? "on" : "off");
    }
}

/// <summary>Every check, and the order results are listed in.</summary>
public static class CheckRegistry
{
    /// <summary>
    /// The guard rails' rows first (the FLVER version, a file row; the data left out of a mesh's checks), then the checks
    /// in the order of the rows of er_conventions' table of conventions (docs/er_conventions/README.md): tangent
    /// direction, W rule, W on _cloth meshes, winding order (front face), backface culling, UseBoneWeights, NormalW.
    /// </summary>
    public static IReadOnlyList<ICheck> All { get; } = new ICheck[]
    {
        new VersionCheck(), new DataLeftOutInfo(), new TangentDirectionCheck(), new WRuleCheck(), new ClothWCheck(), new WindingCheck(), new CullingInfo(),
        new UseBoneWeightsInfo(), new NormalWCheck(),
    };

    static readonly Dictionary<string, int> Position = All.Select((c, i) => (c.Id, i)).ToDictionary(p => p.Id, p => p.i);

    /// <summary>All results for one file, in <see cref="Order"/>.</summary>
    public static IEnumerable<CheckResult> Run(FlverView flver) => Order(All.SelectMany(c => c.Run(flver)));

    /// <summary>
    /// Results mesh by mesh, file rows (<see cref="VersionCheck.FileRow"/>) first, and within a mesh in the order of
    /// <see cref="All"/>; a check id the registry doesn't know goes last. The sort is stable, so results that tie keep their order.
    /// </summary>
    public static IEnumerable<CheckResult> Order(IEnumerable<CheckResult> results) =>
        results.OrderBy(r => r.Mesh).ThenBy(r => Position.TryGetValue(r.CheckId, out int i) ? i : int.MaxValue);
}
