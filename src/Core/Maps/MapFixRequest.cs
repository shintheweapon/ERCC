using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Core.Maps;

/// <summary>Which file a fix trusts when a DDS and its source image differ.</summary>
public enum MapSourceChoice
{
    /// <summary>Not chosen yet: a pair that differs is refused, with how it differs.</summary>
    Ask,
    /// <summary>The source image: it is fixed by its own reading, and the DDS rebuilt from it.</summary>
    Source,
    /// <summary>The DDS: it is fixed alone, and the image left untouched.</summary>
    Dds,
}

/// <summary>A DDS's source image: its path, the hash of the bytes its check saw, its rows, and the fixes chosen on them.</summary>
public sealed record MapFixSource(string Path, string ContentHash, IReadOnlyList<CheckResult> Results, IReadOnlyList<string> Chosen);

/// <summary>
/// A map to fix: a DDS, or an image named directly. <see cref="Results"/> are its check's rows and
/// <see cref="Chosen"/> the check ids chosen (<see cref="MapFixChoice"/>).
/// </summary>
public sealed record MapFixRequest(string Path, string ContentHash, IReadOnlyList<CheckResult> Results, IReadOnlyList<string> Chosen)
{
    /// <summary>The DDS's source image, or null.</summary>
    public MapFixSource? Source { get; init; }

    /// <summary>Which file to trust when the DDS and its source differ; read only when a source is given.</summary>
    public MapSourceChoice Use { get; init; }

    /// <summary>The user's yes to fixing a DDS by itself (the DDS warning), when no source is given.</summary>
    public bool DdsOnly { get; init; }

    /// <summary>The user's yes to fixing a map that doesn't look like a normal map.</summary>
    public bool ConfirmNotNormal { get; init; }

    /// <summary>The user's yes to layout fixes (every one asks first); needed for a trusted image's own layout fix.</summary>
    public bool ConfirmLayout { get; init; }

    /// <summary>The user's yes to writing a 16-bit RGB image back as RGBA (texconv has no 16-bit RGB format).</summary>
    public bool AcceptAlpha { get; init; }
}
