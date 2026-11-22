using System.Buffers.Binary;
using SoulsFormats;

namespace ERConventionChecker.Core.Writing;

/// <summary>
/// Writes a FLVER2 to bytes as SoulsFormatsNEXT does, with one header value set by the game's own rule: the face count
/// at 0x40, which the game's files give without motion-blur face sets and degenerate faces. SoulsFormatsNEXT counts
/// every face of a triangle list there (<c>FaceSet.AddFaceCounts</c>), so without this every vanilla part with
/// motion-blur face sets would change in that value. The total face count at 0x44 already matches.
/// </summary>
public static class FlverWriter
{
    /// <summary>The header offset of the face count that leaves out motion-blur face sets.</summary>
    internal const int TrueFaceCountOffset = 0x40;

    public static byte[] Write(FLVER2 flver)
    {
        var bytes = flver.Write();
        // A compressed file holds its header inside the compressed data; the game's loose parts are never compressed.
        if (flver.Compression.Type != DCX.Type.None)
            return bytes;
        var count = bytes.AsSpan(TrueFaceCountOffset, 4);
        if (flver.Header.BigEndian)
            BinaryPrimitives.WriteInt32BigEndian(count, TrueFaceCount(flver));
        else
            BinaryPrimitives.WriteInt32LittleEndian(count, TrueFaceCount(flver));
        return bytes;
    }

    /// <summary>
    /// Whether <paramref name="written"/> holds <paramref name="fixedFlver"/>: they read with SoulsFormatsNEXT, with the
    /// same meshes, vertex counts, face sets and face indices, and writing what was read gives the same bytes. Null
    /// when they do; otherwise the first difference, in English.
    /// </summary>
    public static string? ReadsBack(FLVER2 fixedFlver, byte[] written)
    {
        FLVER2 read;
        try
        {
            read = FLVER2.Read(written);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return $"the written bytes can't be read: {e.Message}";
        }
        if (read.Meshes.Count != fixedFlver.Meshes.Count)
            return $"{read.Meshes.Count} meshes read back, {fixedFlver.Meshes.Count} written";
        for (int m = 0; m < read.Meshes.Count; m++)
        {
            FLVER2.Mesh got = read.Meshes[m], want = fixedFlver.Meshes[m];
            if (got.Vertices.Count != want.Vertices.Count)
                return $"mesh {m}: {got.Vertices.Count} vertices read back, {want.Vertices.Count} written";
            if (got.FaceSets.Count != want.FaceSets.Count)
                return $"mesh {m}: {got.FaceSets.Count} face sets read back, {want.FaceSets.Count} written";
            for (int f = 0; f < got.FaceSets.Count; f++)
            {
                if (!got.FaceSets[f].Indices.SequenceEqual(want.FaceSets[f].Indices))
                    return $"mesh {m}, face set {f}: the face indices read back differ";
            }
        }
        return Write(read).AsSpan().SequenceEqual(written) ? null : "the bytes read back don't write back the same";
    }

    /// <summary>The faces outside motion-blur face sets, without degenerate ones, as the game's files count them.</summary>
    internal static int TrueFaceCount(FLVER2 flver)
    {
        int count = 0;
        foreach (var mesh in flver.Meshes)
        {
            // As SoulsFormatsNEXT's strip rule: 0xFFFF restarts a strip when the mesh is small enough to allow it.
            bool restarts = mesh.Vertices.Count < ushort.MaxValue;
            foreach (var faceSet in mesh.FaceSets)
            {
                if ((faceSet.Flags & FLVER2.FaceSet.FSFlags.MotionBlur) != 0)
                    continue;
                var ix = faceSet.Indices;
                if (faceSet.TriangleStrip)
                {
                    for (int i = 0; i + 2 < ix.Count; i++)
                    {
                        if (restarts && (ix[i] == 0xFFFF || ix[i + 1] == 0xFFFF || ix[i + 2] == 0xFFFF))
                            continue;
                        if (Whole(ix[i], ix[i + 1], ix[i + 2]))
                            count++;
                    }
                }
                else
                {
                    for (int i = 0; i + 2 < ix.Count; i += 3)
                    {
                        if (Whole(ix[i], ix[i + 1], ix[i + 2]))
                            count++;
                    }
                }
            }
        }
        return count;
    }

    static bool Whole(int a, int b, int c) => a != b && b != c && c != a;
}
