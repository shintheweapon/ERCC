using System.Runtime.InteropServices;

namespace ERConventionChecker.Gui;

/// <summary>
/// The computer's physical memory, from Windows (GlobalMemoryStatusEx). The runtime's own figure gives the memory
/// limit instead once one is set (<see cref="Core.Diagnostics.MemoryLimit.InForce"/>).
/// </summary>
static class ComputerMemory
{
    /// <summary>The computer's physical memory in bytes, or 0 when Windows doesn't say.</summary>
    public static long Total
    {
        get
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status) ? (long)status.TotalPhysical : 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
