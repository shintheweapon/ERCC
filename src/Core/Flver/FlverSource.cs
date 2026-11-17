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
    /// <summary>Reads a .flver file.</summary>
    /// <exception cref="FlverReadException">When SoulsFormatsNEXT can't read the file.</exception>
    public static FlverView Load(string path)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path))
            throw new FlverReadException(name, ReadErrorKind.NotFound, "file not found", null);
        FLVER2 flver;
        try
        {
            flver = FLVER2.Read(path);
        }
        catch (Exception e)
        {
            throw new FlverReadException(name, IsFlver2(path) ? ReadErrorKind.Unreadable : ReadErrorKind.NotFlver2, e.Message, e);
        }
        return FromFlver(name, flver);
    }

    /// <summary>Whether the file's header says FLVER2; a file too short to say counts as not.</summary>
    static bool IsFlver2(string path)
    {
        try
        {
            return FLVER2.Is(path);
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or ArgumentException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>The view of an already read FLVER2.</summary>
    public static FlverView FromFlver(string fileName, FLVER2 flver)
    {
        var meshes = new List<MeshView>(flver.Meshes.Count);
        for (int m = 0; m < flver.Meshes.Count; m++)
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
            meshes.Add(new MeshView(
                m,
                material?.Name ?? "",
                MaterialFileName(material?.MTD ?? ""),
                mesh.UseBoneWeights,
                // Position, Normal and NormalW read the first entry of a list, which a layout without that field
                // leaves empty; such a vertex gets zero rather than an exception.
                vertices.Select(v => v.Positions.Count > 0 ? v.Positions[0] : Vector3.Zero).ToList(),
                vertices.Select(v => v.Normals.Count > 0 ? v.Normals[0] : Vector3.Zero).ToList(),
                vertices.Select(v => v.NormalWs.Count > 0 ? v.NormalWs[0] : 0).ToList(),
                hasTangents ? vertices.Select(v => v.Tangents[0]).ToList() : new List<Vector4>(),
                hasUvs ? vertices.Select(v => new Vector2(v.UVs[0].X, v.UVs[0].Y)).ToList() : new List<Vector2>(),
                faceSets));
        }
        return new FlverView(fileName, flver.Header.Version, meshes);
    }

    /// <summary>The file name at the end of a material path: the text after the last backslash or slash.</summary>
    public static string MaterialFileName(string path) => path.Replace('\\', '/').Split('/')[^1];
}
