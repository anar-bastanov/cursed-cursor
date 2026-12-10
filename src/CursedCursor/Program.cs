using System.ComponentModel;
using System.Diagnostics;
using CursedCursor.Core;
using CursedCursor.Native;
using CursedCursor.Shell;
using CursedCursor.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace CursedCursor;

public static class Program
{
    // Per-session ("Local\") so every signed-in user can run their own copy. The GUID makes the name collision-proof.
    private const string MutexName = @"Local\CursedCursor-{6F1C2B8E-4D7A-4E59-9C3B-2A8F5D61E0B4}";

    [STAThread]
    private static int Main(string[] args)
    {
        var options = CommandLine.Parse(args);

        // "Restart as administrator": the old instance is still shutting down, give it a moment.
        if (options.WaitForProcessId is int pid) WaitForExit(pid);

        using var mutex = new Mutex(initiallyOwned: false, MutexName);
        if (!TryAcquire(mutex))
        {
            // Already running. Launched by hand → bring up the running copy's settings. Duplicate sign-in launch → stay quiet.
            if (!options.Background) ForwardToRunningInstance();
            return 0;
        }

        try
        {
            if (AppAssets.MissingFiles() is { Count: > 0 } missing)
            {
                ShowMissingFiles(missing);
                return 1;
            }

            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App(options); // becomes Application.Current, which keeps it alive
            });
        }
        finally
        {
            mutex.ReleaseMutex();
        }
        return 0;
    }

    /// <summary>
    /// The app's folder is incomplete (an interrupted download or unzip, or files deleted). Starting anyway would
    /// leave it without its tray icon, so it says what's missing, offers the download page, and stops.
    /// </summary>
    private static unsafe void ShowMissingFiles(List<string> missing)
    {
        const int MaxListed = 5;
        var list = string.Join(Environment.NewLine, missing.Take(MaxListed));
        if (missing.Count > MaxListed) list += $"{Environment.NewLine}and {missing.Count - MaxListed} more";

        const string Title = "Cursed Cursor";
        const string Instruction = "Some of Cursed Cursor's files are missing";
        const string OpenText = "Open download page";
        const int OpenButton = 100;
        string content = $"""
            It can't start without them:

            {list}

            Download Cursed Cursor again and replace the whole folder.
            """;

        int pressed = 0;
        int result;
        fixed (char* title = Title, instruction = Instruction, text = content, openText = OpenText)
        {
            var open = new TASKDIALOG_BUTTON { nButtonID = OpenButton, pszButtonText = openText };
            var config = new TASKDIALOGCONFIG
            {
                cbSize = (uint)sizeof(TASKDIALOGCONFIG),
                dwCommonButtons = Win32.TDCBF_CLOSE_BUTTON,
                pszWindowTitle = title,
                hMainIcon = Win32.TD_ERROR_ICON,
                pszMainInstruction = instruction,
                pszContent = text,
                cButtons = 1,
                pButtons = &open,
                nDefaultButton = OpenButton,
            };
            try
            {
                result = Win32.TaskDialogIndirect(&config, &pressed, null, null);
            }
            catch (EntryPointNotFoundException)
            {
                result = -1; // no Common Controls 6 after all
            }
        }

        if (result < 0)
        {
            // The plain message box can't have a button of our own, so it gives the address to type in instead.
            Win32.MessageBoxW(0, $"{Instruction}.{Environment.NewLine}{Environment.NewLine}{content}{Environment.NewLine}{AppInfo.LatestReleaseUrl}",
                Title, Win32.MB_ICONERROR);
        }
        else if (pressed == OpenButton)
        {
            Launch.Open(AppInfo.LatestReleaseUrl);
        }
    }

    private static bool TryAcquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            return true; // the previous instance crashed; the mutex is ours now
        }
    }

    private static void WaitForExit(int pid)
    {
        try
        {
            using var old = Process.GetProcessById(pid);
            if (old.ProcessName.Equals(Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase))
                old.WaitForExit(10_000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // already gone (or gone while we looked at it)
        }
    }

    private static void ForwardToRunningInstance()
    {
        // The running copy may have only just started (a double-click that launched it twice), with its window not
        // made yet, so give it a few seconds.
        for (int attempt = 0; attempt < 30; attempt++)
        {
            nint hwnd = Win32.FindWindowW(TrayHost.ClassName, null);
            if (hwnd != 0)
            {
                Win32.PostMessageW(hwnd, Win32.RegisterWindowMessageW(TrayHost.ShowSettingsMessageName), 0, 0);
                return;
            }
            Thread.Sleep(100);
        }
    }
}
