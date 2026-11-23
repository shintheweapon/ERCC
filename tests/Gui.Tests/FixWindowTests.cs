using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Fixes;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using ERConventionChecker.Core.Writing;
using SoulsFormats;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Fix selected: the button, the confirmation dialog, and the fix on real files, driven through automation peers. The
/// dialog is modal, so a test answers it from the window's FixDialogOpened event, as a user would click.
/// </summary>
public sealed class FixWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    static readonly SystemLook LightWindows = new(Dark: false, HighContrast: false);
    readonly Samples samples = new();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(samples.Folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        samples.Dispose();
    }

    MainWindow Window(IResultSource source, IFixSource? fixes = null)
    {
        var window = new MainWindow(source, new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English, () => LightWindows);
        if (fixes != null)
            window.FixSource = fixes;
        return window;
    }

    /// <summary>Clicks a button through its automation peer, then lets the dispatcher run the click.</summary>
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

    /// <summary>Answers the next dialog: <paramref name="act"/> runs on it once it shows, as queued input would.</summary>
    static void Answer(MainWindow window, Action<FixDialog> act)
    {
        void Opened(FixDialog dialog)
        {
            window.FixDialogOpened -= Opened;
            dialog.Dispatcher.BeginInvoke(() => act(dialog), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        window.FixDialogOpened += Opened;
    }

    static MeshFixOutcome Outcome(string check, int mesh, FixStatus status, string detail, params (string, double)[] numbers) =>
        new(check, mesh, status, $"{check}.fix_{detail}", numbers.ToDictionary(n => n.Item1, n => n.Item2));

    // ---- The button ----

    [Fact]
    public void TheButtonIsEnabledWhenARowIsTickedAndNoCheckRuns() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = Window(new FixedSource(outcomes));
        await window.CheckAsync(samples.Files(outcomes));
        Assert.False(window.Fix.IsEnabled);
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Assert.True(window.Fix.IsEnabled);
        Assert.Null(window.Fix.ToolTip);
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "clear").Button);
        Assert.False(window.Fix.IsEnabled);

        // While a check runs, the button waits.
        var waiting = new WaitingSource(reportDone: 1);
        var busy = Window(waiting);
        var run = busy.CheckAsync(samples.Files(outcomes));
        await waiting.Started.Task;
        Assert.False(busy.Fix.IsEnabled);
        busy.CancelCheck();
        await run;
    });

    // ---- The dialog ----

    /// <summary>A preview with every part: a file that will change, a refused file, and items with nothing to do.</summary>
    internal static (IReadOnlyList<FileFixReport> Preview, IReadOnlyList<CheckResult> Inconclusive) EveryPart()
    {
        var body = new FileFixReport(@"samples\body.flver", FileFixStatus.WouldWrite, null, null, new[]
        {
            Outcome("winding", 0, FixStatus.Changed, "reversed", ("face_sets", 2), ("triangles", 16)),
            Outcome("w_rule", 0, FixStatus.Unchanged, "already"),
            Outcome("tangent", 1, FixStatus.NotFixable, "no_uvs"),
        }, null, null, Array.Empty<string>());
        var cape = new FileFixReport(@"samples\cape.flver", FileFixStatus.WouldWrite, null, null, new[]
        {
            Outcome("normal_w", 3, FixStatus.Changed, "zeroed", ("vertices", 40)),
        }, null, null, Array.Empty<string>());
        var locked = new FileFixReport(@"samples\locked.flver", FileFixStatus.Refused, FixKinds.ReadOnly, "the file is read-only",
            Array.Empty<MeshFixOutcome>(), null, null, Array.Empty<string>());
        // body's mesh 1 tangent was ticked while Inconclusive.
        var inconclusive = new[]
        {
            new CheckResult("body.flver", 1, "tangent", Verdict.Inconclusive, null, "tangent.none", new Dictionary<string, double>()),
        };
        return (new[] { body, cape, locked }, inconclusive);
    }

    FixDialog Dialog(string secondTangent = "always")
    {
        var (preview, inconclusive) = EveryPart();
        return new FixDialog(Preview(preview, inconclusive), new AppSettings { SecondTangent = secondTangent }, Strings.English, LightWindows);
    }

    /// <summary>
    /// The dialog's input from preview reports and Inconclusive results, each result with the path of the report of its
    /// file; no labels, so files show their names.
    /// </summary>
    internal static FixPreview Preview(IReadOnlyList<FileFixReport> reports, IEnumerable<CheckResult> inconclusive, IReadOnlyDictionary<string, int>? unseen = null) =>
        new(reports, inconclusive.Select(r => (reports.First(p => string.Equals(Path.GetFileName(p.Path), r.File, StringComparison.OrdinalIgnoreCase)).Path, r)).ToList(),
            unseen ?? new Dictionary<string, int>(), new Dictionary<string, string>());

    [Fact]
    public void TheDialogListsEachPart() => Sta.Run(() =>
    {
        var dialog = Dialog();
        dialog.Show();
        Sta.Settle();
        Assert.Equal(new[]
        {
            "body.flver",
            "  mesh 0  Winding order (front face): reversed the winding order (face sets: 2, triangles: 16)",
            "cape.flver",
            "  mesh 3  NormalW: set NormalW to 0 (vertices changed: 40)",
        }, dialog.WillBeFixedLines);
        var box = Assert.Single(dialog.InconclusiveBoxes);
        Assert.Equal("body.flver  mesh 1  Tangent direction: not fixable: the mesh has no UVs", FixDialog.Label(box));
        Assert.False(box.IsChecked);
        Assert.Equal(new[]
        {
            "body.flver",
            "  mesh 0  W rule: unchanged: W already follows the W rule",
            "locked.flver: the file is read-only",
        }, dialog.WontBeFixedLines);
        Assert.Contains("Always copy the first tangent into the second tangent (default)", dialog.SettingsLine);
        Assert.Equal("Fix 2 file(s)", dialog.FixButtonControl.Content);
        dialog.Close();
    });

    [Fact]
    public void TickingAnInconclusiveItemThatChangesAFileCountsThatFile() => Sta.Run(() =>
    {
        // cape has no change of its own; its Inconclusive item would change it.
        var cape = new FileFixReport(@"samples\cape.flver", FileFixStatus.WouldWrite, null, null, new[]
        {
            Outcome("winding", 0, FixStatus.Changed, "reversed", ("face_sets", 1), ("triangles", 4)),
        }, null, null, Array.Empty<string>());
        var inconclusive = new[] { new CheckResult("cape.flver", 0, "winding", Verdict.Inconclusive, null, "winding.none", new Dictionary<string, double>()) };
        var dialog = new FixDialog(Preview(new[] { cape }, inconclusive), new AppSettings(), Strings.English, LightWindows);
        dialog.Show();
        Sta.Settle();
        Assert.Empty(dialog.WillBeFixedLines);
        Assert.Equal("Fix 0 file(s)", dialog.FixButtonControl.Content);
        Assert.False(dialog.FixButtonControl.IsEnabled);
        Toggle(Assert.Single(dialog.InconclusiveBoxes));
        Assert.Equal("Fix 1 file(s)", dialog.FixButtonControl.Content);
        Assert.True(dialog.FixButtonControl.IsEnabled);
        Assert.Equal(new[] { (@"samples\cape.flver", 0, "winding") }, dialog.ConfirmedInconclusive);
        dialog.Close();
    });

    // ---- End to end, on real files ----

    /// <summary>
    /// A small FLVER2 on disk: one triangle, its winding reversed so the winding check fails. Without UVs, the tangent
    /// check can't count anything, so it is Inconclusive.
    /// </summary>
    internal static void WriteFlver(string path, bool reverse = true, bool uvs = true, int version = 0x2001A)
    {
        var flver = new FLVER2 { Header = { Version = version }, Skeletons = new FLVER2.SkeletonSet() };
        flver.Materials.Add(new FLVER2.Material("Fabric", @"data\Material\P[X]_Fabric.matxml", 0));
        flver.BufferLayouts.Add(new FLVER2.BufferLayout
        {
            new FLVER.LayoutMember(FLVER.LayoutType.Float3, FLVER.LayoutSemantic.Position),
            new FLVER.LayoutMember(FLVER.LayoutType.Float3, FLVER.LayoutSemantic.Normal),
            new FLVER.LayoutMember(FLVER.LayoutType.Float4, FLVER.LayoutSemantic.Tangent),
        });
        if (uvs)
            flver.BufferLayouts[0].Add(new FLVER.LayoutMember(FLVER.LayoutType.Float2, FLVER.LayoutSemantic.UV));
        var mesh = new FLVER2.Mesh { MaterialIndex = 0 };
        mesh.VertexBuffers.Add(new FLVER2.VertexBuffer(0));
        foreach (var (p, uv) in new[] { (new Vector3(0, 0, 0), new Vector2(0, 0)), (new Vector3(1, 0, 0), new Vector2(1, 0)), (new Vector3(0, 1, 0), new Vector2(0, 1)) })
        {
            var v = new FLVER.Vertex();
            v.Positions.Add(p);
            v.Normals.Add(new Vector3(0, 0, -1));
            v.NormalWs.Add(0);
            v.Tangents.Add(new Vector4(0, 1, 0, 1));
            if (uvs)
                v.UVs.Add(new Vector3(uv, 0));
            mesh.Vertices.Add(v);
        }
        mesh.FaceSets.Add(new FLVER2.FaceSet(FLVER2.FaceSet.FSFlags.None, false, true, 0, reverse ? new List<int> { 0, 2, 1 } : new List<int> { 0, 1, 2 }));
        flver.Meshes.Add(mesh);
        flver.Write(path);
    }

    /// <summary>The disk, but the second read of the target after the swap (the check after the fix) throws.</summary>
    sealed class RecheckFails(string target) : IFileSystem
    {
        readonly DiskFileSystem disk = new();
        bool swapped;
        int reads;

        public bool FileExists(string path) => disk.FileExists(path);
        public bool DirectoryExists(string path) => disk.DirectoryExists(path);
        public byte[] ReadAllBytes(string path)
        {
            if (swapped && string.Equals(Path.GetFullPath(path), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) && ++reads >= 2)
                throw new IOException("the fixed file is held by another program");
            return disk.ReadAllBytes(path);
        }
        public FileAttributes GetAttributes(string path) => disk.GetAttributes(path);
        public long Length(string path) => disk.Length(path);
        public void CreateDirectory(string path) => disk.CreateDirectory(path);
        public IEnumerable<string> EnumerateFiles(string folder, string pattern) => disk.EnumerateFiles(folder, pattern);
        public void Copy(string from, string to) => disk.Copy(from, to);
        public void WriteNew(string path, byte[] bytes) => disk.WriteNew(path, bytes);
        public void Replace(string replacement, string target, string old)
        {
            disk.Replace(replacement, target, old);
            swapped = true;
        }
        public void Move(string from, string to) => disk.Move(from, to);
        public void Delete(string path) => disk.Delete(path);
    }

    /// <summary>The window's own fix source for the preview; the fix runs on a file system whose check after the fix fails.</summary>
    sealed class RecheckFailsFixSource(string target) : IFixSource
    {
        readonly FlverFixSource real = new();

        public Task<IReadOnlyList<FileFixReport>> PreviewAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
            real.PreviewAsync(requests, options, progress, token);

        public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
            Task.Run(() => new FixRunner(new RecheckFails(target), DateTime.Now).FixAll(requests, options, progress, token));
    }

    /// <summary>
    /// A fix whose check after the fix can't read the file shows the file as can't be read, with the reason (2026-11-23
    /// review, bug 5): before, the window kept the old rows, and the next Fix was refused as changed.
    /// </summary>
    [Fact]
    public void AFixWhoseRecheckCantReadTheFileShowsItAsUnreadable() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "real.flver");
        WriteFlver(path);
        var original = File.ReadAllBytes(path);
        var messages = new List<string>();
        var window = Window(new FlverResultSource(), new RecheckFailsFixSource(path));
        window.ShowMessage = messages.Add;
        window.CrashLog = new RecordingLog();
        await window.CheckAsync(new[] { path });
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Answer(window, dialog => Invoke(dialog.FixButtonControl));
        await window.FixSelectedAsync();
        Assert.NotEqual(original, File.ReadAllBytes(path));
        var rows = window.Rows.Items.Where(r => string.Equals(r.Group.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.DoesNotContain(rows, r => r.Row.Result?.CheckId == "winding");
        Assert.Contains(rows, r => r.Row.ReadError == "the fixed file is held by another program");
        Assert.Equal("1 file(s) fixed, 0 not fixed; originals in _backup next to each file", window.StatusText);
        Assert.Empty(messages);
    });

    /// <summary>The recording fix source, but each fix set aside another program's version beside its file.</summary>
    sealed class SetAsideFixSource : IFixSource
    {
        readonly RecordingFixSource inner = new();

        public Task<IReadOnlyList<FileFixReport>> PreviewAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
            inner.PreviewAsync(requests, options, progress, token);

        public async Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token) =>
            (await inner.FixAsync(requests, options, progress, token)).Select(r => r with { SetAside = r.Path + ".1a2b3c4d.ercc-old" }).ToList();
    }

    /// <summary>A file whose fix set aside another program's version is named in a message (2026-11-23 review, bug N).</summary>
    [Fact]
    public void AVersionSetAsideDuringAFixIsNamed() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "real.flver");
        WriteFlver(path);
        var messages = new List<string>();
        var window = Window(new FlverResultSource(), new SetAsideFixSource());
        window.ShowMessage = messages.Add;
        window.CrashLog = new RecordingLog();
        await window.CheckAsync(new[] { path });
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Answer(window, dialog => Invoke(dialog.FixButtonControl));
        await window.FixSelectedAsync();
        Assert.Equal("Another program saved these files while they were being fixed. The fix went in, and the version that program saved was kept beside each file:\nreal.flver: real.flver.1a2b3c4d.ercc-old",
            Assert.Single(messages));
    });

    [Fact]
    public void FixSelectedFixesTheTickedFilesWithBackupsAndShowsTheCheckAfter() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "real.flver");
        WriteFlver(path);
        var original = File.ReadAllBytes(path);
        var window = Window(new FlverResultSource());
        await window.CheckAsync(new[] { path });
        Assert.Contains(window.Rows.Items, r => r.Row.Result is { CheckId: "winding", Verdict: Verdict.Fail });
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        List<string>? willFix = null;
        Answer(window, dialog =>
        {
            willFix = dialog.WillBeFixedLines.ToList();
            Invoke(dialog.FixButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.Equal("real.flver", willFix![0]);
        Assert.NotEqual(original, File.ReadAllBytes(path));
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(samples.Folder, "_backup"), "real.flver", SearchOption.AllDirectories));
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.Equal(Verdict.Pass, window.Rows.Items.Single(r => r.Row.Result?.CheckId == "winding").Row.Result!.Verdict);
        Assert.Equal("1 file(s) fixed, 0 not fixed; originals in _backup next to each file", window.StatusText);
        Assert.Equal(0, window.Rows.TickedCount);
    });

    [Fact]
    public void CancelInTheDialogChangesNothing() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "real.flver");
        WriteFlver(path);
        var original = File.ReadAllBytes(path);
        var window = Window(new FlverResultSource());
        await window.CheckAsync(new[] { path });
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Answer(window, dialog => Invoke(dialog.CancelButtonControl));
        await window.FixSelectedAsync();
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(Directory.Exists(Path.Combine(samples.Folder, "_backup")));
        Assert.Equal("Fix cancelled; nothing was changed.", window.StatusText);
        // The ticks stay, so the user can change them and try again.
        Assert.True(window.Rows.TickedCount > 0);
    });

    [Fact]
    public void RefusedFilesShowAsWontBeFixedAndInTheMessageAfter() => Sta.Run(async () =>
    {
        string locked = Path.Combine(samples.Folder, "locked.flver"), changed = Path.Combine(samples.Folder, "changed.flver");
        WriteFlver(locked);
        WriteFlver(changed);
        var window = Window(new FlverResultSource());
        await window.CheckAsync(new[] { locked, changed });
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        WriteFlver(changed, reverse: false);
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        string? message = null;
        window.ShowMessage = text => message = text;
        List<string>? wont = null;
        Answer(window, dialog =>
        {
            wont = dialog.WontBeFixedLines.ToList();
            Assert.Equal("Fix 0 file(s)", dialog.FixButtonControl.Content);
            Invoke(dialog.CancelButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.Equal(new[] { "changed.flver: the file changed since it was checked", "locked.flver: the file is read-only" }, wont!.OrderBy(l => l));
        Assert.Null(message);
    });

    [Fact]
    public void AFileRefusedOnlyAtFixTimeIsInTheMessage() => Sta.Run(async () =>
    {
        string path = Path.Combine(samples.Folder, "real.flver");
        WriteFlver(path);
        var window = Window(new FlverResultSource());
        await window.CheckAsync(new[] { path });
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        string? message = null;
        window.ShowMessage = text => message = text;
        // The file turns read-only while the dialog is open.
        Answer(window, dialog =>
        {
            File.SetAttributes(path, FileAttributes.ReadOnly);
            Invoke(dialog.FixButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.Equal("These files weren't fixed:\nreal.flver: the file is read-only", message);
        Assert.Equal("0 file(s) fixed, 1 not fixed; originals in _backup next to each file", window.StatusText);
    });

    // ---- Every kind of row, and a long list ----

    [Fact]
    public void OnlyTickableResultsReachThePreview() => Sta.Run(async () =>
    {
        var outcomes = Samples.Hashed(Samples.WithAFileWithNoMeshes());
        var fixes = new RecordingFixSource();
        var window = Window(new FixedSource(outcomes), fixes);
        await window.CheckAsync(samples.Files(outcomes));
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        Answer(window, dialog => Invoke(dialog.CancelButtonControl));
        await window.FixSelectedAsync();
        // The unreadable file and the file with no meshes have no tickable row; Info rows aren't ticked.
        var previewed = Assert.Single(fixes.Previews);
        Assert.Equal(new[] { "sample_body.flver", "sample_cape.flver" }, previewed.Select(r => Path.GetFileName(r.Path)));
        Assert.All(previewed.SelectMany(r => r.Chosen), c => Assert.NotNull(FixRegistry.For(c.CheckId)));
        Assert.Contains((1, "winding"), previewed[0].Chosen);
    });

    [Fact]
    public void ALongPreviewScrollsInTheDialogAndTheListKeepsEveryFileOpenAfter() => Sta.Run(async () =>
    {
        // Every third file at a FLVER version the game's own files don't have, so the dialog's version part is long too.
        var outcomes = Samples.Hashed(Samples.ManyOutcomes(30)).Select((o, i) => i % 3 == 1 ? o with { Version = 0x20010 } : o).ToList();
        var fixes = new RecordingFixSource();
        var window = Window(new FixedSource(outcomes), fixes);
        await window.CheckAsync(samples.Files(outcomes));
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        double? scrollable = null, height = null;
        int versionBoxes = 0;
        Answer(window, dialog =>
        {
            versionBoxes = dialog.VersionBoxes.Count;
            scrollable = dialog.Scroller.ScrollableHeight;
            height = dialog.ActualHeight;
            Invoke(dialog.FixButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.True(scrollable > 0, "the dialog's list scrolls");
        Assert.Equal(30, versionBoxes);
        Assert.True(height <= SystemParameters.WorkArea.Height * 0.8 + 1, $"dialog {height} high");
        Assert.All(window.Rows.Groups, g => Assert.True(g.IsExpanded, g.File));
    });

    // ---- Opt-in: the game's own parts ----

    [PartsFact]
    public void ThePreviewOfEveryVanillaPartListsEveryTickedFileAndWritesNothing() => Sta.Run(async () =>
    {
        string parts = Environment.GetEnvironmentVariable("ERCC_PARTS")!;
        static Dictionary<string, (long, DateTime)> Stamps(string folder) =>
            Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
                .ToDictionary(p => p, p => File.Exists(p) ? (new FileInfo(p).Length, File.GetLastWriteTimeUtc(p)) : (-1L, Directory.GetLastWriteTimeUtc(p)));
        var before = Stamps(parts);
        var window = Window(new FlverResultSource());
        await window.CheckAsync(new[] { parts });
        Invoke(window.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        var ticked = window.Rows.TickedResults.Select(r => r.File).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? listed = null;
        Answer(window, dialog =>
        {
            // A file's own line starts unindented, a refused file's is "name: reason"; Inconclusive boxes start with the name.
            static string Name(string line) => line.Split(':')[0].Trim();
            listed = dialog.WillBeFixedLines.Concat(dialog.WontBeFixedLines).Where(l => !l.StartsWith(' ')).Select(Name)
                .Concat(dialog.InconclusiveBoxes.Select(b => FixDialog.Label(b).Split("  ")[0]))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Invoke(dialog.CancelButtonControl);
        });
        await window.FixSelectedAsync();
        Assert.True(ticked.Count > 1000, $"{ticked.Count} files ticked");
        Assert.Equal(ticked.OrderBy(f => f), listed!.OrderBy(f => f));
        Assert.Equal(before, Stamps(parts));
    });
}

/// <summary>Runs only when ERCC_PARTS names the folder of the game's unpacked parts.</summary>
public sealed class PartsFactAttribute : FactAttribute
{
    public PartsFactAttribute()
    {
        if (!Directory.Exists(Environment.GetEnvironmentVariable("ERCC_PARTS") ?? ""))
            Skip = "set ERCC_PARTS (unpacked vanilla parts)";
    }
}

/// <summary>A fix source that records what it was asked and answers as if every file would change and was fixed.</summary>
sealed class RecordingFixSource : IFixSource
{
    public List<IReadOnlyList<FixRequest>> Previews { get; } = new();

    public List<IReadOnlyList<FixRequest>> Fixes { get; } = new();

    static FileFixReport Report(FixRequest r, FileFixStatus status) => new(r.Path, status, null, null,
        r.Chosen.Select(c => new MeshFixOutcome(c.CheckId, c.Mesh, FixStatus.Changed, $"{c.CheckId}.fix_reversed",
            new Dictionary<string, double> { ["face_sets"] = 1, ["triangles"] = 2, ["vertices"] = 3, ["kept"] = 0, ["second"] = 0, ["second_left"] = 0 })).ToList(),
        status == FileFixStatus.Written ? Path.Combine(Path.GetDirectoryName(r.Path)!, "_backup", "x", Path.GetFileName(r.Path)) : null,
        null, Array.Empty<string>());

    public Task<IReadOnlyList<FileFixReport>> PreviewAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token)
    {
        Previews.Add(requests);
        return Task.FromResult<IReadOnlyList<FileFixReport>>(requests.Select(r => Report(r, FileFixStatus.WouldWrite)).ToList());
    }

    public Task<IReadOnlyList<FileFixReport>> FixAsync(IReadOnlyList<FixRequest> requests, FixOptions options, IProgress<int> progress, CancellationToken token)
    {
        Fixes.Add(requests);
        return Task.FromResult<IReadOnlyList<FileFixReport>>(requests.Select(r => Report(r, FileFixStatus.Written)).ToList());
    }
}
