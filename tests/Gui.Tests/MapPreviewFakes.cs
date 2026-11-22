using System.IO;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The lit preview's stand-in reader (phase 5c part 5), for <see cref="MapPreviewWindowTests"/> and the look, screenshot,
/// leak and real-mouse tests: it records each read, answers at once, or holds each read until the test lets it go.
/// </summary>
internal sealed class FakePreviews : IMapPreviewSource
{
    public List<(string Path, string? Fix)> Calls { get; } = new();

    public bool Hold { get; set; }

    public Queue<(string Path, TaskCompletionSource<MapPreview> Read)> Held { get; } = new();

    public Func<string, string?, MapPreview> Answer { get; set; } = (_, fix) => Picture(fix);

    public Task<MapPreview> ReadAsync(string path, string? fixOutcome)
    {
        Calls.Add((path, fixOutcome));
        if (!Hold)
            return Task.FromResult(Answer(path, fixOutcome));
        var read = new TaskCompletionSource<MapPreview>(TaskCreationOptions.RunContinuationsAsynchronously);
        Held.Enqueue((path, read));
        return read.Task;
    }

    /// <summary>
    /// Commit A's bump as a read, for pictures to judge (screenshots): with a fix, the bump green-inverted before it and
    /// the bump after; without, the bump as it is. The hash the sample outcomes carry.
    /// </summary>
    public static MapPreview Bump(string? fix)
    {
        const int side = 160;
        var bump = MapShading.Bump(side);
        var inverted = new MapPixels(side, side, bump.Red, bump.Green.Select(g => (ushort)(65535 - g)).ToArray());
        var lit = MapShading.Light(bump);
        return fix != null ? new("sample", side, side, MapShading.Light(inverted), lit, null, null) : new("sample", side, side, lit, null, null, null);
    }

    /// <summary>A 4 x 4 map read with the hash the sample outcomes carry; its pixels all <paramref name="grey"/>, and 200 after a fix.</summary>
    public static MapPreview Picture(string? fix, string hash = "sample", byte grey = 100) =>
        new(hash, 4, 4, Enumerable.Repeat(grey, 16).ToArray(), fix != null ? Enumerable.Repeat((byte)200, 16).ToArray() : null, null, null);
}

/// <summary>A check that holds its run until the test lets it go; each run gives new outcome objects, as a real check does.</summary>
sealed class HeldSource(IReadOnlyList<ResultsJson.FileOutcome> outcomes) : IResultSource
{
    public TaskCompletionSource Go { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token)
    {
        Started.TrySetResult();
        await Go.Task;
        return files.Select(f => outcomes.First(o => string.Equals(o.File, Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))
            with { }).ToList();
    }
}

/// <summary>A check that hands each run to the source set last.</summary>
sealed class SwitchedSource(IResultSource first) : IResultSource
{
    public IResultSource Current { get; set; } = first;

    public Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token) =>
        Current.CheckAsync(files, progress, token);
}
