using System.Numerics;

namespace ERConventionChecker.Core.Flver;

/// <summary>The level of detail and motion-blur flag of a face set, from its stored flags.</summary>
public readonly record struct FaceSetKind(int Lod, bool MotionBlur)
{
    // The same bits as er_conventions' checks/winding.py (LOD1, LOD2, MOTION_BLUR).
    public const uint Lod1 = 0x01000000;
    public const uint Lod2 = 0x02000000;
    public const uint MotionBlurFlag = 0x80000000;

    /// <summary>The kind for a face set's stored flags.</summary>
    public static FaceSetKind FromFlags(uint flags) =>
        new((flags & Lod2) != 0 ? 2 : (flags & Lod1) != 0 ? 1 : 0, (flags & MotionBlurFlag) != 0);

    /// <summary>True for LOD0 without motion blur, the face sets the checks count.</summary>
    public bool IsLod0 => Lod == 0 && !MotionBlur;
}

/// <summary>One face set: its kind, its culling flag and its triangles as a flat list of vertex indices.</summary>
public sealed record FaceSetView(FaceSetKind Kind, bool CullBackfaces, IReadOnlyList<int> Triangles);

/// <summary>
/// What <see cref="MeshGuard"/> left out of a mesh's checks: face sets with an index past the vertex list (kept with no
/// triangles), the triangles left out (those in such face sets, and those on a bad vertex), and the bad vertices (a
/// value the checks read that isn't a finite number).
/// </summary>
public readonly record struct DataLeftOut(int FaceSets, int Triangles, int Vertices)
{
    /// <summary>True when anything was left out.</summary>
    public bool Any => FaceSets > 0 || Triangles > 0 || Vertices > 0;
}

/// <summary>
/// The mesh data the checks read, independent of SoulsFormatsNEXT's types so that tests can build it directly.
/// Per-vertex lists have one entry per vertex; a list a mesh doesn't store is empty.
/// </summary>
public sealed record MeshView(
    int Index,
    string Material,
    string MaterialFile,
    bool UseBoneWeights,
    IReadOnlyList<Vector3> Positions,
    IReadOnlyList<Vector3> Normals,
    IReadOnlyList<int> NormalW,
    IReadOnlyList<Vector4> Tangents,
    IReadOnlyList<Vector2> Uvs,
    IReadOnlyList<FaceSetView> FaceSets)
{
    /// <summary>What the guard left out of the checks (<see cref="MeshGuard"/>); nothing for a mesh built directly.</summary>
    public DataLeftOut LeftOut { get; init; }

    /// <summary>
    /// The triangles of the first LOD0 face set without motion blur, the ones the tangent-frame checks use
    /// (the rule er_conventions' flverdump uses); empty when there is none.
    /// </summary>
    public IReadOnlyList<int> FrameTriangles =>
        FaceSets.FirstOrDefault(f => f.Kind.IsLod0)?.Triangles ?? Array.Empty<int>();

    /// <summary>True when the material file name contains "_cloth" (any case): a mesh that keeps W = -1.</summary>
    public bool IsCloth => IsClothMaterialFile(MaterialFile);

    /// <summary>True when a material file name contains "_cloth" (any case).</summary>
    public static bool IsClothMaterialFile(string materialFile) =>
        materialFile.Contains("_cloth", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One FLVER file as the checks see it.</summary>
public sealed record FlverView(string FileName, int Version, IReadOnlyList<MeshView> Meshes);
