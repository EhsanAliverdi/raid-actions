using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Owner 2026-12-10: no account sits at its energy cap; energy at the cap goes before everything but Clan Boss, Tag Team, Classic Arena near its cap and overdue content.</summary>
public class EnergyAtCapTests
{
    private static readonly DateTime Start = new(2026, 12, 10, 1, 0, 0, DateTimeKind.Utc);

    private sealed class QuietRewards : IFreeRewardsGame
    {
        public int Passes { get; private set; }
        public TimeSpan? NextGiftIn => TimeSpan.FromMinutes(45);
        public Task<int> CollectPlaytimeGiftsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public Task<QuestPass> QuestPassAsync(bool claim, bool dryRun, CancellationToken ct, bool claimMissions = true) { Passes++; return Task.FromResult(new QuestPass(0, [])); }
    }

    private static (FakeHost Host, AutoplayEngine Engine) Make(double energy, bool arena = false, double tokens = 2)
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, FreeRewards = new FreeRewardsSettings { Enabled = true },
                Energy = new EnergyPlaySettings { Enabled = true, Targets = [new EnergyTarget { Id = "farm", Difficulty = "Hard" }] },
                ClassicArena = new ClassicArenaSettings { Enabled = arena },
            },
        };
        var game = new FakeEnergyGame(() => host.UtcNow) { Energy = energy, Chain = true };
        host.OnDelay = h => { if (h.Events.Count(e => e.Kind == "turn") >= 2) h.Stop = true; };
        IActivity[] areas = arena
            ? [new FreeRewardsActivity(new QuietRewards()), new ClassicArenaActivity(), new EnergyActivity(game)]
            : [new FreeRewardsActivity(new QuietRewards()), new EnergyActivity(game)];
        var engine = new AutoplayEngine(areas, new FakeArenaGame(() => host.UtcNow) { Energy = energy, Tokens = tokens }, host, false);
        return (host, engine);
    }

    [Fact]
    public async Task Energy_at_its_cap_plays_one_chain_before_the_quest_read()
    {
        var (host, engine) = Make(300);
        // A later run of the day (the quests read once today): the first run after the quest reset reads them first (owner 2026-12-12, Tag Team first).
        var day = DayRecord.New(Start);
        day.QuestsReadUtc = Start.AddMinutes(-30);
        host.SaveDay(day);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        var turns = host.Events.Where(e => e.Kind == "turn").ToList();
        Assert.Equal(EnergyActivity.AreaId, turns[0].Area);
        Assert.Contains(host.Events, e => e.Kind == "order" && e.Text.Contains("energy is at its cap: spent under the cap", StringComparison.Ordinal));
        // A chain, not one run: the quest read (urgent at a new run) does not break it; then the quest read has its turn.
        Assert.Contains("runs from the result screen", turns[0].Text, StringComparison.Ordinal);
        Assert.Contains(host.Events, e => e.Kind == "order" && e.Text.Contains("Free rewards", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Energy_below_its_cap_keeps_the_usual_order()
    {
        var (host, engine) = Make(60);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.DoesNotContain(host.Events, e => e.Kind == "order" && e.Text.Contains("energy is at its cap", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_classic_arena_look_does_not_end_the_chain_only_tokens_near_the_cap_do()
    {
        // Live 10 Dec 06:10, 165078741: the first chain at the cap ended after 1 run for Classic Arena "looking at the arena" (2 tokens).
        var (host, engine) = Make(300, arena: true, tokens: 2);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        var chain = host.Events.FirstOrDefault(e => e.Kind == "turn" && e.Area == EnergyActivity.AreaId);
        Assert.NotNull(chain);
        Assert.DoesNotContain(host.Events, e => e.Kind == "chain" && e.Text.StartsWith("back after 1 run(s): Classic Arena", StringComparison.Ordinal));
        Assert.Contains("runs from the result screen", chain!.Text, StringComparison.Ordinal);
    }
}

public class EnergyChainUsedTests
{
    [Theory]
    [InlineData("Victory: Campaign 12: Brimstone Path Brutal 12-3 (Super Raid): 16 Energy", true)]
    [InlineData("rank-up: none done (4 runs from the result screen)", true)]
    [InlineData("Defeat: Dragon's Lair Hard stage 6", true)]
    [InlineData("rank-up: none done", false)]
    [InlineData("summon: 1 Mystery shard", false)]
    public void Only_a_run_uses_up_the_turns_chain_at_the_cap(string done, bool ran) =>
        // Live 10 Dec 07:31, MoneyMaker001 at 339 of 130: "rank-up: none done" then the chain ended; the turn had no other chance.
        Assert.Equal(ran, RaidActions.Autoplay.AutoplayEngine.PlayedARun(done));

    [Theory]
    [InlineData("rank-up: none done", true)]
    [InlineData("", true)]
    [InlineData("rank-up: 4 food", false)]
    [InlineData("summon: 10 Mystery shard(s)", false)]
    [InlineData("Victory: Campaign 12: Brimstone Path Brutal 12-3 (Super Raid): 16 Energy", false)]
    public void Groundwork_that_did_something_is_not_a_stall_at_the_cap(string done, bool stalled) =>
        // 12 Dec 23:18, killer8465: a summon of 10 shards and a rank-up of 4 food, each cut before its run, stopped energy going first for the rest of the run.
        Assert.Equal(stalled, RaidActions.Autoplay.AutoplayEngine.StalledAtCap(done));
}

public class EnergyAtCapTagFirstTests
{
    private static readonly DateTime Start = new(2026, 12, 10, 0, 40, 0, DateTimeKind.Utc);

    private sealed class Tag(List<string> log) : ITagArenaGame
    {
        public double Tokens { get; set; } = 2;
        private List<ArenaOpponentInfo> _board = [.. Enumerable.Range(1, 8).Select(i => new ArenaOpponentInfo(i, $"o{i}", 100_000 + i, OpponentStatus.None, true))];
        public Task<double> ReadTagTokensAsync(CancellationToken ct) => Task.FromResult(Tokens);
        public Task<ArenaBoard> OpenTagArenaAsync(CancellationToken ct) => Task.FromResult(new ArenaBoard(DateTime.UtcNow, [.. _board], false, null));
        public Task<BattleOutcome> FightTagOpponentAsync(long userId, bool dryRun, CancellationToken ct)
        {
            log.Add("tag");
            Tokens--;
            _board = [.. _board.Select(o => o.UserId == userId ? o with { Status = OpponentStatus.Defeated } : o)];
            return Task.FromResult(new BattleOutcome(BattleResult.Victory, "3 rounds"));
        }
        public Task<ArenaBoard?> RefreshTagFreeAsync(bool dryRun, CancellationToken ct) => Task.FromResult<ArenaBoard?>(null);
    }

    [Theory]
    [InlineData(10, false)]  // tokens at their cap, no quest: the energy first too (owner 2026-12-12: Tag Team past its quest only when nothing else wants the pick)
    [InlineData(2, false)]   // a few tokens, no quest: the energy at its cap first (10 Dec 09:52-10:21: 7 Tag Team battles took the turn, energy none)
    public async Task Tag_team_goes_before_the_energy_at_its_cap_only_with_its_tokens_near_their_cap(double tokens, bool tagFirst)
    {
        // Live 10 Dec 08:42, 165001576: energy took each pick, the Tag Team look ended it before a run, and Tag Team never had the pick.
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Energy = new EnergyPlaySettings { Enabled = true, Targets = [new EnergyTarget { Id = "farm", Difficulty = "Hard" }] },
                TagArena = new ClassicArenaSettings { Enabled = true, MaxOpponentPower = 300_000 },
            },
        };
        var log = new List<string>();
        var energy = new FakeEnergyGame(() => host.UtcNow) { Energy = 300, Chain = true };
        host.OnDelay = h => { if (h.Events.Any(e => e.Kind == "turn" && e.Area == EnergyActivity.AreaId) || h.Events.Count(e => e.Kind == "turn") >= 15) h.Stop = true; };
        var engine = new AutoplayEngine([new EnergyActivity(energy), new TagArenaActivity(new Tag(log) { Tokens = tokens })], new FakeArenaGame(() => host.UtcNow) { Energy = 300 }, host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        // Tag Team looks first either way (its tokens are not known before); it fights before the energy only with its tokens near their cap.
        var energyTurn = host.Events.FirstOrDefault(e => e.Kind == "turn" && e.Area == EnergyActivity.AreaId);
        Assert.NotNull(energyTurn);
        Assert.True(energyTurn!.Text.Contains("runs from the result screen", StringComparison.Ordinal), string.Join(" / ", host.Events.Select(e => $"{e.Area} {e.Kind} {e.Text}")));
        var tagTurnsBefore = host.Events.TakeWhile(e => e != energyTurn).Count(e => e.Kind == "turn" && e.Area == TagArenaActivity.AreaId);
        if (tagFirst) Assert.True(log.Count >= 3, $"tag battles before the energy: {log.Count}");
        else Assert.True(tagTurnsBefore <= 1, $"tag turns before the energy: {tagTurnsBefore}");   // only its first look (tokens not read yet)
    }
}

public class EnergyDeepOverCapTests
{
    private sealed class Crypts : IActivity
    {
        public string Id => FactionWarsActivity.AreaId;
        public string Name => "Faction Wars";
        public bool IsEnabled(AutoplaySettings settings) => true;
        public int Turns { get; private set; }
        public Decision Decide(PlayContext ctx) => Decision.Now("crypt keys to spend");
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct) { Turns++; return Task.FromResult("Victory: crypt"); }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(Id, Name, true, AreaState.Waiting, "", null, [], []);
    }

    // Owner 2026-12-10: "yes, but keep quests and key rows first": with energy at twice its cap or more the chain goes on past overdue Faction Wars
    // (10 Dec, killer8465 at 914 of 130: each chain ended after 3-4 runs, "Faction Wars: due for 6 min"); under twice the cap overdue content still ends it.
    [Theory]
    [InlineData(300, false)]
    [InlineData(200, true)]
    public async Task Overdue_faction_wars_ends_an_energy_chain_only_below_twice_the_cap(double energy, bool ends)
    {
        var host = new FakeHost(new DateTime(2026, 12, 10, 10, 36, 0, DateTimeKind.Utc))
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Energy = new EnergyPlaySettings { Enabled = true, Targets = [new EnergyTarget { Id = "farm", Difficulty = "Hard" }] },
            },
        };
        var game = new FakeEnergyGame(() => host.UtcNow) { Energy = energy, Chain = true };
        var runs = 0;
        game.OnRun = () => { host.UtcNow += TimeSpan.FromMinutes(2); if (++runs >= 12) host.Stop = true; };
        var engine = new AutoplayEngine([new Crypts(), new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow) { Energy = energy }, host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        var broke = host.Events.Any(e => e.Kind == "chain" && e.Area == EnergyActivity.AreaId && e.Text.Contains("Faction Wars: due for", StringComparison.Ordinal));
        Assert.Equal(ends, broke);
    }
}
