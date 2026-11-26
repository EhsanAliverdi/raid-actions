using System.Globalization;
using System.Text.RegularExpressions;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What one area did in the turn: battles, wins, minutes in battle, and what it spent in words ("48 Energy", "6 keys").</summary>
public sealed record ReviewArea(string Area, int Battles, int Wins, double Minutes, string Spent);

/// <summary>One thing the game day still has (to do, held, locked ...), with its cause: no time, held, locked, no team that wins, waiting for a resource, an error, not reached.</summary>
public sealed record ReviewLeft(string Item, string Left, string Why, string Cause);

/// <summary>
/// The review of one turn (bot round 42; owner 27 Nov: "at the end of each switch review what is done, what is left, why it is not done, what could be done better"):
/// written to autoplay\review-&lt;game day&gt;.jsonl, one line per turn, and said in plain words in bot.log. <see cref="Lines"/> is the plain-words version the banner's
/// "Last turn" tab shows.
/// </summary>
public sealed record TurnReviewRecord(string Day, string Account, DateTime StartUtc, DateTime EndUtc, string EndedBy, Dictionary<string, double> Minutes,
    List<ReviewArea> Done, List<ReviewLeft> Left, List<string> Better, List<string> Lines,
    List<ResourceRow>? Resources = null, List<ResourceRow>? DayResources = null, DateTime? StartReadUtc = null, DateTime? EndReadUtc = null, Dictionary<string, double>? EndValues = null);

/// <summary>What the review needs besides the events: the resources at the turn's end and the areas whose resource is capped.</summary>
/// <param name="Start">The account read at the turn's start, <paramref name="End"/> the last read at its end (bot round 43), <paramref name="Previous"/> the previous turn's end read, <paramref name="Regen"/> the caps and periods of the
/// regenerating resources, <paramref name="EarlierToday"/> the game day's earlier turns (for the day's totals).</param>
public sealed record ReviewFacts(double? Energy = null, int EnergyCap = 130, IReadOnlySet<string>? FullAreas = null, ResourceReading? Start = null, ResourceReading? End = null,
    ResourceReading? Previous = null, IReadOnlyDictionary<string, Regen>? Regen = null, IReadOnlyList<TurnReviewRecord>? EarlierToday = null);

/// <summary>
/// Builds the turn review (bot round 42) from the turn's events, the day record's items at the turn's end and the resources. Pure: the engine feeds it, a test or the
/// offline command (<c>turn-review</c>) feeds it logs. The minutes are split by what each gap between two events was spent on.
/// </summary>
public static class TurnReview
{
    public const string Battles = "battles", Travel = "travel", Gear = "gear moves", Chores = "chores", Waits = "waits", Errors = "errors", Idle = "idle";
    public static readonly string[] Splits = [Battles, Travel, Gear, Chores, Waits, Errors, Idle];

    public const string CauseTime = "no time", CauseHeld = "held", CauseLocked = "locked", CauseNoTeam = "no team that wins", CauseResource = "waiting for a resource",
        CauseError = "an error", CauseNotReached = "not reached", CauseOff = "switched off in settings", CauseNothing = "nothing to claim (the dot stays lit)", CauseOther = "cannot today (other reason)";

    private static readonly HashSet<string> Noise = ["order", "timing", "forecast", "hold", "skip", "chain", "quest-plan", "sim", "info", "quests", "summary", "reddot", "start", "stop", "full"];
    private static readonly Regex Seconds = new(@"(\d+) s\b", RegexOptions.Compiled);
    private static readonly Regex EnergyCost = new(@": (\d+) Energy", RegexOptions.Compiled);
    private static readonly Regex Keys = new(@"keys (\d+) -> (\d+)", RegexOptions.Compiled);

    private static string AreaName(string id) => id switch
    {
        "energy" => "Energy rows", "classic-arena" => "Classic Arena", "tag-arena" => "Tag Team Arena", "faction-wars" => "Faction Wars", "clan-boss" => "Clan Boss",
        "doom-tower" => "Doom Tower", "cursed-city" => "Cursed City", "live-arena" => "Live Arena", "hydra" => "Hydra", "chores" => "Chores", "free-rewards" => "Free rewards",
        _ => id,
    };

    /// <summary>The minutes of the turn by activity: each gap between two events belongs to the activity the event that ends it names (a wait event starts a wait).</summary>
    public static Dictionary<string, double> SplitMinutes(IReadOnlyList<AutoplayEvent> events, DateTime startUtc, DateTime endUtc)
    {
        var m = Splits.ToDictionary(s => s, _ => 0.0);
        var prev = startUtc;
        var nextIsWait = false;
        var first = true;
        foreach (var e in events.Where(e => e.Area != "review" && e.Utc >= startUtc && e.Utc <= endUtc).OrderBy(e => e.Utc))
        {
            var isWait = e.Kind is "yield" or "wait" or "break" or "resting";
            if (Noise.Contains(e.Kind) && !isWait && !(e.Kind == "reddot" && e.Area == "chores")) continue;
            var gap = Math.Max(0, (e.Utc - prev).TotalMinutes);
            prev = e.Utc;
            var wasWait = nextIsWait;
            nextIsWait = isWait;
            if (wasWait) { m[Waits] += gap; first = false; continue; }
            if (isWait) { m[Travel] += gap; first = false; continue; }   // up to the wait itself
            var kind = Class(e, first);
            first = false;
            if (kind == Battles)
            {
                var sec = Seconds.Match(e.Text) is { Success: true } s ? int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                var inBattle = Math.Min(gap, sec / 60.0);
                m[Battles] += inBattle;
                var rest = gap - inBattle;
                m[rest > 5 ? Idle : Travel] += rest;
            }
            else m[kind] += gap;
        }
        var tail = Math.Max(0, (endUtc - prev).TotalMinutes);
        m[tail > 1 ? Idle : Travel] += tail;
        return m.ToDictionary(p => p.Key, p => Math.Round(p.Value, 1));
    }

    private static string Class(AutoplayEvent e, bool first)
    {
        if (e.Kind == "error") return Errors;
        if (e.Kind == "battle") return Battles;
        if (e.Kind is "gear" or "remove" or "upgrade" or "rankup" && e.Area != "energy" || e.Kind is "gear" or "remove" or "upgrade") return Gear;
        if (e.Area is "chores" or "free-rewards") return Chores;
        return Travel;
    }

    /// <summary>What each area did: battles and wins, minutes in battle, and what it spent.</summary>
    public static List<ReviewArea> DoneBy(IReadOnlyList<AutoplayEvent> events)
    {
        var done = new List<ReviewArea>();
        foreach (var g in events.Where(e => e.Kind == "battle" && e.Area != "review").GroupBy(e => e.Area))
        {
            var wins = g.Count(e => e.Text.StartsWith("Victory", StringComparison.Ordinal) || e.Text.Contains("damage", StringComparison.Ordinal) && !e.Text.StartsWith("Defeat", StringComparison.Ordinal));
            var minutes = g.Sum(e => Seconds.Match(e.Text) is { Success: true } s ? int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture) / 60.0 : 0);
            var spent = g.Key switch
            {
                "energy" => $"{g.Sum(e => EnergyCost.Match(e.Text) is { Success: true } c ? int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture) : 0)} Energy",
                "faction-wars" => $"{g.Sum(e => Keys.Match(e.Text) is { Success: true } c ? int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture) - int.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture) : 0)} keys",
                "classic-arena" or "tag-arena" => $"{g.Count()} token(s)",
                "clan-boss" => $"{g.Count()} key(s)",
                _ => "",
            };
            done.Add(new ReviewArea(g.Key, g.Count(), wins, Math.Round(minutes, 1), spent));
        }
        var jobs = events.Count(e => e.Kind == "turn" && e.Area is "chores" or "free-rewards");
        if (jobs > 0) done.Add(new ReviewArea("chores", jobs, jobs, 0, $"{jobs} job(s)"));
        return done;
    }

    /// <summary>Why an item of the day is not done, in the owner's causes. <paramref name="timeEnded"/>: the turn ended because its minutes were used.</summary>
    public static string CauseOf(DayItem it, bool timeEnded, bool errorInArea)
    {
        var r = (it.Reason ?? "") + " " + (it.Status ?? "");
        bool Has(params string[] w) => w.Any(x => r.Contains(x, StringComparison.OrdinalIgnoreCase));
        if (it.Id.EndsWith(":held", StringComparison.Ordinal) || Has("held", "on hold", "kept back", "keeping crypt keys")) return CauseHeld;
        if (Has("switched off")) return CauseOff;
        if (Has("nothing can be claimed")) return CauseNothing;
        if (Has("locked", "not open yet", "reach level", "closed today", "not unlocked", "not built")) return CauseLocked;
        if (Has("forecast", "no team", "tried at stage", "no trusted", "simulat", "no floor", "no opponent", "no boss", "lost", "not pushed", "cannot win")) return CauseNoTeam;
        if (errorInArea || Has("error", "failed", "stuck")) return CauseError;
        if (Has("no key", "no token", "not enough", "waiting", "comes back", "next ", "no energy", "all keys used", "daily limit")) return CauseResource;
        if (it.State == DayState.Todo && it.Left != 0) return timeEnded ? CauseTime : CauseNotReached;
        return it.State == DayState.Cannot ? CauseOther : CauseNotReached;
    }

    private static string LeftWords(DayItem i) => i.Left > 0 ? $"{i.Left} left" : i.Left < 0 ? "more to do" : i.State == DayState.Cannot ? "cannot today" : "waiting";

    /// <summary>What is left of the game day, from the record's items at the turn's end, each with its cause.</summary>
    public static List<ReviewLeft> LeftOf(IReadOnlyList<DayItem> items, IReadOnlyList<AutoplayEvent> events, bool timeEnded)
    {
        var errorAreas = events.Where(e => e.Kind == "error" && e.Area != "review").Select(e => e.Area).ToHashSet();
        var left = new List<ReviewLeft>();
        foreach (var i in items)
        {
            if (i.Group == "Inbox" || i.State == DayState.Done || i.Id.StartsWith("refill", StringComparison.Ordinal)) continue;
            // An Endless energy row is never done ("keeping up"): what it leaves is the energy itself, which the review checks against the cap.
            if (i.Id.StartsWith("energy:", StringComparison.Ordinal) || i.Status?.StartsWith("keeping up", StringComparison.Ordinal) == true) continue;
            if (i.State == DayState.Todo && i.Left == 0 && string.IsNullOrWhiteSpace(i.Reason) && i.Done > 0) continue;
            var area = i.Id.Split(':')[0];
            var cause = CauseOf(i, timeEnded, errorAreas.Contains(area));
            var why = !string.IsNullOrWhiteSpace(i.Reason) ? i.Reason! : !string.IsNullOrWhiteSpace(i.Status) ? i.Status! : cause;
            left.Add(new ReviewLeft(i.Label, LeftWords(i), why, cause));
        }
        return left;
    }

    /// <summary>
    /// What would have been better, from hindsight: the step plan puts a resource that expires or is capped before the rest (bot round 32), so a left Limited item next to minutes
    /// spent on a regenerating area, a capped resource left, long gear moves for a cheap area, trips, errors and waits are named.
    /// </summary>
    public static List<string> BetterOf(IReadOnlyList<AutoplayEvent> events, Dictionary<string, double> minutes, IReadOnlyList<DayItem> items, ReviewFacts facts, bool timeEnded)
    {
        var better = new List<string>();
        var total = minutes.Values.Sum();
        if (minutes[Errors] >= 2)
            better.Add($"{minutes[Errors]:0} min went on errors ({string.Join(", ", events.Where(e => e.Kind == "error" && e.Area != "review").Select(e => AreaName(e.Area)).Distinct())}): the cause is worth fixing before more areas are added.");
        if (minutes[Gear] >= 5)
        {
            var gearAreas = events.Where(e => e.Kind is "gear" or "remove").Select(e => e.Area).Distinct().ToList();
            foreach (var a in gearAreas)
            {
                var played = events.Count(e => e.Kind == "battle" && e.Area == a);
                if (played <= 2) better.Add($"{minutes[Gear]:0} min of gear moves for {AreaName(a)}, which then played {played} battle(s): a gear move should come only before an area that plays many battles, or be skipped.");
            }
        }
        if (total >= 10 && minutes[Travel] / total >= 0.3)
            better.Add($"{minutes[Travel] / total:P0} of the turn ({minutes[Travel]:0} min) went on travel, menus and reads: fewer switches between areas, or reads reused, would give battles that time.");
        if (minutes[Waits] >= 3) better.Add($"{minutes[Waits]:0} min were waits (hands off, blocked input): none of it played.");
        if (minutes[Idle] >= 3) better.Add($"{minutes[Idle]:0} min were idle with no event: something waited without saying why.");
        if (facts.Energy is { } en && en >= facts.EnergyCap * 0.9)
            better.Add($"Energy ends the turn at {en:0} of {facts.EnergyCap}: it stops regenerating at the cap, so energy rows should have come first.");
        foreach (var a in facts.FullAreas ?? new HashSet<string>())
            better.Add($"{AreaName(a)} ends the turn capped (its resource stops regenerating): it should have come first.");
        foreach (var i in items.Where(i => i.Id is "classic-arena" or "tag-arena" && i.Left >= 8))
            better.Add($"{i.Label} has {i.Left} tokens left (the cap is 10): tokens near the cap are lost; this area should have come before the rest.");
        // The step plan's hindsight: a Limited allowance (keys that expire at the reset) was left while an Endless area (regenerates) played.
        var limited = items.Where(i => i.State == DayState.Todo && i.Left != 0 && DayKinds.KindOf(i) == DayKinds.Limited && i.Done >= 0 && string.IsNullOrWhiteSpace(i.Reason)).ToList();
        var endlessMinutes = events.Where(e => e.Kind == "battle" && DayKinds.AreaKind(e.Area) == DayKinds.Endless)
            .Sum(e => Seconds.Match(e.Text) is { Success: true } s ? int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture) / 60.0 : 0);
        if (timeEnded && limited.Count > 0 && endlessMinutes >= 10)
            better.Add($"The step plan puts a resource that expires (keys at the reset) before one that regenerates: {limited[0].Label} was left ({LeftWords(limited[0])}) while {endlessMinutes:0} min went on Endless areas (energy, arenas).");
        // Idle chores: a chore with nothing done while battles went on.
        return better;
    }

    /// <summary>The plain-words version: the lines the log and the banner's "Last turn" tab show.</summary>
    public static List<string> Words(string account, DateTime startUtc, DateTime endUtc, string endedBy, Dictionary<string, double> minutes, List<ReviewArea> done, List<ReviewLeft> left, List<string> better)
    {
        var lines = new List<string>();
        var span = Math.Max(1, (endUtc - startUtc).TotalMinutes);
        lines.Add($"Turn {startUtc.ToLocalTime():HH:mm} to {endUtc.ToLocalTime():HH:mm} ({span:0} min), ended: {endedBy}");
        lines.Add("Time: " + string.Join(", ", Splits.Select(s => $"{s} {minutes[s]:0}")) + " min");
        lines.Add(done.Count == 0 ? "Done: nothing fought this turn" : "Done: " + string.Join("; ", done.Select(d => d.Area == "chores" ? $"chores {d.Spent}" : $"{AreaName(d.Area)} {d.Battles} battle(s), {d.Wins} won" + (d.Spent.Length > 0 ? $", {d.Spent}" : ""))));
        if (left.Count == 0) lines.Add("Left: nothing for the game day");
        else
        {
            lines.Add($"Left for the game day: {left.Count} item(s)");
            foreach (var c in left.GroupBy(l => l.Cause).OrderByDescending(g => g.Count()))
                lines.Add($"  {c.Key}: " + string.Join("; ", c.Take(6).Select(l => $"{l.Item} ({l.Left}{(l.Why.Length > 0 && l.Why != l.Cause ? ", " + Short(l.Why) : "")})")) + (c.Count() > 6 ? $"; and {c.Count() - 6} more" : ""));
        }
        lines.Add(better.Count == 0 ? "Better: nothing to name, the turn used its time on battles" : "Better:");
        foreach (var b in better) lines.Add("  " + b);
        return lines;
    }

    private static string Short(string s) => s.Length <= 60 ? s : s[..59].TrimEnd() + "...";

    public static TurnReviewRecord Build(string account, IReadOnlyList<AutoplayEvent> events, DateTime startUtc, DateTime endUtc, string endedBy, IReadOnlyList<DayItem> items, ReviewFacts facts)
    {
        var timeEnded = endedBy.Contains("minutes are used", StringComparison.OrdinalIgnoreCase);
        var own = events.Where(e => e.Area != "review" && e.Utc >= startUtc && e.Utc <= endUtc).ToList();
        var minutes = SplitMinutes(own, startUtc, endUtc);
        var done = DoneBy(own);
        var left = LeftOf(items, own, timeEnded);
        var better = BetterOf(own, minutes, items, facts, timeEnded);
        var rows = ResourceLedger.Build(facts.Start, facts.End, own, facts.Previous, facts.Regen ?? new Dictionary<string, Regen>());
        var record = new TurnReviewRecord(DayRecord.DateOf(endUtc), account, startUtc, endUtc, endedBy, minutes, done, left, better, [], rows, null, facts.Start?.Utc, facts.End?.Utc, facts.End?.Values);
        var dayRows = ResourceLedger.DayTotals([.. (facts.EarlierToday ?? []).Where(t => t.Day == record.Day), record]);
        var lines = Words(account, startUtc, endUtc, endedBy, minutes, done, left, better);
        lines.InsertRange(2, ResourceLedger.Words($"Resources at the turn's start and end (read {facts.Start?.Utc.ToLocalTime():HH:mm} and {facts.End?.Utc.ToLocalTime():HH:mm}):", rows));
        if (rows.Count == 0) lines.Insert(2, "Resources: not read this turn");
        lines.AddRange(ResourceLedger.Words($"Game day {record.Day} so far (this account):", dayRows));
        return record with { Lines = lines, DayResources = dayRows };
    }

    /// <summary>The turns already reviewed for a game day (the review file), oldest first; empty when none.</summary>
    public static List<TurnReviewRecord> Load(string accountDir, string day)
    {
        var list = new List<TurnReviewRecord>();
        try
        {
            var path = PathIn(accountDir, day);
            if (!File.Exists(path)) return list;
            foreach (var line in File.ReadAllLines(path))
                try { if (System.Text.Json.JsonSerializer.Deserialize<TurnReviewRecord>(line) is { } r) list.Add(r); }
                catch (System.Text.Json.JsonException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>The last reviewed turn of the account (today's file, else the newest earlier file): the end reads it left, for what was lost while the account waited.</summary>
    public static TurnReviewRecord? Last(string accountDir, string today)
    {
        try
        {
            var folder = Path.Combine(accountDir, AutoplaySettings.Folder);
            if (!Directory.Exists(folder)) return null;
            foreach (var f in Directory.GetFiles(folder, "review-*.jsonl").OrderByDescending(x => x, StringComparer.Ordinal))
                if (Load(accountDir, Path.GetFileNameWithoutExtension(f)["review-".Length..]).LastOrDefault(r => r.EndValues is not null) is { } r) return r;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    public static string PathIn(string accountDir, string day) => Path.Combine(accountDir, AutoplaySettings.Folder, $"review-{day}.jsonl");

    /// <summary>Appends the turn's line to the game day's review file.</summary>
    public static void Append(string accountDir, TurnReviewRecord r)
    {
        try
        {
            var path = PathIn(accountDir, r.Day);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, System.Text.Json.JsonSerializer.Serialize(r, OneLine) + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static readonly System.Text.Json.JsonSerializerOptions OneLine = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The turns of an account's events file(s): from each "Auto Play started" to its "stopped" (or the last event), for the offline review of logs.</summary>
    public static List<(DateTime Start, DateTime End, string EndedBy, List<AutoplayEvent> Events)> Turns(IEnumerable<AutoplayEvent> all)
    {
        var turns = new List<(DateTime, DateTime, string, List<AutoplayEvent>)>();
        List<AutoplayEvent>? cur = null;
        DateTime start = default;
        foreach (var e in all.OrderBy(e => e.Utc))
        {
            if (e.Area == "review") continue;
            if (e.Area == "engine" && e.Kind == "start") { cur = []; start = e.Utc; }
            if (cur is null) continue;
            cur.Add(e);
            if (e.Area == "engine" && e.Kind is "stop" or "error")
            {
                turns.Add((start, e.Utc, e.Text.Replace("Auto Play stopped: ", ""), cur));
                cur = null;
            }
        }
        if (cur is { Count: > 0 }) turns.Add((start, cur[^1].Utc, "no stop recorded (the bot was killed or is still running)", cur));
        return turns;
    }
}
