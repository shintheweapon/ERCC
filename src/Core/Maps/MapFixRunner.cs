using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Diagnostics;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Core.Maps;

/// <summary>
/// Fixes normal maps on disk as safely as <see cref="FixRunner"/> fixes FLVER files:
/// <list type="number">
/// <item>refuse before anything changes (a missing, read-only, too large or changed file; a bad or missing source;
/// a map that doesn't look like a normal map; a DDS and source that differ; an image that can't be written back
/// as it was);</item>
/// <item>make the fixed files in a temporary folder of their own (<see cref="MapFixRoutes"/>) and verify them
/// (<see cref="MapVerify"/>);</item>
/// <item>back up each original, replace it safely, and check it again.</item>
/// </list>
/// <see cref="Preview"/> runs the first two steps only. A runner is one run: its backups share the run's start time.
/// It never throws for a file; the reports say what happened, one per file (the image's first).
/// </summary>
public sealed class MapFixRunner(IFileSystem files, ITexconv texconv, DateTime started)
{
    /// <summary>The temporary folders' name start, under <see cref="Path.GetTempPath"/>.</summary>
    public const string TempPrefix = "ercc_mapfix_";

    readonly BackupRun backups = new(files, started);

    /// <summary>Reads an image's channels; a test can give its own, since its fake images have no real header.</summary>
    internal Func<string, byte[], ImageChannelsInfo?> Channels { get; init; } = ImageChannels.Read;

    /// <summary>What the first two steps give: reports to stop with, or the files to write (the image's first).</summary>
    sealed record Prepared(IReadOnlyList<FileFixReport>? Stop, IReadOnlyList<PreparedFile> Files, IReadOnlyList<string> Untouched);

    /// <summary>Fixes one map (and its source image, when given).</summary>
    public IReadOnlyList<FileFixReport> FixFile(MapFixRequest request, MapWriteOptions options) => Run(request, options, write: true);

    /// <summary>A dry run of <see cref="FixFile"/>: the same refusals and the same files made and verified; nothing written.</summary>
    public IReadOnlyList<FileFixReport> Preview(MapFixRequest request, MapWriteOptions options) => Run(request, options, write: false);

    IReadOnlyList<FileFixReport> Run(MapFixRequest request, MapWriteOptions options, bool write)
    {
        string temp = Path.Combine(Path.GetTempPath(), TempPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            var prepared = Prepare(request, options, temp);
            if (prepared.Stop != null)
                return prepared.Stop;
            var reports = prepared.Untouched.Select(p => Report(p, FileFixStatus.NothingToChange)).ToList();
            foreach (var file in prepared.Files)
                reports.Add(write ? Write(file) : Report(file.Target, FileFixStatus.WouldWrite, outcomes: file.Outcomes));
            return reports;
        }
        finally
        {
            Delete(temp);
        }
    }

    FileFixReport Report(string path, FileFixStatus status, string? kind = null, string? message = null,
        IReadOnlyList<MeshFixOutcome>? outcomes = null, string? backup = null, ResultsJson.FileOutcome? after = null) =>
        new(path, status, kind, message, outcomes ?? Array.Empty<MeshFixOutcome>(), backup, after, Leftovers.Find(files, path));

    /// <summary>The refusals, then the files made and verified in <paramref name="temp"/>.</summary>
    Prepared Prepare(MapFixRequest request, MapWriteOptions options, string temp)
    {
        string path = request.Path;
        Prepared Stop(FileFixStatus status, string? kind, string? message, Exception? error = null) =>
            new(new[] { Report(path, status, kind, message) with { Error = error } }, Array.Empty<PreparedFile>(), Array.Empty<string>());
        try
        {
            if (Read(path, request.ContentHash) is not { } original)
                return Stop(FileFixStatus.Refused, readKind, readMessage);
            var source = request.Source;
            byte[]? sourceBytes = null;
            if (source != null)
            {
                if (string.Equals(Path.GetFullPath(source.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                    || !IsImage(source.Path) || IsImage(path))
                    return Stop(FileFixStatus.Refused, FixKinds.BadSource, Path.GetFileName(source.Path));
                if (Read(source.Path, source.ContentHash) is not { } read)
                    return new(new[] { Report(source.Path, FileFixStatus.Refused, readKind, readMessage) }, Array.Empty<PreparedFile>(), Array.Empty<string>());
                sourceBytes = read;
            }
            Directory.CreateDirectory(temp);
            var routes = new MapFixRoutes(texconv, options, temp);
            var plan = IsImage(path)
                ? ImageNamed(request, original, routes)
                : source != null && request.Use != MapSourceChoice.Dds ? ThroughSource(request, original, sourceBytes!, routes) : DdsAlone(request, original, routes);
            Guard.ThrowIfFault(path);
            Guard.Hook(path, "fix");
            return plan;
        }
        catch (MapFixRefusal refusal)
        {
            return Stop(FileFixStatus.Refused, refusal.Kind, refusal.Message);
        }
        catch (FlverReadException e)
        {
            return Stop(FileFixStatus.Refused, e.Kind == ReadErrorKind.TexconvFailed ? FixKinds.TexconvFailed : FixKinds.Unreadable, e.ReaderMessage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Stop(FileFixStatus.Refused, FixKinds.Unreadable, e.Message);
        }
        catch (OutOfMemoryException e)
        {
            // Nothing has been written yet; what the file held is garbage now, reclaimed so the next file gets it back.
            MemoryLimit.Reclaim();
            return Stop(FileFixStatus.Refused, FixKinds.OutOfMemory, e.Message);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return Stop(FileFixStatus.Refused, FixKinds.Internal, e.Message, e);
        }
    }

    string? readKind, readMessage;

    /// <summary>A target's bytes, or null with <see cref="readKind"/> set: missing, read-only, too large or changed since its check.</summary>
    byte[]? Read(string path, string hash)
    {
        (readKind, readMessage) = (null, null);
        if (!files.FileExists(path))
            (readKind, readMessage) = (FixKinds.Missing, "file not found");
        else if ((files.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
            (readKind, readMessage) = (FixKinds.ReadOnly, "the file is read-only");
        else if (files.Length(path) is var length && length > FlverSource.MaxFileBytes)
            (readKind, readMessage) = (FixKinds.TooLarge, FlverSource.TooLargeMessage(length));
        else
        {
            var bytes = files.ReadAllBytes(path);
            if (Input.ContentHash.Of(bytes) == hash)
                return bytes;
            (readKind, readMessage) = (FixKinds.Changed, "the file changed since it was checked");
        }
        return null;
    }

    static bool IsImage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".tga" or ".tif" or ".tiff";

    static CheckResult? Row(IReadOnlyList<CheckResult> rows, string check) => rows.FirstOrDefault(r => r.CheckId == check);

    static Prepared Files(params PreparedFile[] prepared) => new(null, prepared, Array.Empty<string>());

    static Prepared Nothing(string path) => new(null, Array.Empty<PreparedFile>(), new[] { path });

    /// <summary>Refused <c>not_normal</c> when the trusted file's row says it may not be a normal map, unless confirmed.</summary>
    static void NotNormal(MapFixRequest request, IReadOnlyList<CheckResult> trusted)
    {
        if (!request.ConfirmNotNormal && Row(trusted, NormalLikeCheck.Id) is { Verdict: not Verdict.Pass })
            throw new MapFixRefusal(FixKinds.NotNormal, "it may not be a normal map");
    }

    /// <summary>The format an image is written back in, by its own header: RGB stays RGB, RGBA stays as read; the rest refused.</summary>
    Func<string, string> ImageFormat(MapFixRequest request, string path, byte[] bytes)
    {
        var channels = Channels(path, bytes);
        return channels switch
        {
            null => throw new MapFixRefusal(FixKinds.ImageKind, "the image's header can't be read"),
            { Layout: ImageLayout.Grey or ImageLayout.GreyAlpha } => throw new MapFixRefusal(FixKinds.GreyWrite, $"a grey image ({channels.Layout}, {channels.Bits} bits)"),
            { Layout: ImageLayout.Palette } => throw new MapFixRefusal(FixKinds.PaletteWrite, "a palette image"),
            { Layout: ImageLayout.Rgb, Bits: 8 } => _ => "B8G8R8X8_UNORM",
            { Layout: ImageLayout.Rgb, Bits: 16 } when request.AcceptAlpha => _ => "R16G16B16A16_UNORM",
            { Layout: ImageLayout.Rgb, Bits: 16 } => throw new MapFixRefusal(FixKinds.AlphaAdded,
                "a 16-bit RGB image: texconv can write it back only with an alpha channel added (solid); the DDS can be fixed alone"),
            { Layout: ImageLayout.Rgba, Bits: 8 or 16 } => readAs => readAs,
            _ => throw new MapFixRefusal(FixKinds.ImageKind, $"an image of {channels.Layout}, {channels.Bits} bits"),
        };
    }

    /// <summary>An image named directly: fixed in place, when its layout fix is chosen.</summary>
    Prepared ImageNamed(MapFixRequest request, byte[] original, MapFixRoutes routes)
    {
        if (!request.Chosen.Contains(LayoutCheck.Id) || MapFixChoice.Outcome(Row(request.Results, LayoutCheck.Id)?.DetailKey ?? "") is not { } outcome
            || !MapTransform.Fixable.Contains(outcome))
            return Nothing(request.Path);
        NotNormal(request, request.Results);
        var format = ImageFormat(request, request.Path, original);
        return Files(routes.Image(request.Path, original, outcome, format));
    }

    /// <summary>A DDS fixed by itself: relabelled when only its format is chosen, decoded and written again for a layout fix.</summary>
    Prepared DdsAlone(MapFixRequest request, byte[] original, MapFixRoutes routes)
    {
        bool layout = request.Chosen.Contains(LayoutCheck.Id), srgb = request.Chosen.Contains(DdsFormatCheck.Id);
        if (!layout && !srgb)
            return Nothing(request.Path);
        if (layout && !request.DdsOnly && request.Use != MapSourceChoice.Dds)
            throw new MapFixRefusal(FixKinds.NeedsSource, "a layout fix of a DDS needs its source image, or the DDS-only fix");
        NotNormal(request, request.Results);
        var info = DdsHeader.Read(Path.GetFileName(request.Path), original);
        string? outcome = layout ? MapFixChoice.Outcome(Row(request.Results, LayoutCheck.Id)!.DetailKey) : null;
        return Files(layout ? routes.DdsOnly(request.Path, original, info, outcome) : routes.Relabel(request.Path, original, info));
    }

    /// <summary>
    /// A DDS with its source image: refused when the two differ and no choice was made; otherwise the image is trusted,
    /// fixed by its own reading (its layout row chosen even when the rule didn't tick it), and the DDS rebuilt from it.
    /// </summary>
    Prepared ThroughSource(MapFixRequest request, byte[] original, byte[] sourceBytes, MapFixRoutes routes)
    {
        var source = request.Source!;
        var info = DdsHeader.Read(Path.GetFileName(request.Path), original);
        var (width, height, imageFile) = routes.ImageSize(source.Path, sourceBytes);
        var ddsLayout = Row(request.Results, LayoutCheck.Id);
        var imageLayout = Row(source.Results, LayoutCheck.Id);
        var differences = MapSourceCompare.Differences(ddsLayout, imageLayout, (info.Width, info.Height), (width, height));
        if (differences.Count > 0 && request.Use == MapSourceChoice.Ask)
            throw new MapFixRefusal(FixKinds.SourceDiffers, string.Join("; ", differences));
        bool imageNeedsFix = imageLayout != null && MapFixChoice.IsFixable(imageLayout);
        if (!imageNeedsFix && differences.Count == 0)
        {
            // The image is right as it is: the DDS needs at most its format relabelled.
            if (!request.Chosen.Contains(DdsFormatCheck.Id))
                return Nothing(request.Path);
            NotNormal(request, request.Results);
            return new(null, new[] { routes.Relabel(request.Path, original, info) }, new[] { source.Path });
        }
        NotNormal(request, source.Results);
        string imageOutcome = MapFixChoice.Outcome(imageLayout?.DetailKey ?? "") ?? "untestable";
        PreparedFile? fixedImage = null;
        if (imageNeedsFix)
        {
            if (!request.ConfirmLayout)
                throw new MapFixRefusal(FixKinds.LayoutUnconfirmed, "the source image's layout fix needs confirming");
            var format = ImageFormat(request, source.Path, sourceBytes);
            fixedImage = routes.Image(source.Path, sourceBytes, imageOutcome, format);
        }
        var outcomes = new List<MeshFixOutcome>();
        string? ddsOutcome = MapFixChoice.Outcome(ddsLayout?.DetailKey ?? "");
        outcomes.Add(MeshFixOutcome.Of(LayoutCheck.Id, 0, FixStatus.Changed,
            ddsOutcome != null && MapTransform.Fixable.Contains(ddsOutcome) ? MapFixRoutes.LayoutDetail(ddsOutcome) : "from_source"));
        if (info.Format.Srgb)
            outcomes.Add(MeshFixOutcome.Of(DdsFormatCheck.Id, 0, FixStatus.Changed, "unorm"));
        var dds = routes.Rebuild(request.Path, original, info, fixedImage?.TempPath ?? imageFile, (width, height), imageOutcome, outcomes);
        return fixedImage != null
            ? new(null, new[] { fixedImage, dds }, Array.Empty<string>())
            : new(null, new[] { dds }, new[] { source.Path });
    }

    /// <summary>Backs the original up, replaces it, and checks it again; never throws.</summary>
    FileFixReport Write(PreparedFile file)
    {
        string path = file.Target;
        string? backup = null;
        try
        {
            var newBytes = File.ReadAllBytes(file.TempPath);
            try
            {
                backup = backups.Save(path, file.Original);
            }
            catch (BackupException e)
            {
                var status = e.Kind == FixKinds.BackupBlocked ? FileFixStatus.Refused : FileFixStatus.Failed;
                return Report(path, status, e.Kind, e.Message, file.Outcomes);
            }
            var result = SafeReplace.Run(files, path, newBytes, file.Original, backup);
            return result.Written
                ? Report(path, FileFixStatus.Written, outcomes: file.Outcomes, backup: backup, after: CheckAgain(path))
                : Report(path, FileFixStatus.Failed, result.Kind, result.Message, file.Outcomes, backup, CheckAgain(path));
        }
        catch (Exception e) when (Guard.IsUnexpected(e) || e is OutOfMemoryException)
        {
            return backup == null
                ? Report(path, FileFixStatus.Refused, FixKinds.Internal, e.Message, file.Outcomes) with { Error = e }
                : Report(path, FileFixStatus.Failed, FixKinds.InternalAfterBackup, e.Message, file.Outcomes, backup, CheckAgain(path)) with { Error = e };
        }
    }

    /// <summary>The map's check after the fix, or null when it can't be done.</summary>
    ResultsJson.FileOutcome? CheckAgain(string path)
    {
        try
        {
            return MapFiles.Check(path, texconv);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return null;
        }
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
