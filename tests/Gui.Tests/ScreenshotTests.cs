using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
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
/// The screenshot harness for review rounds: every tab and dialog in English and Chinese, as PNGs in ERCC_SCREENSHOTS.
/// Each window is captured on its own with PrintWindow, so nothing else on the screen gets into the picture. When
/// ERCC_PARTS names a folder of unpacked parts, one more picture shows the real results on them.
/// </summary>
public sealed class ScreenshotTests : IDisposable
{
    static readonly CultureInfo System = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly string folder = Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS") ?? "";

    public void Dispose() => samples.Dispose();

    [ScreenshotFact]
    public void EveryTabAndDialogInBothLanguages() => Sta.Run(async () =>
    {
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var settings = new AppSettings { Language = language };
            var outcomes = Samples.Outcomes();
            using (var form = Window(new FixedSource(outcomes), settings))
            {
                await form.CheckAsync(samples.Files(outcomes));
                form.SelectButtons.First(b => b.Rule.Id == "failing_high_medium").Button.PerformClick();
                Save(form, $"main_flver_{language}");
                form.ShowTab(1);
                Save(form, $"main_normal_maps_no_texconv_{language}");
                string texconv = Path.Combine(samples.Folder, "texconv.exe");
                File.WriteAllBytes(texconv, Array.Empty<byte>());
                form.ApplySettings(settings with { TexconvPath = texconv });
                Save(form, $"main_normal_maps_texconv_set_{language}");
            }
            var waiting = new WaitingSource(reportDone: 1);
            using (var form = Window(waiting, settings))
            {
                var run = form.CheckAsync(samples.Files(outcomes));
                await waiting.Started.Task;
                await Task.Delay(50);
                Save(form, $"main_checking_{language}");
                form.CancelCheck();
                await run;
                Save(form, $"main_cancelled_{language}");
            }
            using (var dialog = new SettingsForm(settings, Core.Output.Text.ForSetting(language, System), System))
            {
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(40, 40);
                dialog.Show();
                Save(dialog, $"settings_{language}");
            }
        }
    });

    [ScreenshotFact]
    public void TheRealResultsOnTheVanillaParts() => Sta.Run(async () =>
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS") ?? "";
        if (!Directory.Exists(parts))
            return;
        foreach (var language in new[] { "en", "zh-CN" })
        {
            using var form = Window(new FlverResultSource(), new AppSettings { Language = language });
            await form.CheckAsync(new[] { parts });
            form.SelectButtons.First(b => b.Rule.Id == "failing").Button.PerformClick();
            Save(form, $"vanilla_{language}");
        }
    });

    MainForm Window(IResultSource source, AppSettings settings)
    {
        var form = new MainForm(source, settings, Path.Combine(samples.Folder, "settings.json"), System)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(40, 40),
        };
        form.Show();
        return form;
    }

    void Save(Form form, string name)
    {
        for (int i = 0; i < 5; i++)
            Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            var dc = g.GetHdc();
            try
            {
                Assert.True(PrintWindow(form.Handle, dc, PW_RENDERFULLCONTENT));
            }
            finally
            {
                g.ReleaseHdc(dc);
            }
        }
        bitmap.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
    }

    const uint PW_RENDERFULLCONTENT = 2;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
