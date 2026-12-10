using System.ComponentModel;
using System.Diagnostics;
using CursedCursor.Native;

namespace CursedCursor.Shell;

/// <summary>Opens web pages and folders in whatever Windows uses for them.</summary>
internal static class Launch
{
    /// <summary>
    /// Opens <paramref name="target"/> (a web address, or a program with <paramref name="arguments"/>) and lets
    /// what opens come to the front. Windows lets only the app the user is using bring a window to the front, so a
    /// browser that already runs would otherwise just open a tab behind this window. We're that app right after the
    /// user's click, so we pass the permission on (AllowSetForegroundWindow) before launching.
    /// </summary>
    public static void Open(string target, string arguments = "")
    {
        Win32.AllowSetForegroundWindow(Win32.ASFW_ANY);
        try
        {
            Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // No app is set to open web pages, or Windows refused. Windows has usually said so itself already.
            App.ReportError(ex);
        }
    }
}
