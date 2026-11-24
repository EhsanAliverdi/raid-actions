using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 2 (2026-11-25, docs/BOT-ROUNDS.md): a shorter way home, the Events button's screens, the dungeon map's shut tiles.</summary>
public class BotRound2Tests
{
    [Theory]
    [InlineData(false, true, 500)]   // a screen in the middle of the way, after our own close
    [InlineData(true, true, 1000)]   // the village: popups that queue up on arriving are waited for
    [InlineData(false, false, 1000)] // the first look, no close of ours yet
    [InlineData(true, false, 1000)]
    public void The_way_home_waits_less_on_the_screens_in_the_middle(bool atVillage, bool afterOwnClose, int ms) =>
        Assert.Equal(ms, HomeTiming.StableMs(atVillage, afterOwnClose));

    [Theory]
    [InlineData("SoloEventsDialog", true)]
    [InlineData("SoloEventInfoWebView", true)]
    [InlineData("ThreelineEventDialogIndependent", true)]
    [InlineData("UniversalEventDialogIndependent", true)]
    [InlineData("BingoEventDialogIndependent", true)]
    [InlineData("CooperationEventDialogIndependent", true)]
    [InlineData("CooperationEventWorldBossDialog", true)]
    [InlineData("ConquestEventDialog", true)]
    [InlineData("SeasonalCollectionRewardHubDialogIndependent", true)]
    [InlineData("VillageHUD", false)]
    [InlineData("CooperationEventDescriptionOverlay", false)]
    [InlineData(null, false)]
    public void The_events_button_may_open_any_of_the_games_event_screens(string? view, bool opened) => Assert.Equal(opened, EventViews.Opened(view));

    [Fact]
    public void Native_and_co_op_events_are_told_apart()
    {
        Assert.True(EventViews.IsNative("UniversalEventDialogIndependent"));
        Assert.False(EventViews.IsNative("CooperationEventDialogIndependent"));
        Assert.True(EventViews.IsCooperation("CooperationEventDialogIndependent"));
        Assert.True(EventViews.IsCooperation("CooperationEventWorldBossDialog"));
        Assert.False(EventViews.IsCooperation("CooperationEventDescriptionOverlay"));
        Assert.True(EventViews.CardOpened("SoloEventInfoWebView"));
        Assert.False(EventViews.CardOpened("SoloEventsDialog"));
    }

    [Theory]
    [InlineData("VillageHUD", "VillageHUD", true)]               // sent twice, still the village: nothing to open
    [InlineData("VillageHUD", "SoloEventsDialog", false)]        // opened late
    [InlineData("VillageHUD", "MessageBox", false)]            // something else came up: not "nothing"
    [InlineData(null, "VillageHUD", false)]
    public void An_events_tap_that_opened_nothing_is_a_closed_door_not_a_failure(string? before, string? now, bool nothing) =>
        Assert.Equal(nothing, EventViews.NothingToOpen(before, now));

    [Theory]
    [InlineData("ClaimAllButton", "UniversalEventDialog/RewardModule/ClaimAllButton", true)]
    [InlineData("CollectAll_h", "x/CollectAll_h", true)]
    [InlineData("Claim All", "x", true)]
    [InlineData("ClaimButton", "x/ClaimButton", false)]                    // one slot's claim
    [InlineData("BuyClaimAll", "x/BuyClaimAll", false)]                    // paid
    [InlineData("ClaimAllButton", "UniversalEventDialog/PremiumOffer/ClaimAllButton", false)]
    public void An_events_claim_all_is_found_by_name_and_never_a_paid_one(string name, string path, bool claimAll) =>
        Assert.Equal(claimAll, EventViews.IsClaimAll(name, path));

    [Fact]
    public void A_dungeon_tiles_note_gives_its_point_and_state()
    {
        Assert.Equal(("VoidKeep", 0), DungeonMapStates.Parse("region 214 (VoidKeep), state 0"));
        Assert.Equal(("DragonsLair", 1), DungeonMapStates.Parse("region 206 (DragonsLair), state 1"));
        Assert.Equal(("DragonsLair", (int?)null), DungeonMapStates.Parse("region 206 (DragonsLair), state "));
        Assert.Equal((null, null), DungeonMapStates.Parse("something else"));
    }

    [Fact]
    public void The_map_shows_which_dungeons_are_shut_today()
    {
        var notes = new[]
        {
            "region 206 (DragonsLair), state 1", "region 214 (VoidKeep), state 0", "region 215 (SpiritKeep), state 2",
            "region 216 (MagicKeep), state 0", "region 217 (ArcaneKeep), state 2",
        };
        Assert.Equal(new[] { "MagicKeep", "VoidKeep" }, DungeonMapStates.ClosedPoints(notes).Order());
    }

    [Fact]
    public void A_map_that_cannot_be_trusted_says_nothing()
    {
        Assert.Empty(DungeonMapStates.ClosedPoints(["region 1 (VoidKeep), state 0", "region 2 (SpiritKeep), state 0"]));   // all shut: a misread
        Assert.Empty(DungeonMapStates.ClosedPoints(["region 1 (VoidKeep), state 0", "region 2 (DragonsLair), state "]));   // a state unread
        Assert.Empty(DungeonMapStates.ClosedPoints([]));
        Assert.Empty(DungeonMapStates.ClosedPoints([null, "no note"]));
    }

    [Fact]
    public async Task Dungeons_the_map_showed_shut_are_remembered_at_once_and_logged_for_a_restart()
    {
        var start = new DateTime(2026, 10, 30, 1, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Energy = new EnergyPlaySettings { Enabled = true, Targets = [new EnergyTarget { Id = "dl", Difficulty = "Normal", RunsPerDay = 1 }] },
            },
        };
        var game = new FakeEnergyGame(() => host.UtcNow);
        game.ClosedOnMapSet.UnionWith(["VoidKeep", "MagicKeep"]);
        var engine = new AutoplayEngine([new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Contains(host.Events, e => e.Kind == "skip" && e.Text == "Void Keep closed today (the dungeon map shows it shut)");
        Assert.Contains(host.Events, e => e.Kind == "skip" && e.Text == "Magic Keep closed today (the dungeon map shows it shut)");
        Assert.Equal(1, host.Events.Count(e => e.Text.StartsWith("Void Keep closed today", StringComparison.Ordinal)));

        // A restarted bot reads them back from today's events.
        var again = new EnergyActivity(new FakeEnergyGame(() => host.UtcNow));
        again.Restore(host.Events, DateOnly.FromDateTime(start));
    }
}
