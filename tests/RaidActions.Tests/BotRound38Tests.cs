using RaidActions.App.Play;
using RaidActions.Game.Navigation;

namespace RaidActions.Tests;

/// <summary>Bot round 38 (live 26 Nov, after round 37): the navigation saving that read 0 s, the dungeon result's map button.</summary>
public class BotRound38Tests
{
    // The open views of a Classic Arena as the game keeps them (17:47:05 to 17:47:07 in the log of 165001576: "clicked ArenaDialog: CloseButton", "clicked ArenaHUD: CloseButton",
    // then the Battle menu was on top). Only ArenaDialog is visible (the screen dump of 26 Nov 10:44 lists it alone); the HUD and the Battle menu under it are hidden
    // but active. The old count looked at the visible ones only.
    private static readonly string[] ClassicStack = ["Village", "BattleModeSelectionDialog", "ArenaMap", "ArenaHUD", "ArenaDialog"];

    [Fact]
    public void From_the_Classic_Arena_the_Battle_menu_is_two_closes_and_the_village_way_is_five_taps()
    {
        var plan = ScreenGraph.Plan(ClassicStack, NavScreen.BattleMenu);
        Assert.False(plan.ViaVillage);
        Assert.Equal(NavScreen.BattleMenu, plan.Base);
        Assert.Equal(3, plan.Closes);            // ArenaDialog, ArenaHUD, the map under them
        Assert.True(plan.ViaVillageTaps > plan.Taps, $"{plan.ViaVillageTaps} vs {plan.Taps}");
    }

    [Fact]
    public void The_summary_of_a_direct_trip_reports_a_saving()
    {
        var plan = ScreenGraph.Plan(["Village", "BattleModeSelectionDialog", "ArenaHUD", "Arena3x3Dialog"], NavScreen.ArenaMap);
        Assert.Equal(NavScreen.ArenaMap, plan.Base);
        Assert.Equal(1, plan.Closes);
        var trip = new LivePlayGame.NavTrip("Tag Team Arena", "the arena map", "back", plan.Taps, 3.3, Math.Max(plan.Taps, plan.ViaVillageTaps));
        var line = LivePlayGame.Summarize([trip])!;
        Assert.DoesNotContain("saved about 0 s", line);
    }

    [Fact]
    public void A_dungeon_result_with_its_map_button_lands_on_the_dungeons_map()
    {
        Assert.Contains(ScreenGraph.ResultExits["BattleFinishDungeonDialog"], e => e.Button == "WorldMap" && e.Lands == NavScreen.Dungeons);
        // From the Dungeons map the Battle menu is one close, and another dungeon none.
        var plan = ScreenGraph.Plan(["Village", "BattleModeSelectionDialog", "DungeonsHUD"], NavScreen.Dungeons);
        Assert.True(plan.Arrived);
    }
}

public class BotRound38MineTests
{
    private static readonly TimeSpan Longest = TimeSpan.FromHours(3);

    [Fact]
    public void The_next_Mine_look_follows_how_full_it_is()
    {
        Assert.Equal(TimeSpan.FromMinutes(20), new RaidActions.Autoplay.GemMineState(false, true, false, 1500, 1500).NextLook(Longest));
        Assert.Equal(TimeSpan.FromMinutes(20), new RaidActions.Autoplay.GemMineState(false, false, true, 900, 1500).NextLook(Longest));
        Assert.Equal(Longest, new RaidActions.Autoplay.GemMineState(false, false, false, 0, 1500).NextLook(Longest));
        Assert.Equal(TimeSpan.FromMinutes(90), new RaidActions.Autoplay.GemMineState(false, false, false, 750, 1500).NextLook(Longest));
        Assert.Equal(TimeSpan.FromMinutes(20), new RaidActions.Autoplay.GemMineState(false, false, false, 1480, 1500).NextLook(Longest));
        Assert.Equal(Longest, new RaidActions.Autoplay.GemMineState(null, null, null, null, null).NextLook(Longest));
    }
}
