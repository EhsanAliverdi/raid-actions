using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 29: the gem Mine's own job (read from the game, confirmed by the gem count) and the Market checked after the game's own refresh time.</summary>
public class BotRound29ChoresTests
{
    private static readonly DateTime Start = new(2026, 11, 26, 7, 30, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, true, 900, true)]      // the game's flag says collect
    [InlineData(null, false, 900, false)]    // the game says not yet
    [InlineData(null, null, 900, true)]      // flag not read: gems mined
    [InlineData(null, null, 0, false)]
    [InlineData(true, true, 900, false)]     // a locked mine has none
    public void Gems_wait_when_the_game_says_so(bool? locked, bool? available, int mined, bool waiting) =>
        Assert.Equal(waiting, new GemMineState(locked, false, available, mined, 1500).Waiting);

    [Fact]
    public void The_mines_state_reads_in_words() =>
        Assert.Equal("900 of 1,500 gems mined, collect available", new GemMineState(false, false, true, 900, 1500).Describe());

    private sealed class Jobs : IChoresGame
    {
        public List<string> Calls { get; } = [];
        public GemMineOutcome Mine { get; set; } = new("nothing waits", 0, true, false);
        public DateTime? Refresh { get; set; }
        public Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct) { Calls.Add("market"); return Task.FromResult<IReadOnlyList<string>>([]); }
        public Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct) => Task.FromResult(false);
        public Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public bool MasteryRequested() => false;
        public Task<string> ApplyMasteriesAsync(CancellationToken ct) => Task.FromResult("");
        public Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct) { Calls.Add("free"); return Task.FromResult(0); }
        public Task<GemMineOutcome> CollectGemMineAsync(bool dryRun, CancellationToken ct) { Calls.Add("gems"); return Task.FromResult(Mine); }
        public DateTime? MarketNextRefreshUtc() => Refresh;
        public Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct, int attemptsLeft = 1) => Task.FromResult<ArtifactOutcome?>(null);
    }

    private static (FakeHost Host, PlayContext Ctx) Chores(bool market = false)
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true,
                Chores = new ChoresSettings
                {
                    Enabled = true, RedDots = false, FreeItems = true, ClanCheckIn = false, MarketShards = market, MarketEveryMinutes = 30, ArtifactUpgrades = false, TavernLevelUps = false,
                    InboxExpiringTokens = false, PassRewards = false, SparringPit = false, Cleanup = new() { Enabled = false },
                },
            },
        };
        return (host, new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add) { Day = DayRecord.New(Start) });
    }

    [Fact]
    public async Task The_mine_has_its_own_job_that_collects_logs_and_shows_on_the_daily_chores()
    {
        var (host, ctx) = Chores();
        var jobs = new Jobs { Mine = new GemMineOutcome("collected 1,200 gems from the Mine (1,200 of 1,500 gems mined, collect available; 100 to 1,300)", 1200, true, true) };
        var chores = new ChoresActivity(jobs);
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Equal(["gems"], jobs.Calls);   // its own job: the free-shop job did not go
        Assert.Contains(host.Events, e => e.Area == "chores" && e.Kind == "gems" && e.Text.Contains("collected 1,200 gems"));
        var item = Assert.Single(chores.DayItems(ctx)!, i => i.Id == "chores:gems");
        Assert.Equal(DayState.Done, item.State);
        Assert.Contains("collected 1,200 gems", item.Status);
        Assert.Equal(DayKinds.Chores, DayKinds.KindOf(item));
    }

    /// <summary>Runs the turns that are due now (the first look at everything), at most ten.</summary>
    private static async Task Drain(ChoresActivity chores, PlayContext ctx)
    {
        for (var i = 0; i < 10 && chores.Decide(ctx).Act; i++) await chores.RunTurnAsync(ctx, CancellationToken.None);
    }

    [Fact]
    public async Task A_look_with_no_gems_waiting_logs_no_event_and_the_next_look_is_hours_away()
    {
        var (host, ctx) = Chores();
        var jobs = new Jobs();
        var chores = new ChoresActivity(jobs);
        await Drain(chores, ctx);
        Assert.DoesNotContain(host.Events, e => e.Kind == "gems");
        Assert.Contains("nothing waits", ctx.Day.Jobs["gems"].Text);
        Assert.False(chores.Decide(ctx).Act);
        host.UtcNow = Start.AddHours(3).AddMinutes(1);
        Assert.Equal("gems", chores.Decide(ctx).Why);
        await Drain(chores, ctx);
        Assert.Equal(2, jobs.Calls.Count(c => c == "gems"));
    }

    [Fact]
    public async Task The_mines_red_dot_brings_the_job_at_once()
    {
        var (host, ctx) = Chores();
        var jobs = new Jobs();
        var chores = new ChoresActivity(jobs);
        await Drain(chores, ctx);                                                   // the first look at everything
        host.UtcNow = Start.AddMinutes(20);
        Assert.False(chores.Decide(ctx).Act);
        chores.LookAtDots(ctx, [("GemMine", "Indicator")], fromArrival: true);
        Assert.Equal("gems", chores.Decide(ctx).Why);
        await Drain(chores, ctx);
        Assert.Equal(2, jobs.Calls.Count(c => c == "gems"));
    }

    [Fact]
    public void The_next_refresh_is_the_stored_one_plus_the_static_period_and_offset() =>
        Assert.Equal(Start.AddMinutes(30).AddHours(1).AddSeconds(5), ChoresActivity.MarketNextRefresh(Start.AddMinutes(30)));

    [Fact]
    public async Task The_market_is_checked_after_the_games_refresh_time_not_every_interval()
    {
        var (host, ctx) = Chores(market: true);
        var jobs = new Jobs { Refresh = Start.AddMinutes(-10) };      // a refresh time already past: a visit refreshes it
        var chores = new ChoresActivity(jobs);
        await Drain(chores, ctx);
        Assert.Equal(1, jobs.Calls.Count(c => c == "market"));
        // The game moved its time to 65 minutes ahead: the next check is then, not 30 minutes after the visit (the setting).
        jobs.Refresh = Start.AddMinutes(65);
        host.UtcNow = Start.AddMinutes(3);                            // the next sync (every 2 minutes) follows the game
        chores.Decide(ctx);
        host.UtcNow = Start.AddMinutes(40);
        Assert.False(chores.Decide(ctx).Act);
        host.UtcNow = Start.AddMinutes(66);
        await Drain(chores, ctx);
        Assert.Equal(2, jobs.Calls.Count(c => c == "market"));
    }

    [Fact]
    public async Task An_unreadable_refresh_time_keeps_the_fixed_interval()
    {
        var (host, ctx) = Chores(market: true);
        var jobs = new Jobs { Refresh = null };
        var chores = new ChoresActivity(jobs);
        await Drain(chores, ctx);
        Assert.Contains("market", jobs.Calls);
        var item = Assert.Single(chores.DayItems(ctx)!, i => i.Id == "chores:market");
        Assert.Equal(Start.AddMinutes(30), item.NextUtc);
    }

    [Fact]
    public void A_dotnet_date_decodes_to_utc()
    {
        var utc = new DateTime(2026, 11, 26, 7, 42, 11, DateTimeKind.Utc);
        Assert.Equal(utc, RaidActions.Game.Memory.MarketRefreshReader.FromDotNetDateData(utc.Ticks | (1L << 62)));
        Assert.Null(RaidActions.Game.Memory.MarketRefreshReader.FromDotNetDateData(0));
    }
}

/// <summary>The committed offsets (this repo's config next to this source file, raid-extractor's beside the repo) merge and hold the round's new fields.</summary>
public class BotRound29OffsetTests
{
    private static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void The_committed_offsets_merge_and_hold_the_mine_and_market_fields()
    {
        var repo = Repo();
        var extractor = Environment.GetEnvironmentVariable("RaidExtractorRoot") is { Length: > 0 } e ? e : @"F:\MyGithub\raid-extractor";
        if (!File.Exists(Path.Combine(extractor, "config", "offsets.json"))) return;   // not on this machine
        var (merged, problem) = RaidActions.Game.Memory.LiveGame.MergeOffsets(new RaidActions.Game.Memory.LiveGamePaths(extractor,
            Path.Combine(repo, "config", "ui-offsets.json"), Path.Combine(repo, "config", "ui-offsets.manual.json"), Path.GetTempPath()));
        Assert.Null(problem);
        var types = merged!["types"]!.AsObject();
        foreach (var f in new[] { "_locked", "_isFull", "_collectAvailable", "_minedGems", "_maxMinedGems" })
            Assert.NotNull(types["Client.ViewModel.Contextes.Village.GemMineBuildingContext"]?["fields"]?[f]);
        Assert.Equal("0x58", (string?)types["Client.Model.Guard.UserWrapper"]?["fields"]?["MagicShop"]?["offset"]);
        Assert.Equal("0x20", (string?)types["Client.Model.Gameplay.MagicShop.MagicShopWrapperReadOnly"]?["fields"]?["MagicShopData"]?["offset"]);
        Assert.Equal("0x28", (string?)types["SharedModel.Meta.MagicShop.UserMagicShopData"]?["fields"]?["LastRefreshTime"]?["offset"]);
        Assert.Equal("0x168", (string?)types["Client.Model.Guard.UserWrapper"]?["fields"]?["BackgroundAutoBattle"]?["offset"]);
    }
}
