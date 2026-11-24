namespace ERConventionChecker.Core.Writing;

/// <summary>
/// The file calls the write path makes, so that tests can fail any one of them. <see cref="DiskFileSystem"/> makes
/// them on the disk.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    byte[] ReadAllBytes(string path);

    FileAttributes GetAttributes(string path);

    /// <summary>The file's length in bytes.</summary>
    long Length(string path);

    void CreateDirectory(string path);

    /// <summary>The files in <paramref name="folder"/> (not its subfolders) whose names match the pattern.</summary>
    IEnumerable<string> EnumerateFiles(string folder, string pattern);

    /// <summary>Copies a file; throws when <paramref name="to"/> exists, never overwrites it.</summary>
    void Copy(string from, string to);

    /// <summary>
    /// Writes a new file (throws when it exists) and flushes it to the disk before returning. When it throws, a file left
    /// at <paramref name="path"/> isn't this call's: it removes what it made itself.
    /// </summary>
    void WriteNew(string path, byte[] bytes);

    /// <summary>
    /// Replaces <paramref name="target"/> with <paramref name="replacement"/>, keeping the target's original under
    /// <paramref name="old"/> (Windows' ReplaceFile, through <see cref="File.Replace(string, string, string?)"/>).
    /// </summary>
    void Replace(string replacement, string target, string old);

    /// <summary>Moves a file; throws when <paramref name="to"/> exists.</summary>
    void Move(string from, string to);

    void Delete(string path);
}

/// <summary>The write path's file calls, made on the disk.</summary>
public sealed class DiskFileSystem : IFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public FileAttributes GetAttributes(string path) => File.GetAttributes(path);

    public long Length(string path) => new FileInfo(path).Length;

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public IEnumerable<string> EnumerateFiles(string folder, string pattern) =>
        Directory.EnumerateFiles(folder, pattern, SearchOption.TopDirectoryOnly);

    public void Copy(string from, string to) => File.Copy(from, to, overwrite: false);

    public void WriteNew(string path, byte[] bytes)
    {
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The file is this call's (the open above made it): a half-written one isn't left behind.
            try
            {
                File.Delete(path);
            }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }

    public void Replace(string replacement, string target, string old) => File.Replace(replacement, target, old);

    public void Move(string from, string to) => File.Move(from, to, overwrite: false);

    public void Delete(string path) => File.Delete(path);
}
