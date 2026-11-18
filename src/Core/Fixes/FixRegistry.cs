using SoulsFormats;

namespace ERConventionChecker.Core.Fixes;

/// <summary>Every fix, in the order they are applied, and the way to apply a choice of them to a FLVER2.</summary>
public static class FixRegistry
{
    /// <summary>
    /// The fixes in the overall plan's order: winding order first, then tangents, then W (the W rule or _cloth W),
    /// then NormalW. Culling and UseBoneWeights are listed only, so they have none.
    /// </summary>
    public static IReadOnlyList<IFix> All { get; } = new IFix[]
    {
        new WindingFix(), new TangentFix(), new WRuleFix(), new ClothWFix(), new NormalWFix(),
    };

    /// <summary>The fix for a check id, or null when the check has none.</summary>
    public static IFix? For(string checkId) => All.FirstOrDefault(f => f.CheckId == checkId);

    /// <summary>
    /// Applies the chosen fixes, each (mesh, check id) once, in <see cref="All"/>'s order and then mesh by mesh,
    /// whatever order they were given in. A check without a fix, or a mesh that isn't there, gives a not-fixable
    /// outcome and changes nothing; those come last. Without <paramref name="options"/>, <see cref="FixOptions.Default"/>.
    /// </summary>
    public static IReadOnlyList<MeshFixOutcome> Apply(FLVER2 flver, IEnumerable<(int Mesh, string CheckId)> chosen, FixOptions? options = null)
    {
        options ??= FixOptions.Default;
        var wanted = chosen.Distinct().ToList();
        var outcomes = new List<MeshFixOutcome>();
        foreach (var fix in All)
        {
            foreach (int mesh in wanted.Where(w => w.CheckId == fix.CheckId).Select(w => w.Mesh).OrderBy(m => m))
            {
                outcomes.Add(mesh >= 0 && mesh < flver.Meshes.Count
                    ? fix.Apply(flver, mesh, options)
                    : MeshFixOutcome.Of(fix.CheckId, mesh, FixStatus.NotFixable, "no_mesh"));
            }
        }
        foreach (var (mesh, id) in wanted.Where(w => For(w.CheckId) is null))
            outcomes.Add(MeshFixOutcome.Of(id, mesh, FixStatus.NotFixable, "none"));
        return outcomes;
    }
}
