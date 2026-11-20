using System.Buffers.Binary;
using System.Globalization;
using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Maps;

/// <summary>What BC7 verify measured on the top level: the mean and 99th percentile of the error, in 8-bit steps.</summary>
public sealed record Bc7Error(double Mean, double P99);

/// <summary>
/// Verify before replace for the map fixes: a file texconv decoded again (R16G16B16A16, every level) compared with what
/// the fix meant to write, streamed row by row so no second image is held. Each check returns the reason a file
/// fails, or null, as <c>FlverWriter.ReadsBack</c> does.
/// </summary>
public static class MapVerify
{
    /// <summary>The top level's BC7 limits: mean and 99th percentile of the error, out of 255.</summary>
    public const double TopMean = 3.5, TopP99 = 40;

    /// <summary>The smaller levels' BC7 limits, which one block dominates.</summary>
    public const double OtherMean = 9, OtherP99 = 86;

    /// <summary>Exactly the expected values at every level, each first passed through <paramref name="stored"/>.</summary>
    public static string? Exact(MapImage expected, string decodedPath, Func<ushort, ushort> stored)
    {
        string? why = null;
        bool ok = Compare(expected, decodedPath, ref why, (level, row, expectedRow, decodedRow) =>
        {
            for (int i = 0; i < expectedRow.Length; i++)
                if (stored(expectedRow[i]) != decodedRow[i])
                    return string.Create(CultureInfo.InvariantCulture,
                        $"level {level}, row {row}, value {i}: {decodedRow[i]}, not {stored(expectedRow[i])}");
            return null;
        });
        return ok ? null : why;
    }

    /// <summary>Within the BC7 limits at every level; the top level's error when it is.</summary>
    public static (string? Why, Bc7Error? TopLevel) WithinBc7(MapImage expected, string decodedPath)
    {
        string? why = null;
        var histograms = expected.Levels.Select(_ => new long[256]).ToArray();
        var sums = new double[expected.Levels.Count];
        bool ok = Compare(expected, decodedPath, ref why, (level, _, expectedRow, decodedRow) =>
        {
            for (int i = 0; i < expectedRow.Length; i++)
            {
                double steps = Math.Abs(expectedRow[i] - decodedRow[i]) / 257.0;
                sums[level] += steps;
                histograms[level][Math.Min(255, (int)Math.Round(steps))]++;
            }
            return null;
        });
        if (!ok)
            return (why, null);
        Bc7Error? top = null;
        for (int level = 0; level < expected.Levels.Count; level++)
        {
            long n = histograms[level].Sum();
            var error = new Bc7Error(sums[level] / n, Percentile(histograms[level], n, 0.99));
            var (mean, p99) = level == 0 ? (TopMean, TopP99) : (OtherMean, OtherP99);
            if (error.Mean > mean || error.P99 > p99)
                return (string.Create(CultureInfo.InvariantCulture,
                    $"BC7 level {level}: mean error {error.Mean:0.###} and 99th percentile {error.P99} out of 255, over the limits {mean} and {p99}"), null);
            top ??= error;
        }
        return (null, top);
    }

    /// <summary>
    /// The decoded top level reads DirectX, or the same Inconclusive outcome (<c>tie</c> or <c>untestable</c>) as
    /// <paramref name="madeFrom"/>, and never one of <see cref="MapTransform.Fixable"/>. The reading is the layout row's
    /// (<see cref="LayoutCheck"/>), so a tie is a tie here as in the check: the raw test picks a pairing by rounding when
    /// red equals green.
    /// </summary>
    public static string? Layout(string decodedPath, int width, int height, string madeFrom)
    {
        string name = Path.GetFileName(decodedPath);
        var row = LayoutCheck.Run(name, LayoutTest.TestMap(MapPixels.ReadDecoded(name, decodedPath, width, height)));
        string reads = MapFixChoice.Outcome(row.DetailKey) ?? row.DetailKey;
        if (reads == "directx+" || (reads == madeFrom && !MapTransform.Fixable.Contains(reads)))
            return null;
        return $"the fixed map reads as {reads}, not DirectX";
    }

    /// <summary>
    /// The chain's top level holds exactly the image's values in every channel (a chain made by texconv from an image
    /// was tested on red and green of a 16-bit PNG only); the first difference otherwise.
    /// </summary>
    public static string? SameTopLevel(MapImage image, MapImage chain)
    {
        MapLevel a = image.Levels[0], b = chain.Levels[0];
        if ((a.Width, a.Height) != (b.Width, b.Height))
            return string.Create(CultureInfo.InvariantCulture, $"the chain's top level is {b.Width} x {b.Height}, not {a.Width} x {a.Height}");
        var names = new[] { "red", "green", "blue", "alpha" };
        var mine = new[] { a.Red, a.Green, a.Blue, a.Alpha };
        var theirs = new[] { b.Red, b.Green, b.Blue, b.Alpha };
        for (int c = 0; c < 4; c++)
            for (int i = 0; i < mine[c].Length; i++)
                if (mine[c][i] != theirs[c][i])
                    return string.Create(CultureInfo.InvariantCulture,
                        $"the chain's top level differs from the image: {names[c]} at value {i} is {theirs[c][i]}, not {mine[c][i]}");
        return null;
    }

    /// <summary>The bytes equal the original's except the four DXGI bytes at offset 128.</summary>
    public static string? Relabelled(byte[] original, byte[] relabelled)
    {
        if (original.Length != relabelled.Length || original.Length < 148)
            return "the relabelled file has another length";
        if (!original.AsSpan(0, 128).SequenceEqual(relabelled.AsSpan(0, 128)) || !original.AsSpan(132).SequenceEqual(relabelled.AsSpan(132)))
            return "the relabelled file differs beyond its format number";
        if (original.AsSpan(128, 4).SequenceEqual(relabelled.AsSpan(128, 4)))
            return "the format number is unchanged";
        return null;
    }

    /// <summary>The 99th percentile of a histogram of whole steps: the smallest step at or below which 99% of the values fall.</summary>
    static double Percentile(long[] histogram, long n, double fraction)
    {
        long below = 0;
        for (int step = 0; step < histogram.Length; step++)
        {
            below += histogram[step];
            if (below >= fraction * n)
                return step;
        }
        return histogram.Length - 1;
    }

    /// <summary>
    /// Streams the decoded file's rows (every channel, as R16 values) beside the expected levels, giving each pair of
    /// rows to <paramref name="row"/>, which returns why they differ, or null. False with the reason when the file is
    /// not the expected format, size or level count, or a row differs.
    /// </summary>
    static bool Compare(MapImage expected, string decodedPath, ref string? why, Func<int, int, ushort[], ushort[], string?> row)
    {
        using var stream = File.OpenRead(decodedPath);
        var head = new byte[148];
        int got = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        DdsInfo info;
        try
        {
            info = DdsHeader.Read(Path.GetFileName(decodedPath), head[..got], stream.Length);
        }
        catch (FlverReadException e)
        {
            why = $"the decoded file: {e.ReaderMessage}";
            return false;
        }
        if (info.Dxgi != 11 || info.Width != expected.Width || info.Height != expected.Height || info.Mips != expected.Levels.Count)
        {
            why = string.Create(CultureInfo.InvariantCulture,
                $"the decoded file is {info.Width} x {info.Height} with {info.Mips} levels ({info.Format.Name}), not {expected.Width} x {expected.Height} with {expected.Levels.Count}");
            return false;
        }
        stream.Position = info.Dx10 ? 148 : 128;
        for (int level = 0; level < expected.Levels.Count; level++)
        {
            var l = expected.Levels[level];
            var bytes = new byte[l.Width * 8];
            var expectedRow = new ushort[l.Width * 4];
            var decodedRow = new ushort[l.Width * 4];
            for (int y = 0; y < l.Height; y++)
            {
                if (stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) < bytes.Length)
                {
                    why = $"the decoded file is cut short at level {level}";
                    return false;
                }
                for (int x = 0; x < l.Width; x++)
                {
                    int p = y * l.Width + x;
                    (expectedRow[x * 4], expectedRow[x * 4 + 1], expectedRow[x * 4 + 2], expectedRow[x * 4 + 3]) = (l.Red[p], l.Green[p], l.Blue[p], l.Alpha[p]);
                    for (int c = 0; c < 4; c++)
                        decodedRow[x * 4 + c] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((x * 4 + c) * 2));
                }
                if (row(level, y, expectedRow, decodedRow) is { } differs)
                {
                    why = differs;
                    return false;
                }
            }
        }
        return true;
    }
}
