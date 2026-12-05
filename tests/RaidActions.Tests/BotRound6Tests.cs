using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 6 (2026-11-25, Ehsan): red dots in the village are priority over everything; a dot's job repeats while it claims, and a dot that stays lit with nothing to claim is left.</summary>
public class BotRound6Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);

    private sealed class Jobs : IChoresGame
    {
        public List<string> Calls { get; } = [];
        public int FreeClaims { get; set; } = 1;
        public int PassClaims { get; set; }
        public Task<IReadOnlyList<(string Button, string Dot)>> VillageRedDotsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, string)>>([]);
        public Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct) => Task.FromResult(false);
        public Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct) { Calls.Add("inbox"); return Task.FromResult(0); }
        public bool MasteryRequested() => false;
        public Task<string> ApplyMasteriesAsync(CancellationToken ct) => Task.FromResult("");
        public Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct) { Calls.Add("pit"); return Task.FromResult<string?>(null); }
        public Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct) { Calls.Add("pass"); return Task.FromResult(PassClaims); }
        public Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct) { Calls.Add("free"); return Task.FromResult(FreeClaims); }
        public Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct, int attemptsLeft = 1) => Task.FromResult<ArtifactOutcome?>(null);
    }

    private static AutoplaySettings Settings() => new()
    {
        Enabled = true,
        Pacing = new PacingSettings { SessionMinutes = 0 },
        Chores = new ChoresSettings { Enabled = true, ClanCheckIn = false, MarketShards = false, ArtifactUpgrades = false, TavernLevelUps = false, Cleanup = new() { Enabled = false } },
    };

    private static (PlayContext Ctx, FakeHost Host, ChoresActivity Chores, Jobs Jobs) Make()
    {
        var host = new FakeHost(Start) { Settings = Settings() };
        var jobs = new Jobs();
        return (new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add), host, new ChoresActivity(jobs), jobs);
    }

    private static readonly IReadOnlyList<(string Button, string Dot)> Shop = [("ShopButton", "Indicator_h")];

    [Fact]
    public async Task A_job_that_claims_runs_again_at_once_while_its_dot_stays_lit_then_is_left()
    {
        var (ctx, host, chores, jobs) = Make();
        for (var i = 0; i < 6; i++)
        {
            chores.LookAtDots(ctx, Shop, fromArrival: true);
            if (chores.RewardsBrought(ctx)) await chores.RunTurnAsync(ctx, CancellationToken.None);
        }
        Assert.Equal(ChoresActivity.MaxDotRepeats, jobs.Calls.Count(c => c == "free"));
        Assert.Single(host.Events, e => e.Text.Contains("dot stays lit", StringComparison.Ordinal));   // logged once, in words
        Assert.False(chores.RewardsBrought(ctx));
    }

    [Fact]
    public async Task A_job_that_claimed_nothing_marks_the_dot_not_claimable_until_it_goes_out_and_comes_back()
    {
        var (ctx, host, chores, jobs) = Make();
        jobs.FreeClaims = 0;
        chores.LookAtDots(ctx, Shop, true);
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        chores.LookAtDots(ctx, Shop, true);                      // still lit, nothing claimed: left
        Assert.False(chores.RewardsBrought(ctx));
        host.UtcNow += TimeSpan.FromMinutes(90);
        chores.LookAtDots(ctx, Shop, true);                      // the hours have not passed
        Assert.False(chores.RewardsBrought(ctx));
        Assert.Single(jobs.Calls, "free");
        chores.LookAtDots(ctx, [], true);                        // the dot went out
        chores.LookAtDots(ctx, Shop, true);                      // and came back
        Assert.True(chores.RewardsBrought(ctx));
    }

    [Fact]
    public async Task A_left_dot_is_not_tried_again_after_the_hours_only_when_it_changes()
    {
        var (ctx, host, chores, jobs) = Make();
        jobs.FreeClaims = 0;
        chores.LookAtDots(ctx, Shop, true);
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        chores.LookAtDots(ctx, Shop, true);
        host.UtcNow += TimeSpan.FromHours(1);
        chores.LookAtDots(ctx, Shop, true);
        Assert.False(chores.RewardsBrought(ctx));
        host.UtcNow += TimeSpan.FromHours(13);   // 2026-12-05: a dead dot is checked once a day: hours later it is still left
        chores.LookAtDots(ctx, Shop, true);
        Assert.False(chores.RewardsBrought(ctx));
        host.UtcNow = host.UtcNow.Date.AddDays(1).AddMinutes(1);   // the UTC reset brings it back again (round 43's 3-day hold left new rewards unclaimed)
        chores.LookAtDots(ctx, Shop, true);
        Assert.True(chores.RewardsBrought(ctx));
    }

    [Fact]
    public async Task Pass_runs_again_for_a_lit_dot_in_the_same_run()
    {
        var (ctx, _, chores, jobs) = Make();
        jobs.PassClaims = 1;
        IReadOnlyList<(string, string)> dots = [("EventsButton", "Indicator_h")];
        chores.LookAtDots(ctx, dots, true);
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        chores.LookAtDots(ctx, dots, true);
        Assert.True(chores.RewardsBrought(ctx));
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Equal(2, jobs.Calls.Count(c => c == "pass"));
    }

    /// <summary>An area that is urgent all the time.</summary>
    private sealed class UrgentArena(FakeHost host) : IActivity
    {
        public int Runs { get; private set; }
        public string Id => "classic-arena";
        public string Name => "Classic Arena";
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Now("free refresh");
        public bool Urgent(PlayContext ctx) => true;
        public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct) { Runs++; await host.DelayAsync(TimeSpan.FromMinutes(1), ct); return "refresh"; }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Playing, "", null, [], []);
    }

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    [Fact]
    public async Task The_engine_reads_the_dots_on_arrival_and_runs_their_jobs_before_an_urgent_area()
    {
        var host = new FakeHost(Start) { Settings = Settings(), OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(20)) h.Stop = true; } };
        var jobs = new Jobs();
        var arena = new UrgentArena(host);
        var fake = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync, VillageDots = Shop };
        var engine = new AutoplayEngine([arena, new ChoresActivity(jobs)], fake, host, false);
        await engine.RunAsync(once: false, Limit());
        Assert.Equal(ChoresActivity.MaxDotRepeats, jobs.Calls.Count(c => c == "free"));
        Assert.Equal("chores", host.Events.First(e => e.Kind == "turn").Area);   // the first turn was the Shop's, not the urgent arena's
        Assert.True(arena.Runs > 0);
    }

    [Fact]
    public async Task Without_a_village_dot_an_urgent_area_still_goes_first()
    {
        var host = new FakeHost(Start) { Settings = Settings(), OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(5)) h.Stop = true; } };
        var jobs = new Jobs();
        var arena = new UrgentArena(host);
        var fake = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync, VillageDots = [] };
        var engine = new AutoplayEngine([arena, new ChoresActivity(jobs)], fake, host, false);
        await engine.RunAsync(once: false, Limit());
        Assert.Empty(jobs.Calls);
    }
}
