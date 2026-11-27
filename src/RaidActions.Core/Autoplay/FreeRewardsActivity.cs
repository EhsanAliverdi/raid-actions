using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Free rewards asks of the game: the playtime gifts collected (how many; a dry run: 0, the ready ones shown).</summary>
public interface IFreeRewardsGame
{
    Task<int> CollectPlaytimeGiftsAsync(bool dryRun, CancellationToken ct);

    /// <summary>
    /// The countdown to the next playtime gift as the last look read it (bot round 41): the next check is at its end. Null when it was not read
    /// (the fixed check interval then applies).
    /// </summary>
    TimeSpan? NextGiftIn => null;

    /// <summary>
    /// The quests window: every tab read (the quests, their progress) and, when <paramref name="claim"/>, its Claim all pressed where the
    /// game says a reward waits. How many tabs were claimed, and the quests read.
    /// </summary>
    Task<QuestPass> QuestPassAsync(bool claim, bool dryRun, CancellationToken ct, bool claimMissions = true);

    /// <summary>Whether the village's Quests or Missions button has a red dot (a reward to claim); true when it cannot be told.</summary>
    Task<bool> QuestDotAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>
/// Free rewards (Auto Play, plan/free-rewards.md): every <see cref="FreeRewardsSettings.CheckEveryMinutes"/> the playtime gifts that are
/// ready are collected. Nothing is spent. A check that fails is tried again at the next check, never in a loop.
/// </summary>
/// <summary>A quests window visit: tabs claimed, the quests read.</summary>
public sealed record QuestPass(int Claimed, List<QuestRead> Quests, Dictionary<string, string>? TabRewards = null);

public sealed class FreeRewardsActivity(IFreeRewardsGame game) : IActivity
{
    public const string AreaId = "free-rewards";
    public string Id => AreaId;
    public string Name => "Free rewards";

    private DateTime _checkedAt = DateTime.MinValue;
    private DateTime? _giftsAt;
    private DateTime _questAt = DateTime.MinValue;
    private string? _lastQuestText;
    private int _collected;
    private bool _dryShown;

    public bool IsEnabled(AutoplaySettings settings) => settings.FreeRewards.Enabled;

    public void Restore(IEnumerable<AutoplayEvent> events, DateOnly localDay) =>
        _collected = events.Where(e => e.Area == AreaId && e.Kind == "collect" && DateOnly.FromDateTime(e.Utc) == localDay)
            .Sum(e => int.TryParse(e.Text.Split(' ').ElementAtOrDefault(1), out var n) ? n : 0);

    private TimeSpan Every(PlayContext ctx) => TimeSpan.FromMinutes(Math.Max(5, ctx.Settings.FreeRewards.CheckEveryMinutes));

    /// <summary>When the gifts are next looked at: the end of the button's countdown when the last look read one (bot round 41), else the fixed interval.</summary>
    private DateTime GiftsNext(PlayContext ctx) => _giftsAt ?? _checkedAt + Every(ctx);

    private sealed record Saved(DateTime CheckedAt, DateTime QuestAt, string? LastQuestText, DateTime? GiftsAt = null);

    // Kept for the next bot on the account: a rotation's restart does not open the reward pages again.
    public string? SaveState() => System.Text.Json.JsonSerializer.Serialize(new Saved(_checkedAt, _questAt, _lastQuestText, _giftsAt), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { } s) return;
        (_checkedAt, _questAt, _lastQuestText, _giftsAt) = (s.CheckedAt, s.QuestAt, s.LastQuestText, s.GiftsAt);
    }

    /// <summary>Quests not read since the bot started on this account (or since a quest fight): read before any area acts on them.</summary>
    public bool Urgent(PlayContext ctx) => ctx.QuestsStale && (ctx.Settings.FreeRewards.Quests || ctx.Settings.Quests.Enabled);

    public Decision Decide(PlayContext ctx)
    {
        if (_dryShown) return Decision.Off("shown in this dry run");
        if (!ctx.Settings.FreeRewards.PlaytimeGifts && !ctx.Settings.FreeRewards.Quests && !ctx.Settings.Quests.Enabled) return Decision.Off("nothing switched on");
        var next = GiftsNext(ctx);
        if (ctx.QuestsStale && (ctx.Settings.FreeRewards.Quests || ctx.Settings.Quests.Enabled)) return Decision.Now("reading the quests (new run, or after a quest fight)");
        return ctx.Utc >= next ? Decision.Now("checking the free rewards") : Decision.Wait(next, "next check of the free rewards");
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        // A turn only for the quests (a new bot on the account, or after a quest fight) leaves the gifts to their own interval (2026-11-06:
        // each rotation's new bot opened the reward pages at once).
        var giftsDue = ctx.Utc >= GiftsNext(ctx);
        if (giftsDue) { _checkedAt = ctx.Utc; _giftsAt = null; }
        var s = ctx.Settings.FreeRewards;
        var done = new List<string>();
        if (s.PlaytimeGifts && giftsDue)
        {
            try
            {
                var got = await game.CollectPlaytimeGiftsAsync(ctx.DryRun, ct);
                // Next look at the countdown's end (bot round 41: the log showed checks at fixed intervals that found a gift past its time).
                if (!ctx.DryRun && game.NextGiftIn is { } wait)
                {
                    _giftsAt = GiftTimer.NextCheck(ctx.Utc, wait);
                    ctx.Event(AreaId, "info", $"next playtime gift in {(int)wait.TotalMinutes}m {wait.Seconds}s: next look at its end");
                }
                if (got > 0 && !ctx.DryRun)
                {
                    _collected += got;
                    ctx.Day.Bump(Id + ":gifts", got);
                    ctx.Event(AreaId, "collect", $"collected {got} playtime gift(s)");
                    done.Add($"playtime gifts: {got}");
                }
            }
            catch (PlayStopException e) { ctx.Event(AreaId, "error", $"playtime gifts not collected (tried again at the next check): {e.Message}"); }
        }
        // A new bot's quest read is skipped when nothing would come of it (Ehsan 2026-11-24: "there is no red dot in any of the rewards section and it
        // wastes time checking them"): no red dot on Quests or Missions (nothing to claim, nothing finished on another device) and the last read since
        // the daily reset left no quest the bot can play.
        // Bot round 7: the day record knows the board (read today, nothing played or claimed since): the same rule, with the quests it left to play kept in the record.
        if (ctx.QuestsStale && ctx.Settings.Chores.RedDots && (ctx.Day.QuestsKnown
            || ctx.Utc < _questAt && ctx.Host.LoadQuests() is { } last && last.Utc >= ctx.Utc.Date && !last.Quests.Any(q => q.Playable)))
        {
            bool dot;
            try { dot = await game.QuestDotAsync(ct); }
            catch (PlayStopException) { dot = true; }
            if (!dot)
            {
                ctx.QuestsStale = false;
                if (ctx.Day.QuestsKnown) ctx.QuestNeeds = [.. ctx.Day.Needs];
                ctx.Event(AreaId, "info", "quests not opened: no red dot on Quests or Missions, and today's record knows the board" + (ctx.Day.Needs.Any(n => n.Playable) ? " (the quests left to play are kept)" : ""));
            }
        }
        if ((s.Quests || ctx.Settings.Quests.Enabled) && (ctx.Utc >= _questAt || ctx.QuestsStale))
        {
            ctx.QuestsStale = false;
            // The plan: quests read again after a quest fight (QuestsStale), at the reset, or after the fallback; not on every check.
            var p = ctx.Settings.Planner;
            _questAt = p.QuestsOnChange
                ? Min(TodoPlanner.NextReset(ctx.Utc).AddMinutes(2), ctx.Utc + TimeSpan.FromMinutes(Math.Max(s.QuestEveryMinutes, p.QuestFallbackMinutes)))
                : ctx.Utc + TimeSpan.FromMinutes(Math.Max(10, s.QuestEveryMinutes));
            try
            {
                var claim = s.Quests && ctx.Settings.Quests.ClaimRewards;
                var pass = await game.QuestPassAsync(claim, ctx.DryRun, ct, ctx.Settings.Quests.ClaimMissions);
                if (pass.Claimed > 0 && !ctx.DryRun)
                {
                    ctx.Event(AreaId, "quests", $"claimed the quest rewards of {pass.Claimed} tab(s)");
                    done.Add($"quests: {pass.Claimed} tab(s)");
                }
                if (pass.Quests.Count > 0)
                {
                    ctx.QuestNeeds = QuestPlanner.Needs(pass.Quests, ctx.Settings.Quests);
                    if (!ctx.DryRun)
                    {
                        var snap = QuestSnapshot.From(ctx.Utc, pass.Quests, ctx.Settings.Quests);
                        ctx.Host.SaveQuests(snap);
                        var board = QuestBoard.From(ctx.Utc, pass.Quests);
                        ctx.Host.SaveQuestBoard(board);
                        ctx.Day.Quests = DayQuests.Summarize(board, snap);
                        ctx.Day.Board = DayQuests.Items(board, snap);
                        foreach (var (tab, state) in pass.TabRewards ?? []) ctx.Day.TabRewards[tab] = state;
                        ctx.Day.QuestsReadUtc = ctx.Utc;
                        ctx.Day.QuestsDirty = false;
                        ctx.Day.Needs = [.. ctx.QuestNeeds];
                        if (ctx.Settings.Planner.QuestTasks && ctx.Host.Tasks is { } book) QuestTasks.Sync(book, snap);
                    }
                    var open = ctx.QuestNeeds.Where(n => n.Playable).ToList();
                    var text = open.Count == 0 ? "no open quest the bot can play"
                        : string.Join("; ", open.Select(n => $"{n.Tab} {n.Kind} ×{n.Remaining}"));
                    var given = ctx.QuestNeeds.Count(n => !n.Playable);
                    if (text != _lastQuestText)
                    {
                        _lastQuestText = text;
                        ctx.Event(AreaId, "quest-plan", text + (given > 0 ? $" (given up: {given} the bot cannot do)" : ""));
                    }
                }
            }
            catch (PlayStopException e) { ctx.Event(AreaId, "error", $"quests not read (tried again at the next check): {e.Message}"); }
        }
        if (ctx.DryRun) { _dryShown = true; ctx.Event(AreaId, "dry-run", "free rewards shown"); return ""; }
        return string.Join("; ", done);
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        var s = ctx.Settings.FreeRewards;
        var items = new List<DayItem>();
        if (s.PlaytimeGifts)
        {
            var n = ctx.Day.Count(Id + ":gifts");
            items.Add(new DayItem(Id + ":gifts", "Chores", "Playtime gifts", n >= PlaytimeGiftsPerDay ? DayState.Done : DayState.Todo, n, Math.Max(0, PlaytimeGiftsPerDay - n),
                Status: n >= PlaytimeGiftsPerDay ? $"collected all {n}" : $"{n} of {PlaytimeGiftsPerDay} collected: not done yet"));
        }
        return items;
    }

    /// <summary>The playtime gifts the game offers in a day (the bot's logs: 10 collected in one visit).</summary>
    public const int PlaytimeGiftsPerDay = 10;

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.FreeRewards;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next check"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, decision.Why, decision.UntilUtc, new() { ["Collected today"] = _collected }, timers);
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
