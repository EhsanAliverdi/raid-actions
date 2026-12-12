using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;
using RaidActions.Game.Memory;

namespace RaidActions.Tests;

/// <summary>
/// 2026-12-05 (Ehsan: "you are missing so many content while you spend more than 3 hours on each account"): due key and token content goes first after it has been
/// passed over, real losses end a stage, a forecast that does not win starts no gear move, a dead red dot is checked once a day, and a popup that is already closed
/// is nothing to close.
/// </summary>
public class ContentFixTests
{
    private static readonly DateTime Start = new(2026, 12, 4, 23, 0, 0, DateTimeKind.Utc);
    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    // --- the job order ---

    [Fact]
    public void Only_key_and_token_content_is_tracked()
    {
        Assert.True(DueTracker.IsContent(ClanBossActivity.AreaId));
        Assert.True(DueTracker.IsContent(FactionWarsActivity.AreaId));
        Assert.True(DueTracker.IsContent(TagArenaActivity.AreaId));
        Assert.True(DueTracker.IsContent(HydraActivity.AreaId));
        Assert.True(DueTracker.IsContent(ChimeraActivity.AreaId));
        Assert.True(DueTracker.IsContent(CursedCityActivity.AreaId));
        Assert.False(DueTracker.IsContent(EnergyActivity.AreaId));
        Assert.False(DueTracker.IsContent(ChoresActivity.AreaId));
        Assert.False(DueTracker.IsContent(FreeRewardsActivity.AreaId));
    }

    [Fact]
    public void An_area_is_overdue_after_the_wait_and_not_again_until_it_has_played()
    {
        var t = new DueTracker();
        t.Update([FactionWarsActivity.AreaId, EnergyActivity.AreaId], Start);
        Assert.Null(t.Overdue(Start + DueTracker.Wait - TimeSpan.FromSeconds(1)));
        Assert.Equal(FactionWarsActivity.AreaId, t.Overdue(Start + DueTracker.Wait));
        Assert.Null(t.Overdue(Start + DueTracker.Wait, except: FactionWarsActivity.AreaId));
        t.Played(FactionWarsActivity.AreaId);
        t.Update([FactionWarsActivity.AreaId], Start + DueTracker.Wait);   // wants again: the clock starts anew
        Assert.Null(t.Overdue(Start + DueTracker.Wait + TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void An_area_that_stops_wanting_loses_its_wait_and_Tag_Team_goes_before_Faction_Wars()
    {
        var t = new DueTracker();
        t.Update([FactionWarsActivity.AreaId], Start);
        t.Update([], Start + TimeSpan.FromMinutes(3));
        t.Update([FactionWarsActivity.AreaId], Start + TimeSpan.FromMinutes(4));
        Assert.Null(t.Overdue(Start + TimeSpan.FromMinutes(6)));
        t.Update([TagArenaActivity.AreaId, FactionWarsActivity.AreaId], Start + TimeSpan.FromMinutes(5));
        Assert.Equal(TagArenaActivity.AreaId, t.Overdue(Start + TimeSpan.FromMinutes(20)));
        // Clan Boss goes before both (2026-12-08: its keys sat full for days).
        t.Update([TagArenaActivity.AreaId, FactionWarsActivity.AreaId, ClanBossActivity.AreaId], Start + TimeSpan.FromMinutes(21));
        Assert.Equal(ClanBossActivity.AreaId, t.Overdue(Start + TimeSpan.FromMinutes(30)));
    }

    /// <summary>An area that is urgent all the time (the quest read, an arena's free refresh, a full tower).</summary>
    private sealed class UrgentLoop(FakeHost host) : IActivity
    {
        public string Id => "classic-arena";
        public string Name => "Classic Arena";
        public int Runs { get; private set; }
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Now("free refresh");
        public bool Urgent(PlayContext ctx) => true;
        public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct) { Runs++; await host.DelayAsync(TimeSpan.FromMinutes(1), ct); return "refresh"; }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Playing, "", null, [], []);
    }

    /// <summary>Energy in a long chain (20 runs of 3 minutes) that only ends when the chain break says so.</summary>
    private sealed class EnergyChain(FakeHost host) : IActivity
    {
        public string Id => EnergyActivity.AreaId;
        public string Name => "Spending energy";
        public List<string> Breaks { get; } = [];
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Now("energy");
        public bool Urgent(PlayContext ctx) => true;
        public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
        {
            for (var i = 0; i < 20; i++)
            {
                await host.DelayAsync(TimeSpan.FromMinutes(3), ct);
                if (ctx.ChainBreak?.Invoke(Id) is { } why) { Breaks.Add(why); break; }
            }
            return "energy";
        }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Playing, "", null, [], []);
    }

    private sealed class Crypt(FakeHost host, string id = "faction-wars") : IActivity
    {
        public string Id => id;
        public string Name => id;
        public int Keys { get; private set; } = 6;
        public DateTime? FirstBattle { get; private set; }
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Keys > 0 ? Decision.Now("crypt") : Decision.Off("no keys");
        public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
        {
            while (Keys > 0)
            {
                Keys--;
                FirstBattle ??= host.UtcNow;
                await host.DelayAsync(TimeSpan.FromMinutes(2), ct);
            }
            return "crypt";
        }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Playing, "", null, [], []);
    }

    private static FakeHost HostFor(int minutes) => new(Start)
    {
        Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 } },
        OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(minutes)) h.Stop = true; },
    };

    [Fact]
    public async Task Faction_Wars_due_among_urgent_areas_plays_within_the_wait_and_ends_an_energy_chain()
    {
        var host = HostFor(60);
        var energy = new EnergyChain(host);
        var crypt = new Crypt(host);
        // The page's order puts the urgent areas first: before the fix the crypt never played at all.
        var engine = new AutoplayEngine([energy, new UrgentLoop(host), crypt], new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync }, host, false);
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(0, crypt.Keys);
        Assert.True(crypt.FirstBattle is { } at && at - Start <= DueTracker.Wait + TimeSpan.FromMinutes(4), $"first battle {crypt.FirstBattle}");
        Assert.Contains(energy.Breaks, b => b.Contains("due for", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Hydra_and_Cursed_City_due_are_visited_too()
    {
        var host = HostFor(60);
        var hydra = new Crypt(host, HydraActivity.AreaId);
        var city = new Crypt(host, CursedCityActivity.AreaId);
        var engine = new AutoplayEngine([new UrgentLoop(host), hydra, city], new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync }, host, false);
        await engine.RunAsync(once: false, Limit());
        Assert.NotNull(hydra.FirstBattle);
        Assert.NotNull(city.FirstBattle);
    }

    // --- Faction Wars stages ---

    private static (FakeHost Host, FakeFactionWarsGame Game, AutoplayEngine Engine) MakeFw(bool botTeam = true)
    {
        var host = new FakeHost(new DateTime(2026, 12, 4, 6, 0, 0, DateTimeKind.Utc))
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                FactionWars = new FactionWarsSettings { Enabled = true },
                Teams = botTeam ? new() { ["faction-wars"] = new AreaTeams { Default = new TeamChoice { Mode = TeamMode.BotChooses, GearUp = true } } } : [],
            },
        };
        var game = new FakeFactionWarsGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - new DateTime(2026, 12, 4, 6, 0, 0, DateTimeKind.Utc) >= TimeSpan.FromHours(2)) h.Stop = true; };
        return (host, game, new AutoplayEngine([new FactionWarsActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false));
    }

    [Fact]
    public async Task With_the_bot_choosing_the_team_a_stage_is_left_after_two_defeats_in_a_row()
    {
        // 2026-12-04 17:43 BlackLord: Banner Lords stage 14 (forecast 56%), six defeats in a row with six different teams.
        var (_, game, engine) = MakeFw();
        game.Forecast = 0.56;
        game.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "BannerLords", Keys = 18, HighestPassed = 13, Team = [1, 2, 3, 4, 5], WinsUpTo = 13 });
        await engine.RunAsync(once: false, Limit());
        var fights = game.Calls.Where(c => c.StartsWith("fight", StringComparison.Ordinal)).ToList();
        Assert.Equal(FactionWarsActivity.MaxLossesAtAStage, fights.Count(f => f.StartsWith("fight BannerLords 14", StringComparison.Ordinal)));
        Assert.Contains(fights, f => f.StartsWith("fight BannerLords 13", StringComparison.Ordinal));
    }

    [Fact]
    public async Task When_every_team_tried_at_a_stage_lost_the_crypt_plays_one_stage_lower()
    {
        // 2026-12-12 13:19 and 16:34, MoneyMaker001: Sylvan Watchers' 12 keys left unplayed all day: "every Sylvan Watchers team tried at stage 2 lost".
        var (_, game, engine) = MakeFw();
        game.AllTeamsLostFrom = 2;
        game.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "SylvanWatchers", Keys = 12, HighestPassed = 1, Team = [1, 2, 3, 4] });
        await engine.RunAsync(once: false, Limit());
        Assert.Contains("all-tried SylvanWatchers 2", game.Calls);
        Assert.Contains(game.Calls, c => c.StartsWith("fight SylvanWatchers 1", StringComparison.Ordinal));
        Assert.Equal(0, game.Open[0].Keys);
    }

    [Fact]
    public void After_a_restart_a_stage_where_every_team_lost_is_one_stage_lower_not_the_crypt_done()
    {
        // 12 Dec 19:01, 165078741: the 15:47 event "every Sylvan Watchers team tried at stage 4 lost" held its 18 keys for the rest of the day.
        var (host, game, _) = MakeFw();
        var fw = new FactionWarsActivity(game);
        var day = DateOnly.FromDateTime(host.UtcNow);
        fw.Restore([new AutoplayEvent(host.UtcNow, FactionWarsActivity.AreaId, "keys", "Sylvan Watchers stage 4: every Sylvan Watchers team tried at stage 4 lost")], day);
        var crypt = new CryptPlan("SylvanWatchers", "Sylvan Watchers", 18, 3, 21, [1, 2, 3, 4], ["a", "b", "c", "d"], "yours", [], []);
        Assert.True(fw.RunsLeft(crypt, host.Settings.FactionWars, out _) > 0);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(6, true)]
    public void Defeats_in_a_row_step_the_stage_down_from_the_first(int defeats, bool down) => Assert.Equal(down, FactionWarsActivity.StepDown(defeats));

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.5, true)]
    [InlineData(0.56, false)]
    public void The_push_gate_holds_a_forecast_of_half_or_less(double rate, bool held) => Assert.Equal(held, FactionWarsActivity.PushHeld(rate));

    [Fact]
    public async Task A_zero_percent_forecast_starts_no_gear_move_for_the_new_stage()
    {
        // 2026-12-05 09:38 BlackLord: Undead Hordes forecast 0%, a gear prep started anyway, failed (exit 2) and was put off.
        var (host, game, engine) = MakeFw();
        game.ForecastFor = (_, stage) => stage > 12 ? 0.0 : 0.95;
        game.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "UndeadHordes", Keys = 4, HighestPassed = 12, Team = [1, 2, 3, 4, 5] });
        await engine.RunAsync(once: false, Limit());
        Assert.DoesNotContain(game.Calls, c => c.StartsWith("gear", StringComparison.Ordinal));
        Assert.DoesNotContain(game.Calls, c => c.StartsWith("fight UndeadHordes 13", StringComparison.Ordinal));
        Assert.Contains(game.Calls, c => c.StartsWith("fight UndeadHordes 12", StringComparison.Ordinal));
        Assert.Contains(host.Events, e => e.Kind == "sim" && e.Text.Contains("no gear move", StringComparison.Ordinal));
    }

    // --- dead red dots ---

    [Fact]
    public void A_dead_dot_is_held_to_the_next_utc_reset()
    {
        Assert.Equal(new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), ChoresActivity.DeadDotHoldUntil(new DateTime(2026, 12, 4, 3, 36, 29, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), ChoresActivity.DeadDotHoldUntil(new DateTime(2026, 12, 4, 23, 59, 0, DateTimeKind.Utc)));
    }

    // --- the gear driver ---

    private static UiTarget Close(bool active, bool visible = true) =>
        new("popup-close-selected", "popup (selected piece): close", null, "ChampionScreenView", new ClientRect(10, 10, 20, 20), active, true, visible, false, "p", null);

    [Fact]
    public void A_popup_close_that_is_not_active_is_nothing_to_close()
    {
        Assert.False(RaidActions.App.Input.NavigatingDriver.SelectedPopupCloseReady([]));
        Assert.False(RaidActions.App.Input.NavigatingDriver.SelectedPopupCloseReady([Close(active: false)]));
        Assert.True(RaidActions.App.Input.NavigatingDriver.SelectedPopupCloseReady([Close(active: true)]));
    }
}
