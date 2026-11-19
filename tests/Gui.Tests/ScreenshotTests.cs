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
            // Closed and opened again with the real mouse, the way the user does it.
            await RealMouse.Click(RealInputTests.Header(window, window.Rows.Groups[0]));
            Assert.False(window.Rows.Groups[0].IsExpanded);
            Save(window, $"main_flver_collapsed_{name}");
            await RealMouse.Click(RealInputTests.Header(window, window.Rows.Groups[0]));
            Assert.True(window.Rows.Groups[0].IsExpanded);
            SaveDropDown(window.TickFilterHeader, $"filter_tick_{name}");
            SaveDropDown(window.FilterHeaders[2], $"filter_result_{name}");
            SaveDropDown(window.FilterHeaders[4], $"filter_detail_{name}");
            window.ShowTab(1);
            Save(window, $"main_normal_maps_no_texconv_{name}");
            string texconv = Path.Combine(samples.Folder, "texconv.exe");
            File.WriteAllBytes(texconv, Array.Empty<byte>());
            window.ApplySettings(settings with { TexconvPath = texconv });
            Save(window, $"main_normal_maps_texconv_set_{name}");
            window.Close();

            var waiting = new WaitingSource(reportDone: 1);
            window = Show(waiting, settings);
            var run = window.CheckAsync(samples.Files(outcomes));
            await waiting.Started.Task;
            Save(window, $"main_checking_{name}");
            window.CancelCheck();
            await run;
            window.Close();

            var dialog = new SettingsWindow(settings, Core.Output.Text.ForSetting(language, SystemCulture), SystemCulture, () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            };
            dialog.Show();
            Save(dialog, $"settings_{name}");
            dialog.Close();

            // The longest second-tangent label, as the box shows it when chosen.
            dialog = new SettingsWindow(settings with { SecondTangent = "copy-where-matched" }, Core.Output.Text.ForSetting(language, SystemCulture),
                SystemCulture, () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            };
            dialog.Show();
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
            await RealMouse.Click(RealInputTests.Header(window, first));
            Assert.False(first.IsExpanded);
            Save(window, $"vanilla_first_file_closed_{language}_{theme}");
            await RealMouse.Click(RealInputTests.Header(window, first));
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
        var source = (HwndSource)PresentationSource.FromVisual(header.DropDown.Child)!;
        Save(source.Handle, name);
        header.DropDown.IsOpen = false;
    }

    void Save(IntPtr handle, string name)
    {
        Sta.Settle();
        Sta.Settle(System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.True(GetWindowRect(handle, out var r));
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height);
        IntPtr old = SelectObject(memory, bitmap);
        try
        {
            Assert.True(PrintWindow(handle, memory, PW_RENDERFULLCONTENT));
            SelectObject(memory, old);
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    const uint PW_RENDERFULLCONTENT = 2;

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
