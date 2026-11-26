using RaidActions.App.Play;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Navigation;

namespace RaidActions.Tests;

/// <summary>Bot round 34: the screen graph and its shortest ways (no going home when the target is below the Battle menu), the village kept for village screens, and the fallbacks.</summary>
public class BotRound34Tests
{
    private static readonly string[] Village = ["Village", "VillageHUD"];

    private static string[] Stack(params string[] views) => [.. Village, .. views];

    [Fact]
    public void From_the_Tag_Team_dialog_the_Classic_Arena_is_one_close_and_one_tap()
    {
        var plan = ScreenGraph.Plan(Stack("BattleModeSelectionDialog", "ArenaMap", "ArenaHUD", "Arena3x3Dialog"), NavScreen.ArenaMap);
        Assert.Equal(NavScreen.ArenaMap, plan.Base);
        Assert.Equal(1, plan.Closes);
        Assert.Empty(plan.Opens);
        Assert.Contains("ArenaHUD", plan.StopViews);
        // The old way: four screens closed, then Battle, Arena, Classic.
        Assert.True(plan.ViaVillageTaps >= 5, plan.ViaVillageTaps.ToString());
        Assert.False(plan.ViaVillage);
    }

    [Fact]
    public void From_a_mode_screen_the_next_mode_goes_through_the_Battle_menu_only()
    {
        foreach (var (stack, target, closes) in new[]
        {
            (Stack("BattleModeSelectionDialog", "FractionWarsMap", "FractionWarsHUD", "FractionWarsDialog"), NavScreen.BattleMenu, 3),
            (Stack("BattleModeSelectionDialog", "CursedCityMap", "CursedCityHUD"), NavScreen.BattleMenu, 2),
            (Stack("BattleModeSelectionDialog", "ArenaMap", "ArenaHUD"), NavScreen.BattleMenu, 2),
        })
        {
            var plan = ScreenGraph.Plan(stack, target);
            Assert.Equal(NavScreen.BattleMenu, plan.Base);
            Assert.Equal(closes, plan.Closes);
            Assert.Empty(plan.Opens);
            Assert.Equal(["BattleModeSelectionDialog"], plan.StopViews);
        }
    }

    [Fact]
    public void A_target_below_the_Battle_menu_opens_the_rest_from_the_deepest_open_screen()
    {
        // The Battle menu is open and the Faction Wars map is the target: one tap, no close.
        var plan = ScreenGraph.Plan(Stack("BattleModeSelectionDialog"), NavScreen.FactionWars);
        Assert.Equal(NavScreen.BattleMenu, plan.Base);
        Assert.Equal(0, plan.Closes);
        Assert.Equal([new NavHop("mode-fw", NavScreen.FactionWars)], plan.Opens);
        Assert.Equal(1, plan.Taps);
        // From the village: two taps (Battle, the card).
        var fromVillage = ScreenGraph.Plan(Stack(), NavScreen.ClassicArena);
        Assert.True(fromVillage.ViaVillage);
        Assert.Equal(["village-battle", "mode-arena", "arena-classic"], fromVillage.Opens.Select(h => h.Kind));
    }

    [Fact]
    public void Village_screens_start_at_the_village()
    {
        var plan = ScreenGraph.Plan(Stack("BattleModeSelectionDialog", "ArenaMap", "ArenaHUD"), NavScreen.Inbox);
        Assert.True(plan.ViaVillage);
        Assert.Equal([new NavHop("village-inbox", NavScreen.Inbox)], plan.Opens);
        Assert.Equal(["Village", "VillageHUD"], plan.StopViews.Order());
        foreach (var screen in new[] { NavScreen.Quests, NavScreen.Missions, NavScreen.Champions, NavScreen.Tavern, NavScreen.Market, NavScreen.PlaytimeGifts, NavScreen.Portal })
            Assert.True(ScreenGraph.Plan(Stack("BattleModeSelectionDialog"), screen).ViaVillage, screen.ToString());
    }

    [Fact]
    public void A_result_screen_or_an_unknown_stack_takes_the_old_way()
    {
        var withResult = ScreenGraph.Plan(Stack("BattleModeSelectionDialog", "DungeonsHUD", "BattleFinishDungeonDialog"), NavScreen.BattleMenu);
        Assert.True(withResult.ViaVillage);
        Assert.True(withResult.ResultOpen);
        var unknown = ScreenGraph.Plan(Stack("SomethingNewDialog"), NavScreen.BattleMenu);
        Assert.True(unknown.ViaVillage);
        Assert.Equal(1, unknown.Closes);
    }

    [Fact]
    public void Always_open_views_are_not_counted_and_an_offer_on_top_is_a_close()
    {
        var plan = ScreenGraph.Plan(["Village", "VillageHUD", "BlockingView", "BattleTextNotificationsView", "BattleModeSelectionDialog", "ArenaHUD", "AggressiveOfferOverlay"], NavScreen.BattleMenu);
        Assert.Equal(NavScreen.BattleMenu, plan.Base);
        Assert.Equal(2, plan.Closes);
    }

    [Fact]
    public void The_graph_is_a_tree_from_the_village_and_every_open_tap_has_a_kind()
    {
        foreach (var node in ScreenGraph.Nodes)
        {
            var chain = ScreenGraph.Chain(node.Id);
            Assert.Equal(NavScreen.Village, chain[0].Id);
            Assert.All(chain.Skip(1), n => Assert.False(string.IsNullOrEmpty(n.OpenKind)));
        }
        Assert.Equal(NavScreen.ArenaMap, ScreenGraph.Node(NavScreen.TagArena).Parent);
        Assert.Equal(NavScreen.ArenaMap, ScreenGraph.Node(NavScreen.ClassicArena).Parent);
        Assert.Equal(NavScreen.BattleMenu, ScreenGraph.Node(NavScreen.DoomTower).Parent);
        Assert.Equal(NavScreen.Village, ScreenGraph.Node(NavScreen.BattleMenu).Parent);
        // The result buttons: Lobby of a dungeon result is the village, an arena result's button lands on its arena.
        Assert.Contains(("Lobby", (NavScreen?)NavScreen.Village), ScreenGraph.ResultExits["BattleFinishDungeonDialog"]);
        Assert.Contains(("Return to Arena", (NavScreen?)NavScreen.ClassicArena), ScreenGraph.ResultExits["BattleFinishArenaDialog"]);
    }

    [Fact]
    public void Describe_names_the_top_screen_in_words()
    {
        Assert.Equal("Tag Team Arena", ScreenGraph.Describe("Arena3x3Dialog"));
        Assert.Equal("the Battle menu", ScreenGraph.Describe("BattleModeSelectionDialog"));
        Assert.Equal("SomeOffer", ScreenGraph.Describe("SomeOffer"));
        Assert.Equal("an unknown screen", ScreenGraph.Describe(null));
    }

    [Fact]
    public void The_summary_line_compares_with_the_old_way()
    {
        Assert.Null(LivePlayGame.Summarize([]));
        var line = LivePlayGame.Summarize(
        [
            new LivePlayGame.NavTrip("Tag Team Arena", "the arena map", "back to the arena map", 1, 3.3, 5),
            new LivePlayGame.NavTrip("Classic Arena", "the Battle menu", "the village (a result screen is open)", 4, 12.0, 4),
        ])!;
        Assert.Contains("2 trip(s), 5 taps, 15.3 s", line);
        Assert.Contains("old way (through the village) 9 taps", line);
        Assert.Contains("saved about 13 s", line);
    }

    [Fact]
    public async Task After_a_hold_a_game_without_its_own_way_still_goes_home()
    {
        var fake = new FakeArenaGame(() => DateTime.UtcNow);
        await ((IPlayGame)fake).LeaveAfterHoldAsync(CancellationToken.None);
        Assert.Contains("home", fake.Calls);
    }
}
