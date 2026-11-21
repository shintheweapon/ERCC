using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ERConventionChecker.Gui;

/// <summary>
/// Where the lit preview window goes (5c part 5): beside the main window, inside the work area (the screen without the
/// taskbar) of the main window's own screen. The rule (<see cref="Beside"/>) is pure; <see cref="WorkArea"/> only asks
/// Windows. Measuring against all the screens together put the preview half on the next screen (commit B's hand run).
/// </summary>
static class PreviewPlacement
{
    /// <summary>
    /// The work area of the screen <paramref name="main"/> is on (or nearest to), in DIPs: Windows gives it in the
    /// app's pixels, which the window's DPI scale turns into DIPs (the app is system-aware: one scale for every screen).
    /// Empty when the window has no handle.
    /// </summary>
    public static Rect WorkArea(Window main)
    {
        var handle = new WindowInteropHelper(main).Handle;
        if (handle == IntPtr.Zero)
            return Rect.Empty;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(handle, MonitorDefaultToNearest), ref info))
            return Rect.Empty;
        var scale = VisualTreeHelper.GetDpi(main);
        return new Rect(info.Work.Left / scale.DpiScaleX, info.Work.Top / scale.DpiScaleY,
            (info.Work.Right - info.Work.Left) / scale.DpiScaleX, (info.Work.Bottom - info.Work.Top) / scale.DpiScaleY);
    }

    /// <summary>
    /// The preview's place and size: to the right of <paramref name="main"/> if it fits inside <paramref name="work"/>,
    /// else to its left, else over its right side kept inside; its top at the main window's, moved so it ends inside;
    /// cut to the work area's size when larger.
    /// </summary>
    public static Rect Beside(Rect main, Size preview, Rect work)
    {
        double width = Math.Min(preview.Width, work.Width), height = Math.Min(preview.Height, work.Height);
        double left = main.Right + width <= work.Right ? main.Right
            : main.Left - width >= work.Left ? main.Left - width
            : Math.Clamp(main.Right - width, work.Left, work.Right - width);
        double top = Math.Clamp(main.Top, work.Top, work.Bottom - height);
        return new Rect(left, top, width, height);
    }

    const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect32
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Rect32 Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
}
