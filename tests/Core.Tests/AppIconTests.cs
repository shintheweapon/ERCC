using Xunit;

namespace ERConventionChecker.Tests;

/// <summary>
/// The app icon: the built ercc.exe carries an icon of every size Windows asks for, from 16 to 256 pixels. The sizes are
/// written here and read back through Windows' own resource functions, not from the .ico file.
/// </summary>
public sealed class AppIconTests
{
    internal static readonly int[] Sizes = { 16, 24, 32, 48, 64, 128, 256 };

    [Fact]
    public void ErccHasTheIconAtEverySize() =>
        Assert.Equal(Sizes, IconResource.Sizes(Path.Combine(AppContext.BaseDirectory, "ercc.exe")).Order());
}
