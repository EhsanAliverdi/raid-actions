using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Auto Play's engine and Classic Arena on the fake arena, on virtual time (hours of play in milliseconds).</summary>
public class AutoplayEngineTests
{
    private static readonly DateTime Start = new(2026, 10, 29, 1, 0, 0, DateTimeKind.Utc);

    private static AutoplaySettings ArenaOn(Func<ClassicArenaSettings, ClassicArenaSettings>? arena = null, Func<PacingSettings, PacingSettings>? pacing = null) =>
        new() { Enabled = true, ClassicArena = (arena ?? (a => a))(new ClassicArenaSettings { Enabled = true }), Pacing = (pacing ?? (p => p with { SessionMinutes = 0 }))(new PacingSettings()) };

    private static (FakeHost Host, FakeArenaGame Game, AutoplayEngine Engine) Make(AutoplaySettings settings, bool dryRun = false, TimeSpan? stopAfter = null)
    {
        var host = new FakeHost(Start) { Settings = settings };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        if (stopAfter is { } after) host.OnDelay = h => { if (h.UtcNow - Start >= after) h.Stop = true; };
        return (host, game, new AutoplayEngine([new ClassicArenaActivity()], game, host, dryRun));
    }

    /// <summary>A real-time limit: a loop that stops advancing virtual time fails the test instead of hanging the run.</summary>
    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static IEnumerable<long> Fought(FakeArenaGame g) => g.Calls.Where(c => c.StartsWith("fight ", StringComparison.Ordinal)).Select(c => long.Parse(c[6..]));

    [Fact]
    public async Task A_new_bot_keeps_what_the_last_one_knew_and_does_not_open_the_arena_without_a_token()
    {
        // The first bot spends the tokens and stops (a rotation's end).
        var (host, game, engine) = Make(ArenaOn(), stopAfter: TimeSpan.FromMinutes(20));
        await engine.RunAsync(once: false, Limit());
        Assert.True(host.States.ContainsKey(ClassicArenaActivity.AreaId));
        Assert.InRange(game.Tokens, 0, 0.99);

        // The next bot on the account, a few minutes later, with no token: it knows the board and does not go to look.
        host.Stop = false;
        var start = host.UtcNow;
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromMinutes(2)) h.Stop = true; };
        game.Tokens = 0;
        game.Calls.Clear();
        await new AutoplayEngine([new ClassicArenaActivity()], game, host, false).RunAsync(once: false, Limit());
        Assert.DoesNotContain("open-arena", game.Calls);
    }

    [Fact]
    public async Task Switched_off_it_stops_at_once_and_touches_nothing()
    {
        var (host, game, engine) = Make(new AutoplaySettings());
        Assert.Equal("Auto Play is switched off", await engine.RunAsync(once: false, Limit()));
        Assert.Empty(game.Calls);
        Assert.Equal("stopped", host.Last!.Engine);
    }

    [Fact]
    public async Task Three_hours_of_arena_fight_only_under_the_limit_with_free_refreshes_and_regenerated_tokens()
    {
        var (host, game, engine) = Make(ArenaOn(), stopAfter: TimeSpan.FromHours(3));
        var seen = new Dictionary<long, int>();
        game.Calls.Clear();
        Assert.Equal("stopped from the app", await engine.RunAsync(once: false, Limit()));

        var fought = Fought(game).ToList();
        // 10 tokens at the start + about one every 12 minutes for 3 hours: every token spent, none bought.
        Assert.InRange(fought.Count, 20, 26);
        Assert.Contains("refresh", game.Calls);
        Assert.InRange(game.Tokens, 0, 1);
        var battles = host.Events.Where(e => e.Kind == "battle").ToList();
        Assert.Equal(fought.Count, battles.Count);
        Assert.All(battles, e => Assert.Matches(@"^(Victory|Defeat) vs Player\d \((\d{1,2},\d{3})\)", e.Text));
        // Every opponent fought was at most 100,000 (the fake throws for a token it does not have or a paid refresh).
        Assert.All(battles, e => Assert.True(int.Parse(System.Text.RegularExpressions.Regex.Match(e.Text, @"\(([\d,]+)\)").Groups[1].Value.Replace(",", "")) <= 100_000));
        var arena = host.Last!.Areas.Single();
        Assert.Equal(fought.Count, arena.Counters["Battles"]);
        Assert.Contains(host.Last.Resources, r => r.Resource == "Token");
        Assert.DoesNotContain(host.Events, e => e.Kind == "error");
    }

    [Fact]
    public async Task Out_of_tokens_it_takes_the_inbox_tokens_once_then_waits_for_regeneration()
    {
        var (host, game, engine) = Make(ArenaOn(), stopAfter: TimeSpan.FromMinutes(30));
        game.Tokens = 0;
        game.InboxTokens = 5;
        await engine.RunAsync(once: false, Limit());
        Assert.Single(game.Calls, "inbox"); // collected once; not checked again within the hour
        Assert.Contains(host.Events, e => e.Kind == "inbox" && e.Text == "collected 5 arena tokens from the inbox");
        Assert.True(Fought(game).Count() >= 5);
    }

    [Fact]
    public async Task Out_of_tokens_with_nobody_to_fight_it_still_uses_the_free_refresh_so_an_opponent_waits_for_the_next_token()
    {
        // Ehsan (2026-10-30): refresh when nobody is there to fight, even without a token; never while someone is there.
        var (_, game, engine) = Make(ArenaOn(a => a with { CollectInboxTokens = false }), stopAfter: TimeSpan.FromMinutes(40));
        game.Tokens = 0;
        game.TokenPeriod = TimeSpan.FromHours(5);   // no token comes back in the test
        game.Powers = (150_000, 200_000);           // never anyone under the 100,000 limit
        await engine.RunAsync(once: false, Limit());
        Assert.True(game.Calls.Count(c => c == "refresh") >= 2);   // every free refresh is used
        Assert.Empty(Fought(game));

        var (_, game2, engine2) = Make(ArenaOn(a => a with { CollectInboxTokens = false }), stopAfter: TimeSpan.FromMinutes(40));
        game2.Tokens = 0;
        game2.TokenPeriod = TimeSpan.FromHours(5);
        game2.Powers = (40_000, 60_000);            // opponents to fight are there
        await engine2.RunAsync(once: false, Limit());
        Assert.DoesNotContain("refresh", game2.Calls);
    }

    [Fact]
    public async Task Inbox_tokens_are_left_alone_when_switched_off()
    {
        var (_, game, engine) = Make(ArenaOn(a => a with { CollectInboxTokens = false }), stopAfter: TimeSpan.FromMinutes(20));
        game.Tokens = 0;
        game.InboxTokens = 5;
        await engine.RunAsync(once: false, Limit());
        Assert.DoesNotContain("inbox", game.Calls);
        Assert.Equal(5, game.InboxTokens);
    }

    [Fact]
    public async Task A_dry_run_shows_each_battle_and_the_refresh_and_presses_none()
    {
        var (host, game, engine) = Make(ArenaOn(), dryRun: true);
        game.FreeRefreshEvery = TimeSpan.Zero; // the free refresh is on offer
        var why = await engine.RunAsync(once: true, Limit());
        Assert.StartsWith("nothing to do now", why);
        Assert.Empty(Fought(game));
        Assert.DoesNotContain("refresh", game.Calls);
        var eligible = game.Board.Count(o => o.Power <= 100_000);
        Assert.Equal(eligible, game.Calls.Count(c => c.StartsWith("show-fight", StringComparison.Ordinal)));
        Assert.Contains("show-refresh", game.Calls);
        Assert.Equal(10, game.Tokens);
        Assert.True(host.Last!.DryRun);
    }

    [Fact]
    public async Task The_person_using_the_pc_keeps_the_bot_s_hands_off()
    {
        var (host, game, engine) = Make(ArenaOn(), stopAfter: TimeSpan.FromMinutes(10));
        host.OnDelay += h => h.Person = h.UtcNow; // the person keeps moving the mouse
        host.Person = Start;
        await engine.RunAsync(once: false, Limit());
        Assert.Empty(game.Calls);
        Assert.Contains(host.Events, e => e.Text.StartsWith("Auto Play stopped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Errors_send_the_game_home_and_back_off_and_too_many_in_a_row_stop_the_bot()
    {
        var (host, game, engine) = Make(ArenaOn(), stopAfter: TimeSpan.FromHours(1));
        game.FailNext = "unexpected popup";
        await engine.RunAsync(once: false, Limit());
        Assert.Contains(host.Events, e => e.Kind == "error" && e.Text == "unexpected popup");
        Assert.Contains("home", game.Calls);
        Assert.NotEmpty(Fought(game)); // it carried on after the back-off

        var (host2, game2, engine2) = Make(ArenaOn(), stopAfter: TimeSpan.FromHours(1));
        host2.OnDelay += _ => game2.FailNext = "the screen did not change";
        game2.FailNext = "the screen did not change";
        var why = await engine2.RunAsync(once: false, Limit());
        Assert.StartsWith("3 errors in a row", why);
        Assert.Equal("error", host2.Last!.Engine);
    }

    [Fact]
    public async Task Switching_the_area_off_in_the_app_stops_the_battles_at_once()
    {
        var (host, game, engine) = Make(ArenaOn(), stopAfter: TimeSpan.FromHours(1));
        host.OnDelay += h => { if (Fought(game).Count() >= 3) h.Settings = h.Settings with { ClassicArena = h.Settings.ClassicArena with { Enabled = false } }; };
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(3, Fought(game).Count());
        Assert.Equal(AreaState.Off, host.Last!.Areas.Single().State);
    }

    [Fact]
    public async Task The_daily_battle_limit_and_kept_tokens_are_respected()
    {
        var (_, game, engine) = Make(ArenaOn(a => a with { MaxBattlesPerDay = 4 }), stopAfter: TimeSpan.FromHours(2));
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(4, Fought(game).Count());

        var (_, game2, engine2) = Make(ArenaOn(a => a with { KeepTokens = 7 }), stopAfter: TimeSpan.FromMinutes(5));
        await engine2.RunAsync(once: false, Limit());
        Assert.Equal(3, Fought(game2).Count());
        Assert.Equal(7, game2.Tokens);
    }

    [Fact]
    public async Task Outside_the_active_hours_it_rests()
    {
        var local = Start.ToLocalTime();
        var from = local.AddHours(2);
        var (host, game, engine) = Make(ArenaOn(pacing: p => p with { SessionMinutes = 0, ActiveFrom = from.ToString("HH:mm"), ActiveTo = from.AddHours(1).ToString("HH:mm") }),
            stopAfter: TimeSpan.FromMinutes(90));
        await engine.RunAsync(once: false, Limit());
        Assert.Empty(game.Calls);
        Assert.Equal("stopped", host.Last!.Engine);
    }

    /// <summary>An area whose turns throw what it is told; it wants to play every turn.</summary>
    private sealed class Throwing(string id, Func<Exception?> next) : IActivity
    {
        public int Turns { get; private set; }
        public string Id => id;
        public string Name => id;
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Now("due");
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
        {
            Turns++;
            return next() is { } e ? Task.FromException<string>(e) : Task.FromResult("done");
        }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(id, id, true, AreaState.Playing, decision.Why, null, [], []);
    }

    [Fact]
    public async Task A_locked_area_waits_quietly_and_one_failing_area_never_stops_the_others()
    {
        var host = new FakeHost(Start) { Settings = ArenaOn() };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(50)) h.Stop = true; };
        var locked = new Throwing("doom-tower", () => new AreaLockedException("Doom Tower is locked"));
        var broken = new Throwing("hydra", () => new PlayStopException("the screen did not change"));
        var fine = new Throwing("chores", () => null);
        var why = await new AutoplayEngine([locked, broken, fine], game, host, false).RunAsync(once: false, Limit());

        Assert.Equal(1, locked.Turns); // held 6 hours after its first try, no error
        Assert.DoesNotContain(host.Events, e => e.Kind == "error" && e.Area == "doom-tower");
        Assert.Contains(host.Events, e => e.Kind == "hold" && e.Text.StartsWith("doom-tower|", StringComparison.Ordinal) && e.Text.Contains("not open yet"));
        Assert.Equal(2, broken.Turns); // two errors, then an hour's hold
        Assert.Contains(host.Events, e => e.Kind == "hold" && e.Text.StartsWith("hydra|", StringComparison.Ordinal));
        Assert.True(fine.Turns > 5);
        Assert.DoesNotContain("errors in a row", why);
    }

    [Fact]
    public async Task A_game_message_the_bot_closed_rests_the_area_without_counting_an_error()
    {
        var host = new FakeHost(Start) { Settings = ArenaOn() };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(50)) h.Stop = true; };
        var asked = new Throwing("hydra", () => new AreaHoldException("Hydra: the game showed an unknown message \"X\"; answered no", TimeSpan.FromHours(1), null));
        var fine = new Throwing("chores", () => null);
        var why = await new AutoplayEngine([asked, fine], game, host, false).RunAsync(once: false, Limit());

        Assert.Equal(1, asked.Turns); // rested an hour after the first answer
        Assert.DoesNotContain(host.Events, e => e.Kind == "error" && e.Area == "hydra");
        Assert.Contains(host.Events, e => e.Kind == "wait" && e.Area == "hydra" && e.Text.Contains("answered no"));
        Assert.Contains(host.Events, e => e.Kind == "hold" && e.Text.StartsWith("hydra|", StringComparison.Ordinal));
        Assert.True(fine.Turns > 5);
        Assert.DoesNotContain("errors in a row", why);
    }

    /// <summary>An area that logs a step during its turn (as LivePlayGame's "STEP" lines) and notes what the status said then.</summary>
    private sealed class Stepping(string id, string name, DateTime? waitUntil) : IActivity
    {
        public AutoplayEngine? Engine { get; set; }
        public Func<AutoplayStatus?>? Seen { get; set; }
        public AutoplayStatus? DuringTurn { get; private set; }
        public bool Played { get; private set; }
        public string Id => id;
        public string Name => name;
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => waitUntil is { } w ? Decision.Wait(w, "a key comes back") : Played ? Decision.Off("done") : Decision.Now("its turn");
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
        {
            Engine!.Now("going to Dragon's Lair stage 12: 14 Energy");
            DuringTurn = Seen!();
            Played = true;
            return Task.FromResult("played");
        }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Waiting, decision.Why, null, [], []);
    }

    [Fact]
    public async Task The_status_says_what_the_bot_is_doing_now_and_what_comes_next()
    {
        // Ehsan 2026-11-18: "the bot should always show exactly what we are going to do now and what is being done".
        var start = new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 } } };
        var playing = new Stepping("energy", "Energy", null);
        var waiting = new Stepping("clan-boss", "Clan Boss", start.AddMinutes(40));
        host.OnDelay = h => { if (playing.Played) h.Stop = true; };
        var engine = new AutoplayEngine([playing, waiting], new FakeArenaGame(() => host.UtcNow), host, false);
        playing.Engine = engine;
        playing.Seen = () => host.Last;
        await engine.RunAsync(once: false, Limit());
        Assert.Equal("Spending energy: going to Dragon's Lair stage 12: 14 Energy", playing.DuringTurn?.Now);
        Assert.StartsWith("Clan Boss at ", playing.DuringTurn?.Next);
        Assert.EndsWith(": a key comes back", playing.DuringTurn?.Next);
        Assert.Null(host.Last!.Now); // stopped: no step in progress
    }
}
