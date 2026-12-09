using System.Runtime.InteropServices;
using RaidActions.Game.Window;

namespace RaidActions.App.Input;

/// <summary>
/// The only code that sends input to the game: a left click or a mouse-wheel turn at a point of Raid's client area. Before every
/// event: the game is in front (brought there only when it is not), the point is inside the client area, and the window under the
/// point is Raid's own. Otherwise nothing is sent and the reason is returned.
/// </summary>
public static class MouseInput
{
    /// <summary>When this process last sent input (a click, a wheel turn, the keystroke that brings the game to the front): Auto Play
    /// tells the person's input from its own by it.</summary>
    public static DateTime LastSentUtc { get; private set; } = DateTime.MinValue;

    /// <summary>Brings the game to the front if it is not; the reason it could not, or null.</summary>
    public static string? EnsureForeground(GameWindowInfo w, bool requireFront = false)
    {
        if (!requireFront && BackgroundMode.Enabled) return EnsureBackgroundReady(w);
        if (GetForegroundWindow() == w.Handle && SessionProblem() is null) return null;
        // A session that is away (a Remote Desktop left or arriving): Auto Play waits for it, up to 3 minutes, instead of failing the action (SessionGuard).
        var waits = SessionGuard.Waits;
        if (SessionGuard.WaitActive(TimeSpan.FromMinutes(3)) is { } session) return session;
        // The screen may have changed size while the session was away: a point worked out on the old window is not sent.
        if (SessionGuard.Waits != waits && Game.Window.GameWindow.Find().Window is { } now && (now.Handle != w.Handle || now.Client != w.Client))
            return "The game window changed while the session was away (a Remote Desktop came or went): nothing sent; the next step reads it again.";
        if (GetForegroundWindow() == w.Handle) return null;
        // Each way in turn until Windows confirms the game is in front; a second round after a short pause (another window can take the
        // front for a moment, a notification). Still not in front: refuse.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            foreach (var way in Ways)
            {
                var ok = way(w.Handle);
                LastSentUtc = DateTime.UtcNow;
                if (ok) return null;
            }
            Thread.Sleep(500);
        }
        return "Could not bring the game window to the front.";
    }

    private static readonly BackgroundInput Background = new(Win32Background.Instance);

    /// <summary>Background mode: the game is never brought to the front; only the session is checked (waited for when away) and a minimized window restored without activating.</summary>
    private static string? EnsureBackgroundReady(GameWindowInfo w)
    {
        var waits = SessionGuard.Waits;
        if (SessionProblem() is not null && SessionGuard.WaitActive(TimeSpan.FromMinutes(3)) is { } session) return session;
        if (SessionGuard.Waits != waits && Game.Window.GameWindow.Find().Window is { } now && (now.Handle != w.Handle || now.Client != w.Client))
            return "The game window changed while the session was away (a Remote Desktop came or went): nothing sent; the next step reads it again.";
        return null;
    }

    /// <summary>Runs a background gesture; null result and "sent" when done or refused, false when the normal input must do it (logged once per kind).</summary>
    private static bool TryBackground(Gesture g, GameWindowInfo w, Func<string?> send, out string? result)
    {
        result = null;
        if (!BackgroundMode.UseBackground(g)) return false;
        if (EnsureBackgroundReady(w) is { } notReady) { result = notReady; return true; }
        result = send();
        if (BackgroundMode.IsFallback(result)) { BackgroundMode.SayFallback(g, "the background way could not be used (window minimized or cursor not movable)"); return false; }
        LastSentUtc = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Why no window can come to the front (nothing can receive input): the session is disconnected (a closed Remote Desktop) or locked.
    /// Null when the session has the input desktop.
    /// </summary>
    /// <summary>Windows' connect state of this session (0 active, 4 disconnected); -1 when it cannot be read.</summary>
    public static int SessionState()
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, -1, 8 /* WTSConnectState */, out var buffer, out _)) return -1;
        var state = Marshal.ReadInt32(buffer);
        WTSFreeMemory(buffer);
        return state;
    }

    public static string? SessionProblem()
    {
        if (WTSQuerySessionInformation(IntPtr.Zero, -1 /* this session */, 8 /* WTSConnectState */, out var buffer, out _))
        {
            var state = Marshal.ReadInt32(buffer);
            WTSFreeMemory(buffer);
            if (state != 0 /* WTSActive */)
                return "This Windows session is not active (a disconnected Remote Desktop session, state " + state + "): no window can be "
                    + "brought to the front and no input reaches the game. Reconnect, or hand the session to the console (tscon) instead of disconnecting.";
        }
        var desk = OpenInputDesktop(0, false, 0x0100 /* DESKTOP_SWITCHDESKTOP */);
        if (desk == IntPtr.Zero) return "The screen is locked (the input desktop is not this one): no input reaches the game. Unlock the PC.";
        CloseDesktop(desk);
        return null;
    }

    // The ways to the front, in order: Windows lets a process take the front after it sends input, so an Alt tap comes first; then joining
    // the input of the window in front; then minimizing and restoring the game.
    private static readonly Func<IntPtr, bool>[] Ways = [AfterAltTap, Attached, MinimizeRestore];

    private static bool Confirmed(IntPtr game)
    {
        Thread.Sleep(250);
        return GetForegroundWindow() == game;
    }

    /// <summary>
    /// The game's own "back" key (Esc) to the game in front: only for a screen whose close button is off the window (2026-11-11/12: the summoned champion's
    /// card, its close at y -95 on a 1298x732 window). The reason it was not sent, or null.
    /// </summary>
    /// <summary>
    /// Every mouse button and modifier key let go (2026-11-14 01:04: the game ignored every click for an hour, through a game restart; a button or the
    /// Alt of the bring-to-front tap held down is the likely cause). Harmless when nothing is held.
    /// </summary>
    public static void ReleaseStuck()
    {
        mouse_event(LeftUp, 0, 0, 0, IntPtr.Zero);
        mouse_event(0x0010 /* RIGHTUP */, 0, 0, 0, IntPtr.Zero);
        mouse_event(0x0040 /* MIDDLEUP */, 0, 0, 0, IntPtr.Zero);
        foreach (byte vk in new byte[] { 0x12, 0x11, 0x10, 0x5B, 0x5C, 0xA4, 0xA5, 0xA2, 0xA3, 0xA0, 0xA1 }) keybd_event(vk, 0, KeyUp, IntPtr.Zero);
        LastSentUtc = DateTime.UtcNow;   // Windows counts these as input: the bot's own, not the person's
    }

    /// <summary>A real Esc even in "Use the PC" mode (a focus flick there): for screens that ignore a posted Esc (BankOverlay, 2026-11-26).</summary>
    public static string? SendRealEscape(GameWindowInfo w) =>
        TryBackground(Gesture.Escape, w, () => Background.EscapeFocused(w), out var bg) ? bg : SendEscape(w);

    public static string? SendEscape(GameWindowInfo w)
    {
        if (RaidActions.Autoplay.PauseGate.Check() is { } paused) return paused;
        if (TryBackground(Gesture.Escape, w, () => Background.Escape(w), out var bg)) return bg;
        if (EnsureForeground(w, requireFront: true) is { } why) return why;
        keybd_event(0x1B, 0, 0, IntPtr.Zero);
        Thread.Sleep(60);
        keybd_event(0x1B, 0, KeyUp, IntPtr.Zero);
        LastSentUtc = DateTime.UtcNow;
        return null;
    }

    private static bool AfterAltTap(IntPtr game)
    {
        keybd_event(VkMenu, 0, 0, IntPtr.Zero);
        keybd_event(VkMenu, 0, KeyUp, IntPtr.Zero);
        SetForegroundWindow(game);
        return Confirmed(game);
    }

    private static bool Attached(IntPtr game)
    {
        var fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var me = GetCurrentThreadId();
        var attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        try
        {
            BringWindowToTop(game);
            SetForegroundWindow(game);
        }
        finally
        {
            if (attached) AttachThreadInput(me, fgThread, false);
        }
        return Confirmed(game);
    }

    private static bool MinimizeRestore(IntPtr game)
    {
        ShowWindow(game, 6 /* SW_MINIMIZE */);
        Thread.Sleep(150);
        ShowWindow(game, 9 /* SW_RESTORE */);
        SetForegroundWindow(game);
        return Confirmed(game);
    }

    /// <summary>A left click at client point (x, y). Returns null when sent, else why not (nothing sent).</summary>
    public static string? Click(GameWindowInfo w, float x, float y, Random random)
    {
        if (RaidActions.Autoplay.PauseGate.Check() is { } paused) return paused;
        if (TryBackground(Gesture.Click, w, () => Background.Click(w, x, y, random), out var bg)) return bg;
        if (Prepare(w, x, y) is { } problem) return problem;
        // The press carries the point itself (an absolute move with the button): a press after a bare cursor move was read by the game at the
        // previous click's point (2026-12-09 13:53, Eli1990: the Shop tap at (80,465) opened the chat, the last click having been at (853,32)).
        mouse_event(LeftDown | AtPoint, _nx, _ny, 0, IntPtr.Zero);
        Thread.Sleep(random.Next(45, 80)); // bot round 20: was 45-95 ms
        mouse_event(LeftUp, 0, 0, 0, IntPtr.Zero);
        LastSentUtc = DateTime.UtcNow;
        return null;
    }

    /// <summary>
    /// Mouse-wheel notches at client point (x, y): negative scrolls down (towards later items). Sent as one event per notch: the game's
    /// scroll lists move one step per wheel event, whatever the event's delta.
    /// </summary>
    /// <param name="single">One wheel event carrying all the notches (one big turn, as a fast flick of the wheel) instead of one
    /// event per notch.</param>
    /// <param name="gapMs">Pause between two notches (35 ms: a hand turning the wheel; less for a long turn).</param>
    public static string? Wheel(GameWindowInfo w, float x, float y, int notches, bool single = false, int gapMs = 35)
    {
        if (RaidActions.Autoplay.PauseGate.Check() is { } paused) return paused;
        if (TryBackground(Gesture.Wheel, w, () => Background.Wheel(w, x, y, notches, single, gapMs), out var bg))
        {
            if (bg is null) BackgroundMode.NoteWheel(notches);
            return bg;
        }
        if (Prepare(w, x, y) is { } problem) return problem;
        if (single)
        {
            mouse_event(WheelFlag, 0, 0, Math.Clamp(notches, -250, 250) * 120, IntPtr.Zero);
            LastSentUtc = DateTime.UtcNow;
            return null;
        }
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            mouse_event(WheelFlag, 0, 0, Math.Sign(notches) * 120, IntPtr.Zero);
            Thread.Sleep(gapMs);
            LastSentUtc = DateTime.UtcNow;
        }
        return null;
    }

    /// <summary>
    /// A drag from client point (x1, y1) to (x2, y2): press, move in small steps (the game reads the pointer every frame), release.
    /// Used to move a map that is larger than the window (Cursed City). Null when sent, else why not (nothing sent).
    /// </summary>
    public static string? Drag(GameWindowInfo w, float x1, float y1, float x2, float y2, int steps = 18)
    {
        if (RaidActions.Autoplay.PauseGate.Check() is { } paused) return paused;
        if (x2 < 0 || y2 < 0 || x2 >= w.Client.Width || y2 >= w.Client.Height) return $"({x2:0},{y2:0}) is outside the client area.";
        if (TryBackground(Gesture.Drag, w, () => Background.Drag(w, x1, y1, x2, y2, steps), out var bg)) return bg;
        // A small window floating over the start (a screen recorder's; seen 2026-10-31): the same drag from a free point near it.
        string? problem = null;
        foreach (var (dx, dy) in new (float X, float Y)[] { (0, 0), (0, 70), (0, -70), (140, 0), (-140, 0), (140, 70), (-140, -70) })
        {
            var (nx1, ny1, nx2, ny2) = (x1 + dx, y1 + dy, x2 + dx, y2 + dy);
            if (nx1 < 0 || ny1 < 0 || nx2 < 0 || ny2 < 0 || nx1 >= w.Client.Width || nx2 >= w.Client.Width || ny1 >= w.Client.Height || ny2 >= w.Client.Height) continue;
            problem = Prepare(w, nx1, ny1);
            if (problem is null) { (x1, y1, x2, y2) = (nx1, ny1, nx2, ny2); break; }
            if (!problem.StartsWith("The window under", StringComparison.Ordinal)) return problem;
        }
        if (problem is not null) return problem;
        mouse_event(LeftDown, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(60);
        var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            for (var i = 1; i <= steps; i++)
            {
                var x = x1 + (x2 - x1) * i / steps;
                var y = y1 + (y2 - y1) * i / steps;
                SetCursorPos(w.Client.X + (int)Math.Round(x), w.Client.Y + (int)Math.Round(y));
                Thread.Sleep(16);
            }
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
        Thread.Sleep(80);
        mouse_event(LeftUp, 0, 0, 0, IntPtr.Zero);
        LastSentUtc = DateTime.UtcNow;
        return null;
    }

    /// <summary>Why the game's client area is not wholly on the screen (a narrow Remote Desktop screen, a phone in portrait); null when it is.</summary>
    public static string? OffScreen(GameWindowInfo w)
    {
        var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            var (vx, vy, vw, vh) = (GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            var c = w.Client;
            return c.X >= vx && c.Y >= vy && c.X + c.Width <= vx + vw && c.Y + c.Height <= vy + vh ? null
                : $"the game window ({c.Width}x{c.Height} at ({c.X},{c.Y})) is not wholly on the screen ({vw}x{vh})";
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
    }

    private static string? Prepare(GameWindowInfo w, float x, float y)
    {
        if (x < 0 || y < 0 || x >= w.Client.Width || y >= w.Client.Height) return $"({x:0},{y:0}) is outside the client area.";
        // The game can lose the front for a few seconds while a Remote Desktop hands the session to the console (2026-11-09 17:02: a gear run
        // stopped at step 21): waited and tried again, up to twice; a window that changed meanwhile (the console's other size) is not clicked.
        for (var attempt = 0; ; attempt++)
        {
            var why = PrepareOnce(w, x, y);
            // A cursor move refused while a remote viewer shares the mouse (RemoteViewer, 2026-12-09): waited and tried again, up to five times.
            // A refused move without a viewer (2026-12-09 15:14, BlackLord's vault scroll; the PC was loaded by a crash loop) is tried again too.
            var cursor = why is not null && why.StartsWith("Could not move the cursor", StringComparison.Ordinal);
            var viewer = cursor && RemoteViewer.Connected();
            if (why is null || attempt == (viewer ? 5 : 2) || !(cursor || why.StartsWith("Could not bring", StringComparison.Ordinal) || why.StartsWith("The window under", StringComparison.Ordinal)))
                return why;
            Thread.Sleep(3000);
            if (Game.Window.GameWindow.Find().Window is { } now && (now.Handle != w.Handle || now.Client != w.Client))
                return "The game window changed while it was not in front (a Remote Desktop came or went): nothing sent; the next step reads it again.";
        }
    }

    private static string? PrepareOnce(GameWindowInfo w, float x, float y)
    {
        if (EnsureForeground(w) is { } fg) return fg;
        var sx = w.Client.X + (int)Math.Round(x);
        var sy = w.Client.Y + (int)Math.Round(y);
        var old = SetThreadDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2: physical pixels, like the client rect
        try
        {
            var under = GetAncestor(WindowFromPoint(new POINT { X = sx, Y = sy }), 2 /* GA_ROOT */);
            // A point off every screen (a window wider than a narrow Remote Desktop screen) would be clicked at the screen's edge instead.
            var (vx, vy, vw, vh) = (GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            if (sx < vx || sy < vy || sx >= vx + vw || sy >= vy + vh)
                return $"({sx},{sy}) is off the screen ({vw}x{vh} at ({vx},{vy})): the game window does not fit the screen. Use a screen at least as large as the window (Remote Desktop in landscape, or a larger resolution).";
            if (under != w.Handle) return $"The window under ({sx},{sy}) is not the game.";
            var moved = SetCursorPos(sx, sy);
            LastSentUtc = DateTime.UtcNow;
            if (!moved) return $"Could not move the cursor to the point ({sx},{sy}): SetCursorPos refused, error {Marshal.GetLastWin32Error()}.";
            if (!GetCursorPos(out var at) || at.X != sx || at.Y != sy)
                return $"Could not move the cursor to the point ({sx},{sy}): it is at ({at.X},{at.Y}).";
            (_nx, _ny) = ((int)Math.Round((sx - vx) * 65535.0 / Math.Max(1, vw - 1)), (int)Math.Round((sy - vy) * 65535.0 / Math.Max(1, vh - 1)));
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
        Thread.Sleep(80); // the game reads the pointer once a frame (bot round 20 cut it to 40 ms; 2026-12-09 taps read at the old point)
        return null;
    }

    private const uint LeftDown = 0x0002, LeftUp = 0x0004, WheelFlag = 0x0800, KeyUp = 0x0002;
    /// <summary>MOVE | ABSOLUTE | VIRTUALDESK: the event moves the cursor to (dx, dy), normalised 0-65535 over all screens.</summary>
    private const uint AtPoint = 0x0001 | 0x8000 | 0x4000;
    /// <summary>The last point Prepare moved the cursor to, normalised for <see cref="AtPoint"/>.</summary>
    private static int _nx, _ny;
    private const byte VkMenu = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint to, bool on);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr memory);
}
