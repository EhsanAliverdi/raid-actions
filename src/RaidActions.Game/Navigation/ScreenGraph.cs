namespace RaidActions.Game.Navigation;

/// <summary>
/// The places the bot moves between (bot round 34, owner 26 Nov: "there are better ways to go from one place to another instead of always going back to the village").
/// Each is a screen (or a screen and its HUD) that stays open until the player closes it; the tap that opens it is a target kind of PlayTargets.
/// </summary>
public enum NavScreen
{
    Village, BattleMenu,
    Campaign, Dungeons, ArenaMap, ClassicArena, TagArena, LiveArena, FactionWars, CursedCity, DoomTower, ClanBoss,
    // Village side: each opens from the village only.
    Inbox, Quests, Missions, PlaytimeGifts, Champions, Tavern, Portal, Market, Clan,
}

/// <summary>One screen of the graph: where it is entered from, with which tap, and how to tell that it is open.</summary>
/// <param name="Views">The view names whose presence in the open stack means this screen (or the one it was reached through) is open.</param>
/// <param name="TopViews">The views that, when on top, mean the stack has been closed down to this screen (map and its HUD: the HUD is on top).</param>
public sealed record NavNode(NavScreen Id, NavScreen? Parent, string? OpenKind, string[] Views, string[] TopViews, string Label);

/// <summary>A tap that opens a screen from its parent.</summary>
public sealed record NavHop(string Kind, NavScreen To);

/// <summary>
/// The way from the open screens to a target: close what is above <see cref="Base"/> (until a view of <see cref="StopViews"/> is on top), then open down the chain.
/// <see cref="Taps"/> is the estimate (closes counted from the stack, opens exact); <see cref="ViaVillageTaps"/> is the same trip the old way (close everything, village, open the chain).
/// </summary>
public sealed record NavPlan(NavScreen Target, NavScreen Base, IReadOnlySet<string> StopViews, int Closes, IReadOnlyList<NavHop> Opens, int ViaVillageTaps, bool ResultOpen)
{
    public int Taps => Closes + Opens.Count;
    public bool Arrived => Closes == 0 && Opens.Count == 0;
    /// <summary>The way goes through the village (nothing of the chain is open, a result is up, or the target is a village screen).</summary>
    public bool ViaVillage => Base == NavScreen.Village;
}

/// <summary>
/// The screen graph: a tree of "opens from" links (village, Battle menu, each mode card, the arena map and its three arenas, the village screens) with the back
/// of every screen going to its parent, plus the result screens' buttons. Built from the decompiled UI and the bot's dumps and logs (names as the areas use them).
/// The shortest way (fewest taps) from the open stack to a target is: close down to the deepest screen of the target's chain that is open, then open the rest.
/// Pure: reads names only; the bot's driver taps, and every tap is checked there as before.
/// </summary>
public static class ScreenGraph
{
    private static readonly string[] VillageViews = ["Village", "VillageHUD"];

    public static readonly IReadOnlyList<NavNode> Nodes =
    [
        new(NavScreen.Village, null, null, VillageViews, VillageViews, "the village"),
        new(NavScreen.BattleMenu, NavScreen.Village, "village-battle", ["BattleModeSelectionDialog"], ["BattleModeSelectionDialog"], "the Battle menu"),
        new(NavScreen.Campaign, NavScreen.BattleMenu, "mode-campaign", ["MapHUD"], ["MapHUD", "Map"], "Campaign"),
        new(NavScreen.Dungeons, NavScreen.BattleMenu, "mode-dungeon", ["DungeonsHUD"], ["DungeonsHUD", "DungeonsMap"], "Dungeons"),
        new(NavScreen.ArenaMap, NavScreen.BattleMenu, "mode-arena", ["ArenaMap", "ArenaHUD"], ["ArenaMap", "ArenaHUD"], "the arena map"),
        new(NavScreen.ClassicArena, NavScreen.ArenaMap, "arena-classic", ["ArenaDialog"], ["ArenaDialog"], "Classic Arena"),
        new(NavScreen.TagArena, NavScreen.ArenaMap, "arena-tag", ["Arena3x3Dialog"], ["Arena3x3Dialog"], "Tag Team Arena"),
        // The Live Arena opens from its Battle menu card (live-open), with its own dialog over the arena HUD.
        new(NavScreen.LiveArena, NavScreen.BattleMenu, "live-open", ["LiveArenaDialog"], ["LiveArenaDialog"], "Live Arena"),
        new(NavScreen.FactionWars, NavScreen.BattleMenu, "mode-fw", ["FractionWarsMap", "FractionWarsHUD"], ["FractionWarsMap", "FractionWarsHUD"], "Faction Wars"),
        new(NavScreen.CursedCity, NavScreen.BattleMenu, "mode-cc", ["CursedCityMap", "CursedCityHUD"], ["CursedCityMap", "CursedCityHUD"], "Cursed City"),
        new(NavScreen.DoomTower, NavScreen.BattleMenu, "mode-dt", ["DoomTowerHUD", "DoomTowerMap"], ["DoomTowerHUD", "DoomTowerMap"], "Doom Tower"),
        new(NavScreen.ClanBoss, NavScreen.BattleMenu, "mode-clan", ["AllianceActivityMap", "AllianceActivityHUD"], ["AllianceActivityMap", "AllianceActivityHUD"], "Clan Boss"),
        // Village screens: only from the village.
        new(NavScreen.Inbox, NavScreen.Village, "village-inbox", ["InboxDialog"], ["InboxDialog"], "the inbox"),
        new(NavScreen.Quests, NavScreen.Village, "village-quests", ["QuestsDialog"], ["QuestsDialog"], "the quests"),
        new(NavScreen.Missions, NavScreen.Village, "village-missions", ["RecommendedQuestsDialog"], ["RecommendedQuestsDialog"], "the missions"),
        new(NavScreen.PlaytimeGifts, NavScreen.Village, "village-gifts", ["HourlyGiftsOverlay"], ["HourlyGiftsOverlay"], "the playtime gifts"),
        new(NavScreen.Champions, NavScreen.Village, "village-heroes", ["HeroesInfoOverlay"], ["HeroesInfoOverlay"], "the champions"),
        new(NavScreen.Tavern, NavScreen.Village, "village-tavern", ["HeroesDevelopmentDialog"], ["HeroesDevelopmentDialog"], "the Tavern"),
        new(NavScreen.Portal, NavScreen.Village, "village-portal", ["PortalDialog"], ["PortalDialog"], "the Portal"),
        new(NavScreen.Market, NavScreen.Village, "village-market", ["ShopAggregatorDialog"], ["ShopAggregatorDialog"], "the Market"),
        new(NavScreen.Clan, NavScreen.Village, "village-clan", ["AllianceOverlay"], ["AllianceOverlay"], "the clan"),
    ];

    private static readonly Dictionary<NavScreen, NavNode> ById = Nodes.ToDictionary(n => n.Id);

    public static NavNode Node(NavScreen id) => ById[id];

    /// <summary>
    /// The result screens' buttons: where a tap on them lands (from the logs: Lobby of a dungeon result is the village; an arena result's close is its arena dialog; Replay and
    /// Next stage start the next battle at once, no navigation). Documented here for the graph; the areas use them through their own chains.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Button, NavScreen? Lands)>> ResultExits = new Dictionary<string, IReadOnlyList<(string, NavScreen?)>>
    {
        ["BattleFinishDungeonDialog"] = [("Replay", null), ("Next stage", null), ("WorldMap", NavScreen.Dungeons), ("Lobby", NavScreen.Village)],
        ["BattleFinishArenaDialog"] = [("Return to Arena", NavScreen.ClassicArena)],
        ["BattleFinishArena3x3Dialog"] = [("Continue", NavScreen.TagArena)],
        ["BattleFinishLiveArenaDialog"] = [("Continue", NavScreen.LiveArena)],
        ["BattleFinishFractionWarsDialog"] = [("Replay", null), ("Lobby", NavScreen.Village)],
        ["BattleFinishDoomTowerDialog"] = [("Replay", null), ("Lobby", NavScreen.Village)],
        ["BattleFinishStoryDialog"] = [("Replay", null), ("Next", null), ("WorldMap", NavScreen.Campaign), ("Lobby", NavScreen.Village)],
    };

    /// <summary>
    /// Bot round 36: the quest rows' Go button (the game's QuestTransition of the row, read as the quest's Type: the class name). From the decompiled UI
    /// (Client.ViewModel.Contextes.Quests.Transitions): the transitions that land on a screen of this graph. A Go from the quests screen jumps straight there (one tap),
    /// whatever the stack under it. Transitions that land elsewhere (hero selection, level up, summon, the forge, the shop pages, the clan pages) are not in the graph.
    /// The mission tiles have no Go node in the dumps (a tile opens RecommendedQuestItemOverlay): missions are not covered.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, NavScreen> GoTransitions = new Dictionary<string, NavScreen>(StringComparer.Ordinal)
    {
        ["BattleModeSelectionTransition"] = NavScreen.BattleMenu,
        ["CampaignMapTransition"] = NavScreen.Campaign,
        ["CampaignRegionTransition"] = NavScreen.Campaign,
        ["DungeonMapTransition"] = NavScreen.Dungeons,
        ["DungeonRegionTransition"] = NavScreen.Dungeons,
        ["ArenaMapTransition"] = NavScreen.ArenaMap,
        ["ArenaTransition"] = NavScreen.ClassicArena,
        ["Arena3x3Transition"] = NavScreen.TagArena,
        ["LiveArenaTransition"] = NavScreen.LiveArena,
        ["FractionWarsMapTransition"] = NavScreen.FactionWars,
        ["FractionWarsRegionTransition"] = NavScreen.FactionWars,
        ["CursedCityTransition"] = NavScreen.CursedCity,
        ["DoomTowerMapTransition"] = NavScreen.DoomTower,
        ["AllianceBossesTransition"] = NavScreen.ClanBoss,
        ["MarketTransition"] = NavScreen.Market,
        ["HourlyGiftsTransition"] = NavScreen.PlaytimeGifts,
        ["HeroesInfoTransition"] = NavScreen.Champions,
    };

    /// <summary>The screens whose rows carry a Go button the bot uses (the quests; the Go is a tap on the row's GoButton_h, target kind quest-go).</summary>
    public static readonly IReadOnlySet<string> GoScreenViews = new HashSet<string> { "QuestsDialog" };

    /// <summary>Where a quest row's Go lands (its transition's class name), null when it lands outside the graph.</summary>
    public static NavScreen? GoTarget(string? transition) => transition is not null && GoTransitions.TryGetValue(transition, out var n) ? n : null;

    /// <summary>
    /// The quest screen is on top and a row's Go goes to <paramref name="place"/>: one tap beats any plan with more taps. <paramref name="goTransitions"/> are the transitions of the
    /// quest-go targets on screen. Returns the transition to press, or null.
    /// </summary>
    public static string? GoFor(IReadOnlyList<string> stack, NavScreen place, IEnumerable<string?> goTransitions)
    {
        var top = stack.LastOrDefault(v => !Ignored(v));
        if (top is null || !GoScreenViews.Contains(top)) return null;
        if (Plan(stack, place).Taps <= 1) return null;
        return goTransitions.FirstOrDefault(t => GoTarget(t) == place);
    }

    /// <summary>The target and its ancestors, village first.</summary>
    public static IReadOnlyList<NavNode> Chain(NavScreen target)
    {
        var chain = new List<NavNode>();
        for (NavScreen? at = target; at is { } id; at = ById[id].Parent) chain.Insert(0, ById[id]);
        return chain;
    }

    /// <summary>Views that are always open and never count as a screen to close.</summary>
    private static bool Ignored(string view) => view == "BlockingView" || view.Contains("Notification", StringComparison.Ordinal) || view is "Village" or "VillageHUD";

    public static bool ResultOpen(IReadOnlyList<string> stack) => stack.Any(v => v.StartsWith("BattleFinish", StringComparison.Ordinal));

    /// <summary>
    /// The plan from the visible open views (bottom to top) to <paramref name="target"/>. The deepest screen of the target's chain whose view is open is the base; a
    /// result screen anywhere in the stack, or none of the chain open, means the village (the old way; the caller takes it).
    /// </summary>
    public static NavPlan Plan(IReadOnlyList<string> stack, NavScreen target)
    {
        var chain = Chain(target);
        var above = stack.Count(v => !Ignored(v));
        var viaVillage = above + (chain.Count - 1);
        var result = ResultOpen(stack);
        NavPlan ViaVillage() => new(target, NavScreen.Village, new HashSet<string>(VillageViews), above, [.. chain.Skip(1).Select(n => new NavHop(n.OpenKind!, n.Id))], viaVillage, result);
        if (result) return ViaVillage();
        for (var i = chain.Count - 1; i >= 1; i--)
        {
            var node = chain[i];
            if (LastIndex(stack, node.Views) < 0) continue;
            // Closed down to this screen: what is above its top view (the last of its top views in the stack, else of its views).
            var top = LastIndex(stack, node.TopViews);
            var closes = stack.Skip((top >= 0 ? top : LastIndex(stack, node.Views)) + 1).Count(v => !Ignored(v));
            return new NavPlan(target, node.Id, new HashSet<string>(node.TopViews), closes, [.. chain.Skip(i + 1).Select(n => new NavHop(n.OpenKind!, n.Id))], viaVillage, false);
        }
        // Bot round 37 (live 26 Nov: 10 of 10 trips after 14:18 went "by the village", saved 0 s): the target's own view is not among the visible views (the game hides the Battle
        // menu under the arena screens, yet the walk closes down to it: "step 0: clicked BattleModeSelectionDialog: CloseButton"), but a screen below the target in the tree is
        // open: its backs lead up to the target, so closing down to the target is the way (its stop view ends the walk; if it never shows, the caller falls back to the village).
        if (stack.Any(v => !Ignored(v) && Nodes.Any(n => n.Id != target && n.Id != NavScreen.Village && n.Views.Contains(v) && Chain(n.Id).Any(c => c.Id == target))))
            return new NavPlan(target, target, new HashSet<string>(Node(target).TopViews), above, [], viaVillage, false);
        return ViaVillage();
    }

    private static int LastIndex(IReadOnlyList<string> stack, string[] views)
    {
        for (var i = stack.Count - 1; i >= 0; i--) if (views.Contains(stack[i])) return i;
        return -1;
    }

    /// <summary>What the top view is, in words for the travel line (the node whose view it is, else the view's own name).</summary>
    public static string Describe(string? topView) =>
        topView is null ? "an unknown screen" : Nodes.FirstOrDefault(n => n.Views.Contains(topView) && n.Id != NavScreen.Village)?.Label ?? topView;
}
