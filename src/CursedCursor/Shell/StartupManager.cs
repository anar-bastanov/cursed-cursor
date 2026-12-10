using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text;
using CursedCursor.Core;
using Microsoft.Win32;

namespace CursedCursor.Shell;

public enum StartupMode { Off, Normal, Elevated }

/// <summary>"Start with Windows" as seen by this copy of the app.</summary>
/// <param name="Mode">What it's set to for this copy. Off when it starts another copy.</param>
/// <param name="OtherCopy">The exe it starts instead of this one, if any.</param>
/// <param name="OtherCopyElevated">That exe starts as administrator, so changing the setting needs administrator rights.</param>
/// <param name="OtherCopyMissing">That exe no longer exists (only possible when it starts as administrator: anything else
/// is pointed at this copy right away).</param>
public readonly record struct StartupState(
    StartupMode Mode, string? OtherCopy = null, bool OtherCopyElevated = false, bool OtherCopyMissing = false);

/// <summary>
/// "Start with Windows".
/// Normal: the per-user Run key, the same mechanism Task Manager's "Startup apps" lists and can disable.
/// Elevated: a Task Scheduler logon task with highest privileges, the only way to start elevated at sign-in
/// without a UAC prompt every time. Creating or deleting that task needs admin rights, so when we aren't
/// elevated schtasks.exe itself is run through UAC.
/// Every copy of the app (another version, another build, a moved folder) shares the same entry, which starts one
/// exe. Each copy shows it as on only if that exe is itself, and an entry left behind by a copy that was moved or
/// deleted is taken over by the next copy that runs.
/// </summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "CursedCursor";
    // Task names are machine-wide, so each user gets their own; otherwise a second user enabling this would
    // overwrite the first user's task. (Backslashes mean folders in Task Scheduler, so no DOMAIN\ prefix.)
    private static readonly string TaskName = $"Cursed Cursor (administrator, {Environment.UserName})";
    // The exe the task starts, recorded when we create it: schtasks.exe can only report it in the console's code
    // page, which garbles paths with characters outside it.
    private const string AppKey = @"Software\CursedCursor";
    private const string TaskExeValue = "StartupTaskExe";

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "CursedCursor.exe");
    public static bool IsElevated => Environment.IsPrivilegedProcess;

    private static string RunCommand => $"\"{ExePath}\" {CommandLine.BackgroundArg}";

    /// <summary>
    /// Reads the actual state from the system, first pointing an entry left behind by a moved or deleted copy at
    /// this one. Slow-ish (starts schtasks.exe): call off the UI thread.
    /// </summary>
    public static StartupState DetectAndRepair()
    {
        try
        {
            if (TaskExists())
            {
                string? exe = RecordedTaskExe();
                if (exe == null || IsThisExe(exe)) return new(StartupMode.Elevated);
                if (File.Exists(exe)) return new(StartupMode.Off, exe, OtherCopyElevated: true);
                if (!IsElevated) return new(StartupMode.Off, exe, OtherCopyElevated: true, OtherCopyMissing: true);
                // Elevated already, so no UAC prompt; this runs on a pool thread, so blocking is fine.
                return CreateTaskAsync().GetAwaiter().GetResult() == null
                    ? new(StartupMode.Elevated)
                    : new(StartupMode.Off, exe, OtherCopyElevated: true, OtherCopyMissing: true);
            }

            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(ValueName) is not string command || IsDisabledInTaskManager()) return new(StartupMode.Off);
            string runExe = ExeOf(command);
            if (IsThisExe(runExe)) return new(StartupMode.Normal);
            if (File.Exists(runExe)) return new(StartupMode.Off, runExe);
            key.SetValue(ValueName, RunCommand);
            return new(StartupMode.Normal);
        }
        catch (Exception ex)
        {
            App.ReportError(ex);
            return new(StartupMode.Off);
        }
    }

    private static bool IsThisExe(string path)
    {
        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>The exe in a Run command, like "C:\Apps\CursedCursor.exe" --background.</summary>
    private static string ExeOf(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 0 ? command[1..end] : command[1..];
        }
        int space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    private static bool TaskExists() => RunSchtasks($"/Query /TN \"{TaskName}\"") == 0;

    private static string? RecordedTaskExe()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AppKey);
        return key?.GetValue(TaskExeValue) as string;
    }

    private static void RecordTaskExe(string? exe)
    {
        if (exe != null)
        {
            using var key = Registry.CurrentUser.CreateSubKey(AppKey, writable: true);
            key.SetValue(TaskExeValue, exe);
            return;
        }
        using (var key = Registry.CurrentUser.OpenSubKey(AppKey, writable: true))
            key?.DeleteValue(TaskExeValue, throwOnMissingValue: false);
        using (var key = Registry.CurrentUser.OpenSubKey(AppKey))
            if (key is { ValueCount: 0, SubKeyCount: 0 }) Registry.CurrentUser.DeleteSubKey(AppKey, throwOnMissingSubKey: false);
    }

    /// <returns>null on success, otherwise a message for the user.</returns>
    public static async Task<string?> ApplyAsync(StartupMode mode)
    {
        try
        {
            bool hasTask = await Task.Run(TaskExists);
            bool ours = hasTask && (RecordedTaskExe() is not { } exe || IsThisExe(exe));

            // Task changes first: they may need a UAC prompt the user can decline, and then nothing else should change.
            if (mode == StartupMode.Elevated && !ours)
            {
                if (await CreateTaskAsync() is { } error) return error;
            }
            else if (mode != StartupMode.Elevated && hasTask)
            {
                if (await RunSchtasksMaybeElevatedAsync($"/Delete /TN \"{TaskName}\" /F") is { } error) return error;
                RecordTaskExe(null);
            }

            using (var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true))
            {
                if (mode == StartupMode.Normal) key.SetValue(ValueName, RunCommand);
                else key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            // Turning it on here should win over an earlier "Disabled" in Task Manager.
            using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true))
                approved?.DeleteValue(ValueName, throwOnMissingValue: false);

            return null;
        }
        catch (Exception ex)
        {
            App.ReportError(ex);
            return "Something went wrong while changing the startup setting.";
        }
    }

    /// <summary>Task Manager → Startup apps → Disable stores a flag here instead of removing the Run entry.</summary>
    private static bool IsDisabledInTaskManager()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return key?.GetValue(ValueName) is byte[] { Length: > 0 } data && (data[0] & 1) != 0;
    }

    private static async Task<string?> CreateTaskAsync()
    {
        string user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        // The XML sets things a plain "schtasks /Create" can't: no 72-hour time limit, runs on battery,
        // normal process priority (the default 7 is below normal).
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starts Cursed Cursor as administrator when you sign in.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(ExePath)}</Command>
                  <Arguments>{CommandLine.BackgroundArg}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;

        string file = Path.Combine(Path.GetTempPath(), $"CursedCursor-{Guid.NewGuid():N}.xml");
        try
        {
            await File.WriteAllTextAsync(file, xml, Encoding.Unicode);
            var error = await RunSchtasksMaybeElevatedAsync($"/Create /TN \"{TaskName}\" /XML \"{file}\" /F");
            if (error == null) RecordTaskExe(ExePath);
            return error;
        }
        finally
        {
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<string?> RunSchtasksMaybeElevatedAsync(string args)
    {
        if (IsElevated)
            return await Task.Run(() => RunSchtasks(args)) == 0 ? null : "Windows couldn't update the scheduled task.";

        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) return "Windows couldn't update the scheduled task.";
            await p.WaitForExitAsync();
            return p.ExitCode == 0 ? null : "Windows couldn't update the scheduled task.";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            return "Administrator permission is needed for this option.";
        }
    }

    private static int RunSchtasks(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p == null) return -1;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(15_000);
            return p.ExitCode;
        }
        catch (Win32Exception)
        {
            return -1;
        }
    }

    /// <summary>Relaunch this app elevated. Returns false if the user declined UAC.</summary>
    /// <param name="openSettings">Reopen the settings window (it was open). Otherwise it starts like a manual launch,
    /// whose popup confirms it's now running as administrator.</param>
    /// <param name="trace">Keep tracing, which only the command line can turn on.</param>
    public static bool RestartElevated(bool openSettings, bool trace)
    {
        try
        {
            var args = $"{CommandLine.WaitForExitArg} {Environment.ProcessId}";
            if (openSettings) args += " " + CommandLine.SettingsArg;
            if (trace) args += " " + CommandLine.TraceArg;
            Process.Start(new ProcessStartInfo(ExePath, args) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
