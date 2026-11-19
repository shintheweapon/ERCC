using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Tests.Malformed;

/// <summary>
/// One damaged copy checked and previewed in memory, as the window and <c>ercc</c> would, with what went wrong. Nothing
/// touches the disk: the preview reads the bytes through <see cref="MemoryFiles"/>.
/// </summary>
static class InMemory
{
    /// <summary>
    /// The most a check may allocate on its thread: 64 MiB plus 100 bytes per byte of the file. A check of a game part
    /// allocates at most about 36 bytes per file byte; a damaged count once made the reader ask for gigabytes.
    /// </summary>
    public static long MaxAllocatedBytes(int fileLength) => (64L << 20) + 100L * fileLength;

    /// <summary>Every check's fix, as the window's Select all picks them.</summary>
    static readonly string[] FixIds = { "winding", "tangent", "w_rule", "cloth_w", "normal_w" };

    static readonly DateTime Started = new(2026, 11, 19, 12, 0, 0);

    /// <summary>What a case came to, and every problem found with it (empty when the guards held).</summary>
    public sealed record Result(string Kind, IReadOnlyList<string> Problems);

    /// <summary>
    /// Checks the bytes; the check must give an outcome that isn't <see cref="ReadErrorKind.Internal"/>, with finite
    /// numbers, allocating no more than <see cref="MaxAllocatedBytes"/>; a readable file's preview with every fix chosen must
    /// give a report that isn't <see cref="FixKinds.Internal"/>.
    /// </summary>
    public static Result Run(string name, byte[] bytes)
    {
        var problems = new List<string>();
        long before = GC.GetAllocatedBytesForCurrentThread();
        ResultsJson.FileOutcome outcome;
        try
        {
            outcome = FileDiscovery.Check(name, bytes);
        }
        catch (Exception e)
        {
            return new("escaped", new[] { $"{name}: the check threw {e.GetType().Name}: {e.Message}" });
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated > MaxAllocatedBytes(bytes.Length))
            problems.Add($"{name}: the check allocated {allocated:#,0} bytes for a file of {bytes.Length:#,0}");
        if (outcome.ReadErrorKind == ReadErrorKind.Internal)
            problems.Add($"{name}: an unexpected error: {outcome.Error?.GetType().Name}: {outcome.ReadError}");
        foreach (var r in outcome.Results)
            foreach (var (key, value) in r.Numbers)
                if (!double.IsFinite(value))
                    problems.Add($"{name}: mesh {r.Mesh} {r.CheckId} {key} = {value}");
        string kind = outcome.ReadErrorKind is { } k ? ResultsJson.KindKey(k)
            : outcome.Results.Any(r => r.CheckId == "data_left_out") ? "result, data left out" : "result";
        if (outcome.ReadError == null)
        {
            var chosen = outcome.Results.Where(r => r.Mesh >= 0).Select(r => r.Mesh).Distinct()
                .SelectMany(m => FixIds.Select(id => (m, id))).ToList();
            var request = new FixRequest(name, outcome.ContentHash!, chosen) { ConfirmVersion = true };
            try
            {
                var report = new FixRunner(new MemoryFiles(bytes), Started).Preview(request, FixOptions.Default);
                if (report.Kind == FixKinds.Internal)
                    problems.Add($"{name}: the preview met an unexpected error: {report.Error?.GetType().Name}: {report.Message}");
                kind += $"; preview {report.Status}";
            }
            catch (Exception e)
            {
                problems.Add($"{name}: the preview threw {e.GetType().Name}: {e.Message}");
            }
        }
        return new(kind, problems);
    }
}

/// <summary>A file system holding one file's bytes, for previews only: every call that would write throws.</summary>
sealed class MemoryFiles(byte[] bytes) : IFileSystem
{
    public bool FileExists(string path) => true;

    public bool DirectoryExists(string path) => false;

    public byte[] ReadAllBytes(string path) => bytes;

    public FileAttributes GetAttributes(string path) => FileAttributes.Normal;

    public long Length(string path) => bytes.Length;

    public void CreateDirectory(string path) => throw new InvalidOperationException("a preview creates no folder");

    public IEnumerable<string> EnumerateFiles(string folder, string pattern) => Array.Empty<string>();

    public void Copy(string from, string to) => throw new InvalidOperationException("a preview copies nothing");

    public void WriteNew(string path, byte[] bytes) => throw new InvalidOperationException("a preview writes nothing");

    public void Replace(string replacement, string target, string old) => throw new InvalidOperationException("a preview replaces nothing");

    public void Move(string from, string to) => throw new InvalidOperationException("a preview moves nothing");

    public void Delete(string path) => throw new InvalidOperationException("a preview deletes nothing");
}
