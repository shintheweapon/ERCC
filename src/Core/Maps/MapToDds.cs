using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// An image to save as a DDS: its path, the hash of the bytes its check saw, and its check's rows; and the user's yes to
/// its layout fix and to an image that may not be a normal map.
/// </summary>
public sealed record ToDdsRequest(string Path, string ContentHash, IReadOnlyList<CheckResult> Results)
{
    /// <summary>The user's yes to layout fixes (every one asks first).</summary>
    public bool ConfirmLayout { get; init; }

    /// <summary>The user's yes to saving an image that doesn't look like a normal map.</summary>
    public bool ConfirmNotNormal { get; init; }
}

/// <summary>
/// Saves an image as <c>&lt;image name&gt;.dds</c> beside it, with a full chain in the chosen format, as safely as
/// <see cref="MapFixRunner"/> fixes a map: refuse first; make the DDS in a temporary folder and verify it; then back up
/// and replace an existing file, or create a new one; then check it again. A wrong layout is fixed in the new DDS only,
/// when confirmed; the image itself is never written. <see cref="Preview"/> stops before anything is written.
/// </summary>
public sealed class MapToDds(IFileSystem files, ITexconv texconv, DateTime started)
{
    readonly MapFileWriter writer = new(files, texconv, started);

    /// <summary>The DDS an image is saved as: the same name with <c>.dds</c>, beside it.</summary>
    public static string OutputOf(string image) => System.IO.Path.ChangeExtension(image, ".dds");

    /// <summary>
    /// Each image's output DDS (full path), in the order given, and whether an earlier image already takes it: a.png
    /// and a.tga in one folder both name a.dds, and the later one is refused <c>same_output</c>. The output is the key,
    /// case ignored (moved from <c>ercc to-dds</c> in 5c part 4, so the window follows the same rule).
    /// </summary>
    public static IReadOnlyList<(string Image, string Dds, bool Taken)> Outputs(IEnumerable<string> images)
    {
        var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return images.Select(image =>
        {
            string dds = OutputOf(System.IO.Path.GetFullPath(image));
            return (image, dds, !outputs.Add(dds));
        }).ToList();
    }

    /// <summary>
    /// Saves one image as a DDS; never throws for the file. The report's path is the image's when the image itself is
    /// refused (unreadable, changed since its check, not confirmed), and the DDS's otherwise.
    /// </summary>
    public FileFixReport Save(ToDdsRequest request, MapWriteOptions options) => Run(request, options, write: true);

    /// <summary>A dry run of <see cref="Save"/>: the same refusals and the same DDS made and verified; nothing written.</summary>
    public FileFixReport Preview(ToDdsRequest request, MapWriteOptions options) => Run(request, options, write: false);

    FileFixReport Run(ToDdsRequest request, MapWriteOptions options, bool write)
    {
        string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), MapFixRunner.TempPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            var (prepared, existed, stop) = Prepare(request, options, temp);
            if (prepared == null)
                return stop!;
            if (!write)
                return writer.Report(prepared.Target, FileFixStatus.WouldWrite, outcomes: prepared.Outcomes);
            // A DDS that appeared after the check goes to Create, whose move fails rather than overwrite it.
            return existed ? writer.Write(prepared) : writer.Create(prepared);
        }
        finally
        {
            MapFixRunner.DeleteFolder(temp);
        }
    }

    /// <summary>
    /// The refusals, then the DDS made and verified in <paramref name="temp"/>: the file to write and whether the DDS
    /// existed, or the report that stops it.
    /// </summary>
    (PreparedFile? File, bool Existed, FileFixReport? Stop) Prepare(ToDdsRequest request, MapWriteOptions options, string temp)
    {
        string image = request.Path, output = OutputOf(image);
        string at = image;
        (PreparedFile?, bool, FileFixReport?) Refuse(string path, string? kind, string? message, Exception? error = null) =>
            (null, false, writer.Report(path, FileFixStatus.Refused, kind, message) with { Error = error });
        try
        {
            // The image is only read, so a read-only image is fine.
            if (writer.Read(image, request.ContentHash, toWrite: false) is not { } bytes)
                return Refuse(image, writer.ReadKind, writer.ReadMessage);
            var original = Array.Empty<byte>();
            bool existed = files.FileExists(output);
            if (existed)
            {
                if (writer.Read(output, null) is not { } existing)
                    return Refuse(output, writer.ReadKind, writer.ReadMessage);
                original = existing;
            }
            if (!request.ConfirmNotNormal && MapFixRunner.Row(request.Results, NormalLikeCheck.Id) is { Verdict: not Verdict.Pass })
                return Refuse(image, FixKinds.NotNormal, "it may not be a normal map");
            string? outcome = FixOf(request);
            if (outcome != null && !request.ConfirmLayout)
                return Refuse(image, FixKinds.LayoutUnconfirmed, $"its layout fix ({MapFixRoutes.LayoutDetail(outcome)}) needs confirming");
            at = output;
            Directory.CreateDirectory(temp);
            string madeFrom = MapFixChoice.Outcome(MapFixRunner.Row(request.Results, LayoutCheck.Id)?.DetailKey ?? "") ?? "untestable";
            var prepared = new MapFixRoutes(texconv, options, temp).NewDds(output, image, bytes, outcome, madeFrom) with { Original = original };
            Guard.ThrowIfFault(image);
            Guard.Hook(image, "fix");
            return (prepared, existed, null);
        }
        catch (MapFixRefusal refusal)
        {
            return Refuse(at, refusal.Kind, refusal.Message);
        }
        catch (FlverReadException e)
        {
            return Refuse(at, e.Kind == ReadErrorKind.TexconvFailed ? FixKinds.TexconvFailed : FixKinds.Unreadable, e.ReaderMessage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Refuse(at, FixKinds.Unreadable, e.Message);
        }
        catch (OutOfMemoryException e)
        {
            // Nothing has been written yet; what the image held is garbage now, reclaimed so the next image gets it back.
            MemoryLimit.Reclaim();
            return Refuse(at, FixKinds.OutOfMemory, e.Message);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return Refuse(at, FixKinds.Internal, e.Message, e);
        }
    }

    /// <summary>
    /// The layout test outcome the new DDS undoes: any wrong layout the image's row reads, whatever its verdict, since
    /// the user asked for this image (as for a trusted source image); null when there is none to undo.
    /// </summary>
    public static string? FixOf(ToDdsRequest request) =>
        MapFixRunner.Row(request.Results, LayoutCheck.Id) is { } row && MapFixChoice.IsFixable(row)
        && MapFixChoice.Outcome(row.DetailKey) is { } outcome && MapTransform.Fixable.Contains(outcome) ? outcome : null;

    /// <summary>
    /// The yeses a save still lacks, known from the rows before any file is read (5c part 4): the layout fix
    /// (<see cref="FixOf"/>, unconfirmed) and a map that may not be a normal map (unconfirmed), as <c>Prepare</c> refuses
    /// them. With none missing, the save goes on to its file and texconv steps. A test holds this to <see cref="Preview"/>.
    /// </summary>
    public static IReadOnlySet<MapYes> Needs(ToDdsRequest request)
    {
        var needs = new HashSet<MapYes>();
        if (!request.ConfirmNotNormal && MapFixRunner.Row(request.Results, NormalLikeCheck.Id) is { Verdict: not Verdict.Pass })
            needs.Add(MapYes.NotNormal);
        if (!request.ConfirmLayout && FixOf(request) != null)
            needs.Add(MapYes.Layout);
        return needs;
    }
}
