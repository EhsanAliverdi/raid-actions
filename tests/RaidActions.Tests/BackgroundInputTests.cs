using RaidActions.App.Input;
using RaidActions.Game.Window;

namespace RaidActions.Tests;

public class BackgroundInputTests
{
    private class FakeNative : IBackgroundNative
    {
        public long Tick = 100_000;
        public long LastInputTick = 0;
        public GameWindowInfo? Window;
        public bool CanSetCursor = true;
        public readonly List<string> Log = [];
        public (int X, int Y) Cursor = (5, 6);
        public bool MinimizedStaysMinimized;
        public int ShowCalls;
        public GameWindowInfo? ReadWindow(IntPtr handle) => Window;
        public virtual long IdleMs() => Tick - LastInputTick;
        public long TickMs() => Tick;
        public void Sleep(int ms) { Tick += ms; Log.Add("sleep"); }
        public bool GetCursor(out int x, out int y) { (x, y) = Cursor; return true; }
        public bool SetCursor(int x, int y) { if (!CanSetCursor) return false; Cursor = (x, y); Log.Add($"cursor {x},{y}"); return true; }
        public void PostMouse(IntPtr h, uint msg, uint w, int x, int y) => Log.Add($"mouse {msg:X} {w} {x},{y}");
        public void PostWheel(IntPtr h, int d, int x, int y) => Log.Add($"wheel {d} {x},{y}");
        public void RealWheel(int d) => Log.Add($"realwheel {d}");
        public void PostKey(IntPtr h, int vk, bool up) => Log.Add($"key {vk} {(up ? "up" : "down")}");
        public IntPtr Fore = new(99);
        public bool FocusWorks = true;
        public int FocusAfterCalls;   // the focus is taken on this call (when > 0)
        private int _takes;
        public IntPtr Foreground() => Fore;
        public bool TakeFocus(IntPtr h) { Log.Add($"take {h}"); _takes++; var ok = FocusWorks || (FocusAfterCalls > 0 && _takes >= FocusAfterCalls); if (ok) Fore = h; return ok; }
        public void GiveFocus(IntPtr h) { Log.Add($"give {h}"); Fore = h; }
        public void ShowNoActivate(IntPtr h)
        {
            ShowCalls++;
            if (!MinimizedStaysMinimized && Window is { } w) Window = w with { Minimized = false };
        }
    }

    /// <summary>A person whose hand is always on the mouse.</summary>
    private sealed class BusyNative : FakeNative
    {
        public override long IdleMs() => 10;
    }

    private static GameWindowInfo Win(bool minimized = false) =>
        new(new IntPtr(7), 1, "Raid", "UnityWndClass", new PixelRect(90, 90, 1310, 760), new PixelRect(100, 100, 1298, 732), 96, true, minimized, false, false);

    [Fact]
    public void WaitStill_returns_at_once_when_idle()
    {
        var n = new FakeNative();
        Assert.True(new BackgroundInput(n).WaitStill());
        Assert.Empty(n.Log);
    }

    [Fact]
    public void WaitStill_waits_until_the_mouse_has_been_still()
    {
        var n = new FakeNative { LastInputTick = 99_800 }; // idle 200 ms
        Assert.True(new BackgroundInput(n).WaitStill());
        Assert.True(n.Tick - n.LastInputTick >= 1000);
    }

    [Fact]
    public void WaitStill_gives_up_when_the_person_keeps_moving()
    {
        var n = new BusyNative();
        Assert.False(new BackgroundInput(n).WaitStill(1000, 2000));
        Assert.InRange(n.Tick - 100_000, 2000, 2600);
    }

    [Fact]
    public void Click_flicks_posts_and_puts_the_cursor_back()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        var posts = n.Log.Where(l => l.StartsWith("mouse")).ToList();
        Assert.Equal(["mouse 200 0 10,20", "mouse 201 1 10,20", "mouse 202 0 10,20"], posts);
        Assert.Equal("cursor 110,120", n.Log.First(l => l.StartsWith("cursor")));
        Assert.Equal((5, 6), n.Cursor);
    }

    [Fact]
    public void Click_is_a_focus_flick_in_order_and_gives_the_focus_back()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        var steps = n.Log.Where(l => !l.StartsWith("sleep")).ToList();
        Assert.Equal(["take 7", "cursor 110,120", "mouse 200 0 10,20", "mouse 201 1 10,20", "mouse 202 0 10,20", "cursor 5,6", "give 99"], steps);
        Assert.Equal(new IntPtr(99), n.Fore);
    }

    [Fact]
    public void Click_when_the_game_already_has_the_focus_does_not_touch_the_focus()
    {
        var n = new FakeNative { Window = Win(), Fore = new IntPtr(7) };
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        Assert.DoesNotContain(n.Log, l => l.StartsWith("take") || l.StartsWith("give"));
    }

    [Fact]
    public void Click_sends_nothing_when_the_game_does_not_take_the_focus()
    {
        var n = new FakeNative { Window = Win(), FocusWorks = false };
        var why = new BackgroundInput(n).Click(Win(), 10, 20, new Random(1));
        // Round 33: never an error that stops the turn: after the wait the normal way takes over.
        Assert.Equal(BackgroundMode.FallbackSignal, why);
        Assert.True(n.Tick - 100_000 >= BackgroundInput.FocusWaitMs);
        Assert.DoesNotContain(n.Log, l => l.StartsWith("mouse"));
        Assert.Equal((5, 6), n.Cursor);
    }

    [Fact]
    public void A_refused_focus_is_retried_after_the_persons_idle_wait_and_the_click_then_goes_out()
    {
        var n = new FakeNative { Window = Win(), FocusWorks = false, FocusAfterCalls = 3 };
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        Assert.Equal(3, n.Log.Count(l => l.StartsWith("take")));
        Assert.Equal(3, n.Log.Count(l => l.StartsWith("mouse")));
        Assert.Equal("give 99", n.Log.Last(l => !l.StartsWith("sleep")));
        Assert.True(n.Tick - 100_000 < BackgroundInput.FocusWaitMs);
    }

    [Fact]
    public void The_focus_stays_until_the_game_has_had_time_to_read_the_release()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        var up = n.Log.FindIndex(l => l.StartsWith("mouse 202"));
        var give = n.Log.FindIndex(l => l.StartsWith("give"));
        var slept = n.Log.Skip(up).Take(give - up).Count(l => l == "sleep");
        Assert.True(slept >= 1);
        Assert.True(BackgroundInput.ReleaseSettleMs >= 150 && BackgroundInput.FocusSettleMs >= 60);
    }

    [Fact]
    public void Click_waits_for_the_keyboard_and_mouse_to_be_idle_before_taking_the_focus()
    {
        var n = new FakeNative { Window = Win(), LastInputTick = 99_700 }; // typing 300 ms ago
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        Assert.True(n.Log.IndexOf("take 7") > n.Log.IndexOf("sleep"));
        Assert.True(n.Tick - n.LastInputTick >= 1000);
    }

    [Fact]
    public void Busy_person_means_no_focus_flick_at_all()
    {
        var n = new BusyNative { Window = Win() };
        Assert.NotNull(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        Assert.DoesNotContain(n.Log, l => l.StartsWith("take") || l.StartsWith("give"));
    }

    [Fact]
    public void Drag_and_wheel_are_one_focus_flick_each()
    {
        var n = new FakeNative { Window = Win() };
        var b = new BackgroundInput(n);
        Assert.Null(b.Drag(Win(), 10, 10, 10, 100, steps: 3));
        Assert.Equal(1, n.Log.Count(l => l.StartsWith("take")));
        Assert.Equal(1, n.Log.Count(l => l.StartsWith("give")));
        Assert.Null(b.Wheel(Win(), 50, 60, -3));
        Assert.Equal(2, n.Log.Count(l => l.StartsWith("take")));
        Assert.Equal(2, n.Log.Count(l => l.StartsWith("give")));
    }

    [Fact]
    public void Escape_needs_no_focus_and_no_idle_wait()
    {
        var n = new BusyNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Escape(Win()));
        Assert.DoesNotContain(n.Log, l => l.StartsWith("take") || l.StartsWith("give") || l.StartsWith("cursor"));
    }

    [Fact]
    public void The_setting_switches_the_mode_live()
    {
        BackgroundMode.ForTest(null);
        var saved = Environment.GetEnvironmentVariable(BackgroundMode.EnvOn);
        Environment.SetEnvironmentVariable(BackgroundMode.EnvOn, null);
        try
        {
            BackgroundMode.Live = false;
            Assert.False(BackgroundMode.Enabled);
            BackgroundMode.Live = true;
            Assert.True(BackgroundMode.Enabled);
            Assert.True(BackgroundMode.UseBackground(Gesture.Click));
            BackgroundMode.Live = false;
            Assert.False(BackgroundMode.UseBackground(Gesture.Click));
        }
        finally { BackgroundMode.Live = false; Environment.SetEnvironmentVariable(BackgroundMode.EnvOn, saved); }
    }

    [Fact]
    public void Click_outside_the_client_sends_nothing()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Contains("outside", new BackgroundInput(n).Click(Win(), 5000, 20, new Random(1)));
        Assert.Empty(n.Log);
    }

    [Fact]
    public void Click_uses_the_window_read_right_before_the_flick()
    {
        var moved = Win() with { Client = new PixelRect(300, 200, 1298, 732) };
        var n = new FakeNative { Window = moved };
        new BackgroundInput(n).Click(Win(), 10, 20, new Random(1));
        Assert.Equal("cursor 310,220", n.Log.First(l => l.StartsWith("cursor")));
    }

    [Fact]
    public void Click_restores_a_minimized_window_without_activating()
    {
        var n = new FakeNative { Window = Win(minimized: true) };
        Assert.Null(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1)));
        Assert.True(n.ShowCalls >= 1);
    }

    [Fact]
    public void A_window_that_stays_minimized_falls_back()
    {
        var n = new FakeNative { Window = Win(minimized: true), MinimizedStaysMinimized = true };
        Assert.True(BackgroundMode.IsFallback(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1))));
    }

    [Fact]
    public void A_cursor_that_cannot_move_falls_back()
    {
        var n = new FakeNative { Window = Win(), CanSetCursor = false };
        Assert.True(BackgroundMode.IsFallback(new BackgroundInput(n).Click(Win(), 10, 20, new Random(1))));
        Assert.DoesNotContain(n.Log, l => l.StartsWith("mouse"));
    }

    [Fact]
    public void No_click_while_the_person_keeps_using_the_mouse()
    {
        var n = new BusyNative { Window = Win() };
        var why = new BackgroundInput(n).Click(Win(), 10, 20, new Random(1));
        Assert.Contains("mouse", why);
        Assert.DoesNotContain(n.Log, l => l.StartsWith("mouse"));
    }

    [Fact]
    public void Drag_presses_moves_releases_and_restores_the_cursor()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Drag(Win(), 10, 10, 10, 100, steps: 3));
        var posts = n.Log.Where(l => l.StartsWith("mouse")).ToList();
        Assert.Equal("mouse 201 1 10,10", posts[1]);
        Assert.Equal("mouse 202 0 10,100", posts[^1]);
        Assert.Equal((5, 6), n.Cursor);
    }

    [Fact]
    public void Wheel_sends_one_real_wheel_event_per_notch_while_the_game_has_the_focus()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Wheel(Win(), 50, 60, -3));
        Assert.Equal(3, n.Log.Count(l => l == "realwheel -120"));
        Assert.DoesNotContain(n.Log, l => l.StartsWith("wheel ", StringComparison.Ordinal));
    }

    [Fact]
    public void Escape_posts_key_down_and_up_without_moving_the_cursor()
    {
        var n = new FakeNative { Window = Win() };
        Assert.Null(new BackgroundInput(n).Escape(Win()));
        Assert.Equal(["key 27 down", "sleep", "key 27 up"], n.Log);
    }

    [Theory]
    [InlineData(false, null, Gesture.Click, false)]
    [InlineData(true, null, Gesture.Click, true)]
    [InlineData(true, "wheel,drag", Gesture.Wheel, false)]
    [InlineData(true, "wheel, Drag", Gesture.Drag, false)]
    [InlineData(true, "wheel,drag", Gesture.Click, true)]
    public void Routing_decision(bool enabled, string? fallback, Gesture g, bool background) =>
        Assert.Equal(background, BackgroundMode.UseBackground(g, enabled, fallback));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("ON", true)]
    public void Switch_from_env_value(string? v, bool on) => Assert.Equal(on, BackgroundMode.ParseEnabled(v));

    [Fact]
    public void Switch_off_by_default_and_flag_turns_it_on()
    {
        var saved = Environment.GetEnvironmentVariable(BackgroundMode.EnvOn);
        try
        {
            Environment.SetEnvironmentVariable(BackgroundMode.EnvOn, null);
            BackgroundMode.ForTest(null);
            Assert.False(BackgroundMode.Enabled);
            BackgroundMode.Configure(["autoplay"]);
            Assert.False(BackgroundMode.Enabled);
            BackgroundMode.Configure(["autoplay", "--background-clicks"]);
            Assert.True(BackgroundMode.Enabled);
            Assert.Equal("1", Environment.GetEnvironmentVariable(BackgroundMode.EnvOn));
        }
        finally { BackgroundMode.ForTest(null); Environment.SetEnvironmentVariable(BackgroundMode.EnvOn, saved); }
    }
}

public class UseThePcSettingTests
{
    [Fact]
    public void The_hosts_settings_read_sets_the_mode_and_drops_the_yield()
    {
        var dir = Path.Combine(Path.GetTempPath(), "usepc-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new RaidExtractor.Autoplay.AutoplaySettings { UseThePc = true };
            Directory.CreateDirectory(Path.Combine(dir, "autoplay"));
            s.Save(dir);
            var host = new RaidActions.App.Play.LiveAutoplayHost(dir, _ => { }, watchPerson: false);
            var read = host.LoadSettings();
            Assert.True(BackgroundMode.Live);
            Assert.Equal(0, read.Pacing.YieldToPersonMinutes);
            (s with { UseThePc = false }).Save(dir);
            var back = host.LoadSettings();
            Assert.False(BackgroundMode.Live);
            Assert.Equal(3, back.Pacing.YieldToPersonMinutes);
        }
        finally { BackgroundMode.Live = false; try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void Default_is_normal_mode() => Assert.False(new RaidExtractor.Autoplay.AutoplaySettings().UseThePc);
}
