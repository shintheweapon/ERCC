using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Screenshots of the window's real message boxes (5c part 6): the message for files of a type the tool doesn't check,
/// in English and Chinese, as PNGs in ERCC_SCREENSHOTS. A message box is modal, so a timer started before it ticks
/// inside its loop, finds it among this thread's windows, captures it and closes it.
/// </summary>
[Collection(Desktop.Name)]
public sealed class MessageScreenshotTests : IDisposable
{
    readonly Samples samples = new();
    readonly string folder = Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS") ?? "";

    public void Dispose() => samples.Dispose();

    string File(string name)
    {
        string path = Path.Combine(samples.Folder, name);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    [ScreenshotFact]
    public void TheMessageForFilesOfAnotherTypeInBothLanguages() => Sta.Run(async () =>
    {
        string logs = Path.Combine(samples.Folder, "logs");
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var settings = new AppSettings { Language = language, Theme = "light", CrashLogFolder = logs };
            var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), settings,
                Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
                MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds") }),
            };
            window.Show();
            // The window's ShowMessage is left as the real message box here.
            BitmapSource? picture = null;
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                if (++ticks > 50)
                    timer.Stop();
                if (MessageBoxOfThisThread() is not { } box)
                    return;
                timer.Stop();
                picture = Steady(box);
                PostMessage(box, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            };
            timer.Start();
            await window.CheckAsync(new[] { File("a_n.dds"), File("photo.jpg"), File("notes.txt") });
            timer.Stop();
            Assert.True(picture != null, $"{language}: no message box was found to capture");
            Assert.False(ScreenshotTests.IsBlank(picture!), $"{language}: the message box's picture is blank");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture!));
            using (var file = System.IO.File.Create(Path.Combine(folder, $"message_not_supported_{language}.png")))
                encoder.Save(file);
            window.Close();
        }
        Assert.False(Directory.Exists(logs) && Directory.EnumerateFiles(logs).Any(), "a crash log was written");
    });

    /// <summary>Captures until two captures 100 ms apart are the same (at most 20 tries): the box may still be drawing.</summary>
    static BitmapSource Steady(IntPtr box)
    {
        var image = ScreenshotTests.Capture(box);
        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(100);
            var next = ScreenshotTests.Capture(box);
            if (Same(image, next))
                return next;
            image = next;
        }
        return image;
    }

    static bool Same(BitmapSource a, BitmapSource b)
    {
        if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight)
            return false;
        int stride = a.PixelWidth * 4;
        var pa = new byte[stride * a.PixelHeight];
        var pb = new byte[pa.Length];
        new FormatConvertedBitmap(a, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(pa, stride, 0);
        new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(pb, stride, 0);
        return pa.AsSpan().SequenceEqual(pb);
    }

    /// <summary>The visible message box (window class #32770) among this thread's windows, if one is open.</summary>
    static IntPtr? MessageBoxOfThisThread()
    {
        IntPtr found = IntPtr.Zero;
        EnumThreadWindows(GetCurrentThreadId(), (hwnd, _) =>
        {
            var name = new StringBuilder(64);
            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() == "#32770" && IsWindowVisible(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found == IntPtr.Zero ? null : found;
    }

    const uint WM_CLOSE = 0x0010;

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumThreadWindows(uint threadId, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
