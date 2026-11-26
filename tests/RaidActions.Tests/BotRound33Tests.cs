using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 33: a crypt's runs in one go with Replay from the result screen, the Doom Tower boss at once after a plain-floor auto-climb.</summary>
public class BotRound33Tests
{
    private static readonly DateTime Start = new(2026, 11, 26, 6, 0, 0, DateTimeKind.Utc);

    private static (FakeHost Host, FakeFactionWarsGame Game, PlayContext Ctx) FwSetup(bool resultOpen)
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, FactionWars = new FactionWarsSettings { Enabled = true } },
        };
        var game = new FakeFactionWarsGame(() => host.UtcNow) { ResultStaysOpen = resultOpen };
        game.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "SacredOrder", Keys = 12, HighestPassed = 21, Team = [1, 2, 3, 4, 5] });
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        return (host, game, ctx);
    }

    [Fact]
    public async Task A_crypts_runs_after_the_first_are_replays_from_the_result_screen_and_the_screen_is_closed_at_the_end()
    {
        var (_, game, ctx) = FwSetup(resultOpen: true);
        var activity = new FactionWarsActivity(game);
        await activity.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Equal(1, game.Calls.Count(c => c.StartsWith("fight", StringComparison.Ordinal)));
        Assert.True(game.Calls.Count(c => c.StartsWith("replay", StringComparison.Ordinal)) >= 1);
        Assert.Equal(game.Calls.Count(c => c.StartsWith("replay", StringComparison.Ordinal)), activity.Replays);
        Assert.Equal("leave-result", game.Calls[^1]);   // the chain ended on its keys and the open result was closed
    }

    [Fact]
    public async Task Without_an_open_result_every_run_is_the_long_way_as_before()
    {
        var (_, game, ctx) = FwSetup(resultOpen: false);
        var activity = new FactionWarsActivity(game);
        await activity.RunTurnAsync(ctx, CancellationToken.None);
        Assert.True(game.Calls.Count(c => c.StartsWith("fight", StringComparison.Ordinal)) >= 2);
        Assert.Equal(0, activity.Replays);
        Assert.DoesNotContain("leave-result", game.Calls);
    }

    private static DtStage S(int id, int status) => new(id, DoomTowerRules.KindOf(id, false), status, DoomTowerRules.FloorOf(id), DoomTowerRules.HardOf(id));

    [Fact]
    public async Task A_Doom_Tower_auto_climb_that_ended_without_a_loss_makes_the_area_full_at_once_and_a_loss_does_not()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, DoomTower = new DoomTowerSettings { Enabled = true, KeepGold = 1 } } };
        var game = new FakeDoomTowerGame();
        game.Stages.AddRange([S(7021801, 2), S(7021802, 1), S(7021040, 2), S(7021050, 2), S(7021060, 1)]);
        (game.Silver, game.Gold) = (0, 3);
        var dt = new DoomTowerActivity(game);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        await dt.RunTurnAsync(ctx, CancellationToken.None);          // reads the map with a gold key kept
        ctx.Hold("doom-tower:climb-normal", Start.AddDays(1), "test: the plain climb is not due");
        Assert.False(dt.Full(ctx));
        dt.AutoClimbEnded(ctx, new BackgroundBattleInfo(7031061, 7031001, "DoomTower", "Finished", 5, 4, true));   // lost at a floor: nothing urgent
        Assert.False(dt.Full(ctx));
        dt.AutoClimbEnded(ctx, new BackgroundBattleInfo(7031061, 7031001, "DoomTower", "Finished", 5, 5, true));
        Assert.True(dt.Full(ctx) && dt.Urgent(ctx));                // the boss floor it stopped at is fought at once
        await dt.RunTurnAsync(ctx, CancellationToken.None);
        Assert.False(dt.Full(ctx));
    }
}
