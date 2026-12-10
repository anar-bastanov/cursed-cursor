namespace CursedCursor.Core;

/// <summary>
/// Parsed command-line options. Order doesn't matter, matching is case-insensitive, and anything unknown or
/// malformed is ignored, so a hand-made shortcut with odd arguments just starts the app normally.
///
///   --background            started at sign-in: stay quiet in the tray, no greeting
///   --settings              open the settings window
///   --wait-for-exit &lt;pid&gt;   used by "Restart as administrator": wait for the old instance to quit first
///   --trace                 log edge decisions to trace.log (diagnostics)
/// </summary>
public sealed record CommandLine(bool Background, bool OpenSettings, int? WaitForProcessId, bool Trace)
{
    public const string BackgroundArg = "--background";
    public const string SettingsArg = "--settings";
    public const string WaitForExitArg = "--wait-for-exit";
    public const string TraceArg = "--trace";

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        bool background = false, settings = false, trace = false;
        int? waitFor = null;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case BackgroundArg: background = true; break;
                case SettingsArg: settings = true; break;
                case TraceArg: trace = true; break;
                case WaitForExitArg:
                    if (i + 1 < args.Count && int.TryParse(args[i + 1], out int pid) && pid > 0)
                    {
                        waitFor = pid;
                        i++;
                    }
                    break;
            }
        }

        // An explicit request for the window wins over "start quietly".
        if (settings) background = false;
        return new CommandLine(background, settings, waitFor, trace);
    }
}
