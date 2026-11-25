using RaidActions.Autoplay;
using RaidActions.Game.Memory;

namespace RaidActions.Tests;

/// <summary>Bot round 9 (2026-11-25, docs/BOT-ROUNDS.md): ready instead of fixed pauses, the quest and challenge top rewards, the quest boss stage, the arena result's pages.</summary>
public class BotRound9Tests
{
    private static UiState State(int blocking, params string[] views) =>
        new([.. views.Select((v, i) => new OpenView(i, v, "Active", true))], blocking, null);

    private sealed class Clock
    {
        public long Ms;
        public Task Pause(int ms) { Ms += ms; return Task.CompletedTask; }
    }

    [Fact]
    public async Task A_free_and_still_screen_is_ready_after_one_gap()
    {
        var clock = new Clock();
        var (_, ready, looks) = await Readiness.WaitAsync(() => Task.FromResult(State(0, "VillageHUD")), clock.Pause, () => clock.Ms);
        Assert.True(ready);
        Assert.Equal(2, looks);
        Assert.Equal(Readiness.GapMs, clock.Ms);
    }

    [Fact]
    public async Task A_loading_layer_resets_the_wait_and_the_screen_must_then_hold_still_twice()
    {
        var clock = new Clock();
        var reads = new Queue<UiState>([State(2, "A"), State(1, "A"), State(0, "A"), State(0, "A")]);
        var (s, ready, looks) = await Readiness.WaitAsync(() => Task.FromResult(reads.Dequeue()), clock.Pause, () => clock.Ms);
        Assert.True(ready);
        Assert.False(s.UiBlocked);
        Assert.Equal(4, looks);
    }

    [Fact]
    public async Task A_screen_that_changes_between_reads_is_not_at_rest()
    {
        var clock = new Clock();
        var reads = new Queue<UiState>([State(0, "A"), State(0, "A", "B"), State(0, "A", "B")]);
        var (s, ready, looks) = await Readiness.WaitAsync(() => Task.FromResult(reads.Dequeue()), clock.Pause, () => clock.Ms);
        Assert.True(ready);
        Assert.Equal(3, looks);
        Assert.Equal("B", s.Top?.Name);
    }

    [Fact]
    public async Task The_floor_is_kept_even_when_the_screen_is_ready_at_once()
    {
        var clock = new Clock();
        var (_, ready, _) = await Readiness.WaitAsync(() => Task.FromResult(State(0, "VillageHUD")), clock.Pause, () => clock.Ms, floorMs: 450);
        Assert.True(ready);
        Assert.True(clock.Ms >= 450);
        Assert.True(clock.Ms < 450 + Readiness.GapMs);
    }

    [Fact]
    public async Task A_stuck_loading_layer_ends_the_wait_at_the_limit_not_ready()
    {
        var clock = new Clock();
        var (s, ready, _) = await Readiness.WaitAsync(() => Task.FromResult(State(3, "A")), clock.Pause, () => clock.Ms, maxMs: 1000);
        Assert.False(ready);
        Assert.True(s.UiBlocked);
        Assert.True(clock.Ms <= 1000 + Readiness.GapMs);
    }

    [Fact]
    public void A_target_at_rest_moved_less_than_a_pixel_or_two()
    {
        var a = new ClientRect(100, 50, 40, 20);
        Assert.True(Readiness.AtRest(a, new ClientRect(100.5f, 50, 40, 20)));
        Assert.False(Readiness.AtRest(a, new ClientRect(130, 50, 40, 20)));
        Assert.False(Readiness.AtRest(null, a));
    }

    [Fact]
    public void The_click_gate_polls_faster_and_still_waits_six_seconds()
    {
        Assert.Equal(100, ClickGate.PollMs);
        Assert.Equal(6000, ClickGate.PollMs * ClickGate.MaxBlockedPolls);
    }

    // ---- the top rewards

    [Theory]
    [InlineData(true, false, "ready")]
    [InlineData(true, true, "claimed")]
    [InlineData(false, false, "not ready")]
    [InlineData(null, false, "unknown")]
    [InlineData(true, null, "unknown")]
    public void The_reward_is_ready_only_when_the_group_is_done_and_not_claimed(bool? done, bool? claimed, string note) =>
        Assert.Equal(note, PlayTargets.TabRewardNote(done, claimed));

    private static UiNode Button(int i, string name, string? binding = null) =>
        new(i, 0, 1, name, "Q/" + name, true, true, new ClientRect(10 * i, 10, 30, 30), [], null, true, binding);

    [Fact]
    public void The_reward_button_is_the_one_bound_to_the_claim_command_not_claim_all_or_tabs()
    {
        var found = PlayTargets.TabRewardButtons([Button(1, "ClaimAllButton"), Button(2, "1_WeeklyTabButton"), Button(3, "ChestButton", "OnClaimClick"), Button(4, "InfoButton")]);
        Assert.Equal("ChestButton", found?.Name);
    }

    [Fact]
    public void Two_different_candidates_without_a_binding_find_nothing()
    {
        Assert.Null(PlayTargets.TabRewardButtons([Button(1, "RewardChest"), Button(2, "PrizeButton")]));
        Assert.Null(PlayTargets.TabRewardButtons([Button(1, "ClaimAllButton")]));
    }

    [Fact]
    public void Two_candidates_one_bound_to_the_claim_pick_the_bound_one()
    {
        Assert.Equal("Chest", PlayTargets.TabRewardButtons([Button(1, "RewardIcon"), Button(2, "Chest", "ClaimPrize")])?.Name);
    }

    [Fact]
    public void The_new_kinds_are_allowed_clicks()
    {
        Assert.Contains("quest-tab-reward", PlayTargets.Kinds);
        Assert.Contains("challenge-prize", PlayTargets.Kinds);
    }

    // ---- the quest boss stage

    [Fact]
    public void An_any_boss_quest_plays_the_highest_stage_the_energy_pays_for()
    {
        // stage n costs n energy
        Assert.Equal(12, EnergyActivity.QuestBossStage(12, n => n, 124));
        Assert.Equal(9, EnergyActivity.QuestBossStage(12, n => n, 9));
        Assert.Equal(1, EnergyActivity.QuestBossStage(12, n => n, 0.5));
        Assert.Equal(12, EnergyActivity.QuestBossStage(12, _ => null, 3)); // cost not known: the planner decides
    }

    // ---- the arena result's page

    [Fact]
    public void The_arena_result_carries_its_page_when_read()
    {
        Assert.Null(new ArenaResultRead(1, 100, "x").DialogState);
        Assert.Equal(1, new ArenaResultRead(1, 100, "x", 1).DialogState);
    }
}
