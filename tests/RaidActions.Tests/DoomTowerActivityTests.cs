using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Auto Play's Doom Tower on a fake tower: every silver and gold key spent on beaten stages, kept keys kept, a quest first.</summary>
public class DoomTowerActivityTests
{
    private static readonly DateTime Start = new(2026, 10, 31, 1, 0, 0, DateTimeKind.Utc);

    private static DtStage S(int id, int status) => new(id, DoomTowerRules.KindOf(id, false), status, DoomTowerRules.FloorOf(id), DoomTowerRules.HardOf(id));

    private static (FakeHost Host, FakeDoomTowerGame Game, AutoplayEngine Engine) Make(DoomTowerSettings dt)
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, DoomTower = dt } };
        var game = new FakeDoomTowerGame();
        game.Stages.AddRange([S(7021801, 2), S(7021802, 1), S(7021040, 2), S(7021050, 2), S(7021060, 1)]);
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromHours(3)) h.Stop = true; };
        return (host, game, new AutoplayEngine([new DoomTowerActivity(game)], Arena = new FakeArenaGame(() => host.UtcNow), host, false));
    }

    [ThreadStatic] private static FakeArenaGame? Arena;

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    [Fact]
    public async Task Silver_keys_replay_the_highest_boss_and_gold_goes_to_the_open_boss()
    {
        var (_, game, engine) = Make(new DoomTowerSettings { Enabled = true });
        (game.Silver, game.Gold) = (2, 2);
        await engine.RunAsync(once: false, Limit());
        // Gold first (Ehsan 2026-11-26: silver only once the gold keys are finished), then the two silver keys on the beaten boss: one Super Raid (x2) battle.
        Assert.Equal(["fight 7021060", "fight 7021060", "fight 7021050"], game.Calls);
        Assert.Equal([false, false, true], game.Supers);
        Assert.Equal((0d, 0d), (game.Silver, game.Gold));
    }

    [Fact]
    public async Task One_visit_chains_battles_until_the_keys_run_out_and_stops_at_a_loss()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, DoomTower = new DoomTowerSettings { Enabled = true, KeepGold = 1 } } };
        var game = new FakeDoomTowerGame();
        game.Stages.AddRange([S(7021801, 2), S(7021802, 1), S(7021040, 2), S(7021050, 2), S(7021060, 1)]);
        (game.Silver, game.Gold) = (3, 3);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        var result = await new DoomTowerActivity(game).RunTurnAsync(ctx, CancellationToken.None);
        // 2 gold (1 kept) first, then 3 silver (a Super Raid battle, then a replay from the result screen), in ONE visit.
        Assert.Equal(["fight 7021060", "fight 7021060", "fight 7021050", "replay 7021050"], game.Calls);
        Assert.Equal((0d, 1d), (game.Silver, game.Gold));
        Assert.Contains("4 battles in a row", result, StringComparison.Ordinal);

        var game2 = new FakeDoomTowerGame();
        game2.Stages.AddRange([S(7021050, 2), S(7021060, 1)]);
        (game2.Silver, game2.Gold) = (3, 3);
        game2.Loses.Add(7021060);   // the first battle (gold first) is lost: the chain stops there
        var result2 = await new DoomTowerActivity(game2).RunTurnAsync(ctx, CancellationToken.None);
        Assert.Single(game2.Calls);
        Assert.StartsWith("Defeat", result2, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kept_keys_stay_and_a_lost_boss_is_not_tried_again()
    {
        var (_, game, engine) = Make(new DoomTowerSettings { Enabled = true, KeepGold = 2 });
        (game.Silver, game.Gold) = (3, 2);
        game.Loses.Add(7021050);
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(["fight 7021050", "fight 7021040"], game.Calls);
        Assert.Equal(2, game.Gold);
    }

    [Fact]
    public async Task The_map_read_is_kept_for_the_next_bot_on_the_account()
    {
        var (host, game, engine) = Make(new DoomTowerSettings { Enabled = true });
        (game.Silver, game.Gold) = (0, 0);
        await engine.RunAsync(once: false, Limit());
        Assert.True(host.States.ContainsKey(DoomTowerActivity.AreaId));

        // The next bot, half an hour after the last read: it knows the map and does not open the tower to read it.
        var next = new DoomTowerActivity(game);
        var saved = host.States[DoomTowerActivity.AreaId];
        host.UtcNow = System.Text.Json.JsonDocument.Parse(saved).RootElement.GetProperty("readAt").GetDateTime().ToUniversalTime() + TimeSpan.FromMinutes(30);
        next.LoadState(saved, host.UtcNow);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false);
        var why = next.Decide(ctx).Why;
        Assert.DoesNotContain("reading", why);
    }

    [Fact]
    public async Task The_Normal_tower_is_climbed_when_no_key_has_anything_to_do_even_with_Climb_off()
    {
        var (_, game, engine) = Make(new DoomTowerSettings { Enabled = true, Climb = false });
        game.Stages.Clear(); // nothing for the keys: climbing is what is left
        (game.Silver, game.Gold, game.NormalDone) = (0, 5, false);
        await engine.RunAsync(once: false, Limit());
        Assert.True(game.NormalClimbs > 0);
        Assert.Equal(0, game.Climbs);
    }

    [Fact]
    public async Task Hard_climbing_comes_once_the_Normal_tower_has_no_floor_left()
    {
        var (_, game, engine) = Make(new DoomTowerSettings { Enabled = true, Climb = true });
        game.Stages.Clear(); // nothing for the keys: climbing is what is left
        (game.Silver, game.Gold, game.NormalDone) = (0, 5, true);
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(0, game.NormalClimbs);
        Assert.True(game.Climbs > 0);
    }

    [Fact]
    public async Task With_no_key_in_the_account_the_tower_is_not_opened()
    {
        var (_, game, engine) = Make(new DoomTowerSettings { Enabled = true, Climb = true });
        (game.Silver, game.Gold, game.NormalDone) = (0, 0, false);
        Arena!.Resources = new() { [DoomTowerRules.Gold] = 0, [DoomTowerRules.Silver] = 0 };
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(0, game.NormalClimbs + game.Climbs + game.Reads);
    }

    private static async Task<(FakeDoomTowerGame Game, string Result)> Chain(double silver, Action<FakeDoomTowerGame>? set = null)
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, DoomTower = new DoomTowerSettings { Enabled = true, UseGold = false } } };
        var game = new FakeDoomTowerGame();
        game.Stages.AddRange([S(7021030, 2), S(7021040, 1)]);
        game.Silver = silver;
        set?.Invoke(game);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        return (game, await new DoomTowerActivity(game).RunTurnAsync(ctx, CancellationToken.None));
    }

    [Fact]
    public async Task A_won_boss_is_replayed_from_the_result_screen_with_Super_Raid_while_the_keys_cover_it()
    {
        var (game, result) = await Chain(5);
        Assert.Equal(["fight 7021030", "replay 7021030", "replay 7021030"], game.Calls);
        Assert.Equal([true, true, false], game.Supers);
        Assert.Equal(0d, game.Silver);
        Assert.Equal(2, game.Reads); // the first look, and the last one that finds no key left
        Assert.Contains("3 battles in a row", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_Super_Raid_box_each_replay_costs_one_battle_of_keys()
    {
        var (game, _) = await Chain(3, g => g.NoSuperRaid = true);
        Assert.Equal(["fight 7021030", "replay 7021030", "replay 7021030"], game.Calls);
        Assert.Equal(0d, game.Silver);
    }

    [Fact]
    public async Task A_loss_ends_the_chain_and_a_missing_replay_takes_the_long_way()
    {
        var (lost, r) = await Chain(5, g => g.Loses.Add(7021030));
        Assert.Single(lost.Calls);
        Assert.StartsWith("Defeat", r, StringComparison.Ordinal);

        var (longWay, _) = await Chain(3, g => g.NoResultScreen = true);
        Assert.Equal(["fight 7021030", "fight 7021030"], longWay.Calls);
        Assert.Equal(3, longWay.Reads);
    }
}
