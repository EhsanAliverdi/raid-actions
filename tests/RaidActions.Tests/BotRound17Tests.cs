using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 17 (2026-11-25, docs/BOT-ROUNDS.md): event rewards behind a red dot, and a Classic Arena Battle tap the game ignores.</summary>
public class BotRound17Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 7, 0, 0, DateTimeKind.Utc);

    // ---- event rewards

    [Theory]
    [InlineData(true, false, "ready")]
    [InlineData(true, true, "collected")]
    [InlineData(false, false, "not ready")]
    [InlineData(null, false, "unknown")]
    [InlineData(true, null, "unknown")]
    [InlineData(null, null, "unknown")]
    public void A_reward_is_ready_only_when_available_and_not_collected(bool? available, bool? collected, string note) =>
        Assert.Equal(note, EventRewards.Note(available, collected));

    [Theory]
    [InlineData("RewardsTabButton", null, true, true)]
    [InlineData("Ratings", null, true, true)]
    [InlineData("Tab_2", false, true, true)]
    [InlineData("SomeSwitch", false, true, true)]     // a switch that is off, with a dot
    [InlineData("RewardsTabButton", true, true, false)]   // already the open tab
    [InlineData("RewardsTabButton", null, false, false)]  // no red dot
    [InlineData("InfoButton", null, true, false)]
    [InlineData("CloseButton", null, true, false)]
    [InlineData("BuyPassTab", null, true, false)]
    [InlineData("OfferTabButton", null, true, false)]
    [InlineData("ClaimAllButton", null, true, false)]
    [InlineData("Background", null, true, false)]    // an element that is no tab by name
    public void Only_a_tab_with_a_dot_that_is_not_a_purchase_or_claim_is_opened(string name, bool? isOn, bool dot, bool expected) =>
        Assert.Equal(expected, EventRewards.IsDottedTab(name, isOn, dot));

    [Fact]
    public void The_new_kinds_are_allowed_clicks_and_not_repeated_opening_taps()
    {
        Assert.Contains("event-reward", PlayTargets.Kinds);
        Assert.Contains("event-tab", PlayTargets.Kinds);
        Assert.DoesNotContain("event-reward", ClickGate.OpeningKinds);
    }

    [Fact]
    public void The_limits_keep_a_flag_that_never_clears_from_looping()
    {
        Assert.InRange(EventRewards.MaxPresses, 10, 100);
        Assert.InRange(EventRewards.MaxTabs, 2, 10);
    }

    // ---- the arena's refusal

    [Fact]
    public void An_arena_still_on_top_after_the_battle_tap_is_a_refusal_of_that_opponent()
    {
        const string msg = "After clicking arena: Battle zR BanE115 (7,550), expected the team selection for zR BanE115 (7,550) opens; the screen shows ArenaDialog.";
        Assert.True(ArenaBattleRefusal.IsRefusal(msg, "ArenaDialog"));
        Assert.False(ArenaBattleRefusal.IsRefusal(msg, "ArenaHUD"));
        Assert.False(ArenaBattleRefusal.IsRefusal(msg, null));
        Assert.False(ArenaBattleRefusal.IsRefusal("After clicking arena: tab 2, expected x; the screen shows ArenaDialog.", "ArenaDialog"));
        Assert.False(ArenaBattleRefusal.IsRefusal("arena-opponent: not on screen (top ArenaDialog).", "ArenaDialog"));
    }

    [Fact]
    public void The_refusal_line_names_the_board_flags_and_the_tokens()
    {
        var line = ArenaBattleRefusal.Describe("zR BanE115 (7,550)", 0, true, false, 6);
        Assert.Contains("zR BanE115 (7,550)", line);
        Assert.Contains("tokens 6", line);
        Assert.Contains("playable", line);
        Assert.Contains("tokens not read", ArenaBattleRefusal.Describe("x", 0, true, true, -1));
        Assert.Contains("quarantined", ArenaBattleRefusal.Describe("x", 0, true, true, 3));
    }

    private static (ClassicArenaActivity Arena, FakeArenaGame Game, FakeHost Host, PlayContext Ctx) Setup()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true, MaxOpponentPower = 400_000, UpToMyPower = false } } };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        return (new ClassicArenaActivity(), game, host, new PlayContext(host.Settings, game, host, false, host.Events.Add));
    }

    [Fact]
    public async Task A_refused_opponent_is_left_for_the_board_without_an_error_and_the_next_one_fights()
    {
        var (arena, game, host, ctx) = Setup();
        game.RefuseNext = 1;
        var said = await arena.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Equal("", said);
        var refused = Assert.Single(game.Calls, c => c.StartsWith("refused ", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Events, e => e.Kind == "error");
        Assert.Contains(host.Events, e => e.Kind == "warning" && e.Text.Contains("did not open the team selection", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Events, e => e.Kind == "battle");
        // The next turn takes another opponent, never the refused one again.
        await arena.RunTurnAsync(ctx, CancellationToken.None);
        var fought = Assert.Single(game.Calls, c => c.StartsWith("fight ", StringComparison.Ordinal));
        Assert.NotEqual(refused["refused ".Length..], fought["fight ".Length..]);
        Assert.Contains(host.Events, e => e.Kind == "battle");
    }
}
