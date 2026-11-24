using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ERConventionChecker.Core.Maps;

/// <summary>What a run of another program gave: its exit code, its output, and whether it was stopped.</summary>
/// <param name="ExitCode">The program's exit code; -1 when it was stopped.</param>
/// <param name="Output">Its standard output, then its standard error, as read.</param>
/// <param name="TimedOut">Whether it ran past its time limit and was stopped.</param>
/// <param name="InJob">Whether it ran inside the job that caps its memory (false off Windows).</param>
public sealed record ProcessResult(int ExitCode, string Output, bool TimedOut, bool InJob);

/// <summary>
/// Runs another program (texconv) with no shell and no window, under a time limit and, on Windows, inside a job object
/// that caps its memory and ends it, with anything it started, when the run ends. The memory limit of this process
/// (<see cref="Diagnostics.MemoryLimit"/>) doesn't reach another process; the job gives it the same cap.
/// </summary>
public static class ProcessRun
{
    /// <summary>How long the output may take to end after the program has.</summary>
    static readonly TimeSpan OutputGrace = TimeSpan.FromSeconds(10);

    /// <summary>
    /// For tests only: when set, called in place of stopping a program that ran past its time limit, so a test can make
    /// the stop fail as Windows sometimes does (2026-11-23 review, bug 9). Null outside tests.
    /// </summary>
    internal static readonly AsyncLocal<Action<Process>?> KillHook = new();

    /// <summary>
    /// Runs <paramref name="executable"/> with <paramref name="arguments"/> (passed as they are, each its own argument),
    /// stopping it after <paramref name="timeLimit"/>; <paramref name="memoryLimitBytes"/> caps the memory it may
    /// commit, and 0 sets no cap.
    /// </summary>
    /// <exception cref="System.ComponentModel.Win32Exception">When the program can't be started.</exception>
    public static ProcessResult Run(string executable, IReadOnlyList<string> arguments, TimeSpan timeLimit, long memoryLimitBytes)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in arguments)
            start.ArgumentList.Add(a);
        using var job = OperatingSystem.IsWindows() ? Job.Create(memoryLimitBytes) : null;
        using var process = Process.Start(start)!;
        // Between the start and this line the program runs uncapped; only its start-up falls in that moment.
        bool inJob = job != null && job.Assign(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        bool timedOut = !process.WaitForExit(timeLimit);
        if (timedOut)
        {
            try
            {
                if (KillHook.Value is { } hook)
                    hook(process);
                else
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended on its own just now.
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or AggregateException)
            {
                // Windows refused the stop (one process, or some of the tree); the job's closing below ends them, and
                // the run is still reported as timed out (2026-11-23 review, bug 9: this escaped as an unexpected error).
            }
            // Ends whatever is left in the job, so nothing still holds the output open.
            job?.Dispose();
            process.WaitForExit(OutputGrace);
        }
        // A child left outside the job could hold the output open; the readers get a grace period, not forever.
        Task.WaitAll(new Task[] { output, error }, OutputGrace);
        string text = (output.IsCompletedSuccessfully ? output.Result : "") + (error.IsCompletedSuccessfully ? error.Result : "");
        return new ProcessResult(timedOut ? -1 : process.ExitCode, text, timedOut, inJob);
    }

    /// <summary>A Windows job object whose processes end when it is closed, with an optional memory cap per process.</summary>
    sealed class Job : IDisposable
    {
        const uint LimitProcessMemory = 0x100, LimitKillOnJobClose = 0x2000;
        const int ExtendedLimitInformation = 9;

        IntPtr handle;

        Job(IntPtr handle) => this.handle = handle;

        public static Job? Create(long memoryLimitBytes)
        {
            var handle = CreateJobObjectW(IntPtr.Zero, null);
            if (handle == IntPtr.Zero)
                return null;
            var info = new ExtendedLimit();
            info.Basic.LimitFlags = LimitKillOnJobClose | (memoryLimitBytes > 0 ? LimitProcessMemory : 0);
            info.ProcessMemoryLimit = memoryLimitBytes > 0 ? (UIntPtr)(ulong)memoryLimitBytes : UIntPtr.Zero;
            if (!SetInformationJobObject(handle, ExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<ExtendedLimit>()))
            {
                CloseHandle(handle);
                return null;
            }
            return new Job(handle);
        }

        public bool Assign(Process process) => AssignProcessToJobObject(handle, process.Handle);

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
                CloseHandle(handle);
            handle = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimit
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimit
        {
            public BasicLimit Basic;
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimit info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseHandle(IntPtr handle);
    }
}
