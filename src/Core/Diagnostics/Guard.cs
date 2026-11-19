namespace ERConventionChecker.Core.Diagnostics;

/// <summary>
/// What a per-file guard catches: every exception except cancelling (which must stay cancelling) and running out of
/// memory (which goes on to the last-resort handler). Used as <c>catch (Exception e) when (Guard.IsUnexpected(e))</c>.
/// </summary>
public static class Guard
{
    /// <summary>Whether a guard should turn <paramref name="e"/> into the file's error.</summary>
    public static bool IsUnexpected(Exception e) => e is not (OutOfMemoryException or OperationCanceledException);
}
