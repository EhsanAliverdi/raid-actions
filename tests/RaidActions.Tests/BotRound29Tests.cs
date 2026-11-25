using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 29: what runs beside a background battle (the game's own rule), one hold event per battle, the end of a climb read at once.</summary>
public class BotRound29Tests
{
    private static readonly DateTime Start = new(2026, 11, 26, 7, 30, 0, DateTimeKind.Utc);

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    [Theory]
    [InlineData("classic-arena", false)]
    [InlineData("tag-arena", false)]
    [InlineData("live-arena", false)]
    [InlineData("cursed-city", false)]
    [InlineData("chores", false)]
    [InlineData("free-rewards", false)]
    [InlineData("doom-tower", true)]
    [InlineData("faction-wars", true)]
    [InlineData("energy", true)]
    [InlineData("clan-boss", true)]
    [InlineData("hydra", true)]
    [InlineData("chimera", true)]
    public void The_game_stops_only_the_areas_outside_its_parallel_list(string area, bool blocked) =>
        Assert.Equal(blocked, BackgroundRules.Blocks(area));

    [Fact]
    public void The_parallel_list_is_the_games_static_data()
    {
        // GameplayData.json (AutoBattleSettings.ParallelBattlesEnabledRegionIds): the arenas, Live Arena, Cursed City and Foggy Forest; never a dungeon, the campaign or the tower.
        Assert.Contains("Arena", BackgroundRules.ParallelRegions);
        Assert.Contains("Arena3x3", BackgroundRules.ParallelRegions);
        Assert.Contains("LiveArena", BackgroundRules.ParallelRegions);
        Assert.Contains("CursedCityMainBoss", BackgroundRules.ParallelRegions);
        Assert.DoesNotContain("AllianceBoss", BackgroundRules.ParallelRegions);
        Assert.DoesNotContain(BackgroundRules.ParallelRegions, r => r.StartsWith("DoomTower", StringComparison.Ordinal) || r.StartsWith("Fraction_", StringComparison.Ordinal));
    }

    [Fact]
    public void A_battles_key_stays_while_it_goes_on()
    {
        var a = new BackgroundBattleInfo(7031010, 7031001, "DoomTower", "Started", 3, 3, true);
        Assert.Equal(BackgroundRules.Key(a), BackgroundRules.Key(a with { Completed = 9, Won = 8, StageId = 7031012 }));
        Assert.NotEqual(BackgroundRules.Key(a), BackgroundRules.Key(a with { State = "Finished" }));
    }

    /// <summary>An area that plays one short turn at a time and says when.</summary>
    private sealed class Stub(string id) : IActivity
    {
        public List<DateTime> Turns { get; } = [];
        public string Id => id;
        public string Name => id;
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Now("its turn");
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
        {
            Turns.Add(ctx.Utc);
            return ctx.Host.DelayAsync(TimeSpan.FromMinutes(1), ct).ContinueWith(_ => "played", ct);
        }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Waiting, decision.Why, null, [], []);
    }

    private static async Task<(FakeHost Host, FakeArenaGame Game, Stub Arena, Stub Tower)> Run(int minutes, int climbEndsAfter, bool finishedStays = false)
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 } } };
        var game = new FakeArenaGame(() => host.UtcNow)
        {
            Delay = host.DelayAsync,
            Background = new BackgroundBattleInfo(7031010, 7031001, "DoomTower", "Started", 3, 3, true),
        };
        var arena = new Stub("classic-arena");
        var tower = new Stub("doom-tower");
        host.OnDelay = h =>
        {
            if (h.UtcNow - Start >= TimeSpan.FromMinutes(climbEndsAfter) && game.Background is { Running: true } b)
                game.Background = finishedStays ? b with { State = "Finished" } : null;
            if (h.UtcNow - Start >= TimeSpan.FromMinutes(minutes)) h.Stop = true;
        };
        await new AutoplayEngine([tower, arena], game, host, dryRun: false).RunAsync(once: false, Limit());
        return (host, game, arena, tower);
    }

    [Fact]
    public async Task The_arena_plays_and_the_tower_waits_while_the_climb_runs_with_one_event()
    {
        var (host, _, arena, tower) = await Run(minutes: 20, climbEndsAfter: 999);
        Assert.True(arena.Turns.Count >= 5, $"the arena played {arena.Turns.Count} turns");
        Assert.Empty(tower.Turns);
        // One hold event for the whole climb, not one every 5 s (BlackLord65 events of 26 Nov).
        Assert.Single(host.Events, e => e.Kind == "hold");
        Assert.DoesNotContain(host.Events, e => e.Kind == "hold" && e.Area == "doom-tower");
    }

    [Fact]
    public async Task The_held_area_starts_at_once_when_the_climb_is_over()
    {
        var (host, game, arena, tower) = await Run(minutes: 25, climbEndsAfter: 10);
        Assert.NotEmpty(tower.Turns);
        // The climb's end is read within about two minutes (the arena's chain ends for it), and the tower is not held for the rest of a hold's time.
        Assert.True(tower.Turns[0] - Start.AddMinutes(10) <= TimeSpan.FromMinutes(2.5), $"the tower started {(tower.Turns[0] - Start).TotalMinutes:0.0} min in");
        Assert.True(arena.Turns.Count > 0);
        Assert.Null(game.Background);
    }
}
