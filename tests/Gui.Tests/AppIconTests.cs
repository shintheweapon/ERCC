using System.IO;
using ERConventionChecker.Tests;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The app icon: the built window app carries an icon of every size Windows asks for, from 16 to 256 pixels. A window
/// with no icon of its own takes the exe's (WPF's Window.UpdateIcon), so this covers the title bars and the taskbar.
/// The sizes are written here and read back through Windows' own resource functions, not from the .ico file. No window.
/// </summary>
public sealed class AppIconTests
{
    static readonly int[] Sizes = { 16, 24, 32, 48, 64, 128, 256 };

    [Fact]
    public void TheWindowAppHasTheIconAtEverySize() =>
        Assert.Equal(Sizes, IconResource.Sizes(Path.Combine(AppContext.BaseDirectory, "ERConventionChecker.exe")).Order());
}
