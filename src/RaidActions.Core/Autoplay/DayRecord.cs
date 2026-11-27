using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>Where an item of the day stands: still to do, done, or something the bot cannot do today (with the reason).</summary>
public enum DayState { Todo, Done, Cannot }

/// <summary>
/// One planned thing of the day (bot round 7): "Arcane Keep Hard stage 3 (Super Raid)" 2 done, 1 left; "Clan check-in" done; "Tag Team quest" cannot (no tokens).
/// <paramref name="Left"/> is the count still to do (-1: open-ended, as many as the resource allows); <paramref name="Done"/> the count done today.
/// </summary>
/// <param name="Kind">Bot round 28: the owner's four groups, <see cref="DayKinds"/> (Endless, Limited; "" for an older record).</param>
/// <param name="Status">An Endless item's short status ("3 tokens", "keeping up", "unable: no opponent under the power limit").</param>
/// <param name="NextUtc">An Endless item: when the next token or key comes (UTC); null: not known.</param>
public sealed record DayItem(string Id, string Group, string Label, DayState State, int Done = 0, int Left = -1, string? Reason = null, DateTime UpdatedUtc = default,
    string Kind = "", string? Status = null, DateTime? NextUtc = null);

/// <summary>One quest or mission of the board (bot round 28): its tab (Daily, Weekly, Monthly, Advanced, Mission), words, progress, and whether it is done, open or one the bot cannot do (why).</summary>
public sealed record DayQuestItem(string Tab, string Text, string? Progress, DayState State, string? Reason = null);

/// <summary>What a once-a-day job of the bot last did today and when (UTC): "sold 4 piece(s)" at 07:21 (bot round 28, the Daily chores group).</summary>
public sealed record DayJob(string Text, DateTime AtUtc);

/// <summary>One quest tab of the day: how many quests are done, how many there are, how many the bot cannot do.</summary>
public sealed record DayQuestTab(string Tab, int Done, int Total, int Cannot);

/// <summary>
/// The day record of one account (output\accounts\&lt;id&gt;\autoplay\today-&lt;date&gt;.json, bot round 7; Ehsan 2026-11-25: "the bot is stateless: every time it comes
/// to an account it starts everything from the beginning"). One file per account per game day (the game's day is the UTC day): what is planned, what is done (with
/// the count), what is to do (with the count left), what cannot be done (with the reason), and the quest board's counts. Each activity updates it as it acts
/// (<see cref="IActivity.DayItems"/>, the engine's counters); a new bot reads it and carries on, and the banner shows it.
/// </summary>
public sealed class DayRecord
{
    public string Date { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
    public List<DayItem> Items { get; set; } = [];
    public List<DayQuestTab> Quests { get; set; } = [];

    /// <summary>Every quest and mission of the last board read with its state (bot round 28); the banner's Quests and Missions groups.</summary>
    public List<DayQuestItem> Board { get; set; } = [];

    /// <summary>Each quest tab's overall reward as read: "claimed", "ready" (done, not claimed) or "not ready" (bot round 28).</summary>
    public Dictionary<string, string> TabRewards { get; set; } = [];

    /// <summary>The last result of each daily job by key (cleanup, market, upgrade, checkin, ...), for the Daily chores group.</summary>
    public Dictionary<string, DayJob> Jobs { get; set; } = [];

    /// <summary>The account's level at the last read (bot round 28); 0: not read.</summary>
    public int Level { get; set; }

    /// <summary>When the quest board was last read (UTC); null: not today.</summary>
    public DateTime? QuestsReadUtc { get; set; }

    /// <summary>The open quests as needs at the last read (what is left of each; the areas spend them down): a new bot plays them without opening the quests again.</summary>
    public List<QuestNeed> Needs { get; set; } = [];

    /// <summary>The quest board was read on this game day and nothing has changed it since.</summary>
    public bool QuestsKnown => QuestsReadUtc is { } t && IsDay(t) && !QuestsDirty;

    /// <summary>A quest fight or claim since the read changed the board: the next read is needed.</summary>
    public bool QuestsDirty { get; set; }

    /// <summary>Counts kept by key (battles per area today): added to as the bot acts, never lost across a restart.</summary>
    public Dictionary<string, int> Counts { get; set; } = [];

    /// <summary>
    /// The game day a moment belongs to, as the record's date: the UTC calendar day. Ehsan 2026-11-27: "the banner's data should refresh at UTC time even in the
    /// middle of an account"; the logs agree (the first daily-quest claims and the first playtime gift of each day just after 00:00 UTC). Round 41 had moved the
    /// day to the Clan Boss reset (10:00 UTC), which is the Clan Boss's own day only (ClanBossActivity keeps it).
    /// </summary>
    public static string DateOf(DateTime utc) => utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The record's file name date for a viewer that names the day by the UTC calendar (the banner of raid-extractor, which this repo does not edit).</summary>
    public static string UtcDateOf(DateTime utc) => utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static DayRecord New(DateTime utc) => new() { Date = DateOf(utc), UpdatedUtc = utc };

    public static string PathIn(string accountDir, string date) => Path.Combine(accountDir, AutoplaySettings.Folder, $"today-{date}.json");

    /// <summary>The record of this game day, or a new one (a file of another day is never taken).</summary>
    public static DayRecord LoadOrNew(string accountDir, DateTime utc)
    {
        var date = DateOf(utc);
        try
        {
            var path = PathIn(accountDir, date);
            if (File.Exists(path) && System.Text.Json.JsonSerializer.Deserialize<DayRecord>(File.ReadAllText(path), AutoplayJson.Options) is { } r && r.Date == date) return r;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { }
        return New(utc);
    }

    /// <summary>
    /// Writes the record. With <paramref name="nowUtc"/> (bot round 41): between UTC midnight and the 10:00 reset the game day is yesterday's, and the banner
    /// (raid-extractor's BannerToday, read only here) opens today-&lt;UTC date&gt;.json; a copy under that name keeps the banner on the current game day. At the reset
    /// the two names are the same again and the real record replaces the copy (a copy's own date is the old day, so the bot never loads it as the new one).
    /// </summary>
    public void Save(string accountDir, DateTime? nowUtc = null)
    {
        AutoplayJson.WriteAtomic(PathIn(accountDir, Date), this);
        if (nowUtc is { } now && UtcDateOf(now) != Date) AutoplayJson.WriteAtomic(PathIn(accountDir, UtcDateOf(now)), this);
    }

    /// <summary>Whether this record is for the game day of <paramref name="utc"/>.</summary>
    public bool IsDay(DateTime utc) => Date == DateOf(utc);

    public DayItem? Get(string id) => Items.FirstOrDefault(i => i.Id == id);

    /// <summary>Done today by an earlier look, run or bot.</summary>
    public bool IsDone(string id) => Get(id) is { State: DayState.Done };

    public int Count(string key) => Counts.GetValueOrDefault(key);

    public void Bump(string key, int n)
    {
        if (n > 0) Counts[key] = Count(key) + n;
    }

    /// <summary>
    /// Sets an item. A done count never goes down within the day (a bot that restarts and has not counted yet must not wipe what was done); a
    /// <see cref="DayState.Done"/> item stays done unless the new one says there is more to do (<paramref name="reopen"/>).
    /// </summary>
    public void Upsert(DayItem item, DateTime utc, bool reopen = true)
    {
        var at = Items.FindIndex(i => i.Id == item.Id);
        var next = item with { UpdatedUtc = utc };
        if (at < 0) { Items.Add(next); UpdatedUtc = utc; return; }
        var old = Items[at];
        next = next with { Done = Math.Max(old.Done, next.Done) };
        if (old.State == DayState.Done && next.State != DayState.Done && !reopen) next = old;
        if (next with { UpdatedUtc = old.UpdatedUtc } == old) return;
        Items[at] = next;
        UpdatedUtc = utc;
    }

    /// <summary>Items by state, for the banner's headline ("5 done, 7 to do, 2 cannot").</summary>
    public (int Done, int Todo, int Cannot) Totals() =>
        (Items.Count(i => i.State == DayState.Done), Items.Count(i => i.State == DayState.Todo), Items.Count(i => i.State == DayState.Cannot));
}

/// <summary>Items an area builds the same way.</summary>
public static class DayItemKit
{
    /// <summary>An area that fights as often as a resource allows: the battles done today (kept in the record), how many it can fight now (null: not known).</summary>
    public static DayItem Fights(PlayContext ctx, string areaId, string group, string label, int? left, string? reason = null)
    {
        var done = ctx.Day.Count(areaId + ":battles");
        // Nothing can be spent now (no key, no token): finished for the day, not a to-do (bot round 27); it opens again if the resource comes back.
        if (left == 0) return new DayItem(areaId, group, label, done > 0 ? DayState.Done : DayState.Cannot, done, 0, reason);
        return new DayItem(areaId, group, label, DayState.Todo, done, left ?? -1, reason);
    }

    /// <summary>
    /// Items of the record an area no longer reports (bot round 27): its placeholder (the item with the area's own id, written before the area knew its rows)
    /// once the area reports rows of its own, and a to-do row of an old plan that the new plan does not have. Done and cannot rows stay (a restarted bot
    /// has not counted yet); refill entries (group Inbox) belong to the refill gate. Returns the ids dropped.
    /// </summary>
    public static List<string> Retire(DayRecord day, string areaId, IReadOnlyList<DayItem> reported)
    {
        var dropped = new List<string>();
        if (reported.Count == 0) return dropped;
        var ids = reported.Select(i => i.Id).ToHashSet();
        var prefix = areaId + ":";
        foreach (var i in day.Items.ToList())
        {
            if (ids.Contains(i.Id) || i.Group == "Inbox" || i.State != DayState.Todo) continue;
            if (i.Id == areaId && ids.Any(x => x.StartsWith(prefix, StringComparison.Ordinal)) || i.Id.StartsWith(prefix, StringComparison.Ordinal) && !i.Id.EndsWith(":held", StringComparison.Ordinal))
            {
                day.Items.Remove(i);
                dropped.Add(i.Id);
            }
        }
        return dropped;
    }
}

/// <summary>The quest board's counts per tab, pure.</summary>
public static class DayQuests
{
    private static readonly string[] Tabs = ["Daily", "Weekly", "Monthly", "Advanced"];

    /// <summary>
    /// The board as day items (bot round 28): done, open (with the progress) or one the bot cannot do (the planner's reason). A mission is an item of the tab "Mission".
    /// </summary>
    public static List<DayQuestItem> Items(QuestBoard board, QuestSnapshot? open)
    {
        var order = new[] { "Daily", "Weekly", "Monthly", "Advanced", "Mission" };
        return
        [
            .. board.Quests.OrderBy(q => Array.IndexOf(order, q.Tab) is var i && i < 0 ? 99 : i).Select(q =>
            {
                if (q.Done) return new DayQuestItem(q.Tab, q.Text, q.Progress, DayState.Done);
                var seen = open?.Quests.FirstOrDefault(o => o.Tab == q.Tab && o.Text == q.Text);
                return seen is { Playable: false } ? new DayQuestItem(q.Tab, q.Text, q.Progress, DayState.Cannot, seen.Why ?? "the bot cannot do this one")
                    : new DayQuestItem(q.Tab, q.Text, q.Progress, DayState.Todo);
            }),
        ];
    }

    /// <summary>
    /// Daily, Weekly and Monthly: the quests done of all on the board, and those open that the bot cannot do (not playable: switched off or not built).
    /// <paramref name="open"/> is the snapshot of the open quests with the bot's plan for each.
    /// </summary>
    public static List<DayQuestTab> Summarize(QuestBoard board, QuestSnapshot? open) =>
    [
        .. Tabs.Select(t =>
        {
            var all = board.Quests.Where(q => q.Tab == t).ToList();
            var cannot = open?.Quests.Count(q => q.Tab == t && !q.Playable) ?? 0;
            return new DayQuestTab(t, all.Count(q => q.Done), all.Count, cannot);
        }).Where(t => t.Total > 0),
    ];
}

/// <summary>
/// The quest board kept live between reads (bot round 42; owner 27 Nov: "Use 12 Crypt Keys in Faction Wars" showed 5/12 after more than 18 keys were spent). The board and the needs
/// were read once, at a quest read; the areas spend the needs down as they fight but the board's progress stayed as read. Found in the logs of 165078741: the 08:44 read said 5/12,
/// the bot then played 9 more keys and the banner still said 5/12 (the quest id and the counter were right; the read was stale).
/// </summary>
public static class QuestProgress
{
    /// <summary>"5/12" as (5, 12); null when the text is not a count.</summary>
    public static (int Done, int Of)? Parse(string? progress)
    {
        if (progress is null) return null;
        var m = System.Text.RegularExpressions.Regex.Match(progress, @"^\s*(\d+)\s*/\s*(\d+)");
        return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;
    }

    /// <summary>
    /// Brings the board's progress up to what the needs now say: a need that went down (the area spent it) moves its quest's count up by the same amount; a need that is gone
    /// (spent to nothing) makes its quest done. <paramref name="before"/> are the needs at the last look. Returns whether the board changed.
    /// </summary>
    public static bool Sync(List<DayQuestItem> board, IReadOnlyList<QuestNeed> before, IReadOnlyList<QuestNeed> now)
    {
        var changed = false;
        foreach (var b in before)
        {
            var current = now.FirstOrDefault(n => n.Tab == b.Tab && n.Text == b.Text);
            var drop = b.Remaining - (current?.Remaining ?? 0);
            if (drop <= 0) continue;
            var at = board.FindIndex(q => q.Tab == b.Tab && q.Text == b.Text && q.State != DayState.Done);
            if (at < 0) continue;
            var q = board[at];
            if (Parse(q.Progress) is not { } p) continue;
            var done = current is null ? p.Of : Math.Min(p.Of, p.Done + drop);
            board[at] = q with { Progress = $"{done}/{p.Of}", State = done >= p.Of ? DayState.Done : q.State };
            changed = true;
        }
        return changed;
    }
}
