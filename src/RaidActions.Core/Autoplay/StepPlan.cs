using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>Why a step is where it is in the plan; a lower tier goes first (bot round 32, owner 26 Nov).</summary>
public enum StepTier
{
    /// <summary>Classic Arena tokens within <see cref="ClassicArenaActivity.NearCapMargin"/> of the cap (owner 2026-12-07): before everything, quests included; they stop regenerating at the cap.</summary>
    NearCap = -1,
    /// <summary>It advances an open daily / weekly / monthly / advanced quest or mission (or a follow-up task due): a quest that uses energy comes first.</summary>
    Quest = 0,
    /// <summary>It grants keys or energy that another step spends (Tag Team gives the Faction Wars keys; free rewards give energy): before its consumer.</summary>
    Producer = 1,
    /// <summary>What it spends is at its cap and no longer regenerates.</summary>
    Full = 3,
    /// <summary>What it spends is lost at a fixed time (the crypt keys at the reset) and little time is left.</summary>
    Expiring = 2,
    /// <summary>The rest, by value (the order on the Auto Play page).</summary>
    Value = 4,
    /// <summary>Energy without a quest (owner 2026-12-07: limited content first, energy last): it gets the time that is left, at its cap too.</summary>
    Energy = 5,
}

/// <summary>One step of the plan: the area that plays next, its tier and the reason in words.</summary>
public sealed record PlanStep(IActivity Area, StepTier Tier, string Why);

/// <summary>
/// The dependency-aware step plan (bot round 32; owner 26 Nov: "the bot should handle these like a dynamic graph which is constantly changing, one step to the
/// next"): built from the areas that want to act now, rebuilt before every step. Order: (a) steps that advance an open quest or mission, energy ones first;
/// (b) producers before their consumers; (c) a capped resource; (d) a resource that expires at a fixed time; (e) the rest in the page's order. Pure.
/// </summary>
public static class StepPlan
{
    /// <summary>
    /// The Live Arena quests ("Complete 1 Live Arena battle", "Win 1 ranked Live Arena battle"): the quest reader files them as arena quests; they are Live
    /// Arena's (12 Dec, BlackLord65: Classic Arena was played for them, Live Arena never, and the Advanced quests' 250 energy was missed). A kind of this
    /// planner only (the reader's list is not changed).
    /// </summary>
    public const QuestNeedKind LiveArenaQuest = (QuestNeedKind)1001;

    /// <summary>An arena quest that is about Live Arena.</summary>
    public static bool IsLiveArena(QuestNeed n) => n.Kind is QuestNeedKind.ArenaBattle or QuestNeedKind.ArenaWin && n.Text.Contains("Live Arena", StringComparison.OrdinalIgnoreCase);

    /// <summary>The quest kinds each area's steps advance.</summary>
    public static IReadOnlyList<QuestNeedKind> QuestKinds(string areaId) => areaId switch
    {
        ClassicArenaActivity.AreaId => [QuestNeedKind.ArenaBattle, QuestNeedKind.ArenaWin, QuestNeedKind.ArenaAffinities],
        TagArenaActivity.AreaId => [QuestNeedKind.TagArena],
        LiveArenaActivity.AreaId => [LiveArenaQuest],
        FactionWarsActivity.AreaId => [QuestNeedKind.FactionWars, QuestNeedKind.FactionWarsBoss],
        ClanBossActivity.AreaId => [QuestNeedKind.ClanBoss],
        HydraActivity.AreaId => [QuestNeedKind.Hydra],
        CursedCityActivity.AreaId => [QuestNeedKind.CursedCity],
        DoomTowerActivity.AreaId => [QuestNeedKind.DoomTower],
        EnergyActivity.AreaId => [QuestNeedKind.Campaign, QuestNeedKind.CampaignBoss, QuestNeedKind.CampaignStage, QuestNeedKind.DungeonBoss, QuestNeedKind.UseEnergy,
            QuestNeedKind.Summon, QuestNeedKind.RankUp, QuestNeedKind.IronTwins],
        _ => [],
    };

    /// <summary>Areas that spend energy: their quest steps come first inside the quest tier ("a quest that uses energy comes first").</summary>
    public static bool SpendsEnergy(string areaId) => areaId == EnergyActivity.AreaId;

    /// <summary>
    /// Areas that share a screen (owner 2026-12-07, less travel): among steps of the same tier the one on the screen the last step left goes first
    /// (Classic Arena then Tag Team from the arena map, Live Arena beside them). Null: no shared screen.
    /// </summary>
    public static string? ScreenGroup(string areaId) => areaId switch
    {
        ClassicArenaActivity.AreaId or TagArenaActivity.AreaId or LiveArenaActivity.AreaId => "arena-map",
        HydraActivity.AreaId or ChimeraActivity.AreaId or ClanBossActivity.AreaId => "clan-bosses",
        FactionWarsActivity.AreaId or DoomTowerActivity.AreaId or CursedCityActivity.AreaId => "battle-menu",
        _ => null,
    };

    /// <summary>
    /// The content with a daily limit or a time limit that goes before energy (owner 2026-12-07): the arenas, Hydra, Chimera, Clan Boss, Faction Wars, Doom Tower,
    /// Cursed City (progress only), Live Arena, the daily chores and the free rewards. An energy chain ends for any of them that wants to act.
    /// </summary>
    public static bool IsLimited(string areaId) => areaId is ClassicArenaActivity.AreaId or TagArenaActivity.AreaId or LiveArenaActivity.AreaId or HydraActivity.AreaId
        or ChimeraActivity.AreaId or ClanBossActivity.AreaId or FactionWarsActivity.AreaId or DoomTowerActivity.AreaId or CursedCityActivity.AreaId
        or ChoresActivity.AreaId or FreeRewardsActivity.AreaId;

    /// <summary>The areas whose keys or energy this area's step grants (it goes before them); when the quest asks for it or it always does.</summary>
    public static IReadOnlyList<string> Feeds(string areaId, Func<QuestNeedKind, int> questLeft) => areaId switch
    {
        // The daily "5 Tag Team Arena battles" quest pays the +6 crypt keys (owner 20 Nov).
        TagArenaActivity.AreaId when questLeft(QuestNeedKind.TagArena) > 0 => [FactionWarsActivity.AreaId],
        // The free rewards (inbox, gifts) bring energy and keys that the spending areas then use.
        FreeRewardsActivity.AreaId => [EnergyActivity.AreaId, FactionWarsActivity.AreaId],
        _ => [],
    };

    /// <summary>
    /// The plan for the areas in <paramref name="wanting"/> (those that want to act now, in the page's order). <paramref name="planned"/> is the area an open
    /// follow-up or a quest task due soon names (the task book); <paramref name="full"/> and <paramref name="expiring"/> say what each area's resource is.
    /// </summary>
    public static List<PlanStep> Build(IReadOnlyList<IActivity> wanting, Func<IActivity, Decision> decide, Func<QuestNeedKind, int> questLeft, IActivity? planned,
        Func<IActivity, bool> full, Func<IActivity, bool> expiring, Func<IActivity, bool>? nearCap = null, string? lastArea = null)
    {
        var lastGroup = lastArea is null ? null : ScreenGroup(lastArea);
        var steps = new List<PlanStep>();
        foreach (var a in wanting)
        {
            var left = QuestKinds(a.Id).Where(k => questLeft(k) > 0).ToList();
            if (nearCap?.Invoke(a) == true) steps.Add(new PlanStep(a, StepTier.NearCap, "its tokens are at the cap or within " + ClassicArenaActivity.NearCapMargin + " of it: spent before everything else"));
            else if (planned == a) steps.Add(new PlanStep(a, StepTier.Quest, "a follow-up or a quest task of it is due"));
            else if (left.Count > 0) steps.Add(new PlanStep(a, StepTier.Quest, $"it advances an open quest ({left[0]}, {questLeft(left[0])} left)"));
            // Owner 2026-12-07 (replacing Ehsan 2026-11-28's energy-at-cap-first rule): limited content first, energy last; it gets the time that is left. Quests that
            // spend energy keep their place above.
            else if (SpendsEnergy(a.Id)) steps.Add(new PlanStep(a, StepTier.Energy, full(a) ? "energy is at its cap: it gets the time the limited content leaves" : decide(a).Why));
            // The playtime gifts and the quests read are cheap: collected whenever due (owner 2026-12-07), before the rest of the plan.
            else if (a.Id == FreeRewardsActivity.AreaId) steps.Add(new PlanStep(a, StepTier.Producer, "a gift or the quests are due: cheap, collected whenever ready"));
            else if (full(a)) steps.Add(new PlanStep(a, StepTier.Full, "what it spends is at its cap and stops regenerating"));
            else if (expiring(a)) steps.Add(new PlanStep(a, StepTier.Expiring, "what it spends, or its open window, ends soon"));
            else steps.Add(new PlanStep(a, StepTier.Value, decide(a).Why));
        }
        // Stable order: tier, then energy quests first inside the quest tier, then the page's order.
        var ordered = steps.Select((s, i) => (s, i)).OrderBy(x => (int)x.s.Tier).ThenBy(x => x.s.Tier == StepTier.Quest && SpendsEnergy(x.s.Area.Id) ? 0 : 1).ThenBy(x => x.s.Tier != StepTier.Quest && lastGroup is not null && ScreenGroup(x.s.Area.Id) == lastGroup ? 0 : 1).ThenBy(x => x.i).Select(x => x.s).ToList();
        // Producers before consumers: a producer that stands behind the consumer it feeds moves in front of it, whatever its own tier.
        for (var i = 0; i < ordered.Count; i++)
        {
            var consumer = ordered[i];
            for (var j = i + 1; j < ordered.Count; j++)
            {
                var p = ordered[j];
                if (!Feeds(p.Area.Id, questLeft).Contains(consumer.Area.Id)) continue;
                ordered.RemoveAt(j);
                var why = p.Tier == StepTier.Quest ? p.Why : $"it gives keys or energy that {AutoplayEngine.Say(consumer.Area.Name)} spends";
                ordered.Insert(i, p with { Tier = p.Tier == StepTier.Quest ? p.Tier : StepTier.Producer, Why = why });
                i++;   // the consumer moved one place on
            }
        }
        return ordered;
    }
}
