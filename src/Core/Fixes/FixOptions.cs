using System.Numerics;
using SoulsFormats;

namespace ERConventionChecker.Core.Fixes;

/// <summary>What the fixes do with a vertex's second tangent, which the checks don't read.</summary>
public enum SecondTangent
{
    /// <summary>The second tangent follows the first wherever a fix changes the first (the default).</summary>
    AlwaysCopy,

    /// <summary>As <see cref="AlwaysCopy"/>, but only on a mesh whose second tangent was a copy of the first.</summary>
    CopyWhereMatched,

    /// <summary>The second tangent is never changed.</summary>
    Leave,
}

/// <summary>Choices that change how the fixes work. <see cref="Default"/> is what the tool uses unless told otherwise.</summary>
public sealed record FixOptions(SecondTangent SecondTangent = SecondTangent.AlwaysCopy)
{
    public static FixOptions Default { get; } = new();

    /// <summary>The names of the second-tangent choices, as <c>ercc fix --second-tangent</c> and the setting spell them.</summary>
    static readonly (string Name, SecondTangent Value)[] Names =
    {
        ("always", SecondTangent.AlwaysCopy), ("copy-where-matched", SecondTangent.CopyWhereMatched), ("leave", SecondTangent.Leave),
    };

    /// <summary>The options for a second-tangent name, or null for a name the tool doesn't know.</summary>
    public static FixOptions? FromName(string name) =>
        Names.Where(n => n.Name == name).Select(n => new FixOptions(n.Value)).FirstOrDefault();

    /// <summary>The name of a second-tangent choice.</summary>
    public static string Name(SecondTangent value) => Names.First(n => n.Value == value).Name;
}

/// <summary>
/// The second-tangent rule the fixes share. Vanilla meshes that store a second tangent mostly keep a copy of the
/// first there; some keep something else, for a purpose not known.
/// </summary>
internal static class SecondTangents
{
    /// <summary>The median cosine between the two tangents at or above which a mesh "keeps a copy".</summary>
    internal const double CopyCosine = 0.99;

    /// <summary>Whether any vertex of the mesh stores a second tangent.</summary>
    internal static bool Has(FLVER2.Mesh mesh) => mesh.Vertices.Any(v => v.Tangents.Count > 1);

    /// <summary>
    /// Whether the mesh keeps a copy of the first tangent in the second: the median cosine between their directions,
    /// over the vertices where both have length, is at least <see cref="CopyCosine"/>.
    /// </summary>
    internal static bool KeepsCopy(FLVER2.Mesh mesh)
    {
        var cosines = new List<double>();
        foreach (var v in mesh.Vertices.Where(v => v.Tangents.Count > 1))
        {
            var a = Xyz(v.Tangents[0]);
            var b = Xyz(v.Tangents[1]);
            double la = a.Length(), lb = b.Length();
            if (la > 0 && lb > 0)
                cosines.Add(Vector3.Dot(a, b) / (la * lb));
        }
        if (cosines.Count == 0)
            return false;
        cosines.Sort();
        int mid = cosines.Count / 2;
        double median = cosines.Count % 2 == 1 ? cosines[mid] : (cosines[mid - 1] + cosines[mid]) / 2;
        return median >= CopyCosine;
    }

    /// <summary>
    /// Whether the fixes copy into the mesh's second tangent under <paramref name="options"/>, judged on the mesh as it
    /// is now (call it before the fix changes the first tangent).
    /// </summary>
    internal static bool Copies(FLVER2.Mesh mesh, FixOptions options) => options.SecondTangent switch
    {
        SecondTangent.AlwaysCopy => true,
        SecondTangent.CopyWhereMatched => KeepsCopy(mesh),
        _ => false,
    };

    /// <summary>
    /// 1 when <see cref="SecondTangent.CopyWhereMatched"/> leaves a mesh's differing second tangent alone, else 0.
    /// </summary>
    internal static int Left(FLVER2.Mesh mesh, FixOptions options) =>
        options.SecondTangent == SecondTangent.CopyWhereMatched && Has(mesh) && !KeepsCopy(mesh) ? 1 : 0;

    static Vector3 Xyz(Vector4 t) => new(t.X, t.Y, t.Z);
}
