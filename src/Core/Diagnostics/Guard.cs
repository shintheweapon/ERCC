namespace ERConventionChecker.Core.Diagnostics;

/// <summary>
/// What a per-file guard catches: every exception except cancelling (which must stay cancelling) and running out of
/// memory (which goes on to the last-resort handler). Used as <c>catch (Exception e) when (Guard.IsUnexpected(e))</c>.
/// </summary>
public static class Guard
{
    /// <summary>Whether a guard should turn <paramref name="e"/> into the file's error.</summary>
    public static bool IsUnexpected(Exception e) => e is not (OutOfMemoryException or OperationCanceledException);

    /// <summary>
    /// For the guards' tests only: a file name whose check and fix throw, as a fault in the tool would. The data
    /// guards leave no real data that throws, and the command-line and window tests run the real paths from disk. An
    /// <see cref="AsyncLocal{T}"/> keeps it to the flow of the test that set it, so tests running in parallel are
    /// unaffected; nothing else sets it.
    /// </summary>
    internal static readonly AsyncLocal<string?> FaultFile = new();

    /// <summary>Throws <see cref="InvalidOperationException"/> when <paramref name="fileName"/> names the test fault's file.</summary>
    internal static void ThrowIfFault(string fileName)
    {
        if (FaultFile.Value is { } fault && string.Equals(Path.GetFileName(fileName), fault, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"test fault in {fault}");
    }
}
