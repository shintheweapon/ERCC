using System.Globalization;
using ERConventionChecker.Core.Flver;

namespace ERConventionChecker.Core.Maps;

/// <summary>One normal map as read: its format, its header when it is a DDS, its pixels and the hash of its bytes.</summary>
/// <param name="FileName">The file's name, no folder.</param>
/// <param name="IsImage">True for PNG, TGA and TIF; false for DDS.</param>
/// <param name="Format">The pixel format: the DDS header's, or for an image the one texconv reads it as.</param>
/// <param name="Dds">The DDS header; null for an image.</param>
/// <param name="Pixels">The decoded pixels; null when the format isn't supported (signed), so nothing was decoded.</param>
/// <param name="ContentHash">The SHA-256 of the bytes decoded.</param>
public sealed record MapRead(string FileName, bool IsImage, string Format, DdsInfo? Dds, MapPixels? Pixels, string ContentHash);

/// <summary>
/// Reads one normal map: its bytes once (hashed), the DDS header guards, then texconv on a copy of the bytes in a
/// temporary folder of its own, which is deleted afterwards. The copy has a fixed ASCII name, so texconv never sees the
/// user's path, and the hash is of exactly the bytes texconv decodes.
/// </summary>
public static class MapSource
{
    /// <summary>The extensions of files named directly that are read as normal maps.</summary>
    public static readonly IReadOnlyList<string> Extensions = new[] { ".dds", ".png", ".tga", ".tif", ".tiff" };

    /// <summary>The temporary folders' name start, under <see cref="Path.GetTempPath"/>.</summary>
    public const string TempPrefix = "ercc_maps_";

    /// <summary>Reads the map at <paramref name="path"/> with <paramref name="texconv"/>.</summary>
    /// <exception cref="FlverReadException">When it can't be read, with the kind saying why.</exception>
    public static MapRead Read(string path, ITexconv texconv)
    {
        string name = Path.GetFileName(path);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        bool isImage = extension != ".dds";
        var bytes = ReadBytes(path, name);
        string hash = Input.ContentHash.Of(bytes);
        DdsInfo? dds = isImage ? null : DdsHeader.Read(name, bytes);
        if (dds is { Format.Signed: true })
            return new MapRead(name, false, dds.Format.Name, dds, null, hash);
        string folder = Path.Combine(Path.GetTempPath(), TempPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            string input = Path.Combine(folder, "input" + extension), output = Path.Combine(folder, "out");
            // texconv doesn't create its output folder (HRESULT 80070003).
            Directory.CreateDirectory(output);
            File.WriteAllBytes(input, dds is null ? bytes : DdsHeader.AsUnorm(bytes, dds));
            var result = texconv.Decode(input, output, isImage, 1);
            Diagnostics.Guard.Hook(name, "read");
            if (result.TimedOut)
                throw new FlverReadException(name, ReadErrorKind.TexconvTimedOut, "texconv was stopped after its time limit", null);
            string decoded = Path.Combine(output, "input.dds");
            if (result.ExitCode != 0 || !File.Exists(decoded))
                throw Failed(name, result);
            var reading = TexconvOutput.Reading(result.Output);
            var (width, height) = dds is null
                ? reading is { } r ? (r.Width, r.Height) : throw Failed(name, result, "no reading line")
                : (dds.Width, dds.Height);
            var pixels = MapPixels.ReadDecoded(name, decoded, width, height);
            string format = dds?.Format.Name ?? reading!.Value.Format;
            return new MapRead(name, isImage, format, dds, pixels, hash);
        }
        finally
        {
            Delete(folder);
        }
    }

    /// <summary>The file's bytes, read once.</summary>
    static byte[] ReadBytes(string path, string name)
    {
        if (!File.Exists(path))
            throw new FlverReadException(name, ReadErrorKind.NotFound, "file not found", null);
        try
        {
            long length = new FileInfo(path).Length;
            if (length > FlverSource.MaxFileBytes)
                throw new FlverReadException(name, ReadErrorKind.TooLarge, FlverSource.TooLargeMessage(length), null);
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file that can't be opened can't be read as an image either.
            throw new FlverReadException(name, ReadErrorKind.NotImage, e.Message, e);
        }
    }

    /// <summary>The read error for a failed texconv call, by its HRESULT (as the 5a probes saw them).</summary>
    internal static FlverReadException Failed(string name, TexconvResult result, string? why = null)
    {
        string? code = result.FailCode;
        var kind = code switch
        {
            "8007000E" => ReadErrorKind.OutOfMemory,
            "80070026" => ReadErrorKind.Truncated,
            "88982F50" => ReadErrorKind.NotImage,
            _ => ReadErrorKind.TexconvFailed,
        };
        string message = why ?? (code != null ? $"texconv: HRESULT {code}"
            : result.ExitCode != 0 ? string.Create(CultureInfo.InvariantCulture, $"texconv: exit code {result.ExitCode}")
            : "texconv wrote no file");
        return new FlverReadException(name, kind, message, null);
    }

    /// <summary>Deletes the temporary folder; a folder that can't be deleted now is left for the system's cleanup.</summary>
    static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
