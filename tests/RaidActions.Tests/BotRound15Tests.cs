using RaidActions.App.Play;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 15 (time audit 2026-11-25): a dot that stays lit empty is looked at less and less often, an account read is reused for 8 s, a Cursed City level's locked champions are kept for the next bot.</summary>
public class BotRound15Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);

    private sealed class Jobs : IChoresGame
    {
        public List<string> Calls { get; } = [];
        public int FreeClaims { get; set; }
        public Task<IReadOnlyList<(string Button, string Dot)>> VillageRedDotsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, string)>>([]);
        public Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct) => Task.FromResult(false);
        public Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public bool MasteryRequested() => false;
        public Task<string> ApplyMasteriesAsync(CancellationToken ct) => Task.FromResult("");
        public Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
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

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 4)]
    [InlineData(2, 8)]
    [InlineData(3, 12)]
    [InlineData(9, 12)]
    public void The_wait_doubles_with_each_empty_run_up_to_the_cap(int emptyRuns, int hours) =>
        Assert.Equal(TimeSpan.FromHours(hours), ChoresActivity.NotClaimableAfter(emptyRuns));

    /// <summary>One look at the dots and, when the dot brought the job, its run: true when the job ran.</summary>
    private static async Task<bool> LookAndRun(PlayContext ctx, ChoresActivity chores)
    {
        chores.LookAtDots(ctx, Shop, true);
        if (!chores.RewardsBrought(ctx)) return false;
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        return true;
    }

    [Fact]
    public async Task A_dot_that_stays_lit_empty_is_left_4_then_8_then_12_hours()
    {
        var (ctx, host, chores, jobs) = Make();
        Assert.True(await LookAndRun(ctx, chores));                       // run 1: nothing claimed
        Assert.False(await LookAndRun(ctx, chores));                      // judged: left 4 h
        host.UtcNow += TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1);
        Assert.True(await LookAndRun(ctx, chores));                       // run 2: nothing again
        Assert.False(await LookAndRun(ctx, chores));                      // left 8 h now
        host.UtcNow += TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1);
        Assert.False(await LookAndRun(ctx, chores));                      // 4 h would have been enough before
        host.UtcNow += TimeSpan.FromHours(4);
        Assert.True(await LookAndRun(ctx, chores));                       // run 3
        Assert.False(await LookAndRun(ctx, chores));
        host.UtcNow += TimeSpan.FromHours(11);
        Assert.False(await LookAndRun(ctx, chores));
        host.UtcNow += TimeSpan.FromHours(1.5);
        Assert.True(await LookAndRun(ctx, chores));                       // capped at 12 h
        Assert.Equal(4, jobs.Calls.Count);
    }

    [Fact]
    public async Task A_claim_or_a_dot_that_goes_out_starts_the_wait_again_at_4_hours()
    {
        var (ctx, host, chores, jobs) = Make();
        await LookAndRun(ctx, chores);
        await LookAndRun(ctx, chores);
        host.UtcNow += TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1);
        await LookAndRun(ctx, chores);
        await LookAndRun(ctx, chores);                                    // 8 h now
        chores.LookAtDots(ctx, [], true);                                 // the dot went out
        chores.LookAtDots(ctx, Shop, true);                               // and came back: a new dot
        Assert.True(chores.RewardsBrought(ctx));
        await chores.RunTurnAsync(ctx, CancellationToken.None);           // nothing again: the first empty run after a new dot
        Assert.False(await LookAndRun(ctx, chores));
        host.UtcNow += TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1);
        Assert.True(await LookAndRun(ctx, chores));                       // 4 h, not 8: the streak went with the dot

        jobs.FreeClaims = 1;
        await chores.RunTurnAsync(ctx, CancellationToken.None);           // a claim ends the streak too
        jobs.FreeClaims = 0;
        await LookAndRun(ctx, chores);
    }

    [Fact]
    public async Task The_empty_runs_in_a_row_are_kept_for_the_next_bot()
    {
        var (ctx, host, chores, _) = Make();
        await LookAndRun(ctx, chores);
        await LookAndRun(ctx, chores);
        host.UtcNow += TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1);
        await LookAndRun(ctx, chores);
        await LookAndRun(ctx, chores);                                    // 8 h
        var saved = chores.SaveState()!;

        var (ctx2, host2, chores2, _) = Make();
        host2.UtcNow = host.UtcNow;
        chores2.LoadState(saved, host.UtcNow);
        host2.UtcNow += TimeSpan.FromHours(5);                            // past 4 h, inside 8 h
        chores2.LookAtDots(ctx2, Shop, true);
        Assert.False(chores2.RewardsBrought(ctx2));
        host2.UtcNow += TimeSpan.FromHours(4);
        chores2.LookAtDots(ctx2, Shop, true);
        Assert.True(chores2.RewardsBrought(ctx2));
    }

    [Fact]
    public void An_account_read_is_reused_for_8_seconds_without_input_and_not_after_input()
    {
        var started = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        var done = started.AddSeconds(2.4);
        var before = started.AddSeconds(-5);
        Assert.True(AccountReadReuse.Fresh(done.AddSeconds(5.5), started, done, before));    // the old 3 s window said no
        Assert.True(AccountReadReuse.Fresh(done.AddSeconds(7.9), started, done, before));
        Assert.False(AccountReadReuse.Fresh(done.AddSeconds(8.1), started, done, before));
        Assert.False(AccountReadReuse.Fresh(done.AddSeconds(1), started, done, started.AddSeconds(1)));   // input while it was read
        Assert.False(AccountReadReuse.Fresh(done.AddSeconds(1), started, done, done.AddSeconds(0.5)));    // input after it
        Assert.False(AccountReadReuse.Fresh(done.AddSeconds(1), started, done, null));                    // input time unknown: read again
        Assert.False(AccountReadReuse.Fresh(started, started, done, before));                             // a clock step back
    }

    private static string TempFile() => Path.Combine(Path.GetTempPath(), "bot15-" + Guid.NewGuid().ToString("N"), "cc-disabled.json");

    [Fact]
    public void Locked_champions_of_a_level_survive_a_restart_within_the_rotation_and_a_day()
    {
        var path = TempFile();
        var rotation = new DateTime(2026, 11, 24, 6, 0, 0, DateTimeKind.Utc);
        var since = new DateTime(2026, 11, 25, 3, 10, 0, DateTimeKind.Utc);
        try
        {
            CcDisabledStore.Save(path, rotation, since, new Dictionary<int, HashSet<int>> { [10011020] = [793, 1, 3], [10011015] = [], [10011005] = [2144] });
            var (levels, learnt) = CcDisabledStore.Load(path, rotation, since.AddHours(5));
            Assert.Equal(2, levels.Count);                                  // a level with nobody disabled is not kept
            Assert.Equal(new HashSet<int> { 793, 1, 3 }, levels[10011020]);
            Assert.Equal(since, learnt);

            Assert.Empty(CcDisabledStore.Load(path, rotation.AddDays(1), since.AddHours(5)).Levels);   // a new rotation: learnt afresh
            Assert.Empty(CcDisabledStore.Load(path, null, since.AddHours(5)).Levels);
            Assert.Empty(CcDisabledStore.Load(path, rotation, since + CcDisabledStore.MaxAge + TimeSpan.FromMinutes(1)).Levels);   // a day old
            Assert.Empty(CcDisabledStore.Load(path, rotation, since.AddHours(-1)).Levels);                                          // from the future: not trusted
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public void A_missing_or_broken_file_is_an_empty_list()
    {
        var path = TempFile();
        var now = DateTime.UtcNow;
        Assert.Empty(CcDisabledStore.Load(path, null, now).Levels);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, "{ not json");
            var (levels, since) = CcDisabledStore.Load(path, null, now);
            Assert.Empty(levels);
            Assert.Null(since);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }
}
