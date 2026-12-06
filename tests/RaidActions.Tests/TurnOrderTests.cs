using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Owner 2026-12-07: limited content first, energy last, the arena near its cap first, no turn extension for energy, less travel between steps.</summary>
public class TurnOrderTests
{
    private sealed class Stub(string id, bool full = false) : IActivity
    {
        public string Id => id;
        public string Name => id;
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Now(id + " wants");
        public bool Full(PlayContext ctx) => full;
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct) => Task.FromResult("");
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(id, id, true, AreaState.Waiting, "", null, [], []);
    }

    private static List<PlanStep> Plan(IReadOnlyList<IActivity> acts, Func<QuestNeedKind, int>? quests = null, Func<IActivity, bool>? nearCap = null, string? last = null)
        => StepPlan.Build(acts, a => ((Stub)a).Decide(null!), quests ?? (_ => 0), null, a => ((Stub)a).Full(null!), _ => false, nearCap, last);

    private static string[] Ids(List<PlanStep> p) => [.. p.Select(s => s.Area.Id)];

    [Fact]
    public void Limited_content_goes_before_energy_even_when_energy_is_at_its_cap_and_first_in_the_page_order()
    {
        var plan = Plan([new Stub("energy", full: true), new Stub("doom-tower"), new Stub("classic-arena"), new Stub("hydra", full: true)]);
        Assert.Equal("energy", Ids(plan).Last());
        Assert.Equal(StepTier.Energy, plan.Last().Tier);
    }

    [Fact]
    public void An_open_energy_quest_still_goes_first()
    {
        var plan = Plan([new Stub("classic-arena"), new Stub("energy")], k => k == QuestNeedKind.Campaign ? 2 : 0);
        Assert.Equal(["energy", "classic-arena"], Ids(plan));
    }

    [Fact]
    public void Arena_tokens_near_the_cap_go_before_everything_quests_included()
    {
        var plan = Plan([new Stub("energy"), new Stub("faction-wars"), new Stub("classic-arena")], k => k is QuestNeedKind.Campaign or QuestNeedKind.FactionWars ? 3 : 0, a => a.Id == "classic-arena");
        Assert.Equal("classic-arena", Ids(plan)[0]);
        Assert.Equal(StepTier.NearCap, plan[0].Tier);
        Assert.DoesNotContain(StepTier.NearCap, Plan([new Stub("classic-arena")]).Select(s => s.Tier));
    }

    [Fact]
    public void The_arena_is_near_its_cap_from_two_tokens_below_it()
    {
        var host = new FakeHost(new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc)) { Settings = new AutoplaySettings { Enabled = true } };
        var game = new FakeArenaGame(() => host.UtcNow);
        var arena = new ClassicArenaActivity();
        var ctx = new PlayContext(host.Settings, game, host, false);
        game.Tokens = 7; ctx.ReadResourcesAsync(default).Wait();
        Assert.False(arena.NearCap(ctx));
        game.Tokens = 8; ctx.ReadResourcesAsync(default).Wait();
        Assert.True(arena.NearCap(ctx));
    }

    [Fact]
    public void Playtime_gifts_are_collected_ahead_of_the_limited_content_and_energy()
    {
        var plan = Plan([new Stub("energy"), new Stub("doom-tower"), new Stub("free-rewards")]);
        Assert.Equal("free-rewards", Ids(plan)[0]);
    }

    [Fact]
    public void Steps_that_share_a_screen_with_the_last_one_go_first_inside_a_tier()
    {
        var acts = new List<IActivity> { new Stub("doom-tower"), new Stub("tag-arena"), new Stub("hydra") };
        Assert.Equal(["doom-tower", "tag-arena", "hydra"], Ids(Plan(acts)));
        Assert.Equal(["tag-arena", "doom-tower", "hydra"], Ids(Plan(acts, last: "classic-arena")));
        Assert.Equal(["hydra", "doom-tower", "tag-arena"], Ids(Plan(acts, last: "chimera")));
    }

    [Fact]
    public async Task A_turn_ends_at_its_slice_the_engine_no_longer_asks_the_host_to_hold_it_for_energy()
    {
        // The host's overflow hold is gone from the engine's contract (the live host's TurnHeldFor keeps only the task hold).
        Assert.Null(typeof(IAutoplayHost).GetMethod("OverflowHold"));
        await Task.CompletedTask;
    }
}
