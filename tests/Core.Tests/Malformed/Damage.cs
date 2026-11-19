using System.Buffers.Binary;
using System.Numerics;
using SoulsFormats;

namespace ERConventionChecker.Tests.Malformed;

/// <summary>
/// Damaged copies of a FLVER file, made one at a time, each with a file name that says what was done: the ways a
/// modder's file can be broken that the game's own files never are. Shared by Core.Tests and Gui.Tests (linked).
/// </summary>
static class Damage
{
    /// <summary>One damaged copy: a file name (unique within a set) and its bytes.</summary>
    public sealed record Case(string Name, byte[] Bytes);

    /// <summary>The huge values written into a 32-bit field: the largest int, and one that asks for 256 MB of a 4-byte list.</summary>
    public static readonly int[] HugeValues = { 0x7FFFFFFF, 0x10000000 };

    /// <summary>The first <paramref name="length"/> bytes.</summary>
    public static Case CutShort(string stem, byte[] original, int length) => new($"{stem}_cut_{length:X}.flver", original[..length]);

    /// <summary>1 to 16 bytes changed, at places and to values chosen by <paramref name="seed"/>.</summary>
    public static Case Flipped(string stem, byte[] original, int seed)
    {
        var random = new Random(seed);
        var bytes = (byte[])original.Clone();
        for (int n = random.Next(1, 17); n > 0; n--)
        {
            int i = random.Next(bytes.Length);
            bytes[i] ^= (byte)random.Next(1, 256);
        }
        return new($"{stem}_flip_{seed}.flver", bytes);
    }

    /// <summary>The 0x80 header bytes (or all of a shorter file) set to zero.</summary>
    public static Case ZeroedHeader(string stem, byte[] original)
    {
        var bytes = (byte[])original.Clone();
        Array.Clear(bytes, 0, Math.Min(0x80, bytes.Length));
        return new($"{stem}_zero_header.flver", bytes);
    }

    /// <summary>The 32-bit little-endian field at <paramref name="offset"/> set to <paramref name="value"/>.</summary>
    public static Case HugeField(string stem, byte[] original, int offset, int value)
    {
        var bytes = (byte[])original.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
        return new($"{stem}_field_{offset:X}_{value:X}.flver", bytes);
    }

    /// <summary>
    /// The offsets of the 32-bit fields from 0x0C up to the data offset that the header holds at 0x0C (its counts and
    /// tables: what a reader sizes its lists by); up to the file's end when that offset points past it.
    /// </summary>
    public static IEnumerable<int> FieldOffsets(byte[] original)
    {
        int end = original.Length >= 0x10 ? BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0x0C)) : 0;
        if (end <= 0x0C || end > original.Length)
            end = original.Length;
        for (int offset = 0x0C; offset + 4 <= end; offset += 4)
            yield return offset;
    }

    /// <summary>
    /// Every damaged copy of a small file: cut short at every fourth length, 100 seeds of changed bytes, the header
    /// zeroed, and every field before the data set to each huge value.
    /// </summary>
    public static IEnumerable<Case> All(string stem, byte[] original)
    {
        for (int length = 0; length < original.Length; length += 4)
            yield return CutShort(stem, original, length);
        for (int seed = 1; seed <= 100; seed++)
            yield return Flipped(stem, original, seed);
        yield return ZeroedHeader(stem, original);
        foreach (int offset in FieldOffsets(original))
            foreach (int value in HugeValues)
                yield return HugeField(stem, original, offset, value);
    }

    /// <summary>
    /// A few damaged copies of each kind, for a folder on disk: cut short at the start, inside the header, after it,
    /// half way and one byte short; five seeds of changed bytes; the header zeroed; and huge values in the header's
    /// first fields and in the first and last field of the tables.
    /// </summary>
    public static IEnumerable<Case> Sample(string stem, byte[] original)
    {
        foreach (int length in new[] { 0, 3, 0x40, 0x80, original.Length / 2, original.Length - 1 }.Distinct())
            yield return CutShort(stem, original, length);
        for (int seed = 1; seed <= 5; seed++)
            yield return Flipped(stem, original, seed);
        yield return ZeroedHeader(stem, original);
        var offsets = FieldOffsets(original).ToList();
        foreach (int offset in offsets.Take(3).Append(offsets[offsets.Count / 2]).Append(offsets[^1]).Distinct())
            yield return HugeField(stem, original, offset, HugeValues[0]);
    }

    /// <summary>
    /// Three damaged copies of a part, different on each part (by <paramref name="seed"/>): cut short somewhere, bytes
    /// changed, and one field before the data set to a huge value.
    /// </summary>
    public static IEnumerable<Case> Few(string stem, byte[] original, int seed)
    {
        var random = new Random(seed);
        yield return CutShort(stem, original, random.Next(original.Length));
        yield return Flipped(stem, original, seed);
        var offsets = FieldOffsets(original).ToList();
        yield return HugeField(stem, original, offsets[random.Next(offsets.Count)], HugeValues[random.Next(HugeValues.Length)]);
    }

    /// <summary>
    /// The phase 4 probe's damage to mesh 0, each on a fresh FLVER from <paramref name="make"/>, written with
    /// SoulsFormatsNEXT: a face index of 60000, every normal NaN, every position's x NaN, every tangent NaN.
    /// </summary>
    public static IEnumerable<Case> Edits(string stem, Func<FLVER2> make)
    {
        static Case Edit(string name, Func<FLVER2> make, Action<FLVER2.Mesh> edit)
        {
            var flver = make();
            edit(flver.Meshes[0]);
            return new(name, flver.Write());
        }
        yield return Edit($"{stem}_bad_index.flver", make, m => m.FaceSets[0].Indices[0] = 60000);
        yield return Edit($"{stem}_nan_normals.flver", make, m => m.Vertices.ForEach(v => v.Normals[0] = new Vector3(float.NaN)));
        yield return Edit($"{stem}_nan_positions.flver", make, m => m.Vertices.ForEach(v => v.Positions[0] = v.Positions[0] with { X = float.NaN }));
        yield return Edit($"{stem}_nan_tangents.flver", make, m => m.Vertices.ForEach(v => v.Tangents[0] = new Vector4(float.NaN)));
    }
}
