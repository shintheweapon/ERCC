using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Clicks with the real mouse (SendInput), so the click takes the same path as the user's: through Windows, the
/// window's input queue and every control under the pointer. It moves the pointer and needs the window in front, so
/// only opt-in tests use it.
/// </summary>
static class RealMouse
{
    /// <summary>Clicks the middle of an element, after checking that the point is on the element's window.</summary>
    public static async Task Click(FrameworkElement element)
    {
        var window = Window.GetWindow(element)!;
        BringToFront(window);
        element.UpdateLayout();
        var middle = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        var point = new NativePoint { X = (int)Math.Round(middle.X), Y = (int)Math.Round(middle.Y) };
        IntPtr handle = new WindowInteropHelper(window).Handle;
        IntPtr found = GetAncestor(WindowFromPoint(point), GA_ROOT);
        Assert.True(found == handle, $"at ({point.X}, {point.Y}) the window is {Describe(found)}, not the test window {Describe(handle)}");
        Assert.True(SetCursorPos(point.X, point.Y));
        var inputs = new[] { Button(MOUSEEVENTF_LEFTDOWN), Button(MOUSEEVENTF_LEFTUP) };
        Assert.Equal((uint)inputs.Length, SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()));
        // The input goes through Windows first; give it time to reach the window's queue, then let it run.
        await Task.Delay(150);
        Sta.Settle();
        Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Turns the wheel over the middle of an element: positive notches scroll up, negative ones down.</summary>
    public static async Task Wheel(FrameworkElement element, int notches)
    {
        var window = Window.GetWindow(element)!;
        BringToFront(window);
        var middle = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        Assert.True(SetCursorPos((int)Math.Round(middle.X), (int)Math.Round(middle.Y)));
        for (int i = 0; i < Math.Abs(notches); i++)
        {
            var input = new[] { new Input { Type = INPUT_MOUSE, Mouse = new MouseInput { Flags = MOUSEEVENTF_WHEEL, MouseData = unchecked((uint)(Math.Sign(notches) * WHEEL_DELTA)) } } };
            Assert.Equal(1u, SendInput(1, input, Marshal.SizeOf<Input>()));
            await Task.Delay(60);
            Sta.Settle();
        }
        await Task.Delay(150);
        Sta.Settle();
        Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Every element of a type below a root in the visual tree, in tree order.</summary>
    public static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
                yield return found;
            foreach (var deeper in FindAll<T>(child))
                yield return deeper;
        }
    }

    /// <summary>The first element of a type below a root in the visual tree, or null.</summary>
    public static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
                return found;
            if (Find<T>(child) is { } deeper)
                return deeper;
        }
        return null;
    }

    static void BringToFront(Window window)
    {
        window.Topmost = true;
        window.Activate();
        SetForegroundWindow(new WindowInteropHelper(window).Handle);
        Sta.Settle();
    }

    static Input Button(uint flags) => new() { Type = INPUT_MOUSE, Mouse = new MouseInput { Flags = flags } };

    const uint INPUT_MOUSE = 0, MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004, GA_ROOT = 2, MOUSEEVENTF_WHEEL = 0x0800;
    const int WHEEL_DELTA = 120;

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public IntPtr ExtraInfo;
    }

    // INPUT is a union of mouse, keyboard and hardware input; the mouse one is the largest, so it alone sets the size.
    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>A window's class, its process and whether it is always on top, for a failure message.</summary>
    static string Describe(IntPtr hwnd)
    {
        var name = new System.Text.StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        GetWindowThreadProcessId(hwnd, out uint pid);
        string process;
        try
        {
            process = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
        }
        catch (ArgumentException)
        {
            process = "gone";
        }
        bool topmost = (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        return $"{name} of {process}{(topmost ? ", always on top" : "")}";
    }

    const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int count);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr hwnd, int index);
}
