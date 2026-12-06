using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 32: the step plan, the "Next account" reaction, stuck battles, an expiring token item.</summary>
public class BotRound32Tests
{
    private sealed class Stub(string id, Decision? decision = null, bool full = false, bool expiring = false) : IActivity
    {
        public string Id => id;
        public string Name => id;
        public bool IsEnabled(AutoplaySettings settings) => true;
        private bool _ran;
        public Decision Decide(PlayContext ctx) => _ran ? Decision.Off("done") : decision ?? Decision.Now(id + " wants");
        public bool Full(PlayContext ctx) => full;
        public bool KeysExpiring(PlayContext ctx) => expiring;
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct) { _ran = true; return Task.FromResult(""); }
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(id, id, true, AreaState.Waiting, "", null, [], []);
    }

    private static List<PlanStep> Plan(IReadOnlyList<IActivity> acts, Func<QuestNeedKind, int>? quests = null, IActivity? planned = null)
        => StepPlan.Build(acts, a => ((Stub)a).Decide(null!), quests ?? (_ => 0), planned, a => ((Stub)a).Full(null!), a => ((Stub)a).KeysExpiring(null!));

    private static string[] Ids(List<PlanStep> p) => [.. p.Select(s => s.Area.Id)];

    [Fact]
    public void A_quest_step_goes_before_a_full_resource_and_an_energy_quest_before_other_quests()
    {
        var acts = new List<IActivity> { new Stub("classic-arena"), new Stub("doom-tower", full: true), new Stub("energy"), new Stub("clan-boss") };
        var plan = Plan(acts, k => k is QuestNeedKind.Campaign or QuestNeedKind.ArenaBattle ? 3 : 0);
        Assert.Equal(["energy", "classic-arena", "doom-tower", "clan-boss"], Ids(plan));
        Assert.Equal([StepTier.Quest, StepTier.Quest, StepTier.Full, StepTier.Value], plan.Select(s => s.Tier));
        Assert.Contains("open quest", plan[0].Why);
    }

    [Fact]
    public void The_tag_team_quest_goes_before_faction_wars_even_when_faction_wars_is_first_in_the_order()
    {
        var acts = new List<IActivity> { new Stub("faction-wars"), new Stub("tag-arena") };
        var plan = Plan(acts, k => k == QuestNeedKind.TagArena ? 5 : 0);
        Assert.Equal(["tag-arena", "faction-wars"], Ids(plan));
        // No quest: Tag Team is no producer, the page's order stands.
        Assert.Equal(["faction-wars", "tag-arena"], Ids(Plan(acts)));
    }

    [Fact]
    public void A_producer_stands_before_its_consumer_whatever_the_tiers()
    {
        var acts = new List<IActivity> { new Stub("faction-wars"), new Stub("tag-arena"), new Stub("energy", full: true) };
        var plan = Plan(acts, k => k is QuestNeedKind.FactionWars or QuestNeedKind.TagArena ? 2 : 0);
        Assert.True(Ids(plan).ToList().IndexOf("tag-arena") < Ids(plan).ToList().IndexOf("faction-wars"));
        // Free rewards feed the spenders: before a full energy area.
        var plan2 = Plan([new Stub("energy", full: true), new Stub("free-rewards")]);
        Assert.Equal(["free-rewards", "energy"], Ids(plan2));
        Assert.Equal(StepTier.Producer, plan2[0].Tier);
        Assert.Contains("collected whenever ready", plan2[0].Why);
    }

    [Fact]
    public void Expiring_keys_come_before_a_full_resource_and_the_rest()
    {
        var plan = Plan([new Stub("classic-arena"), new Stub("faction-wars", expiring: true), new Stub("doom-tower", full: true)]);
        Assert.Equal(["faction-wars", "doom-tower", "classic-arena"], Ids(plan));
        Assert.Equal([StepTier.Expiring, StepTier.Full, StepTier.Value], plan.Select(s => s.Tier));
    }

    [Fact]
    public void An_open_follow_up_goes_first()
    {
        var a = new Stub("doom-tower"); var b = new Stub("classic-arena");
        Assert.Equal(["classic-arena", "doom-tower"], Ids(Plan([a, b], planned: b)));
    }

    private sealed class Wait(string id, DateTime until) : IActivity
    {
        public string Id => id;
        public string Name => id;
        public bool IsEnabled(AutoplaySettings settings) => true;
        public Decision Decide(PlayContext ctx) => Decision.Wait(until, "later");
        public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct) => Task.FromResult("");
        public AreaStatus Status(PlayContext ctx, Decision decision) => new(id, id, true, AreaState.Waiting, "", null, [], []);
    }

    [Fact]
    public async Task Next_account_ends_a_break_within_seconds()
    {
        var start = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start) { CanMove = true, Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 1, BreakMinutes = 40 } } };
        host.OnDelay = h => { if (h.UtcNow > start.AddMinutes(5)) h.NextAccount = true; };
        var engine = new AutoplayEngine([new Wait("classic-arena", start.AddHours(5))], new FakeArenaGame(() => host.UtcNow), host, false);
        var why = await engine.RunAsync(false, CancellationToken.None);
        Assert.StartsWith("rotation:", why);
        Assert.True(host.UtcNow < start.AddMinutes(5).AddSeconds(15), $"the break went on until {host.UtcNow:HH:mm:ss}");
    }

    [Fact]
    public async Task Each_choice_is_logged_with_its_reason()
    {
        var start = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start) { Settings = new AutoplaySettings { Enabled = true } };
        var engine = new AutoplayEngine([new Stub("classic-arena"), new Stub("doom-tower", full: true)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(true, CancellationToken.None);
        Assert.Contains(host.Events, e => e.Kind == "order" && e.Text.StartsWith("next: doom-tower because what it spends is at its cap", StringComparison.Ordinal));
    }

    [Fact]
    public void A_battle_with_the_same_count_is_stuck_after_eight_minutes_at_x2_and_twelve_at_x1()
    {
        var t0 = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        Assert.False(BattleStall.Stalled("count 3 boss 0", t0, t0.AddMinutes(7.9), atX2: true));
        Assert.True(BattleStall.Stalled("count 3 boss 0", t0, t0.AddMinutes(8), atX2: true));
        Assert.False(BattleStall.Stalled("count 3 boss 0", t0, t0.AddMinutes(11), atX2: false));
        Assert.True(BattleStall.Stalled("count 3 boss 0", t0, t0.AddMinutes(12), atX2: false));
        Assert.False(BattleStall.Stalled("count ? boss 0", t0, t0.AddHours(1), atX2: true));   // the count unread: a long Super Raid run cannot be told from a stuck battle
        Assert.False(BattleStall.Stalled("count 1 boss 1", t0, t0.AddHours(1), atX2: true));   // a long boss fight is left alone
        Assert.False(BattleStall.Stalled(null, t0, t0.AddHours(1), atX2: true));
    }

    private static InboxEntry Tokens(string? expires, string kind = "Token") =>
        new("Quest Reward", "10 tokens", $"http://x {kind} item 4/1 pic", true, null, expires);

    [Fact]
    public void A_token_item_in_its_last_two_hours_is_claimed_with_the_loss()
    {
        Assert.True(InboxLoss.Accept(Tokens("1h 10m")));
        Assert.True(InboxLoss.Accept(Tokens("2h")));
        Assert.True(InboxLoss.Accept(Tokens("45m")));
        Assert.False(InboxLoss.Accept(Tokens("2h 1m")));
        Assert.False(InboxLoss.Accept(Tokens("5h")));
        Assert.False(InboxLoss.Accept(Tokens("3d 2h")));
        Assert.False(InboxLoss.Accept(Tokens(null)));
        Assert.False(InboxLoss.Accept(new InboxEntry("Gift", "a sword", "http://x Silver item 1/1 pic", true, null, "30m")));   // not a token
        Assert.Contains("lost", InboxLoss.Lost(Tokens("1h"), 9, 10));
    }

    [Fact]
    public void The_cap_overlays_ok_button_is_recognized_and_a_target_kind_is_allowed()
    {
        Assert.True(InboxLoss.IsOkButton("OkButton"));
        Assert.True(InboxLoss.IsOkButton("ApplyButton_h"));
        Assert.True(InboxLoss.IsOkButton("OK"));
        Assert.False(InboxLoss.IsOkButton("CloseButton"));
        Assert.False(InboxLoss.IsOkButton(null));
        Assert.Contains("inbox-accept-loss", PlayTargets.Kinds);
    }
}
