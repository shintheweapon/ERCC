using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>A test that runs only when ERCC_SCREENSHOTS names a folder for the pictures.</summary>
public sealed class ScreenshotFactAttribute : FactAttribute
{
    public ScreenshotFactAttribute()
    {
        if (!Directory.Exists(Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS") ?? ""))
            Skip = "set ERCC_SCREENSHOTS to a folder for the screenshots";
    }
}

/// <summary>The screenshot harness's test for a blank capture (phase 4c), which always runs.</summary>
public sealed class BlankPictureTests
{
    static BitmapSource Picture(int width, int height, Func<int, int, uint> pixel)
    {
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = pixel(x, y);
        return BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4);
    }

    [Fact]
    public void APictureOfOneColourBelowItsTitleIsBlank() => Sta.Run(() =>
    {
        // A title bar of its own colour, the rest one colour: as the blank captures looked.
        Assert.True(ScreenshotTests.IsBlank(Picture(40, 40, (_, y) => y < 8 ? 0xFF202020u : 0xFFF3F3F3u)));
    });

    [Fact]
    public void OneDifferentPixelBelowTheTitleIsNotBlank() => Sta.Run(() =>
    {
        Assert.False(ScreenshotTests.IsBlank(Picture(40, 40, (x, y) => x == 20 && y == 30 ? 0xFF000000u : 0xFFF3F3F3u)));
    });
}

/// <summary>
/// The screenshot harness for review rounds: every tab and window in English and Chinese, in the light and the dark
/// theme, as PNGs in ERCC_SCREENSHOTS. Each window is captured on its own with PrintWindow, title bar included, so
/// nothing else on the screen gets into the picture. When ERCC_PARTS names a folder of unpacked parts, more pictures
/// show the real results on them.
/// </summary>
[Collection(Desktop.Name)]
public sealed class ScreenshotTests : IDisposable
{
    static readonly CultureInfo SystemCulture = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly string folder = Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS") ?? "";

    public void Dispose() => samples.Dispose();

    static IEnumerable<(string Language, string Theme)> Looks() =>
        from language in new[] { "en", "zh-CN" } from theme in new[] { "light", "dark" } select (language, theme);

    [ScreenshotFact]
    public void EveryTabAndWindowInBothLanguagesAndThemes() => Sta.Run(async () =>
    {
        foreach (var (language, theme) in Looks())
        {
            string name = $"{language}_{theme}";
            var settings = new AppSettings { Language = language, Theme = theme };
            var outcomes = Samples.Outcomes();
            var window = Show(new FixedSource(outcomes), settings);
            await window.CheckAsync(samples.Files(outcomes));
            Click(window.SelectButtons.First(b => b.Rule.Id == "failing_high_medium").Button);
            // A selected row, to show the selection's look in each theme.
            RealInputTests.Select(window, window.Rows.Items.First(r => r.Row.Result != null));
            Save(window, $"main_flver_{name}");
            // Closed and opened again with the real mouse, the way the user does it (a double-click since review round 3).
            await RealMouse.DoubleClick(RealInputTests.Header(window, window.Rows.Groups[0]));
            Assert.False(window.Rows.Groups[0].IsExpanded);
            Save(window, $"main_flver_collapsed_{name}");
            await RealMouse.DoubleClick(RealInputTests.Header(window, window.Rows.Groups[0]));
            Assert.True(window.Rows.Groups[0].IsExpanded);
            SaveDropDown(window.TickFilterHeader, $"filter_tick_{name}");
            SaveDropDown(window.FilterHeaders[2], $"filter_result_{name}");
            SaveDropDown(window.FilterHeaders[4], $"filter_detail_{name}");
            // The Normal maps tab without texconv: the band, and each map listed as not checked (the window's own source).
            string dds = Path.Combine(samples.Folder, "BD_M_1730_n.dds"), other = Path.Combine(samples.Folder, "WP_A_0100_n.dds"),
                image = Path.Combine(samples.Folder, "BD_M_1730_n.png");
            foreach (var file in new[] { dds, other, image })
                File.WriteAllBytes(file, Array.Empty<byte>());
            await window.CheckAsync(new[] { dds, other });
            window.ShowTab(1);
            Save(window, $"main_normal_maps_no_texconv_{name}");
            window.Close();

            // With texconv set: maps with their rows, a source under its DDS, a row selected for Pick source image....
            string texconv = Path.Combine(samples.Folder, "texconv.exe");
            File.WriteAllBytes(texconv, Array.Empty<byte>());
            window = new MainWindow(new FixedSource(outcomes), settings with { TexconvPath = texconv }, Path.Combine(samples.Folder, "settings.json"),
                SystemCulture, () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
                MapSource = new FixedSource(new[]
                {
                    MapWindowTests.MapOutcome("BD_M_1730_n.dds"), MapWindowTests.MapOutcome("WP_A_0100_n.dds", Core.Checks.Verdict.Pass),
                    MapWindowTests.MapOutcome("BD_M_1730_n.png", Core.Checks.Verdict.Pass),
                }),
                PickSourceFile = () => image,
            };
            window.Show();
            await window.CheckAsync(new[] { dds, other });
            window.MapList.Grid.SelectedItem = window.MapList.Rows.Items[0];
            Sta.Settle();
            await window.PickSourceAsync();
            window.MapList.Grid.SelectedItem = window.MapList.Rows.Items[0];
            // A ticked map, to show the box on its header (review round 3: one box per map).
            MapTickWindowTests.TickMap(window.MapList, dds);
            Save(window, $"main_normal_maps_{name}");
            // The Source line highlighted: the same fill and text as a highlighted row, and in dark the accent bar.
            window.MapList.Grid.SelectedItem = window.MapList.Rows.Entries.Single(e => e.IsSourceLine);
            Save(window, $"main_normal_maps_source_line_{name}");
            window.Close();

            // The lit preview beside the tab: a map with a layout fix (before and after), then one that passed.
            window = new MainWindow(new FixedSource(outcomes), settings with { TexconvPath = texconv }, Path.Combine(samples.Folder, "settings.json"),
                SystemCulture, () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
                MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("BD_M_1730_n.dds"), MapWindowTests.MapOutcome("WP_A_0100_n.dds", Core.Checks.Verdict.Pass) }),
                MapPreviews = new FakePreviews { Answer = (_, fix) => FakePreviews.Bump(fix) },
                PreviewOpensItself = true,
            };
            window.Show();
            await window.CheckAsync(new[] { dds, other });
            window.ShowTab(1);
            foreach (var (path, shot) in new[] { (dds, "fix"), (other, "pass") })
            {
                window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == path);
                Sta.Settle();
                if (window.LastPreview is { } read)
                    await read;
                Sta.Settle();
                Assert.NotNull(window.PreviewWindow);
                Save(window.PreviewWindow!, $"preview_{shot}_{name}");
                if (shot != "fix")
                    continue;
                // Zoomed (commit 2): 2.4x around the middle of the first picture, both pictures in step.
                var box = window.PreviewWindow!.PictureBoxes[0];
                window.PreviewWindow.ZoomAt(0, new Point(box.ActualWidth / 2, box.ActualHeight / 2), 4);
                Sta.Settle();
                Save(window.PreviewWindow, $"preview_zoomed_{name}");
                window.PreviewWindow.ResetZoom();
            }
            Save(window, $"main_normal_maps_preview_button_{name}");
            window.Close();

            var waiting = new WaitingSource(reportDone: 1);
            window = Show(waiting, settings);
            var run = window.CheckAsync(samples.Files(outcomes));
            await waiting.Started.Task;
            Save(window, $"main_checking_{name}");
            window.CancelCheck();
            await run;
            window.Close();

            // Each tab; the Normal maps tab with a texconv path and its version line (the seam's: no texconv runs).
            var dialog = new SettingsWindow(settings with { TexconvPath = texconv }, Core.Output.Text.ForSetting(language, SystemCulture),
                SystemCulture, () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
                TexconvVersion = _ => "2026.5.8.1",
            };
            dialog.Show();
            await dialog.VersionShown;
            foreach (var (tab, tabName) in dialog.TabItems.Zip(new[] { "general", "flver", "maps" }))
            {
                tab.IsSelected = true;
                Save(dialog, $"settings_{tabName}_{name}");
            }
            dialog.Close();

            // The longest second-tangent label, as the box shows it when chosen.
            dialog = new SettingsWindow(settings with { SecondTangent = "copy-where-matched" }, Core.Output.Text.ForSetting(language, SystemCulture),
                SystemCulture, () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            };
            dialog.Show();
            dialog.TabItems[1].IsSelected = true;
            Save(dialog, $"settings_second_tangent_matched_{name}");
            dialog.Close();
        }
    });

    [ScreenshotFact]
    public void TheRealResultsOnTheVanillaParts() => Sta.Run(async () =>
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS") ?? "";
        if (!Directory.Exists(parts))
            return;
        foreach (var (language, theme) in Looks())
        {
            var window = Show(new FlverResultSource(), new AppSettings { Language = language, Theme = theme });
            var run = window.CheckAsync(new[] { parts });
            // Part way through the real run, to show the progress bar on a long check.
            await Task.Delay(3000);
            Save(window, $"vanilla_checking_{language}_{theme}");
            await run;
            Click(window.SelectButtons.First(b => b.Rule.Id == "failing").Button);
            Save(window, $"vanilla_{language}_{theme}");
            // Every file shows a header, the files with no meshes included.
            Assert.Equal(window.Rows.Groups.Count, window.Rows.View.Cast<RowView>().Count(e => e.IsHeader));
            var first = window.Rows.Groups[0];
            await RealMouse.DoubleClick(RealInputTests.Header(window, first));
            Assert.False(first.IsExpanded);
            Save(window, $"vanilla_first_file_closed_{language}_{theme}");
            await RealMouse.DoubleClick(RealInputTests.Header(window, first));
            Assert.True(first.IsExpanded);
            window.Rows.Filter.SetVerdicts(new[] { Core.Checks.Verdict.Fail, Core.Checks.Verdict.Review });
            Save(window, $"vanilla_filtered_{language}_{theme}");
            window.Close();
        }
    });

    [ScreenshotFact]
    public void TheFixDialogInBothLanguagesAndThemes() => Sta.Run(async () =>
    {
        foreach (var (language, theme) in Looks())
        {
            // Real files, so every part shows real text: one to fix, one without UVs (an Inconclusive tangent), one at a
            // FLVER version the game's own files don't have (its tick in the version part), and one that changes after
            // its check (refused).
            string dir = Directory.CreateDirectory(Path.Combine(samples.Folder, $"fix_{language}_{theme}")).FullName;
            string body = Path.Combine(dir, "BD_M_0000.flver"), flat = Path.Combine(dir, "HD_M_0000.flver"), changed = Path.Combine(dir, "LG_M_0000.flver");
            FixWindowTests.WriteFlver(body);
            FixWindowTests.WriteFlver(flat, uvs: false);
            FixWindowTests.WriteFlver(changed);
            FixWindowTests.WriteFlver(Path.Combine(dir, "AM_M_0000.flver"), version: 0x20010);
            var window = Show(new FlverResultSource(), new AppSettings { Language = language, Theme = theme });
            await window.CheckAsync(new[] { dir });
            Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
            Save(window, $"fix_list_{language}_{theme}");
            FixWindowTests.WriteFlver(changed, reverse: false);
            Click(window.SelectButtons.First(b => b.Rule.Id == "all").Button);
            FixDialog? shown = null;
            window.FixDialogOpened += dialog => dialog.Dispatcher.BeginInvoke(() =>
            {
                shown = dialog;
                dialog.InconclusiveBoxes[0].IsChecked = true;
                Save(dialog, $"fix_dialog_{language}_{theme}");
                dialog.Close();
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await window.FixSelectedAsync();
            Assert.NotNull(shown);
            window.Close();
        }
    });

    [ScreenshotFact]
    public void TheSaveDdsDialogInBothLanguagesAndThemes() => Sta.Run(() =>
    {
        foreach (var (language, theme) in Looks())
        {
            // BC7 output and large sizes, so the large-map note shows; the layout ticks on, so will be saved has lines.
            var settings = new AppSettings { Language = language, Theme = theme, FixedMapFormat = Core.Maps.MapWriteOptions.Bc7 };
            var dialog = SaveDdsWindowTests.EveryPart(settings, Core.Output.Text.ForSetting(language, SystemCulture));
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = 40;
            dialog.Top = 40;
            dialog.Show();
            foreach (var box in dialog.LayoutBoxes)
                box.IsChecked = true;
            Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
            Save(dialog, $"save_dds_dialog_{language}_{theme}");
            dialog.Close();
        }
    });

    [ScreenshotFact]
    public void TheMapFixDialogInBothLanguagesAndThemes() => Sta.Run(() =>
    {
        foreach (var (language, theme) in Looks())
        {
            // BC7 output, so the large-map note shows beside the DDS warning; the layout ticks on, so will be fixed has lines.
            var settings = new AppSettings { Language = language, Theme = theme, FixedMapFormat = Core.Maps.MapWriteOptions.Bc7 };
            var dialog = MapFixWindowTests.EveryPart(settings, Core.Output.Text.ForSetting(language, SystemCulture));
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = 40;
            dialog.Top = 40;
            dialog.Show();
            foreach (var box in dialog.LayoutBoxes)
                box.IsChecked = true;
            Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
            Save(dialog, $"map_fix_dialog_{language}_{theme}");
            dialog.Close();
        }
    });

    MainWindow Show(IResultSource source, AppSettings settings)
    {
        var window = new MainWindow(source, settings, Path.Combine(samples.Folder, "settings.json"), SystemCulture, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        window.Show();
        return window;
    }

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    void Save(Window window, string name) => Save(new WindowInteropHelper(window).Handle, name);

    /// <summary>Saves a filter's open drop-down, which is a pop-up window of its own.</summary>
    void SaveDropDown(FilterHeader header, string name)
    {
        header.Open();
        Sta.Settle();
        // On a busy machine the pop-up's window can come a moment after it opens (seen once in a full run): wait for it.
        var source = PresentationSource.FromVisual(header.DropDown.Child) as HwndSource;
        for (int retry = 0; retry < CaptureRetries && source == null; retry++)
        {
            Thread.Sleep(200);
            Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
            source = PresentationSource.FromVisual(header.DropDown.Child) as HwndSource;
        }
        Assert.True(source != null, $"{name}: the drop-down has no window after {CaptureRetries} more waits");
        Save(source.Handle, name);
        header.DropDown.IsOpen = false;
    }

    void Save(IntPtr handle, string name)
    {
        Sta.Settle();
        Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
        // A busy machine can give a capture before the window has drawn (seen once in a full run, and again with the
        // Core regressions running beside this test): wait, let it draw, and capture again.
        var image = SteadyCapture(handle);
        for (int retry = 0; retry < CaptureRetries && IsBlank(image); retry++)
        {
            Thread.Sleep(200);
            Sta.Settle(System.Windows.Threading.DispatcherPriority.Render);
            Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
            image = SteadyCapture(handle);
        }
        Assert.False(IsBlank(image), $"{name}: the picture is still blank below the title bar after {CaptureRetries} more captures");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    /// <summary>
    /// A capture once the window's picture holds still: captures until two in a row are the same, at most
    /// <see cref="SteadyTries"/> times, with at least <see cref="SteadyGap"/> of drawn frames between them. WPF draws on
    /// its own render thread, which an idle dispatcher doesn't wait for: a Settings tab selected just before was captured
    /// as the previous tab, even after the dispatcher settled (5c part 2 probe). The gap is counted in frames the window
    /// draws, not slept: an animation's first frame draws its starting value, so two captures with a sleep between them
    /// could both show an animation that had just begun (Fluent's slider thumb, which shrinks over 0.1 s when its tab is
    /// shown again; 5c part 3).
    /// </summary>
    internal static BitmapSource SteadyCapture(IntPtr handle)
    {
        WaitForFrames(SteadyGap);
        var image = Capture(handle);
        for (int i = 0; i < SteadyTries; i++)
        {
            WaitForFrames(SteadyGap);
            Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
            var next = Capture(handle);
            if (SamePixels(image, next))
                return next;
            image = next;
        }
        return image;
    }

    const int SteadyTries = 20;

    /// <summary>The drawing time between two captures: longer than Fluent's control animations (0.1 s for the slider thumb).</summary>
    static readonly TimeSpan SteadyGap = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Runs the dispatcher until WPF has drawn frames spanning <paramref name="span"/> of rendering time (from
    /// <see cref="System.Windows.Media.CompositionTarget.Rendering"/>, which fires before each frame while it has a
    /// handler).
    /// </summary>
    static void WaitForFrames(TimeSpan span)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        TimeSpan? start = null;
        EventHandler drawn = (_, e) =>
        {
            var time = ((System.Windows.Media.RenderingEventArgs)e).RenderingTime;
            start ??= time;
            if (time - start >= span)
                frame.Continue = false;
        };
        System.Windows.Media.CompositionTarget.Rendering += drawn;
        try
        {
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        finally
        {
            System.Windows.Media.CompositionTarget.Rendering -= drawn;
        }
    }

    static bool SamePixels(BitmapSource a, BitmapSource b)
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

    /// <summary>The window as PrintWindow draws it, title bar included.</summary>
    internal static BitmapSource Capture(IntPtr handle)
    {
        Assert.True(GetWindowRect(handle, out var r));
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height);
        IntPtr old = SelectObject(memory, bitmap);
        try
        {
            Assert.True(PrintWindow(handle, memory, PW_RENDERFULLCONTENT));
            SelectObject(memory, old);
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>
    /// Whether the lower three quarters of the picture are one colour: a window captured before it had drawn. Every
    /// real window has text there.
    /// </summary>
    internal static bool IsBlank(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, top = bgra.PixelHeight / 4, height = bgra.PixelHeight - top;
        if (width == 0 || height <= 0)
            return true;
        var pixels = new uint[width * height];
        bgra.CopyPixels(new Int32Rect(0, top, width, height), pixels, width * 4, 0);
        return Array.TrueForAll(pixels, p => p == pixels[0]);
    }

    const uint PW_RENDERFULLCONTENT = 2;

    /// <summary>How many more captures a blank one gets, 200 ms apart.</summary>
    const int CaptureRetries = 5;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr hdc);
}
