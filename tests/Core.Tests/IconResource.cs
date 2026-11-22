using System.Runtime.InteropServices;

namespace ERConventionChecker.Tests;

/// <summary>
/// Reads an exe's icon through Windows' own resource functions: the sizes listed in its first icon group (the icon
/// Explorer and the title bar take). Shared with Gui.Tests. An exe with no icon group gives none.
/// </summary>
static class IconResource
{
    public static IReadOnlyList<int> Sizes(string exe)
    {
        IntPtr module = LoadLibraryEx(exe, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE);
        if (module == IntPtr.Zero)
            throw new InvalidOperationException($"{exe} could not be loaded: error {Marshal.GetLastWin32Error()}");
        try
        {
            IntPtr found = IntPtr.Zero;
            EnumResourceNames(module, RT_GROUP_ICON, (m, type, name, _) =>
            {
                found = FindResource(m, name, type);
                return false;
            }, IntPtr.Zero);
            if (found == IntPtr.Zero)
                return Array.Empty<int>();
            IntPtr data = LockResource(LoadResource(module, found));
            int count = Marshal.ReadInt16(data, 4);
            // GRPICONDIR: reserved, type, count (2 bytes each), then 14-byte entries whose first byte is the width (0 for 256).
            return Enumerable.Range(0, count).Select(i => Marshal.ReadByte(data, 6 + 14 * i)).Select(w => w == 0 ? 256 : (int)w).ToList();
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    const uint LOAD_LIBRARY_AS_DATAFILE = 0x2, LOAD_LIBRARY_AS_IMAGE_RESOURCE = 0x20;
    static readonly IntPtr RT_GROUP_ICON = 14;

    delegate bool EnumResNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr param);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    [DllImport("kernel32.dll")]
    static extern bool FreeLibrary(IntPtr module);

    [DllImport("kernel32.dll")]
    static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumResNameProc callback, IntPtr param);

    [DllImport("kernel32.dll")]
    static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll")]
    static extern IntPtr LoadResource(IntPtr module, IntPtr info);

    [DllImport("kernel32.dll")]
    static extern IntPtr LockResource(IntPtr data);
}
