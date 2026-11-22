using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Core.Maps;

/// <summary>A fixed file made in the temporary folder: what it replaces, the original's bytes, and what the fix did.</summary>
internal sealed record PreparedFile(string Target, string TempPath, byte[] Original, IReadOnlyList<MeshFixOutcome> Outcomes);

/// <summary>A refusal found while the files were being made (nothing at the targets has changed).</summary>
internal sealed class MapFixRefusal(string kind, string message) : Exception(message)
{
    public string Kind { get; } = kind;
}

/// <summary>
/// Makes a map fix's files in its own temporary folder (<see cref="MapFixRunner"/> deletes it), each verified
/// (<see cref="MapVerify"/>) before it is returned. The originals' copies are named <c>input.*</c>; every file the
/// fix makes has another name.
/// </summary>
internal sealed class MapFixRoutes(ITexconv texconv, MapWriteOptions options, string temp)
{
    int folders;

    string Folder()
    {
        string folder = Path.Combine(temp, $"s{++folders:D2}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>The DDS's format relabelled as UNORM, verified to change nothing else.</summary>
    public PreparedFile Relabel(string target, byte[] original, DdsInfo info)
    {
        var relabelled = DdsHeader.AsUnorm(original, info);
        if (MapVerify.Relabelled(original, relabelled) is { } why)
            throw new MapFixRefusal(FixKinds.VerifyFailed, why);
        string path = Path.Combine(Folder(), "relabelled.dds");
        File.WriteAllBytes(path, relabelled);
        return new(target, path, original, new[] { MeshFixOutcome.Of(DdsFormatCheck.Id, 0, FixStatus.Changed, "unorm") });
    }

    /// <summary>The DDS decoded at every level, its layout undone (when <paramref name="outcome"/> is given), and written again.</summary>
    public PreparedFile DdsOnly(string target, byte[] original, DdsInfo info, string? outcome)
    {
        var (image, _) = Decode(target, DdsHeader.AsUnorm(original, info), ".dds", info.Mips);
        var fixedImage = outcome != null ? MapTransform.Undo(outcome, image) : image;
        image = null;
        var outcomes = new List<MeshFixOutcome>();
        if (outcome != null)
            outcomes.Add(MeshFixOutcome.Of(LayoutCheck.Id, 0, FixStatus.Changed, LayoutDetail(outcome)));
        if (info.Format.Srgb)
            outcomes.Add(MeshFixOutcome.Of(DdsFormatCheck.Id, 0, FixStatus.Changed, "unorm"));
        string path = WriteDds(target, fixedImage, outcome ?? "directx+", outcomes);
        return new(target, path, original, outcomes);
    }

    /// <summary>
    /// An image decoded, its layout undone, and written back in its own type and in the format
    /// <paramref name="format"/> gives for the format texconv reads it as.
    /// </summary>
    public PreparedFile Image(string target, byte[] original, string outcome, Func<string, string> format)
    {
        string extension = Path.GetExtension(target).ToLowerInvariant();
        var (image, readAs) = Decode(target, original, extension, 1);
        var fixedImage = MapTransform.Undo(outcome, image);
        image = null;
        string r16 = Path.Combine(Folder(), "fixed.dds");
        using (var stream = File.Create(r16))
            DdsWriter.WriteR16(stream, fixedImage);
        string type = extension == ".tiff" ? "tif" : extension.TrimStart('.');
        string written = Encode(target, r16, TexconvTarget.Image(type, format(readAs)));
        var (decoded, _) = DecodeFile(target, written, true, 1);
        string? why = MapVerify.Exact(fixedImage, decoded, v => v)
            ?? MapVerify.Layout(decoded, fixedImage.Width, fixedImage.Height, outcome);
        if (why != null)
            throw new MapFixRefusal(FixKinds.VerifyFailed, why);
        return new(target, written, original, new[] { MeshFixOutcome.Of(LayoutCheck.Id, 0, FixStatus.Changed, LayoutDetail(outcome)) });
    }

    /// <summary>An image copied into the temporary folder, with its size as texconv reads it.</summary>
    public (int Width, int Height, string ImageFile) ImageSize(string target, byte[] bytes)
    {
        string input = Path.Combine(Folder(), "input" + Path.GetExtension(target).ToLowerInvariant());
        File.WriteAllBytes(input, bytes);
        var (decoded, reading) = DecodeFile(target, input, true, 1);
        File.Delete(decoded);
        return (reading.Width, reading.Height, input);
    }

    /// <summary>
    /// The DDS rebuilt from an image (fixed, or as it is): a chain texconv makes from it, scaled to the DDS's size when
    /// it differs, of which the DDS's first levels are written as the DDS-only route writes them.
    /// </summary>
    public PreparedFile Rebuild(string target, byte[] original, DdsInfo info, string imageFile, (int Width, int Height) imageSize,
        string madeFrom, IReadOnlyList<MeshFixOutcome> outcomes)
    {
        var kept = Chain(target, imageFile, imageSize, (info.Width, info.Height), info.Mips);
        var all = outcomes.ToList();
        string path = WriteDds(target, kept, madeFrom, all);
        return new(target, path, original, all);
    }

    /// <summary>
    /// A new DDS made from an image (<c>ercc to-dds</c>), at the image's own size with a full chain: the image decoded,
    /// its layout undone when <paramref name="outcome"/> is given (through a 16-bit PNG), a chain made from it, the
    /// chain's top level checked against the decode in every channel, then written as the DDS-only route writes.
    /// <paramref name="madeFrom"/> is the image's own reading, for verify's layout rule. The prepared file's original
    /// is empty: <c>MapToDds</c> gives the existing DDS's bytes, when there is one.
    /// </summary>
    public PreparedFile NewDds(string target, string image, byte[] imageBytes, string? outcome, string madeFrom)
    {
        string input = Path.Combine(Folder(), "input" + Path.GetExtension(image).ToLowerInvariant());
        File.WriteAllBytes(input, imageBytes);
        var (decodedPath, reading) = DecodeFile(target, input, true, 1);
        var top = MapImage.ReadDecoded(Path.GetFileName(image), decodedPath, reading.Width, reading.Height, 1);
        string chainFrom = input;
        var outcomes = new List<MeshFixOutcome>();
        if (outcome != null)
        {
            top = MapTransform.Undo(outcome, top);
            string r16 = Path.Combine(Folder(), "fixed.dds");
            using (var stream = File.Create(r16))
                DdsWriter.WriteR16(stream, top);
            // Through a 16-bit PNG: the chain is made from an image, as texconv was tested to keep its top level.
            chainFrom = Encode(target, r16, TexconvTarget.Image("png", "R16G16B16A16_UNORM"));
            outcomes.Add(MeshFixOutcome.Of(LayoutCheck.Id, 0, FixStatus.Changed, LayoutDetail(outcome)));
        }
        var size = (top.Width, top.Height);
        var chain = Chain(target, chainFrom, size, size, MapImage.FullChain(top.Width, top.Height));
        if (MapVerify.SameTopLevel(top, chain) is { } why)
            throw new MapFixRefusal(FixKinds.VerifyFailed, why);
        top = null;
        string path = WriteDds(target, chain, madeFrom, outcomes);
        return new(target, path, Array.Empty<byte>(), outcomes);
    }

    /// <summary>
    /// A chain texconv makes from an image, scaled to <paramref name="size"/> when the image's own size differs, read
    /// back with its first <paramref name="keep"/> levels.
    /// </summary>
    MapImage Chain(string target, string imageFile, (int Width, int Height) imageSize, (int Width, int Height) size, int keep)
    {
        var to = imageSize == size ? TexconvTarget.R16Chain : TexconvTarget.R16ChainAt(size.Width, size.Height);
        string chain = Encode(target, imageFile, to);
        var full = MapImage.ReadDecoded(Path.GetFileName(target), chain, size.Width, size.Height, MapImage.FullChain(size.Width, size.Height));
        return keep == full.Levels.Count ? full : new MapImage(full.Levels.Take(keep).ToList());
    }

    /// <summary>
    /// Writes <paramref name="expected"/> as the chosen format (32 bpp by Core, or BC7 by texconv), decodes it again and
    /// verifies it. A BC7 write adds its top level's error to <paramref name="outcomes"/>.
    /// </summary>
    string WriteDds(string target, MapImage expected, string madeFrom, List<MeshFixOutcome> outcomes)
    {
        bool bc7 = options.Format == MapWriteOptions.Bc7;
        string path = Path.Combine(Folder(), "fixed.dds");
        using (var stream = File.Create(path))
        {
            if (bc7)
                DdsWriter.WriteR16(stream, expected);
            else
                DdsWriter.WriteRgba32(stream, expected);
        }
        if (bc7)
            path = Encode(target, path, TexconvTarget.Bc7(expected.Levels.Count, options.UseGpu));
        var (decoded, _) = DecodeFile(target, path, false, expected.Levels.Count);
        string? why;
        if (bc7)
        {
            (why, var top) = MapVerify.WithinBc7(expected, decoded);
            if (top != null)
                outcomes.Add(MeshFixOutcome.Of(DdsFormatCheck.Id, 0, FixStatus.Changed, "bc7", ("mean", top.Mean), ("p99", top.P99)));
        }
        else
            why = MapVerify.Exact(expected, decoded, v => (ushort)(DdsWriter.To8(v) * 257));
        why ??= MapVerify.Layout(decoded, expected.Width, expected.Height, madeFrom);
        if (why != null)
            throw new MapFixRefusal(FixKinds.VerifyFailed, why);
        return path;
    }

    /// <summary>A copy of a file's bytes decoded at <paramref name="levels"/> levels: every level, and its format as read.</summary>
    (MapImage Image, string Format) Decode(string target, byte[] bytes, string extension, int levels)
    {
        string input = Path.Combine(Folder(), "input" + extension);
        File.WriteAllBytes(input, bytes);
        var (decoded, reading) = DecodeFile(target, input, extension != ".dds", levels);
        return (MapImage.ReadDecoded(Path.GetFileName(target), decoded, reading.Width, reading.Height, levels), reading.Format);
    }

    /// <summary>A file decoded by texconv into a folder of its own: the decoded file's path, and what the reading line says.</summary>
    (string Decoded, (int Width, int Height, string Format) Reading) DecodeFile(string target, string input, bool isImage, int levels)
    {
        string output = Folder();
        var result = texconv.Decode(input, output, isImage, levels);
        Diagnostics.Guard.Hook(target, "read");
        string decoded = Path.Combine(output, Path.GetFileNameWithoutExtension(input) + ".dds");
        Check(target, result, decoded, "decode");
        var reading = TexconvOutput.Reading(result.Output)
            ?? throw new MapFixRefusal(FixKinds.TexconvFailed, "texconv's decode: no reading line");
        return (decoded, reading);
    }

    /// <summary>A file encoded by texconv into a folder of its own; the written file's path.</summary>
    string Encode(string target, string input, TexconvTarget to)
    {
        string output = Folder();
        var result = texconv.Encode(input, output, to);
        string written = Path.Combine(output, Path.GetFileNameWithoutExtension(input) + "." + to.FileType);
        Check(target, result, written, "encode");
        return written;
    }

    /// <summary>A timed-out call is <c>timed_out</c>; a failed one, or one that wrote nothing, is <c>texconv_failed</c> (out of memory as such).</summary>
    static void Check(string target, TexconvResult result, string written, string call)
    {
        if (result.TimedOut)
            throw new MapFixRefusal(FixKinds.TimedOut, $"texconv's {call} was stopped after its time limit");
        if (result.ExitCode != 0 || !File.Exists(written))
        {
            var failed = MapSource.Failed(Path.GetFileName(target), result);
            throw new MapFixRefusal(failed.Kind == ReadErrorKind.OutOfMemory ? FixKinds.OutOfMemory : FixKinds.TexconvFailed,
                $"texconv's {call}: {failed.ReaderMessage}");
        }
    }

    /// <summary>The fix outcome's detail for a layout test outcome undone.</summary>
    internal static string LayoutDetail(string outcome) => outcome switch
    {
        "directx-" => "green_inverted",
        "swapped+" => "swapped",
        "swapped-" => "swapped_inverted",
        _ => throw new ArgumentException($"no fix undoes \"{outcome}\"", nameof(outcome)),
    };
}
