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
}
