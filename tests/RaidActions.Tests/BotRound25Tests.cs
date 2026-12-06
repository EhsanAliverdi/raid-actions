using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 25: Faction Wars keys that are lost at the reset, and a Cursed City search result that waits behind other areas.</summary>
public class BotRound25Tests
{
    private static readonly DateTime Morning = new(2026, 11, 20, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Evening = new(2026, 11, 20, 16, 0, 0, DateTimeKind.Utc);

    private static (FakeHost Host, FakeFactionWarsGame Fw, AutoplayEngine Engine) Make(DateTime start)
    {
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                AreaOrder = ["classic-arena", "faction-wars"],
                ClassicArena = new ClassicArenaSettings { Enabled = true, MaxOpponentPower = 300_000 },
                FactionWars = new FactionWarsSettings { Enabled = true, GearTeam = false, RemoveGearAfter = false, StripYesterdaysTeams = false },
            },
        };
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromMinutes(30)) h.Stop = true; };
        var fw = new FakeFactionWarsGame(() => host.UtcNow) { Delay = host.DelayAsync };
        fw.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "SacredOrder", Keys = 4, HighestPassed = 10, Team = [1, 2, 3] });
        return (host, fw, new AutoplayEngine([new ClassicArenaActivity(), new FactionWarsActivity(fw)], new FakeArenaGame(() => host.UtcNow) { Tokens = 6 }, host, false));   // tokens below the near-cap margin: the arena is no longer first by itself (owner 2026-12-07)
    }

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static string FirstBattleArea(FakeHost host) => host.Events.First(e => e.Kind == "battle").Area;

    [Fact]
    public async Task Early_in_the_day_the_order_is_kept()
    {
        var (host, _, engine) = Make(Morning);
        await engine.RunAsync(once: false, Limit());
        Assert.Equal("classic-arena", FirstBattleArea(host));
    }

    [Fact]
    public async Task In_the_last_hours_of_the_day_Faction_Wars_keys_go_first()
    {
        var (host, _, engine) = Make(Evening);
        await engine.RunAsync(once: false, Limit());
        Assert.Equal("faction-wars", FirstBattleArea(host));
    }

    private static readonly DateTime Now = new(2026, 11, 25, 9, 0, 0, DateTimeKind.Utc);

    private static TaskRow Lent(string area, TodoState state = TodoState.Blocked) => new(0, "fw-return:x", "return", area, "Back to the Reserve Vault", "follow-up", state,
        DeadlineUtc: Now.Date.AddDays(1), Parent: "fw-gear:x", CreatedUtc: Now.AddMinutes(-8), UpdatedUtc: Now.AddMinutes(-8));

    [Fact]
    public void Lent_gear_with_keys_left_keeps_the_turn_only_while_Faction_Wars_acts()
    {
        Assert.NotNull(TurnHold.Pick([Lent("faction-wars")], Now, new HashSet<string> { "faction-wars" }));
        Assert.Null(TurnHold.Pick([Lent("faction-wars")], Now, new HashSet<string> { "classic-arena" }));
        Assert.Null(TurnHold.Pick([Lent("faction-wars")], Now.AddDays(1), new HashSet<string> { "faction-wars" }));
        Assert.Null(TurnHold.Pick([Lent("cursed-city")], Now, new HashSet<string> { "cursed-city" }));
    }

    [Fact]
    public async Task A_finished_search_is_urgent_and_a_running_one_is_not()
    {
        var gate = new TaskCompletionSource();
        var search = new BackgroundSearch<int, string?>();
        search.Poll(1, async _ => { await gate.Task; return "x"; }, out _, out _);
        Assert.Equal(0, search.Completed);
        gate.SetResult();
        await search.WaitAsync(1, TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.Equal(1, search.Completed);
        search.Remove(1);
        Assert.Equal(0, search.Completed);
    }
}
