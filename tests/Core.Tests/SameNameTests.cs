using System.Globalization;
using System.Text.Json;
using ERConventionChecker.Cli;
using ERConventionChecker.Core.Input;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// Files with the same name from different folders, given in one run (finding 2 of the 2026-11-23 code review): every
/// one is found and checked, the same file given twice is found once, and ercc names each same-named file with its
/// folder. Before the fix, only the first in sorted order was kept, also for files given one by one.
/// </summary>
public sealed class SameNameTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ercc_samename_{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }

    string Sub(string name) => Path.Combine(folder, name);

    /// <summary>The small FLVER2 on disk; reversed, its winding fails (and its bytes differ from the plain one).</summary>
    string Flver(string relative, bool reverse = false)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var flver = ReadingTests.SmallFlver();
        if (reverse)
            flver.Meshes[0].FaceSets[0].Indices = new List<int> { 0, 2, 1 };
        flver.Write(path);
        return path;
    }

    string Write(string relative, byte[] bytes)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = CliApp.Run(args, output, error, CultureInfo.GetCultureInfo("en-GB"), new AppSettings());
        return (code, output.ToString(), error.ToString());
    }

    static List<string> Lines(string text) => text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    // ---- Finding the files ----

    [Fact]
    public void TwoFlverFilesSharingANameAreBothFound()
    {
        string a = Flver(@"a\X.flver"), b = Flver(@"b\X.flver", reverse: true);
        Assert.Equal(new[] { a, b }, FileDiscovery.FlverFiles(new[] { folder }));
        Assert.Equal(new[] { a, b }, FileDiscovery.FlverFiles(new[] { Sub("b"), Sub("a") }));
        Assert.Equal(new[] { a, b }, FileDiscovery.FlverFiles(new[] { b, a }));
    }

    [Fact]
    public void TwoImagesSharingANameAreBothFound()
    {
        string a = Write(@"a\Same_n.png", new byte[] { 1 }), b = Write(@"b\Same_n.png", new byte[] { 2 });
        Assert.Equal(new[] { a, b }, FileDiscovery.NormalMapImages(new[] { folder }));
        Assert.Equal(new[] { a, b }, FileDiscovery.NormalMapImages(new[] { b, a }));
    }

    [Fact]
    public void OneFileGivenOnItsOwnAndInItsFolderIsFoundOnce()
    {
        string a = Flver(@"a\X.flver");
        string roundabout = Path.Combine(folder, "a", "..", "a", "X.flver");
        var found = FileDiscovery.FlverFiles(new[] { a, Sub("a"), a.ToUpperInvariant(), roundabout });
        Assert.Equal(a, Assert.Single(found), StringComparer.OrdinalIgnoreCase);
    }

    // ---- Labels ----

    [Fact]
    public void ALabelAddsTheFolderOnlyWhereANameIsShared()
    {
        string a = Path.Combine(folder, "a", "X.flver"), b = Path.Combine(folder, "b", "x.flver"), y = Path.Combine(folder, "a", "Y.flver");
        var english = FileLabels.For(new[] { a, b, y }, Text.English);
        Assert.Equal($"X.flver ({Sub("a")})", english[a]);
        Assert.Equal($"x.flver ({Sub("b")})", english[b]);
        Assert.Equal("Y.flver", english[y]);
        var chinese = FileLabels.For(new[] { a, b }, Text.Chinese);
        Assert.Equal($"X.flver（{Sub("a")}）", chinese[a]);
        Assert.Equal("Y.flver", FileLabels.Of(english, y));
        Assert.Equal("Z.flver", FileLabels.Of(english, Path.Combine(folder, "Z.flver")));
    }

    // ---- ercc ----

    [Fact]
    public void CheckNamesTwoSameNamedFilesByTheirFolders()
    {
        string a = Flver(@"a\X.flver"), b = Flver(@"b\X.flver", reverse: true);
        string[] labels = { $"X.flver ({Sub("a")})", $"X.flver ({Sub("b")})" };
        foreach (var args in new[] { new[] { "check", a, b }, new[] { "check", folder } })
        {
            var (code, output, err) = Run(args);
            Assert.True(code == CliApp.Found, output + err);
            var lines = Lines(output);
            Assert.All(labels, label => Assert.Contains(label, lines));
            Assert.DoesNotContain("X.flver", lines);

            var json = Run(args.Append("--json").ToArray());
            using var doc = JsonDocument.Parse(json.Out);
            Assert.Equal(labels, doc.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("file").GetString()));
        }
    }

    [Fact]
    public void AUniqueNameKeepsItsBareName()
    {
        string a = Flver(@"a\X.flver"), y = Flver(@"b\Y.flver");
        var (_, output, _) = Run("check", a, y);
        var lines = Lines(output);
        Assert.Contains("X.flver", lines);
        Assert.Contains("Y.flver", lines);
        using var doc = JsonDocument.Parse(Run("check", a, y, "--json").Out);
        Assert.Equal(new[] { "X.flver", "Y.flver" }, doc.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("file").GetString()));
    }

    [Fact]
    public void FixNamesTwoSameNamedFilesByTheirFolders()
    {
        Flver(@"a\X.flver", reverse: true);
        Flver(@"b\X.flver", reverse: true);
        var (_, output, err) = Run("fix", folder, "--dry-run");
        var lines = Lines(output);
        Assert.True(lines.Contains($"X.flver ({Sub("a")})") && lines.Contains($"X.flver ({Sub("b")})"), output + err);
        Assert.Contains("2 file(s): 2 would be fixed, 0 with nothing to change, 0 would not be fixed", output);
    }
}
