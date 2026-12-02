using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>Why a step is where it is in the plan; a lower tier goes first (bot round 32, owner 26 Nov).</summary>
public enum StepTier
{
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
    /// <summary>The quest kinds each area's steps advance.</summary>
    public static IReadOnlyList<QuestNeedKind> QuestKinds(string areaId) => areaId switch
    {
        ClassicArenaActivity.AreaId => [QuestNeedKind.ArenaBattle, QuestNeedKind.ArenaWin, QuestNeedKind.ArenaAffinities],
        TagArenaActivity.AreaId => [QuestNeedKind.TagArena],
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
        Func<IActivity, bool> full, Func<IActivity, bool> expiring)
    {
        var steps = new List<PlanStep>();
        foreach (var a in wanting)
        {
            var left = QuestKinds(a.Id).Where(k => questLeft(k) > 0).ToList();
            if (planned == a) steps.Add(new PlanStep(a, StepTier.Quest, "a follow-up or a quest task of it is due"));
            else if (left.Count > 0) steps.Add(new PlanStep(a, StepTier.Quest, $"it advances an open quest ({left[0]}, {questLeft(left[0])} left)"));
            // Ehsan 2026-11-28 ("energies are piled up on all accounts"): energy at its cap goes with the quests, first among them. The 27 Nov turns ended at
            // 217-493 of 130 energy while an open 28-battle arena quest took the turn time (165001576: 48 energy spent in 46 minutes). The other quest steps
            // still get their turn when energy steps aside (after six in a row).
            else if (SpendsEnergy(a.Id) && full(a)) steps.Add(new PlanStep(a, StepTier.Quest, "energy is at its cap and stops regenerating: spent before the other quests"));
            else if (full(a)) steps.Add(new PlanStep(a, StepTier.Full, "what it spends is at its cap and stops regenerating"));
            else if (expiring(a)) steps.Add(new PlanStep(a, StepTier.Expiring, "what it spends, or its open window, ends soon"));
            else steps.Add(new PlanStep(a, StepTier.Value, decide(a).Why));
        }
        // Stable order: tier, then energy quests first inside the quest tier, then the page's order.
        var ordered = steps.Select((s, i) => (s, i)).OrderBy(x => (int)x.s.Tier).ThenBy(x => x.s.Tier == StepTier.Quest && SpendsEnergy(x.s.Area.Id) ? 0 : 1).ThenBy(x => x.i).Select(x => x.s).ToList();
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
