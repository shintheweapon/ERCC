using System.Security.Cryptography;

namespace ERConventionChecker.Core.Writing;

/// <summary>
/// Replaces a file with new bytes so that the original or the new file is always complete. The new bytes go to
/// <c>&lt;name&gt;.&lt;random&gt;.ercc-tmp</c> beside the file and are read back; then Windows' ReplaceFile swaps them in,
/// keeping the original as <c>&lt;name&gt;.&lt;random&gt;.ercc-old</c>, so every failure state Microsoft documents leaves
/// the original under a known name:
/// <list type="bullet">
/// <item>1175, 1176 and any other error: both files keep their names, and the original stands;</item>
/// <item>1177: the original is under the old name, and it is moved back;</item>
/// <item>if the original still isn't intact after that, the backup is copied back as the last resort.</item>
/// </list>
/// A file that something else moved, deleted or changed after the backup copy, so the swap failed, is left as it was
/// found (<see cref="FixKinds.GoneDuringFix"/>, <see cref="FixKinds.ChangedDuringFix"/>): neither the move back nor
/// the last resort touches it (2026-11-23 review, finding 3). The same test runs just before the swap, so a new version
/// saved after the backup copy is left as it is too (bug N); one saved in the instant after that test is kept as the
/// old file, and the result names it (<see cref="Result.SetAside"/>).
/// </summary>
static class SafeReplace
{
    /// <summary>What the replace did; <paramref name="SetAside"/> names an old file holding another program's version.</summary>
    public sealed record Result(bool Written, string? Kind, string? Message, string? SetAside = null);

    public static Result Run(IFileSystem files, string target, byte[] newBytes, byte[] originalBytes, string backup)
    {
        string kind = FixKinds.WriteFailed;
        string temp = "", old = "";
        Exception failure;
        try
        {
            string name;
            do
            {
                string tag = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
                name = $"{target}.{tag}.ercc-tmp";
                old = $"{target}.{tag}.ercc-old";
            }
            while (files.FileExists(name) || files.FileExists(old));
            files.WriteNew(name, newBytes);
            // Only now is the temp file this run's: a write that threw left nothing of its own, and a file another program
            // made under the name meanwhile is left alone (PutBack skips an empty temp name).
            temp = name;
            if (!Holds(files, temp, newBytes))
                throw new IOException("the temp file read back differs from what was written");
            // Just before the swap: a file another program moved, deleted or saved anew since the backup copy is left as
            // it is (2026-11-23 review, bug N); before, a swap that went through set the new version aside.
            if (Found(files, target, originalBytes, newBytes) is { } found)
            {
                TryDelete(files, temp);
                return new(false, found, found == FixKinds.GoneDuringFix
                    ? "the file was moved or deleted after its backup copy"
                    : "the file changed after its backup copy");
            }
            kind = FixKinds.ReplaceFailed;
            files.Replace(temp, target, old);
            if (!Holds(files, target, newBytes))
                throw new IOException("the replaced file read back differs from what was written");
            DeleteIfHolds(files, old, originalBytes);
            // A save in the instant between that check and the swap: the swap kept it as the old file, which is named.
            var setAside = Read(files, old) is { } kept && !kept.AsSpan().SequenceEqual(originalBytes) ? old : null;
            return new(true, null, null, setAside);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failure = e;
        }
        return PutBack(files, target, temp, old, newBytes, originalBytes, backup, kind, failure);
    }

    /// <summary>
    /// After a failure: a file that something else moved, deleted or changed is left as found (<see cref="LeftAsFound"/>);
    /// otherwise the original back under its name, this run's temp file gone, and a last resort.
    /// </summary>
    static Result PutBack(IFileSystem files, string target, string temp, string old, byte[] newBytes, byte[] originalBytes,
        string backup, string kind, Exception failure)
    {
        if (LeftAsFound(files, target, temp, old, newBytes, originalBytes, kind) is { } found)
        {
            if (temp.Length > 0 && Exists(files, temp))
                TryDelete(files, temp);
            return new(false, found, failure.Message);
        }
        if (temp.Length > 0)
        {
            // The original under the old name (1177, or a replace whose result read back wrong) goes back.
            if (Holds(files, old, originalBytes) && !Holds(files, target, originalBytes))
            {
                if (Exists(files, target))
                    TryDelete(files, target);
                TryMove(files, old, target);
            }
            if (Exists(files, temp))
                TryDelete(files, temp);
            DeleteIfHolds(files, old, originalBytes, unlessTarget: target);
        }
        if (Holds(files, target, originalBytes))
            return new(false, kind, failure.Message);
        try
        {
            if (files.FileExists(target))
                files.Delete(target);
            files.Copy(backup, target);
            if (Holds(files, target, originalBytes))
                return new(false, FixKinds.RestoredFromBackup, failure.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(false, FixKinds.RestoreFailed, $"{failure.Message}; {e.Message}; the original is in {backup}");
        }
        return new(false, FixKinds.RestoreFailed, $"{failure.Message}; the original is in {backup}");
    }

    /// <summary>
    /// Whether the file at the target is something else's doing, to be left as found: the new bytes never reached the
    /// target (the temp file wasn't written, or it is still there holding them), the old file doesn't hold the original
    /// (so this run didn't move it), and the target is gone (<see cref="FixKinds.GoneDuringFix"/>) or can be read and
    /// holds neither the original nor the new bytes (<see cref="FixKinds.ChangedDuringFix"/>). Null otherwise, also when
    /// the target can't be read: that keeps the put-back path.
    /// </summary>
    static string? LeftAsFound(IFileSystem files, string target, string temp, string old, byte[] newBytes, byte[] originalBytes, string kind)
    {
        bool swapped = kind == FixKinds.ReplaceFailed && !Holds(files, temp, newBytes);
        if (swapped || Holds(files, old, originalBytes))
            return null;
        return Found(files, target, originalBytes, newBytes);
    }

    /// <summary>
    /// How the file at the target stands against what this run read and wrote, judged the same way before the swap and
    /// after a failed one: <see cref="FixKinds.GoneDuringFix"/> when nothing is there, <see cref="FixKinds.ChangedDuringFix"/>
    /// when it can be read and holds neither the original nor the new bytes; null when it holds one of them or can't
    /// be read.
    /// </summary>
    static string? Found(IFileSystem files, string target, byte[] originalBytes, byte[] newBytes)
    {
        try
        {
            if (!files.FileExists(target))
                return FixKinds.GoneDuringFix;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return Read(files, target) is { } now && !now.AsSpan().SequenceEqual(originalBytes) && !now.AsSpan().SequenceEqual(newBytes)
            ? FixKinds.ChangedDuringFix
            : null;
    }

    /// <summary>A file's bytes, or null when it is missing or can't be read.</summary>
    static byte[]? Read(IFileSystem files, string path)
    {
        try
        {
            return files.FileExists(path) ? files.ReadAllBytes(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Deletes this run's old file once the original is safe elsewhere (the new file, or the original back in place).</summary>
    static void DeleteIfHolds(IFileSystem files, string old, byte[] originalBytes, string? unlessTarget = null)
    {
        if (unlessTarget != null && !Holds(files, unlessTarget, originalBytes))
            return;
        if (Holds(files, old, originalBytes))
            TryDelete(files, old);
    }

    /// <summary>Whether the file exists and holds exactly these bytes; false when it can't be read.</summary>
    static bool Holds(IFileSystem files, string path, byte[] bytes)
    {
        try
        {
            return files.FileExists(path) && files.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static bool Exists(IFileSystem files, string path)
    {
        try
        {
            return files.FileExists(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static void TryMove(IFileSystem files, string from, string to)
    {
        try
        {
            files.Move(from, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The last resort below copies the backup back.
        }
    }

    /// <summary>How many times a delete is tried, and the wait between tries.</summary>
    const int DeleteTries = 3;
    static readonly TimeSpan DeleteWait = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Deletes a file this run made, trying again twice after a short wait, since another program (a virus scan or
    /// the search indexer, most likely) can hold a file that was just renamed. A file still held is left, to be
    /// reported as a leftover next time.
    /// </summary>
    internal static void TryDelete(IFileSystem files, string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                files.Delete(path);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == DeleteTries)
                    return;
            }
            Thread.Sleep(DeleteWait);
        }
    }
}
