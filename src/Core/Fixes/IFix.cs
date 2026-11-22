using SoulsFormats;

namespace ERConventionChecker.Core.Fixes;

/// <summary>What a fix did to one mesh.</summary>
public enum FixStatus
{
    /// <summary>The mesh was changed.</summary>
    Changed,

    /// <summary>The mesh already followed the convention, so nothing changed.</summary>
    Unchanged,

    /// <summary>The fix can't apply to this mesh (the detail says why); nothing changed.</summary>
    NotFixable,
}

/// <summary>
/// The outcome of one fix on one mesh. <see cref="DetailKey"/> follows the checks' <c>&lt;id&gt;.&lt;detail&gt;</c>
/// keys (for example <c>winding.fix_reversed</c>), and <see cref="Numbers"/> fills its placeholders.
/// </summary>
public sealed record MeshFixOutcome(string CheckId, int Mesh, FixStatus Status, string DetailKey, IReadOnlyDictionary<string, double> Numbers)
{
    internal static MeshFixOutcome Of(string checkId, int mesh, FixStatus status, string detail, params (string Name, double Value)[] numbers) =>
        new(checkId, mesh, status, $"{checkId}.fix_{detail}", numbers.ToDictionary(n => n.Name, n => n.Value));
}

/// <summary>
/// The fix for one check: an in-memory edit of one mesh of a FLVER2, which brings the mesh to the check's convention.
/// A fix never writes a file.
/// </summary>
public interface IFix
{
    /// <summary>The id of the check this fix answers (for example "winding").</summary>
    string CheckId { get; }

    /// <summary>
    /// Applies the fix to the mesh at <paramref name="mesh"/>, which must exist, with <paramref name="options"/>
    /// deciding what happens to the second tangent.
    /// </summary>
    MeshFixOutcome Apply(FLVER2 flver, int mesh, FixOptions options);
}
