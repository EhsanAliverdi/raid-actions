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
        // The quests not read in this run (no free-rewards area here): the page's order, not "Faction Wars first" (owner 2026-12-12), which waits for the read.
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

/// <summary>10 Dec 13:22, BlackLord65: the village stood still 80 s while a crypt's stages were simulated; the day's forecasts now run beside the bot.</summary>
public class FactionWarsForecastAheadTests
{
    [Fact]
    public async Task Every_open_crypt_is_forecast_once_the_day_is_read_not_at_its_own_turn()
    {
        var start = new DateTime(2026, 11, 20, 3, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                FactionWars = new FactionWarsSettings { Enabled = true, GearTeam = false, RemoveGearAfter = false, StripYesterdaysTeams = false },
            },
        };
        var fw = new FakeFactionWarsGame(() => host.UtcNow) { Delay = host.DelayAsync, Forecast = 0.95 };
        fw.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "SacredOrder", Keys = 4, HighestPassed = 10, Team = [1, 2, 3] });
        fw.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "Dwarves", Keys = 4, HighestPassed = 8, Team = [4, 5, 6] });
        var engine = new AutoplayEngine([new FactionWarsActivity(fw)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        // One turn plays one crypt; the other crypt's forecast was asked as well (in the background), so its own turn does not wait for it.
        for (var i = 0; i < 50 && !Snapshot(fw).Any(f => f.StartsWith("Dwarves", StringComparison.Ordinal)); i++) await Task.Delay(100);
        Assert.Contains(Snapshot(fw), f => f.StartsWith("Dwarves", StringComparison.Ordinal));
        Assert.Contains(Snapshot(fw), f => f.StartsWith("SacredOrder", StringComparison.Ordinal));
    }

    private static List<string> Snapshot(FakeFactionWarsGame fw) { lock (fw.Forecasts) return [.. fw.Forecasts]; }
}
