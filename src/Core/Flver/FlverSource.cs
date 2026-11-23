using System.Numerics;
using SoulsFormats;

namespace ERConventionChecker.Core.Flver;

/// <summary>Why a file could not be read.</summary>
public enum ReadErrorKind
{
    /// <summary>The file doesn't exist.</summary>
    NotFound,
    /// <summary>The file isn't a FLVER2 (its header doesn't say so).</summary>
    NotFlver2,
    /// <summary>A FLVER2 header, but the rest couldn't be read.</summary>
    Unreadable,
    /// <summary>
    /// Something unexpected went wrong while the file was read or checked (a fault in the tool, or data it doesn't
    /// guard against yet); the exception is on the outcome, and the caller logs it.
    /// </summary>
    Internal,
    /// <summary>The file is larger than <see cref="FlverSource.MaxFileBytes"/>, so it wasn't read.</summary>
    TooLarge,
    /// <summary>
    /// Reading or checking the file needed more memory than the memory limit allows
    /// (<see cref="Diagnostics.MemoryLimit"/>); the other files go on. For a normal map, also texconv running out of
    /// memory under the same limit.
    /// </summary>
    OutOfMemory,
    // The kinds below are for normal maps (phase 5a). The enum stays in this namespace although it now covers maps
    // too: moving it would edit seven files with no change in behaviour.
    /// <summary>A normal map, but no texconv is set, or the path set doesn't name a file.</summary>
    NoTexconv,
    /// <summary>texconv can't read the file as an image (HRESULT 88982F50).</summary>
    NotImage,
    /// <summary>The file doesn't start with a DDS header, or the header is damaged.</summary>
    NotDds,
    /// <summary>The DDS is shorter than its header says.</summary>
    Truncated,
    /// <summary>The DDS is a cubemap, a volume or an array, not one 2D texture.</summary>
    Not2D,
    /// <summary>texconv failed for another reason; the message gives its HRESULT or exit code.</summary>
    TexconvFailed,
    /// <summary>texconv took longer than its time limit and was stopped.</summary>
    TexconvTimedOut,
    /// <summary>
    /// The file exists but couldn't be opened: another program holds it, or access is denied. For FLVER files and
    /// normal maps alike; added last so no other kind's number changes (2026-11-23 review, bug 4).
    /// </summary>
    CantOpen,
}

/// <summary>A FLVER file that could not be read, with why and the reader's message.</summary>
public sealed class FlverReadException(string fileName, ReadErrorKind kind, string message, Exception? inner)
    : Exception($"{fileName}: {message}", inner)
{
    public string FileName { get; } = fileName;

    public ReadErrorKind Kind { get; } = kind;

    /// <summary>The reader's own message (English, from SoulsFormatsNEXT or the file system).</summary>
    public string ReaderMessage { get; } = message;
}

/// <summary>Reads a FLVER2 file into a <see cref="FlverView"/>.</summary>
public static class FlverSource
{
    /// <summary>
    /// The largest file read: 512 MiB. The game's largest part is about 6 MB; the limit keeps a mistaken or damaged
    /// file from filling memory.
    /// </summary>
    public const long MaxFileBytes = 512L * 1024 * 1024;

    /// <summary>Reads a .flver file.</summary>
    /// <exception cref="FlverReadException">When the file is missing or SoulsFormatsNEXT can't read it.</exception>
    public static FlverView Load(string path) => FromBytes(Path.GetFileName(path), ReadBytes(path));

    /// <summary>
    /// A file's bytes, read once, for <see cref="FromBytes"/> and for its content hash; normal maps are read through it
    /// too (<see cref="Maps.MapSource"/>).
    /// </summary>
    /// <exception cref="FlverReadException">
    /// When the file is missing (not found), larger than <see cref="MaxFileBytes"/> (too large, not read) or can't be
    /// opened (<see cref="OpenErrorKind"/>).
    /// </exception>
    public static byte[] ReadBytes(string path)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path))
            throw new FlverReadException(name, ReadErrorKind.NotFound, "file not found", null);
        try
        {
            long length = new FileInfo(path).Length;
            if (length > MaxFileBytes)
                throw new FlverReadException(name, ReadErrorKind.TooLarge, TooLargeMessage(length), null);
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FlverReadException(name, OpenErrorKind(e), e.Message, e);
        }
    }

    /// <summary>
    /// The kind for an IO or access error met while opening or reading a file: not found when the file or its folder
    /// is gone, otherwise can't be opened (another program holds it, or access is denied). The readers and the check
    /// after a fix all name such an error through it (2026-11-23 review, bug 4: a held file was "not a FLVER2 file").
    /// </summary>
    public static ReadErrorKind OpenErrorKind(Exception e) =>
        e is FileNotFoundException or DirectoryNotFoundException ? ReadErrorKind.NotFound : ReadErrorKind.CantOpen;

    /// <summary>The reader's message for a file over the limit, with both sizes.</summary>
    public static string TooLargeMessage(long length) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"the file is {length:#,0} bytes, over the limit of {MaxFileBytes:#,0} bytes");

    /// <summary>Parses a .flver file's bytes.</summary>
    /// <exception cref="FlverReadException">When SoulsFormatsNEXT can't read them.</exception>
    /// <exception cref="OutOfMemoryException">When reading them needs more memory than the limit allows.</exception>
    public static FlverView FromBytes(string fileName, byte[] bytes)
    {
        FLVER2 flver;
        try
        {
            Diagnostics.Guard.Hook(fileName, "read");
            flver = FLVER2.Read(bytes);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new FlverReadException(fileName, IsFlver2(bytes) ? ReadErrorKind.Unreadable : ReadErrorKind.NotFlver2, e.Message, e);
        }
        return FromFlver(fileName, flver);
    }

    /// <summary>Whether the bytes' header says FLVER2; bytes too short to say count as not.</summary>
    static bool IsFlver2(byte[] bytes)
    {
        try
        {
            return FLVER2.Is(bytes);
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or ArgumentException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>The view of an already read FLVER2.</summary>
    public static FlverView FromFlver(string fileName, FLVER2 flver) =>
        new(fileName, flver.Header.Version, Enumerable.Range(0, flver.Meshes.Count).Select(m => MeshOf(flver, m)).ToList());

    /// <summary>The view of one mesh of a FLVER2, as the checks read it (the fixes read it too).</summary>
    public static MeshView MeshOf(FLVER2 flver, int m)
    {
        var mesh = flver.Meshes[m];
        var material = mesh.MaterialIndex >= 0 && mesh.MaterialIndex < flver.Materials.Count
            ? flver.Materials[mesh.MaterialIndex] : null;
        var vertices = mesh.Vertices;
        // Index width as er_conventions' flverdump triangulates: 16-bit when the vertex count allows it.
        bool small = vertices.Count < ushort.MaxValue;
        var faceSets = mesh.FaceSets.Select(f => new FaceSetView(
            FaceSetKind.FromFlags((uint)f.Flags), f.CullBackfaces, f.Triangulate(small))).ToList();
        // A mesh's vertices share one layout, so the first vertex tells (as er_conventions' mesh_corners reads it).
        bool hasTangents = vertices.Count > 0 && vertices[0].Tangents.Count > 0;
        bool hasUvs = vertices.Count > 0 && vertices[0].UVs.Count > 0;
        // A Float3 normal, or none, keeps no NormalW; the list is then empty, as MeshView says of a list a mesh
        // doesn't store (2026-11-23 review, bug 11: it was all zeros, so the NormalW check passed).
        bool hasNormalW = vertices.Count > 0 && vertices[0].NormalWs.Count > 0;
        // Position and Normal read the first entry of a list, which a layout without that field leaves empty; such a
        // vertex gets zero rather than an exception.
        var positions = vertices.Select(v => v.Positions.Count > 0 ? v.Positions[0] : Vector3.Zero).ToList();
        var normals = vertices.Select(v => v.Normals.Count > 0 ? v.Normals[0] : Vector3.Zero).ToList();
        var tangents = hasTangents ? vertices.Select(v => v.Tangents[0]).ToList() : new List<Vector4>();
        var uvs = hasUvs ? vertices.Select(v => new Vector2(v.UVs[0].X, v.UVs[0].Y)).ToList() : new List<Vector2>();
        var (guarded, leftOut) = MeshGuard.Apply(faceSets, positions, normals, tangents, uvs);
        return new MeshView(
            m,
            material?.Name ?? "",
            MaterialFileName(material?.MTD ?? ""),
            mesh.UseBoneWeights,
            positions,
            normals,
            hasNormalW ? vertices.Select(v => v.NormalWs[0]).ToList() : new List<int>(),
            tangents,
            uvs,
            guarded)
        {
            LeftOut = leftOut,
        };
    }

    /// <summary>The file name at the end of a material path: the text after the last backslash or slash.</summary>
    public static string MaterialFileName(string path) => path.Replace('\\', '/').Split('/')[^1];
}
