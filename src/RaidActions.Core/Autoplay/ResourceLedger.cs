using System.Globalization;
using System.Text.RegularExpressions;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>A read of the account's resources at one moment (the account read the bot already makes; no extra screens).</summary>
public sealed record ResourceReading(DateTime Utc, Dictionary<string, double> Values)
{
    /// <summary>The tracked resources of a read (<see cref="ResourceLedger.IsTracked"/>); Energy, Token and Gem come from the read's own fields when the full table is missing.</summary>
    public static ResourceReading? From(GameResources? r)
    {
        if (r is null) return null;
        var v = new Dictionary<string, double>();
        foreach (var (k, x) in r.All ?? new Dictionary<string, double>())
            if (ResourceLedger.IsTracked(k)) v[k] = x;
        v.TryAdd("Energy", r.Energy);
        v.TryAdd("Token", r.Tokens);
        v.TryAdd("Gem", r.Gems);
        return new ResourceReading(r.Utc, v);
    }
}

/// <summary>
/// One resource over a turn (bot round 43; owner 27 Nov: "how much resources before and after: how much energy, how many keys ... without this we cannot measure performance").
/// <see cref="Spent"/>: what the bot's battles and chores used; <see cref="Gained"/>: what came in beyond regeneration (rewards, collected items, regeneration of the resources whose rate is not known);
/// <see cref="LostInTurn"/>: regeneration that ran over the cap while the turn went on; <see cref="LostAway"/>: the same since the account's last turn (it was waiting for its slice).
/// </summary>
public sealed record ResourceRow(string Name, string Label, double Start, double End, double Spent, double Gained, double LostInTurn, double LostAway, double? Cap);

/// <summary>Regeneration of a resource: the cap and the seconds one unit takes.</summary>
public sealed record Regen(double Cap, double PeriodSeconds);

/// <summary>
/// The resources of a turn: before and after, spent, gained and lost to a cap (bot round 43). Pure: the engine feeds it the account reads at the turn's start and end, the turn's events and the
/// previous turn's end; the offline command and the tests feed it too. The totals of a game day per account sum the turns' rows.
/// </summary>
public static class ResourceLedger
{
    private static readonly Regex Faction = new(@"vs (.+?) stage", RegexOptions.Compiled);
    private static readonly Regex KeysUsed = new(@"keys (\d+) -> (\d+)", RegexOptions.Compiled);
    private static readonly Regex EnergyCost = new(@": (\d+) Energy", RegexOptions.Compiled);
    private static readonly TimeSpan AwayLimit = TimeSpan.FromDays(3);

    /// <summary>The resources the bot spends or collects: energy, silver, gems, arena tokens, every kind of key, auto-battle tickets, brews and potions, shards.</summary>
    public static bool IsTracked(string name) =>
        name is "Energy" or "Silver" or "Gem" or "Token" or "Arena3x3Token" or "LiveArenaToken" or "AutoBattleTicket"
        || name.Contains("Key", StringComparison.Ordinal) || name.Contains("Brew", StringComparison.OrdinalIgnoreCase) || name.Contains("Potion", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Shard_", StringComparison.Ordinal);

    public static string Label(string name) => name switch
    {
        "Energy" => "Energy", "Silver" => "Silver", "Gem" => "Gems", "Token" => "Classic Arena tokens", "Arena3x3Token" => "Tag Team tokens", "LiveArenaToken" => "Live Arena tokens",
        "AllianceBossKey" => "Clan Boss keys", "AllianceHydraKey" => "Hydra keys", "AllianceChimeraKey" => "Chimera keys", "DoomTowerGoldKey" => "Doom Tower gold keys",
        "DoomTowerSilverKey" => "Doom Tower silver keys", "CursedCity_Key" => "Cursed City keys", "AutoBattleTicket" => "Auto-battle tickets",
        _ when name.StartsWith("FractionWarKey_", StringComparison.Ordinal) => "Faction Wars keys, " + Spaced(name["FractionWarKey_".Length..]),
        _ when name.StartsWith("Shard_", StringComparison.Ordinal) => name["Shard_".Length..] + " shards",
        _ when name.Contains("Key", StringComparison.Ordinal) && (name.Contains("IronTwins", StringComparison.OrdinalIgnoreCase) || name.StartsWith("DoubleAscend_", StringComparison.Ordinal)) => "Iron Twins keys (" + name + ")",
        _ => name,
    };

    private static string Spaced(string s) => Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");

    private static int Order(string name) => name switch
    {
        "Energy" => 0, "Silver" => 1, "Gem" => 2, "Token" => 3, "Arena3x3Token" => 4, "LiveArenaToken" => 5, "AllianceBossKey" => 6, "AllianceHydraKey" => 7, "AllianceChimeraKey" => 8,
        "DoomTowerGoldKey" => 9, "DoomTowerSilverKey" => 10, "CursedCity_Key" => 12, "AutoBattleTicket" => 14,
        _ when name.StartsWith("FractionWarKey_", StringComparison.Ordinal) => 11,
        _ when name.StartsWith("Shard_", StringComparison.Ordinal) => 16,
        _ => 15,
    };

    /// <summary>What the turn's events say the areas spent, by resource name. Resources not named here are spent as far as they went down (a key does not regenerate).</summary>
    public static Dictionary<string, double> SpentBy(IReadOnlyList<AutoplayEvent> events, IEnumerable<string> resourceNames)
    {
        var spent = new Dictionary<string, double>();
        void Add(string k, double v) => spent[k] = spent.GetValueOrDefault(k) + v;
        var crypts = resourceNames.Where(n => n.StartsWith("FractionWarKey_", StringComparison.Ordinal)).ToList();
        foreach (var e in events.Where(e => e.Kind == "battle" && e.Area != "review"))
        {
            switch (e.Area)
            {
                case "energy" when EnergyCost.Match(e.Text) is { Success: true } c: Add("Energy", int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture)); break;
                case "classic-arena": Add("Token", 1); break;
                case "tag-arena": Add("Arena3x3Token", 1); break;
                case "live-arena": Add("LiveArenaToken", 1); break;
                case "clan-boss": Add("AllianceBossKey", 1); break;
                case "faction-wars" when KeysUsed.Match(e.Text) is { Success: true } k && Faction.Match(e.Text) is { Success: true } f:
                    var want = f.Groups[1].Value.Replace(" ", "", StringComparison.Ordinal);
                    var name = crypts.FirstOrDefault(n => string.Equals(n["FractionWarKey_".Length..], want, StringComparison.OrdinalIgnoreCase));
                    if (name is not null) Add(name, int.Parse(k.Groups[1].Value, CultureInfo.InvariantCulture) - int.Parse(k.Groups[2].Value, CultureInfo.InvariantCulture));
                    break;
            }
        }
        return spent;
    }

    /// <summary>
    /// Regeneration over a cap: of <paramref name="elapsed"/> the resource could have grown by elapsed / period; it grows only while below the cap, so after <paramref name="spent"/> it has
    /// room for max(0, cap - start) + spent and the rest ran over and was lost. Returns (regeneration that counted, lost).
    /// </summary>
    public static (double Counted, double Lost) Overflow(double start, double spent, TimeSpan elapsed, Regen r)
    {
        var potential = Math.Max(0, elapsed.TotalSeconds / r.PeriodSeconds);
        var room = Math.Max(0, r.Cap - start) + Math.Max(0, spent);
        var counted = Math.Min(potential, room);
        return (counted, potential - counted);
    }

    public static List<ResourceRow> Build(ResourceReading? start, ResourceReading? end, IReadOnlyList<AutoplayEvent> events, ResourceReading? previousEnd, IReadOnlyDictionary<string, Regen> regen)
    {
        if (start is null || end is null) return [];
        var names = start.Values.Keys.Union(end.Values.Keys).Where(IsTracked).OrderBy(Order).ThenBy(n => n, StringComparer.Ordinal).ToList();
        var known = SpentBy(events, names);
        var elapsed = end.Utc > start.Utc ? end.Utc - start.Utc : TimeSpan.Zero;
        var rows = new List<ResourceRow>();
        foreach (var n in names)
        {
            var s = start.Values.GetValueOrDefault(n);
            var e = end.Values.GetValueOrDefault(n);
            double spent, gained = 0, lost = 0, lostAway = 0;
            double? cap = null;
            if (regen.TryGetValue(n, out var rg))
            {
                cap = rg.Cap;
                spent = known.GetValueOrDefault(n);
                var (counted, over) = Overflow(s, spent, elapsed, rg);
                lost = over;
                var expected = s + counted - spent;
                var diff = e - expected;
                if (diff > 0.5) gained = diff;
                else if (diff < -0.5) spent += -diff;   // went down more than the events say (a refill, a chore): spent
                if (previousEnd is not null && previousEnd.Values.TryGetValue(n, out var before) && start.Utc > previousEnd.Utc && start.Utc - previousEnd.Utc <= AwayLimit)
                    lostAway = Overflow(before, 0, start.Utc - previousEnd.Utc, rg).Lost;
            }
            else
            {
                var net = e - s;
                spent = Math.Max(known.GetValueOrDefault(n), net < 0 ? -net : 0);
                gained = Math.Max(0, net + spent);
            }
            rows.Add(new ResourceRow(n, Label(n), Round(s), Round(e), Round(spent), Round(gained), Round(lost), Round(lostAway), cap));
        }
        return rows;
    }

    private static double Round(double v) => Math.Round(v, 1);

    /// <summary>A game day's total for an account: the first turn's start and the last turn's end, and the sums of what was spent, gained and lost.</summary>
    public static List<ResourceRow> DayTotals(IEnumerable<TurnReviewRecord> turns)
    {
        var all = turns.Where(t => t.Resources is { Count: > 0 }).OrderBy(t => t.StartUtc).ToList();
        if (all.Count == 0) return [];
        var rows = new List<ResourceRow>();
        foreach (var n in all.SelectMany(t => t.Resources!).Select(r => r.Name).Distinct().OrderBy(Order).ThenBy(x => x, StringComparer.Ordinal))
        {
            var mine = all.Select(t => t.Resources!.FirstOrDefault(r => r.Name == n)).Where(r => r is not null).Select(r => r!).ToList();
            rows.Add(new ResourceRow(n, Label(n), mine[0].Start, mine[^1].End, Round(mine.Sum(r => r.Spent)), Round(mine.Sum(r => r.Gained)), Round(mine.Sum(r => r.LostInTurn)),
                Round(mine.Sum(r => r.LostAway)), mine[^1].Cap));
        }
        return rows;
    }

    /// <summary>One row in words: "Energy 323 -> 280 (cap 130): spent 90, gained 47, lost over the cap 12 in the turn, 160 since the last turn".</summary>
    public static string Say(ResourceRow r)
    {
        var parts = new List<string> { $"spent {r.Spent:0.#}", $"gained {r.Gained:0.#}" };
        if (r.Cap is not null || r.LostInTurn > 0 || r.LostAway > 0) parts.Add($"lost over the cap {r.LostInTurn:0.#} in the turn, {r.LostAway:0.#} since the last turn");
        return $"{r.Label} {r.Start:0.#} -> {r.End:0.#}" + (r.Cap is { } c ? $" (cap {c:0})" : "") + ": " + string.Join(", ", parts);
    }

    public static List<string> Words(string title, IReadOnlyList<ResourceRow> rows) =>
        rows.Count == 0 ? [] : [title, .. rows.Select(r => "  " + Say(r))];
}
