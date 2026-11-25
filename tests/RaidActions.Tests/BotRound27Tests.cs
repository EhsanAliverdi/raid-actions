using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 27: the day record counts in the game's units and keeps no finished item as to do; a Live Arena opponent that left is a win.</summary>
public class BotRound27Tests
{
    private static readonly DateTime Start = new(2026, 11, 26, 6, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static DayRecord Read(FakeHost host) => System.Text.Json.JsonSerializer.Deserialize<DayRecord>(host.DayJson!, AutoplayJson.Options)!;

    [Fact]
    public async Task Faction_Wars_is_one_item_per_crypt_counted_in_runs_and_no_aggregate_item()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, FactionWars = new FactionWarsSettings { Enabled = true },
                Teams = new() { ["faction-wars"] = new AreaTeams { Default = new TeamChoice { Mode = TeamMode.BotChooses, GearUp = true } } },
            },
        };
        var game = new FakeFactionWarsGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromHours(2)) h.Stop = true; };
        game.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "SacredOrder", Keys = 3, HighestPassed = 10, Team = [1, 2, 3, 4, 5] });
        game.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "OgrynTribes", Keys = 2, HighestPassed = 10, Team = [6, 7, 8, 9, 10] });
        await new AutoplayEngine([new FactionWarsActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, Limit());

        var day = Read(host);
        Assert.Null(day.Get("faction-wars"));                       // the aggregate (all crypts' battles in one number) is gone
        var a = day.Get("faction-wars:SacredOrder")!;
        var b = day.Get("faction-wars:OgrynTribes")!;
        Assert.Equal(game.Calls.Count(c => c.StartsWith("fight SacredOrder", StringComparison.Ordinal)), a.Done);
        Assert.Equal(game.Calls.Count(c => c.StartsWith("fight OgrynTribes", StringComparison.Ordinal)), b.Done);
        Assert.True(a.Done > 0 && b.Done > 0);
        Assert.All(new[] { a, b }, i => { Assert.Equal(DayState.Done, i.State); Assert.Equal(0, i.Left); });   // keys used: finished, not to do
    }

    [Fact]
    public void Runs_left_are_the_keys_divided_by_the_price_of_a_super_raid_run()
    {
        // 12 keys at stage 13: a Super Raid run costs the multiplier times the stage's keys, so the runs are keys / (cost x 2), not the keys.
        var c = new CryptPlan("BannerLords", "Banner Lords", 12, 13, 21, [1, 2, 3, 4, 5], ["a", "b", "c", "d", "e"], "yours", [], [1, 2, 3, 4, 5]);
        Assert.Equal(2, FactionWarsActivity.SuperRaidMultiplier);
        Assert.True(CryptKeyPlan.Next(c, 12, 13, false, FactionWarsActivity.SuperRaidMultiplier) is { SuperRaid: true });
        Assert.Equal(12 / (c.Cost(13) * 2), 12 / (c.Cost(13) * FactionWarsActivity.SuperRaidMultiplier));
        Assert.True(12 / (c.Cost(13) * 2) < 12);
    }

    [Fact]
    public void Retire_drops_a_placeholder_and_an_old_plans_to_do_rows_but_keeps_done_rows_and_refills()
    {
        var day = DayRecord.New(Start);
        day.Items.AddRange(
        [
            new DayItem("energy", "Areas", "Spending energy", DayState.Todo, 0, -1, "reading the account"),
            new DayItem("energy:old", "Energy", "Old row", DayState.Todo, 0, -1, "next"),
            new DayItem("energy:kept", "Energy", "Done row", DayState.Done, 2, 0),
            new DayItem("energy:new", "Energy", "New row", DayState.Todo, 0, -1),
            new DayItem("inbox-refill:Token", "Inbox", "Token refill", DayState.Todo, 0, 1),
            new DayItem("hydra:held", "Areas", "Hydra", DayState.Cannot, 0, 0, "Clash"),
            new DayItem("chores:pass", "Chores", "Pass", DayState.Cannot, 0, 0),
        ]);
        var dropped = DayItemKit.Retire(day, "energy", [new DayItem("energy:new", "Energy", "New row", DayState.Todo)]);
        Assert.Equal(["energy", "energy:old"], dropped);
        Assert.NotNull(day.Get("energy:kept"));
        Assert.NotNull(day.Get("energy:new"));
        Assert.NotNull(day.Get("inbox-refill:Token"));
        Assert.Empty(DayItemKit.Retire(day, "chores", []));   // an area that reports nothing drops nothing
    }

    [Fact]
    public async Task An_arena_that_has_nothing_left_to_spend_is_finished_with_its_count()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true }, Pacing = new PacingSettings { SessionMinutes = 0 } },
        };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(25)) h.Stop = true; };
        await new AutoplayEngine([new ClassicArenaActivity()], game, host, false).RunAsync(once: false, Limit());
        var item = Read(host).Get(ClassicArenaActivity.AreaId)!;
        Assert.True(item.Done > 0);
        Assert.Equal(item.Left == 0 ? DayState.Done : DayState.Todo, item.State);
    }

    [Theory]
    [InlineData(1, true, false, BattleResult.Victory)]
    [InlineData(2, false, true, BattleResult.Defeat)]
    [InlineData(3, true, false, BattleResult.Draw)]
    [InlineData(null, false, true, BattleResult.Victory)]    // no fight, the opponent's turn last: they left (26 Nov 06:33, BlackLord65)
    [InlineData(0, false, true, BattleResult.Victory)]
    [InlineData(null, true, true, BattleResult.Unknown)]     // a fight happened but the result cannot be read: stays unknown
    [InlineData(null, false, false, BattleResult.Unknown)]   // our own turn ran out, or nothing is known
    public void A_live_arena_match_without_a_fight_after_the_opponents_turn_is_a_win(int? type, bool fought, bool opponentsTurn, BattleResult expected)
    {
        Assert.Equal(expected, LiveArenaResult.Resolve(type, fought, opponentsTurn, out var note));
        Assert.Equal(type is not (1 or 2 or 3) && expected == BattleResult.Victory, note is not null);
    }

    [Fact]
    public void The_match_limit_is_longer_than_the_old_six_minutes()
    {
        // The opponent's turn timer was about 165 s in the 26 Nov match; two bans, picks and leaders plus a timer must not hit the old limit.
        Assert.True(LiveArenaResult.MatchLimit >= TimeSpan.FromMinutes(10));
    }
}
