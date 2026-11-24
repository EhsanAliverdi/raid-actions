using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Chores on a fake game: the quests' jobs first, one job a turn, a failed job waits and the others go on.</summary>
public class ChoresActivityTests
{
    private sealed class Game : IChoresGame
    {
        public List<string> Calls { get; } = [];
        public bool FailMarket { get; set; }
        public List<(string Button, string Dot)> Dots { get; } = [];

        public Task<IReadOnlyList<(string Button, string Dot)>> VillageRedDotsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, string)>>(Dots);

        public Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct)
        {
            Calls.Add($"market quest={quest}");
            if (FailMarket) throw new PlayStopException("no market");
            return Task.FromResult<IReadOnlyList<string>>(["Bandit"]);
        }

        public Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct)
        {
            Calls.Add("level");
            return Task.FromResult(true);
        }

        public Task<string> JoinClanAsync(bool dryRun, CancellationToken ct)
        {
            Calls.Add("clan");
            return Task.FromResult("joined the clan Test [TST] with Quick Join");
        }

        public Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct)
        {
            Calls.Add("inbox");
            return Task.FromResult(0);
        }

        public bool MasteryRequested() => false;

        public Task<string> ApplyMasteriesAsync(CancellationToken ct) => Task.FromResult("");

        public Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct)
        {
            Calls.Add("pit");
            return Task.FromResult<string?>(null);
        }

        public Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct)
        {
            Calls.Add("pass");
            return Task.FromResult(0);
        }

        public Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct)
        {
            Calls.Add("free");
            return Task.FromResult(1);
        }

        public Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct)
        {
            Calls.Add($"upgrade {minLevel} {attempts} {keepSilver}");
            return Task.FromResult<ArtifactOutcome?>(new ArtifactOutcome("done", 2, 12));
        }
    }

    private static readonly DateTime Start = new(2026, 10, 31, 1, 0, 0, DateTimeKind.Utc);

    private static QuestNeed Need(QuestNeedKind kind, int left, int? min = null) => new(kind, left, kind.ToString(), "Daily", true, MinStage: min);

    private static (PlayContext Ctx, Game Game, ChoresActivity Chores) Make(params QuestNeed[] needs)
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, Cleanup = new GearCleanupSettings { Enabled = false } } } };
        var game = new Game();
        return (new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add) { QuestNeeds = [.. needs] }, game, new ChoresActivity(game));
    }

    [Fact]
    public async Task Auto_join_clan_runs_when_switched_on_and_not_again_for_six_hours()
    {
        var (off, _, offChores) = Make();
        Assert.NotEqual("clan", offChores.Decide(off).Why);     // off by default
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, AutoJoinClan = true, RedDots = false, Cleanup = new GearCleanupSettings { Enabled = false } } } };
        var game = new Game();
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        var chores = new ChoresActivity(game);
        Assert.Equal("clan", chores.Decide(ctx).Why);
        Assert.Contains("joined", await chores.RunTurnAsync(ctx, CancellationToken.None));
        Assert.NotEqual("clan", chores.Decide(ctx).Why);
        Assert.Single(game.Calls, "clan");
    }

    [Fact]
    public async Task The_quests_jobs_come_first_then_the_market_and_the_advised_upgrades()
    {
        var (ctx, game, chores) = Make(Need(QuestNeedKind.Market, 1), Need(QuestNeedKind.LevelUp, 1), Need(QuestNeedKind.ArtifactAttempts, 4), Need(QuestNeedKind.ArtifactLevel, 1, 12));
        for (var i = 0; i < 8; i++) await chores.RunTurnAsync(ctx, CancellationToken.None); // the red dots and the clan check-in (on by default since 2026-11-16) take a turn each
        // Quests' upgrades keep the silver kept from everything too (600K by default, Ehsan 2026-11-17).
        Assert.Equal(["market quest=True", "level", "upgrade  True 600000", "upgrade  True 600000", "upgrade 12 False 600000", "inbox"], game.Calls);
    }

    [Fact]
    public async Task A_failed_job_waits_and_the_next_one_goes_on()
    {
        var (ctx, game, chores) = Make(Need(QuestNeedKind.Market, 1), Need(QuestNeedKind.LevelUp, 1));
        game.FailMarket = true;
        await chores.RunTurnAsync(ctx, CancellationToken.None);   // the red-dot look comes first (2026-11-24)
        await Assert.ThrowsAsync<PlayStopException>(() => chores.RunTurnAsync(ctx, CancellationToken.None));
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Equal(["market quest=True", "level"], game.Calls);
    }

    [Fact]
    public async Task The_gear_clean_up_comes_first_once_a_day()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, RedDots = false, ClanCheckIn = false } } };
        var game = new Game();
        var chores = new ChoresActivity(game);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        Assert.True(chores.Full(ctx));
        Assert.Equal("cleanup", chores.Decide(ctx).Why);
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.NotEqual("cleanup", chores.Decide(ctx).Why);
        Assert.False(chores.Full(ctx));
    }

    [Fact]
    public async Task Red_dots_bring_their_job_forward_and_one_not_handled_is_a_warning()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, Cleanup = new GearCleanupSettings { Enabled = false } } } };
        var game = new Game();
        game.Dots.AddRange([("InboxButton", "HasItemsIndicator_h"), ("CollectionButton", "HasNewHeroIndicator_h"), ("TournamentsButton", "Indicator_h")]);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        var chores = new ChoresActivity(game);
        Assert.Equal("dots", chores.Decide(ctx).Why);
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Contains(host.Events, e => e.Kind == "reddot" && e.Text.Contains("InboxButton → inbox", StringComparison.Ordinal));
        Assert.Contains(host.Events, e => e.Kind == "reddot" && e.Text.Contains("CollectionButton", StringComparison.Ordinal));
        Assert.Contains(host.Events, e => e.Kind == "warning" && e.Text.Contains("TournamentsButton", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_red_dots_and_the_check_in_go_first_until_done()
    {
        // 2026-11-16: Chores played only on the fair turns and the dots and the check-in never came in a rotation.
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, Cleanup = new() { Enabled = false } } } };
        var game = new Game();
        var chores = new ChoresActivity(game);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        Assert.True(chores.Full(ctx));
        for (var i = 0; i < 2; i++) await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.False(chores.Full(ctx));
    }

    [Fact]
    public async Task A_dot_that_stays_lit_does_not_bring_its_job_back_within_the_hour()
    {
        // 2026-11-16: the Shop's dot stays lit; each look brought the free-offer job again and broke every Brutal push chain.
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, ClanCheckIn = false, Cleanup = new() { Enabled = false } } } };
        var game = new Game();
        game.Dots.Add(("ShopButton", "Indicator_h"));
        var chores = new ChoresActivity(game);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        for (var i = 0; i < 12 && chores.Full(ctx); i++) await chores.RunTurnAsync(ctx, CancellationToken.None);  // the look, then the jobs due (the Shop's among them)
        Assert.False(chores.Full(ctx));
        host.UtcNow += TimeSpan.FromMinutes(45);
        await chores.RunTurnAsync(ctx, CancellationToken.None);                                                       // a look while the dot is still lit
        Assert.Contains(host.Events, e => e.Kind == "reddot" && e.Text.Contains("later", StringComparison.Ordinal));
        Assert.False(chores.Full(ctx));
    }

    [Fact]
    public async Task Reward_screens_open_only_on_a_red_dot()
    {
        // 2026-11-24 (Ehsan): "there is no red dot in any of the rewards section and it wastes time checking them"; "whenever on the village and there
        // is a red dot for any reward screen, event, tournament ... claim the reward".
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, ClanCheckIn = false, MarketShards = false,
            ArtifactUpgrades = false, Cleanup = new() { Enabled = false } } } };
        var game = new Game();
        var chores = new ChoresActivity(game);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        for (var i = 0; i < 8; i++) await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.DoesNotContain("pass", game.Calls);
        Assert.DoesNotContain("pit", game.Calls);
        Assert.DoesNotContain("free", game.Calls);

        game.Dots.AddRange([("BattlePass_h", "Indicator_h"), ("Academy", "Indicator")]);
        host.UtcNow += TimeSpan.FromMinutes(11);
        for (var i = 0; i < 8; i++) await chores.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Contains("pass", game.Calls);
        Assert.Contains("pit", game.Calls);
        Assert.DoesNotContain("free", game.Calls);
    }
}
