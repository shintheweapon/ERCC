using ERConventionChecker.Core.Writing;

namespace ERConventionChecker.Tests;

/// <summary>
/// The disk's file calls with a hook before each one, so a test can fail any call, leave the files as a partial
/// failure would, or corrupt what is copied or written. <see cref="Calls"/> lists every call made, in order.
/// </summary>
sealed class FailingFileSystem : IFileSystem
{
    readonly DiskFileSystem disk = new();

    /// <summary>Called with the call's name, its 1-based number among all calls, and its first path.</summary>
    public Action<string, int, string>? Before { get; set; }

    /// <summary>Changes the bytes a copy writes (the copy is made, then overwritten with these bytes).</summary>
    public Func<byte[], byte[]>? CorruptCopy { get; set; }

    /// <summary>Changes the bytes a new file is written with.</summary>
    public Func<byte[], byte[]>? CorruptWrite { get; set; }

    /// <summary>Replaces the Replace call: given (replacement, target, old), it does what it likes and may throw.</summary>
    public Action<string, string, string>? ReplaceInstead { get; set; }

    /// <summary>Replaces the Length call's answer.</summary>
    public Func<string, long>? LengthInstead { get; set; }

    public List<string> Calls { get; } = new();

    void Hook(string call, string path)
    {
        Calls.Add(call);
        Before?.Invoke(call, Calls.Count, path);
    }

    public bool FileExists(string path) { Hook(nameof(FileExists), path); return disk.FileExists(path); }

    public bool DirectoryExists(string path) { Hook(nameof(DirectoryExists), path); return disk.DirectoryExists(path); }

    public byte[] ReadAllBytes(string path) { Hook(nameof(ReadAllBytes), path); return disk.ReadAllBytes(path); }

    public FileAttributes GetAttributes(string path) { Hook(nameof(GetAttributes), path); return disk.GetAttributes(path); }

    public long Length(string path) { Hook(nameof(Length), path); return LengthInstead?.Invoke(path) ?? disk.Length(path); }

    public void CreateDirectory(string path) { Hook(nameof(CreateDirectory), path); disk.CreateDirectory(path); }

    public IEnumerable<string> EnumerateFiles(string folder, string pattern)
    {
        Hook(nameof(EnumerateFiles), folder);
        return disk.EnumerateFiles(folder, pattern).ToList();
    }

    public void Copy(string from, string to)
    {
        Hook(nameof(Copy), from);
        disk.Copy(from, to);
        if (CorruptCopy != null)
            File.WriteAllBytes(to, CorruptCopy(File.ReadAllBytes(to)));
    }

    public void WriteNew(string path, byte[] bytes)
    {
        Hook(nameof(WriteNew), path);
        disk.WriteNew(path, CorruptWrite != null ? CorruptWrite(bytes) : bytes);
    }

    public void Replace(string replacement, string target, string old)
    {
        Hook(nameof(Replace), replacement);
        if (ReplaceInstead != null)
            ReplaceInstead(replacement, target, old);
        else
            disk.Replace(replacement, target, old);
    }

    public void Move(string from, string to) { Hook(nameof(Move), from); disk.Move(from, to); }

    public void Delete(string path) { Hook(nameof(Delete), path); disk.Delete(path); }
}
