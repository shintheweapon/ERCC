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
    /// <summary>
    /// Clicks the middle of an element, after checking that the point is on the element's window; with
    /// <paramref name="control"/>, the Ctrl key is held down through the click (a Ctrl+click adds a row to a grid's
    /// highlighted rows).
    /// </summary>
    public static async Task Click(FrameworkElement element, bool control = false)
    {
        if (control)
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
        try
        {
            await ClickOnce(element);
        }
        finally
        {
            if (control)
                keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
    }

    const byte VK_CONTROL = 0x11;
    const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll")]
    static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extraInfo);

    static async Task ClickOnce(FrameworkElement element)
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
        // Let the move reach the window first: a notch sent at once was seen lost (the lit preview's zoom took one of two).
        await Task.Delay(150);
        Sta.Settle();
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

    /// <summary>
    /// Presses the left button at the middle of an element, moves by <paramref name="by"/> (DIPs) in a few steps, and
    /// releases it there.
    /// </summary>
    public static async Task Drag(FrameworkElement element, Vector by)
    {
        var window = Window.GetWindow(element)!;
        BringToFront(window);
        element.UpdateLayout();
        var start = new Point(element.ActualWidth / 2, element.ActualHeight / 2);
        Assert.True(SetCursorPos(At(element, start).X, At(element, start).Y));
        Assert.Equal(1u, SendInput(1, new[] { Button(MOUSEEVENTF_LEFTDOWN) }, Marshal.SizeOf<Input>()));
        await Task.Delay(60);
        Sta.Settle();
        const int steps = 5;
        for (int i = 1; i <= steps; i++)
        {
            var point = At(element, start + by * i / steps);
            Assert.True(SetCursorPos(point.X, point.Y));
            await Task.Delay(40);
            Sta.Settle();
        }
        Assert.Equal(1u, SendInput(1, new[] { Button(MOUSEEVENTF_LEFTUP) }, Marshal.SizeOf<Input>()));
        await Task.Delay(150);
        Sta.Settle();
        Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Double-clicks the middle of an element: two clicks in one input batch, within the double-click time.</summary>
    public static async Task DoubleClick(FrameworkElement element)
    {
        var window = Window.GetWindow(element)!;
        BringToFront(window);
        element.UpdateLayout();
        var point = At(element, new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        var inputs = new[] { Button(MOUSEEVENTF_LEFTDOWN), Button(MOUSEEVENTF_LEFTUP), Button(MOUSEEVENTF_LEFTDOWN), Button(MOUSEEVENTF_LEFTUP) };
        Assert.Equal((uint)inputs.Length, SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()));
        await Task.Delay(150);
        Sta.Settle();
        Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>A point of an element on the screen, in whole pixels.</summary>
    static NativePoint At(FrameworkElement element, Point point)
    {
        var screen = element.PointToScreen(point);
        return new NativePoint { X = (int)Math.Round(screen.X), Y = (int)Math.Round(screen.Y) };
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
