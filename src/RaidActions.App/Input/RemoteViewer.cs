using System.Diagnostics;

namespace RaidActions.App.Input;

/// <summary>
/// A remote viewer on the console session (Ehsan 2026-12-09: "make the bot detect remote desktop"). Chrome Remote Desktop runs
/// <c>remoting_desktop.exe</c> only while someone is connected; meanwhile the viewer and the bot share one mouse: 2026-12-09 06:42 to 11:00 the bot's
/// cursor moves were refused ("Could not move the cursor to the point") or knocked off target, and turns ended on errors. While it is connected the
/// bot yields to the person's input (even with --no-yield) and a refused cursor move waits and tries again instead of failing the step.
/// </summary>
public static class RemoteViewer
{
    private static readonly string[] Processes = ["remoting_desktop"];
    private static DateTime _checkedUtc;
    private static bool _connected;

    /// <summary>True while a remote viewer is connected (checked at most every 5 s).</summary>
    public static bool Connected()
    {
        var now = DateTime.UtcNow;
        if (now - _checkedUtc < TimeSpan.FromSeconds(5)) return _connected;
        _checkedUtc = now;
        try { _connected = Processes.Any(p => Process.GetProcessesByName(p).Length > 0); }
        catch (InvalidOperationException) { _connected = false; }
        return _connected;
    }

    /// <summary>Minutes the bot waits after the person's last input while a viewer is connected.</summary>
    public const int YieldMinutes = 1;
}
