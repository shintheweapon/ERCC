using System.Diagnostics;
using System.IO;

namespace ERConventionChecker.Tests;

/// <summary>
/// A temp folder <c>outer</c> holding <c>a_n.dds</c>, <c>a.flver</c> and a subfolder <c>locked</c> (with
/// <c>b_n.dds</c>) whose listing is denied to the current user through icacls, as Windows denies a folder the user
/// may not open. The lock is checked on creation, and <see cref="Denied"/> keeps the system's message for it, taken
/// from a listing made here, not by the code under test. Disposing removes the denial and the folder.
/// </summary>
sealed class LockedFolder : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), $"ercc_locked_{Guid.NewGuid():N}");
    readonly string account = $"{Environment.UserDomainName}\\{Environment.UserName}";

    /// <summary>The folder to search, as a test gives it.</summary>
    public string Outer { get; }

    /// <summary>The subfolder that can't be listed.</summary>
    public string Locked { get; }

    /// <summary>The system's message when <see cref="Locked"/> is listed.</summary>
    public string Denied { get; }

    public LockedFolder()
    {
        Outer = Path.Combine(root, "outer");
        Locked = Path.Combine(Outer, "locked");
        Directory.CreateDirectory(Locked);
        File.WriteAllBytes(Path.Combine(Outer, "a_n.dds"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(Outer, "a.flver"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(Locked, "b_n.dds"), new byte[] { 1 });
        Icacls("/deny", $"{account}:(RD)");
        try
        {
            Directory.EnumerateFiles(Locked).ToList();
        }
        catch (UnauthorizedAccessException e)
        {
            Denied = e.Message;
            return;
        }
        Dispose();
        throw new InvalidOperationException("the lock didn't take: the locked folder could still be listed");
    }

    void Icacls(string action, string what)
    {
        using var process = Process.Start(new ProcessStartInfo("icacls", new[] { Locked, action, what })
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"icacls {action} gave exit code {process.ExitCode}");
    }

    public void Dispose()
    {
        if (!Directory.Exists(root))
            return;
        Icacls("/remove:d", account);
        Directory.Delete(root, recursive: true);
    }
}
