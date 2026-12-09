using System.Runtime.InteropServices;
using RaidActions.Game.Window;

namespace RaidActions.App.Input;

/// <summary>The Win32 calls background input needs; faked in tests.</summary>
public interface IBackgroundNative
{
    /// <summary>The game window now (fresh rectangle), or null when it is gone.</summary>
    GameWindowInfo? ReadWindow(IntPtr handle);
    /// <summary>Milliseconds since the last input of the person (GetLastInputInfo).</summary>
    long IdleMs();
    long TickMs();
    void Sleep(int ms);
    bool GetCursor(out int x, out int y);
    bool SetCursor(int x, int y);
    /// <summary>PostMessage of a mouse message with client coordinates.</summary>
    void PostMouse(IntPtr hwnd, uint msg, uint wParam, int clientX, int clientY);
    /// <summary>PostMessage WM_MOUSEWHEEL: delta in 120ths, the point in screen coordinates.</summary>
    void PostWheel(IntPtr hwnd, int delta, int screenX, int screenY);
    /// <summary>A real wheel event (mouse_event), for the moment the game has the focus and the cursor is over it (2026-11-26 trial: posted wheel messages
    /// were ignored even with the focus; 80 turns of the gear list never moved it).</summary>
    void RealWheel(int delta) { }
    /// <summary>A real key press (keybd_event) for the moment the game has the focus (2026-11-26: the Shop's bank page ignored a posted Esc).</summary>
    void RealKey(int vk) { }
    void PostKey(IntPtr hwnd, int vk, bool up);
    /// <summary>ShowWindow(SW_SHOWNOACTIVATE): restores a minimized window without taking the focus.</summary>
    void ShowNoActivate(IntPtr hwnd);
    /// <summary>The window that has the focus now (0 when none).</summary>
    IntPtr Foreground();
    /// <summary>Takes the focus for the window by every means Windows allows (round 33: Alt tap; AllowSetForegroundWindow; AttachThreadInput to the foreground
    /// thread; topmost flip) and says whether the window has the focus after it. One call is one round of those means.</summary>
    bool TakeFocus(IntPtr hwnd);
    /// <summary>SetForegroundWindow back to the person's window (best effort).</summary>
    void GiveFocus(IntPtr hwnd);
}

/// <summary>
/// "Use the PC" input (bot round 31). Probes 2026-11-23 and 2026-11-26: a posted Esc works without focus, but the game acts on posted mouse buttons only while
/// its window HAS FOCUS (and the real cursor is over the target: Unity's legacy input reads the position from the cursor). So a click, a drag and a wheel
/// turn are a focus flick: Alt tap, SetForegroundWindow(game), cursor to the point, the posted messages, cursor back, SetForegroundWindow(the window that had
/// it): about 0.3 s (321 ms in the probe). Each is sent only when the person's keyboard and mouse have been idle for about a second, so typing is never split.
/// No SendInput of clicks.
/// Every method returns null when sent, else why not (nothing sent), or <see cref="BackgroundMode.FallbackSignal"/>.
/// </summary>
public sealed class BackgroundInput(IBackgroundNative n)
{
    public const uint WmMouseMove = 0x0200, WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, MkLButton = 1;
    public const int StillMs = 1000, MaxWaitMs = 60_000;
    /// <summary>How long a focus that Windows refuses is waited for (the person typing holds the foreground lock) before the click is left to the normal way; never an error.</summary>
    public const int FocusWaitMs = 120_000;
    /// <summary>Pauses (ms), round 33: the game needs a frame or two with focus before the cursor and the button reach it, and a frame or two after the release
    /// before the focus leaves (the 26 Nov overlay closes that "did not take" were clicks whose release the game had not read when the focus went back).</summary>
    public const int FocusSettleMs = 90, CursorSettleMs = 60, ReleaseSettleMs = 200;

    private long _lastFlickEndTick = long.MinValue;

    /// <summary>Waits until the person's input has been still for <paramref name="stillMs"/>; false when that did not come within <paramref name="maxWaitMs"/>.</summary>
    public bool WaitStill(int stillMs = StillMs, int maxWaitMs = MaxWaitMs)
    {
        var start = n.TickMs();
        while (true)
        {
            var idle = n.IdleMs();
            var now = n.TickMs();
            // The last input was our own flick (SetCursorPos may count as input): not the person's.
            if (_lastFlickEndTick != long.MinValue && Math.Abs(idle - (now - _lastFlickEndTick)) <= 120) idle = long.MaxValue;
            if (idle >= stillMs) return true;
            if (now - start >= maxWaitMs) return false;
            n.Sleep((int)Math.Clamp(stillMs - idle + 20, 20, 250));
        }
    }

    /// <summary>The window as it is now, restored without activating when minimized; or the reason / fallback signal.</summary>
    private (GameWindowInfo? W, string? Why) Ready(GameWindowInfo w)
    {
        var now = n.ReadWindow(w.Handle);
        if (now is null) return (null, "The game window is gone.");
        if (now.Minimized)
        {
            n.ShowNoActivate(w.Handle);
            n.Sleep(300);
            now = n.ReadWindow(w.Handle);
            if (now is null || now.Minimized) return (null, BackgroundMode.FallbackSignal);
        }
        return (now, null);
    }

    private static string? Inside(GameWindowInfo w, float x, float y) =>
        x < 0 || y < 0 || x >= w.Client.Width || y >= w.Client.Height ? $"({x:0},{y:0}) is outside the client area." : null;

    /// <summary>Waits for the still mouse, then re-reads the window right before the flick (the person may have moved it meanwhile).</summary>
    private (GameWindowInfo? W, string? Why) Prepare(GameWindowInfo w)
    {
        var (ready, why) = Ready(w);
        if (ready is null) return (null, why);
        if (!WaitStill()) return (null, "You kept using the mouse for a minute: no click sent (background clicks wait for the mouse to be still).");
        return Ready(ready);
    }

    public string? Click(GameWindowInfo w, float x, float y, Random random)
    {
        if (Inside(w, x, y) is { } outside) return outside;
        var (win, why) = Prepare(w);
        if (win is null) return why;
        if (Inside(win, x, y) is { } outside2) return outside2;
        var (cx, cy) = ((int)Math.Round(x), (int)Math.Round(y));
        return WithFocus(w.Handle, win.Client.X + cx, win.Client.Y + cy, () =>
        {
            n.PostMouse(w.Handle, WmMouseMove, 0, cx, cy);
            n.PostMouse(w.Handle, WmLButtonDown, MkLButton, cx, cy);
            n.Sleep(random.Next(100, 140));   // bot round 43: a press shorter than a slow frame can be missed
            n.PostMouse(w.Handle, WmLButtonUp, 0, cx, cy);
        });
    }

    public string? Drag(GameWindowInfo w, float x1, float y1, float x2, float y2, int steps = 18)
    {
        if (Inside(w, x1, y1) is { } o1) return o1;
        if (Inside(w, x2, y2) is { } o2) return o2;
        var (win, why) = Prepare(w);
        if (win is null) return why;
        int ax = (int)Math.Round(x1), ay = (int)Math.Round(y1);
        return WithFocus(w.Handle, win.Client.X + ax, win.Client.Y + ay, () =>
        {
            n.PostMouse(w.Handle, WmMouseMove, 0, ax, ay);
            n.PostMouse(w.Handle, WmLButtonDown, MkLButton, ax, ay);
            n.Sleep(60);
            int lx = ax, ly = ay;
            for (var i = 1; i <= steps; i++)
            {
                lx = (int)Math.Round(x1 + (x2 - x1) * i / steps);
                ly = (int)Math.Round(y1 + (y2 - y1) * i / steps);
                n.SetCursor(win.Client.X + lx, win.Client.Y + ly); // Unity reads the position from the real cursor
                n.PostMouse(w.Handle, WmMouseMove, MkLButton, lx, ly);
                n.Sleep(16);
            }
            n.Sleep(80);
            n.PostMouse(w.Handle, WmLButtonUp, 0, lx, ly);
        });
    }

    public string? Wheel(GameWindowInfo w, float x, float y, int notches, bool single = false, int gapMs = 35)
    {
        if (Inside(w, x, y) is { } outside) return outside;
        var (win, why) = Prepare(w);
        if (win is null) return why;
        int cx = (int)Math.Round(x), cy = (int)Math.Round(y);
        int sx = win.Client.X + cx, sy = win.Client.Y + cy;
        return WithFocus(w.Handle, sx, sy, () =>
        {
            n.PostMouse(w.Handle, WmMouseMove, 0, cx, cy);
            n.Sleep(30);
            // Real wheel events while the game holds the focus (posted WM_MOUSEWHEEL was ignored live); a short wait after, so the game reads the last one
            // before the focus goes back.
            if (single) n.RealWheel(Math.Clamp(notches, -250, 250) * 120);
            else
                for (var i = 0; i < Math.Abs(notches); i++)
                {
                    n.RealWheel(Math.Sign(notches) * 120);
                    n.Sleep(gapMs);
                }
            n.Sleep(120);
        });
    }

    /// <summary>A real Esc inside a focus flick, for screens that ignore a posted one (the Shop's bank page, BankOverlay).</summary>
    public string? EscapeFocused(GameWindowInfo w)
    {
        var (win, why) = Prepare(w);
        if (win is null) return why;
        return WithFocus(w.Handle, win.Client.X + win.Client.Width / 2, win.Client.Y + win.Client.Height / 2, () => { n.RealKey(0x1B); n.Sleep(150); });
    }

    /// <summary>Esc posted as a key: no cursor, so no still-mouse wait.</summary>
    public string? Escape(GameWindowInfo w)
    {
        var (win, why) = Ready(w);
        if (win is null) return why;
        n.PostKey(w.Handle, 0x1B, up: false);
        n.Sleep(60);
        n.PostKey(w.Handle, 0x1B, up: true);
        return null;
    }

    /// <summary>
    /// The focus flick: remember the cursor and the window that has the focus, give the game the focus, move the cursor to the screen point, run the posted
    /// messages, put the cursor back and the focus back (always). When the game does not get the focus nothing is sent (returns why).
    /// </summary>
    private string? WithFocus(IntPtr game, int sx, int sy, Action send)
    {
        var hadOld = n.GetCursor(out var ox, out var oy);
        var previous = n.Foreground();
        var had = previous == game;
        try
        {
            if (!had && !AcquireFocus(game, out previous)) return BackgroundMode.FallbackSignal; // Windows kept refusing for FocusWaitMs: the normal way takes over, no error
            n.Sleep(FocusSettleMs);
            if (!n.SetCursor(sx, sy)) return BackgroundMode.FallbackSignal; // the cursor cannot be moved here (a session that is away): the normal way explains it
            n.Sleep(CursorSettleMs);
            send();
            n.Sleep(ReleaseSettleMs);   // the game acts on the release in its next frame: the focus stays until then
        }
        finally
        {
            // Unity reads the press's position from the real cursor in its next frame: a cursor put back onto the game itself, before a slow frame,
            // moved the tap there (2026-12-09: the cursor rested on the game's top-right close/chat corner, and taps opened the chat or closed
            // screens; 0 battles in whole turns). Put back only when it was off the game; there it stays on the point just tapped.
            if (hadOld && !OnGame(game, ox, oy)) n.SetCursor(ox, oy);
            if (!had && previous != IntPtr.Zero) n.GiveFocus(previous);
            _lastFlickEndTick = n.TickMs();
        }
        return null;
    }

    /// <summary>Whether a screen point lies on the game window (a cursor put back there would move the game's next tap to it).</summary>
    private bool OnGame(IntPtr game, int x, int y) =>
        n.ReadWindow(game) is { } w && x >= w.Window.X && y >= w.Window.Y && x < w.Window.X + w.Window.Width && y < w.Window.Y + w.Window.Height;

    /// <summary>
    /// Takes the focus, and when Windows refuses (the foreground lock: the person is typing or just clicked elsewhere) waits for the person's idle and tries again,
    /// for up to <see cref="FocusWaitMs"/>. <paramref name="previous"/> is re-read at each try (the person's window may have changed meanwhile). False only after the wait.
    /// </summary>
    private bool AcquireFocus(IntPtr game, out IntPtr previous)
    {
        var start = n.TickMs();
        var attempt = 0;
        while (true)
        {
            previous = n.Foreground();
            if (previous == game) return true;
            if (n.TakeFocus(game)) return true;
            if (n.TickMs() - start >= FocusWaitMs) return false;
            attempt++;
            n.Sleep(Math.Min(250 * attempt, 2000));
            WaitStill(StillMs, 10_000);   // the person is the usual reason: wait for the hands to rest, then try again
        }
    }
}

/// <summary>The real Win32 calls.</summary>
public sealed class Win32Background : IBackgroundNative
{
    public static readonly Win32Background Instance = new();
    private const uint WmMouseWheel = 0x020A, WmKeyDown = 0x0100, WmKeyUp = 0x0101;

    public GameWindowInfo? ReadWindow(IntPtr handle) =>
        GameWindow.Find().Window is { } w && w.Handle == handle ? w : null;

    public long IdleMs()
    {
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.dwTime) : long.MaxValue;
    }

    public long TickMs() => Environment.TickCount64;
    public void Sleep(int ms) => Thread.Sleep(ms);

    public bool GetCursor(out int x, out int y)
    {
        var old = SetThreadDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2: physical pixels, like the client rect
        try { var ok = GetCursorPos(out var p); (x, y) = (p.X, p.Y); return ok; }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
    }

    public bool SetCursor(int x, int y)
    {
        var old = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { return SetCursorPos(x, y) && GetCursorPos(out var at) && at.X == x && at.Y == y; }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
    }

    public void PostMouse(IntPtr hwnd, uint msg, uint wParam, int cx, int cy) =>
        PostMessage(hwnd, msg, (UIntPtr)wParam, (IntPtr)(((cy & 0xFFFF) << 16) | (cx & 0xFFFF)));

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
    public void RealWheel(int delta) => mouse_event(0x0800, 0, 0, delta, IntPtr.Zero);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    public void RealKey(int vk) { keybd_event((byte)vk, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(60); keybd_event((byte)vk, 0, 2, IntPtr.Zero); }

    public void PostWheel(IntPtr hwnd, int delta, int sx, int sy) =>
        PostMessage(hwnd, WmMouseWheel, (UIntPtr)(uint)((delta & 0xFFFF) << 16), (IntPtr)(((sy & 0xFFFF) << 16) | (sx & 0xFFFF)));

    public void PostKey(IntPtr hwnd, int vk, bool up)
    {
        var scan = MapVirtualKey((uint)vk, 0);
        var l = (IntPtr)(1 | (int)(scan << 16) | (up ? (1 << 30) | unchecked((int)(1u << 31)) : 0));
        PostMessage(hwnd, up ? WmKeyUp : WmKeyDown, (UIntPtr)(uint)vk, l);
    }

    public void ShowNoActivate(IntPtr hwnd) => ShowWindow(hwnd, 4 /* SW_SHOWNOACTIVATE */);

    public IntPtr Foreground() => GetForegroundWindow();

    public bool TakeFocus(IntPtr hwnd)
    {
        bool Has() { for (var i = 0; i < 5 && GetForegroundWindow() != hwnd; i++) Thread.Sleep(30); return GetForegroundWindow() == hwnd; }
        if (GetForegroundWindow() == hwnd) return true;
        AllowSetForegroundWindow(-1 /* ASFW_ANY */);
        // 1. Alt tap: lets SetForegroundWindow work for this process.
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        SetForegroundWindow(hwnd);
        if (Has()) return true;
        // 2. Attach this thread's input to the foreground window's thread (and the game's), so the call counts as coming from the owner of the foreground.
        var fore = GetForegroundWindow();
        var foreThread = fore == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fore, out _);
        var gameThread = GetWindowThreadProcessId(hwnd, out _);
        var me = GetCurrentThreadId();
        var attachedFore = foreThread != 0 && foreThread != me && AttachThreadInput(me, foreThread, true);
        var attachedGame = gameThread != 0 && gameThread != me && gameThread != foreThread && AttachThreadInput(me, gameThread, true);
        try
        {
            LockSetForegroundWindow(2 /* LSFW_UNLOCK */);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            if (Has()) return true;
            // 3. A topmost flip without activation, then the call again.
            SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            SetForegroundWindow(hwnd);
            return Has();
        }
        finally
        {
            if (attachedFore) AttachThreadInput(me, foreThread, false);
            if (attachedGame) AttachThreadInput(me, gameThread, false);
        }
    }

    public void GiveFocus(IntPtr hwnd) => SetForegroundWindow(hwnd);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] private static extern bool LockSetForegroundWindow(uint code);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
