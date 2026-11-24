using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Core.Diagnostics;

/// <summary>
/// The per-file guard of a check, shared by FLVER files (<see cref="FileDiscovery"/>) and normal maps
/// (<see cref="Maps.MapFiles"/>): what one file throws gives that file's outcome, and the run goes on; cancelling stops
/// it.
/// </summary>
internal static class FileGuard
{
    /// <summary>
    /// Runs <paramref name="body"/> for one file, so that what it throws, cancelling aside, gives the file's outcome: a
    /// file that can't be read gives its reason; running out of memory gives <see cref="ReadErrorKind.OutOfMemory"/>,
    /// after <see cref="MemoryLimit.Reclaim"/> so the next file gets the memory back; any other unexpected error gives a
    /// <see cref="ReadErrorKind.Internal"/> outcome carrying the exception, for the caller to log.
    /// </summary>
    public static ResultsJson.FileOutcome? Guarded(string fileName, byte[]? bytes, Func<ResultsJson.FileOutcome?> body)
    {
        try
        {
            return body();
        }
        catch (FlverReadException e)
        {
            return Unread(e, bytes);
        }
        catch (OutOfMemoryException e)
        {
            // What the file held is garbage now; without reclaiming it, the next file can run out as well.
            MemoryLimit.Reclaim();
            return Failed(fileName, bytes, ReadErrorKind.OutOfMemory, e.Message);
        }
        catch (Exception e) when (Guard.IsUnexpected(e))
        {
            return Failed(fileName, bytes, ReadErrorKind.Internal, e.Message) with { Error = e };
        }
    }

    static ResultsJson.FileOutcome Unread(FlverReadException e, byte[]? bytes) =>
        new(e.FileName, null, Array.Empty<CheckResult>(), e.ReaderMessage)
        {
            ReadErrorKind = e.Kind,
            ContentHash = bytes is null ? null : ContentHash.Of(bytes),
        };

    /// <summary>A file's outcome when it couldn't be read or checked: no results, the message and its kind.</summary>
    internal static ResultsJson.FileOutcome Failed(string fileName, byte[]? bytes, ReadErrorKind kind, string message) =>
        new(fileName, null, Array.Empty<CheckResult>(), message)
        {
            ReadErrorKind = kind,
            ContentHash = bytes is null ? null : ContentHash.Of(bytes),
        };
}
