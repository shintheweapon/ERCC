using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Tests.Malformed;
using SoulsFormats;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Phase 4c in the window: damaged copies of small FLVER files (Damage.cs, linked from Core.Tests) found in a folder,
/// as a drop or Add files gives it, checked with the real source, then every row fixed through Fix selected with the
/// real fix source. Every file shows, nothing is logged as a crash, and each file is left as it was or fixed with its
/// original backed up exactly; no file stays open and no temp file is left.
/// </summary>
public sealed class MalformedWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(samples.Folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        samples.Dispose();
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static void Toggle(CheckBox box)
    {
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!).Toggle();
        Sta.Settle();
    }

    /// <summary>Lets the window's unawaited run finish: until it is no longer busy, or 60 seconds.</summary>
    static async Task Idle(MainWindow window)
    {
        for (int i = 0; i < 1200 && window.IsChecking; i++)
            await Task.Delay(50);
        Sta.Settle();
    }

    /// <summary>
    /// The damaged copies in a folder: the small FLVER with its winding reversed (fixable), without UVs (an
    /// Inconclusive tangent), at a FLVER version the game's files don't have, and with no meshes, each undamaged too.
    /// </summary>
    string WriteFolder()
    {
        string folder = Directory.CreateDirectory(Path.Combine(samples.Folder, "files")).FullName;
        string source = Path.Combine(samples.Folder, "source.flver");
        foreach (var (stem, write) in new (string, Action<string>)[]
        {
            ("small", p => FixWindowTests.WriteFlver(p)),
            ("no_uvs", p => FixWindowTests.WriteFlver(p, uvs: false)),
            ("odd_version", p => FixWindowTests.WriteFlver(p, version: 0x20010)),
            ("no_meshes", p =>
            {
                FixWindowTests.WriteFlver(p);
                var flver = FLVER2.Read(p);
                flver.Meshes.Clear();
                flver.Write(p);
            }),
        })
        {
            write(source);
            var original = File.ReadAllBytes(source);
            File.WriteAllBytes(Path.Combine(folder, stem + ".flver"), original);
            foreach (var c in Damage.Sample(stem, original))
                File.WriteAllBytes(Path.Combine(folder, c.Name), c.Bytes);
            if (stem != "no_meshes")
                foreach (var c in Damage.Edits(stem, () => FLVER2.Read(original)))
                    File.WriteAllBytes(Path.Combine(folder, c.Name), c.Bytes);
        }
        File.Delete(source);
        return folder;
    }

    [Fact]
    public void DamagedFilesGoThroughTheWindowsCheckAndFix() => Sta.Run(async () =>
    {
        string folder = WriteFolder();
        var files = FileDiscovery.FlverFiles(new[] { folder });
        var original = files.ToDictionary(p => p, File.ReadAllBytes);
        var tempBefore = TempFiles();
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = new MainWindow(new FlverResultSource(), new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English,
            () => new SystemLook(Dark: false, HighContrast: false))
        {
            CrashLog = log,
            ShowMessage = messages.Add,
            Left = -4000,
            Top = -4000,
            ShowInTaskbar = false,
        };
        window.Show();

        // The folder as a drop or Add files gives it.
        await window.CheckAsync(new[] { folder });
        Sta.Settle();
        Assert.Equal(files.Count, window.Rows.Groups.Count);
        Assert.Equal(files.Count, window.Rows.View.Cast<RowView>().Count(e => e.IsHeader));
        Assert.Contains(window.Rows.Items, r => r.Row.ReadError != null);
        Assert.Contains(window.Rows.Items, r => r.Row.Result?.CheckId == "data_left_out");
        Assert.Contains(window.Rows.Items, r => r.Row.Result?.CheckId == "version");
        Assert.DoesNotContain(window.Rows.Items, r => r.Detail.Contains("something went wrong", StringComparison.Ordinal));
        var scroller = RealMouse.FindAll<ScrollViewer>(window.Grid).First();
        Assert.True(scroller.ScrollableHeight > 0, "the list scrolls");
        Assert.Empty(log.Entries);
        Assert.Empty(messages);

        // Every row picked, every Inconclusive and version tick set, then Fix.
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        bool answered = false;
        void Opened(FixDialog dialog)
        {
            window.FixDialogOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() =>
            {
                foreach (var box in dialog.InconclusiveBoxes.Concat(dialog.VersionBoxes))
                    Toggle(box);
                answered = true;
                Invoke(dialog.FixButtonControl);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.FixDialogOpened += Opened;
        Invoke(window.Fix);
        await Idle(window);
        Assert.True(answered, "the Fix dialog opened");
        Assert.Empty(log.Entries);
        Assert.DoesNotContain(messages, m => m.Contains("something went wrong", StringComparison.Ordinal));

        // Each file unchanged with no backup, or fixed with its original in the backup folder.
        var backups = Directory.Exists(Path.Combine(folder, "_backup"))
            ? Directory.EnumerateFiles(Path.Combine(folder, "_backup"), "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetFileName(p)!, File.ReadAllBytes)
            : new Dictionary<string, byte[]>();
        int changed = 0;
        foreach (var (path, bytes) in original)
        {
            string name = Path.GetFileName(path);
            if (File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                Assert.False(backups.ContainsKey(name), $"{name}: unchanged, but backed up");
                continue;
            }
            changed++;
            Assert.True(backups.TryGetValue(name, out var backup) && backup.AsSpan().SequenceEqual(bytes), $"{name}: changed without its original backed up");
        }
        Assert.True(changed > 0, "some damaged files were fixed");
        Assert.Equal(backups.Count, changed);
        window.Close();

        // Nothing left behind: no temp or old file, nothing open, no temp file.
        Assert.DoesNotContain(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories), p => p.Contains(".ercc-", StringComparison.Ordinal));
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Assert.Empty(TempFiles().Except(tempBefore));
    });

    /// <summary>A shown window off screen with the real check source, its crash log and its messages caught.</summary>
    (MainWindow Window, RecordingLog Log, List<string> Messages) Shown()
    {
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = new MainWindow(new FlverResultSource(), new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English,
            () => new SystemLook(Dark: false, HighContrast: false))
        {
            CrashLog = log,
            ShowMessage = messages.Add,
            Left = -4000,
            Top = -4000,
            ShowInTaskbar = false,
        };
        window.Show();
        Sta.Settle();
        return (window, log, messages);
    }

    /// <summary>
    /// A dropped file whose normal is stored as Float3, so with no NormalW: its NormalW row says so in both languages
    /// (2026-11-23 review, bug 11). Before, it gave a range of NormalW values the file doesn't hold.
    /// </summary>
    [Fact]
    public void AMeshWithNoNormalWStoredShowsItIsNotStored() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "w.flver");
        FixWindowTests.WriteFlver(path);
        var (window, log, messages) = Shown();
        await window.CheckAsync(new[] { path });
        Sta.Settle();
        var row = window.Rows.Items.Single(r => r.Row.Result?.CheckId == "normal_w");
        Assert.Equal("NormalW is not stored: the vertex layout has no fourth value for the normal, so there is nothing to check", row.Detail);
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal("未存储 NormalW：顶点布局中法线没有第四个分量，无可检查的值", row.Detail);
        Assert.Empty(log.Entries);
        Assert.Empty(messages);
        window.Close();
    });

    /// <summary>
    /// A dropped FLVER another program holds open says it couldn't be opened, in both languages, with the reader's
    /// message on hover (2026-11-23 review, bug 4). Before, it said "not a FLVER2 file".
    /// </summary>
    [Fact]
    public void AFileHeldByAnotherProgramShowsItCantBeOpened() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "held.flver");
        FixWindowTests.WriteFlver(path);
        var (window, log, messages) = Shown();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await window.CheckAsync(new[] { path });
        Sta.Settle();
        var row = window.Rows.Items.Single(r => r.Row.ReadError != null);
        Assert.Equal("could not be read: the file could not be opened (another program may be using it, or access is denied)", row.Detail);
        Assert.Contains("being used by another process", row.DetailTip);
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal("无法读取：无法打开文件（可能正被其他程序占用，或没有访问权限）", row.Detail);
        Assert.Empty(log.Entries);
        Assert.Empty(messages);
        window.Close();
    });

    /// <summary>The temp folder's own files that a FLVER tool could leave, for "no temp file left".</summary>
    static HashSet<string> TempFiles() => Directory.EnumerateFiles(Path.GetTempPath())
        .Where(p => p.Contains("ercc", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".flver", StringComparison.OrdinalIgnoreCase))
        .ToHashSet();
}
