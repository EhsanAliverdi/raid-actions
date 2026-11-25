using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>Why an energy row has its place in the order (bot round 30; owner, 26 Nov): the rank is the enum's number.</summary>
public enum EnergyGroup
{
    /// <summary>Serves an open mission or daily / weekly / monthly / advanced quest, and its place is open today.</summary>
    Quest,
    /// <summary>Spends keys that do not renew (Iron Twins' Fortress keys).</summary>
    Keys,
    /// <summary>The owner's own rows, in his order.</summary>
    List,
    /// <summary>The food farm: always after the rest.</summary>
    Food,
    /// <summary>The farm for the energy no row wants (round 24): after everything.</summary>
    Surplus,
}

/// <summary>
/// The order the energy is spent in, as the owner put it (26 Nov): (a) rows that serve an open mission or quest and whose place is open today, (b) key-limited rows (Iron Twins),
/// (c) his other rows in his order, the food farm last, the surplus farm after it. Pure: the planner sorts by <see cref="Rank"/> (a stable sort, so his order stands within a group).
/// </summary>
public static class EnergyPlanOrder
{
    /// <summary>Rows that spend their own keys: the Iron Twins' fortresses (and the "whichever is open today" row of them).</summary>
    public static bool OwnKeys(EnergyTarget t) => t.Region == EnergyPlaces.AnyIronTwins || t.Region.EndsWith("DoubleAscendDungeon", StringComparison.Ordinal);

    public static EnergyGroup GroupOf(EnergyTarget t)
    {
        if (t.Id.StartsWith("quest-", StringComparison.Ordinal)) return EnergyGroup.Quest;
        if (t.Id.EndsWith("-surplus", StringComparison.Ordinal)) return EnergyGroup.Surplus;
        if (t.Food) return EnergyGroup.Food;
        return OwnKeys(t) ? EnergyGroup.Keys : EnergyGroup.List;
    }

    public static int Rank(EnergyTarget t) => (int)GroupOf(t);

    public static string GroupName(EnergyGroup g) => g switch
    {
        EnergyGroup.Quest => "quest", EnergyGroup.Keys => "keys", EnergyGroup.Food => "food", EnergyGroup.Surplus => "surplus", _ => "list",
    };

    private static string TabWords(string tab) => tab switch
    {
        "Mission" => "mission", "Daily" => "daily quest", "Weekly" => "weekly quest", "Monthly" => "monthly quest", "Advanced" => "advanced quest", _ => "quest",
    };

    /// <summary>The quests an energy quest row (<c>quest-dungeon-X</c>, <c>quest-campaign-boss</c>, <c>quest-story-R-S</c>) stands for.</summary>
    public static List<QuestNeed> NeedsOf(EnergyTarget t, IEnumerable<QuestNeed> needs)
    {
        var all = needs.Where(n => n.Remaining > 0);
        if (t.Id.StartsWith("quest-dungeon-", StringComparison.Ordinal)) return [.. all.Where(n => n.Kind == QuestNeedKind.DungeonBoss && $"quest-dungeon-{n.Region ?? "any"}" == t.Id)];
        if (t.Id == "quest-campaign-boss") return [.. all.Where(n => n.Kind == QuestNeedKind.CampaignBoss)];
        if (t.Id.StartsWith("quest-story-", StringComparison.Ordinal)) return [.. all.Where(n => n.Kind == QuestNeedKind.CampaignStage && $"quest-story-{n.Region}-{n.MinStage}" == t.Id)];
        return [];
    }

    /// <summary>The place of a row today for the reason line: "Force Keep is open today", "Iron Twins (Force) is open today (the fortress of the weekday)".</summary>
    public static string OpenNote(EnergyTarget t, DateTime utc, IReadOnlySet<string> closed)
    {
        if (t.Area != "Dungeon") return "";
        if (EnergyPlaces.Group(t.Region) is { } group)
        {
            var open = group.Where(r => !closed.Contains(r)).Select(r => EnergyPlaces.Find("Dungeon", r)?.Name ?? r).ToList();
            return open.Count == 0 ? "none of them is open today" : "open today: " + string.Join(", ", open);
        }
        var name = EnergyPlaces.Find("Dungeon", t.Region)?.Name ?? t.Region;
        if (closed.Contains(t.Region) || DungeonOpenDays.IsOpen(t.Region, utc.DayOfWeek) == false) return name + " is closed today";
        return DungeonOpenDays.IsOpen(t.Region, utc.DayOfWeek) == true || t.Region.EndsWith("Keep", StringComparison.Ordinal) ? name + " is open today" : "";
    }

    /// <summary>The reason a row has its place, in plain words (shown on the page).</summary>
    public static string Reason(EnergyTarget t, IEnumerable<QuestNeed> needs, DateTime utc, IReadOnlySet<string> closed)
    {
        var open = OpenNote(t, utc, closed);
        switch (GroupOf(t))
        {
            case EnergyGroup.Quest:
            {
                var mine = NeedsOf(t, needs);
                var first = mine.OrderBy(n => n.Tab == "Mission" ? 1 : 0).FirstOrDefault();
                var what = first is null ? "an open quest" : $"the {TabWords(first.Tab)} \"{first.Text}\"" + (mine.Count > 1 ? $" and {mine.Count - 1} more" : "");
                return $"serves {what}{(open.Length > 0 ? "; " + open : "")}";
            }
            case EnergyGroup.Keys:
                return "its keys do not renew, so it goes before the energy rows" + (open.Length > 0 ? "; " + open : "");
            case EnergyGroup.Food:
                return "food farm: always after the other rows";
            case EnergyGroup.Surplus:
                return "the energy no other row wants (it would be lost at the cap, or a quest asks for Campaign wins)";
            default:
                return (EnergyOrder.IsKeepRow(t) ? "Keep row: after your other rows (the potions can wait unless a quest asks for them)" : "your row, in your order") + (open.Length > 0 ? "; " + open : "");
        }
    }
}

/// <summary>What the plan builder needs: the planner's rows in its order and what today has already seen.</summary>
public sealed record EnergyTodayInput(
    DateTime Utc,
    IReadOnlyList<EnergyRowState> Rows,
    string? CurrentId,
    IReadOnlyDictionary<string, int> RunsToday,
    IReadOnlyDictionary<string, (double Energy, string Resource)> SpentToday,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyList<(string Id, string Label, string Why)> Skipped,
    IEnumerable<QuestNeed> Needs,
    IReadOnlySet<string> Closed);

/// <summary>
/// The energy plan of the day for the app's "Energy today" page (<see cref="EnergyToday"/>): the planner's rows in the order the energy will be spent, the row in progress marked,
/// the rows that are finished for today moved to the end (with their runs and energy), the rows that cannot play with the reason. Pure.
/// </summary>
public static class EnergyTodayBuilder
{
    public static EnergyToday Build(EnergyTodayInput x)
    {
        var live = new List<EnergyTodayRow>();
        var skipped = new List<EnergyTodayRow>();
        var done = new List<EnergyTodayRow>();
        var seen = new HashSet<string>();
        foreach (var r in x.Rows)
        {
            var t = r.Target;
            if (r.State == "off" || !seen.Add(t.Id)) continue;
            var label = EnergyPlanner.Where(t);
            var group = EnergyPlanOrder.GroupName(EnergyPlanOrder.GroupOf(t));
            var reason = EnergyPlanOrder.Reason(t, x.Needs, x.Utc, x.Closed);
            var runs = x.RunsToday.GetValueOrDefault(t.Id);
            var (spent, resource) = x.SpentToday.TryGetValue(t.Id, out var s) ? s : (0, r.Resource);
            EnergyTodayRow Row(string state, string? why = null) => new(t.Id, label, group, reason, state, runs, spent, resource, why);
            var state = r.State;
            if (state.StartsWith("done", StringComparison.Ordinal)) done.Add(Row("done", state));
            else if (state.StartsWith("next", StringComparison.Ordinal) || state.StartsWith("ranking up", StringComparison.Ordinal) || state.StartsWith("opening Mystery", StringComparison.Ordinal))
                live.Add(Row(x.CurrentId == t.Id ? "in progress" : "next", state.StartsWith("next;", StringComparison.Ordinal) ? state[5..].Trim() : null));
            else if (state.StartsWith("waiting for", StringComparison.Ordinal) || state.StartsWith("waits:", StringComparison.Ordinal))
                live.Add(Row(x.CurrentId == t.Id ? "in progress" : "waiting", state));
            else if (state == "after the rows above") live.Add(Row(x.CurrentId == t.Id ? "in progress" : "later"));
            else skipped.Add(Row("skipped", state));
        }
        // A row that played today and is gone from the plan (a quest done, so its row left): finished.
        foreach (var (id, runs) in x.RunsToday.Where(p => p.Value > 0 && !seen.Contains(p.Key)))
        {
            var (spent, resource) = x.SpentToday.TryGetValue(id, out var s) ? s : (0, "Energy");
            var group = id.StartsWith("quest-", StringComparison.Ordinal) ? "quest" : id.EndsWith("-surplus", StringComparison.Ordinal) ? "surplus" : "list";
            done.Add(new EnergyTodayRow(id, x.Labels.GetValueOrDefault(id) ?? id, group, group == "quest" ? "the quest it served is done" : "no longer in the plan", "done", runs, spent, resource, "done: nothing left to do there today"));
        }
        foreach (var (id, label, why) in x.Skipped.Where(k => !seen.Contains(k.Id) && !done.Any(d => d.Id == k.Id)))
            skipped.Add(new EnergyTodayRow(id, label, "quest", "serves an open quest", "skipped", x.RunsToday.GetValueOrDefault(id), x.SpentToday.TryGetValue(id, out var e) ? e.Energy : 0, "Energy", why));
        var rows = new List<EnergyTodayRow>([.. live, .. skipped, .. done]);
        var spentTotal = done.Concat(live).Sum(r => r.Resource == "Energy" ? r.Spent : 0);
        var summary = $"{live.Count} to do, {done.Count} done ({done.Sum(r => r.Runs)} runs), {skipped.Count} skipped";
        _ = spentTotal;
        return new EnergyToday(EnergyToday.DateOf(x.Utc), x.Utc, rows, summary);
    }
}
