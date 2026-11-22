using System.Runtime.InteropServices;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Lets go of UI Automation's references to this process's elements, so a leak test checks only the app's own.
/// </summary>
/// <remarks>
/// WPF gives UI Automation a provider for each element it is asked about and never disconnects them, so while a UI
/// Automation client holds one (a screen reader, a testing tool), the element and its window stay alive after the window
/// closes (dotnet/wpf issue 11337). A heap dump showed such holds on a closed Settings window after the screen tests
/// (task_db030b33). Clients connect again when they next ask.
/// </remarks>
static class AutomationHolds
{
    [DllImport("UIAutomationCore.dll")]
    static extern int UiaDisconnectAllProviders();

    public static void Release() => Assert.Equal(0, UiaDisconnectAllProviders());
}
