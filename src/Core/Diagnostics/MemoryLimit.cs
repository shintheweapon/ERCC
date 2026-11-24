namespace ERConventionChecker.Core.Diagnostics;

/// <summary>
/// The memory limit of the process: the most memory its garbage-collected heap may hold (the runtime's
/// GCHeapHardLimit). A file that needs more runs out of memory, which the per-file guards turn into that file's error
/// (<see cref="Flver.ReadErrorKind.OutOfMemory"/>), so one file can't take the computer's memory. <c>ercc</c> applies
/// the saved setting (<see cref="Settings.AppSettings.MemoryLimitGb"/>) when it starts, or its --memory-limit in place
/// of it. The window applies the saved setting when it starts, and asks for a new one when Settings changes it; the
/// runtime may refuse a lower one while the app holds a lot.
/// </summary>
public static class MemoryLimit
{
    /// <summary>The default limit in GB.</summary>
    public const int DefaultGb = 2;

    /// <summary>The limits offered, in GB, in the slider's order; 0 means no limit.</summary>
    public static readonly IReadOnlyList<int> Choices = new[] { 2, 4, 8, 16, 32, 0 };

    /// <summary>What <see cref="Apply(int)"/> did.</summary>
    public enum Outcome
    {
        /// <summary>The limit is in force.</summary>
        Applied,
        /// <summary>
        /// The runtime refused a lower limit, because the process holds too much memory for it at the moment; it applies
        /// at the next start.
        /// </summary>
        Refused,
        /// <summary>The process was started with a limit in its environment, which wins; nothing was changed.</summary>
        FromEnvironment,
    }

    /// <summary>The environment variables that set the limit when the process starts.</summary>
    static readonly string[] EnvironmentVariables = { "DOTNET_GCHeapHardLimit", "COMPlus_GCHeapHardLimit" };

    /// <summary>Applies <paramref name="gb"/> (one of <see cref="Choices"/>), unless the environment set a limit.</summary>
    public static Outcome Apply(int gb) => Apply(gb, Environment.GetEnvironmentVariable);

    /// <summary><see cref="Apply(int)"/> with the environment variables read through <paramref name="environment"/>.</summary>
    internal static Outcome Apply(int gb, Func<string, string?> environment) =>
        FromEnvironmentVariable(environment) ? Outcome.FromEnvironment : Set(Bytes(gb));

    /// <summary>Whether the environment sets the limit.</summary>
    internal static bool FromEnvironmentVariable(Func<string, string?> environment) =>
        EnvironmentVariables.Any(name => !string.IsNullOrWhiteSpace(environment(name)));

    /// <summary>A choice in bytes: 0 (no limit) stays 0; an unknown choice gives the default.</summary>
    public static long Bytes(int gb) => (Choices.Contains(gb) ? gb : DefaultGb) * (1L << 30);

    /// <summary>
    /// Sets the limit to <paramref name="bytes"/> (0 for none). Before a lower limit the heap is collected, since the
    /// runtime refuses a limit close to what the process holds.
    /// </summary>
    internal static Outcome Set(long bytes)
    {
        if (bytes > 0 && bytes < InForce)
            Reclaim();
        try
        {
            AppContext.SetData("GCHeapHardLimit", (ulong)bytes);
            GC.RefreshMemoryLimit();
            return Outcome.Applied;
        }
        catch (InvalidOperationException)
        {
            return Outcome.Refused;
        }
    }

    /// <summary>
    /// Collects the garbage and gives the memory it held back to the system, after running out of memory and before a
    /// lower limit. A plain collection frees the objects but keeps their memory committed, so under the limit the next
    /// file could run out as well; the aggressive mode decommits it.
    /// </summary>
    public static void Reclaim() => GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    /// <summary>The limit in force in bytes; with no limit, the memory the computer has.</summary>
    public static long InForce => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
}
