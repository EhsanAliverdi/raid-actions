using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Tag Team Arena asks of the game (the live game: Battle → Arena → Tag Team Arena, its battle tab).</summary>
public interface ITagArenaGame : IRefillGame
{
    /// <summary>Tag Team Arena tokens now (Arena3x3Token).</summary>
    Task<double> ReadTagTokensAsync(CancellationToken ct);

    /// <summary>The battle tab and its board (opponents, power = the three teams', status, free refresh).</summary>
    Task<ArenaBoard> OpenTagArenaAsync(CancellationToken ct);

    /// <summary>One fight (three rounds) with the teams the game has set; a dry run shows Start only.</summary>
    Task<BattleOutcome> FightTagOpponentAsync(long userId, bool dryRun, CancellationToken ct);

    /// <summary>The free refresh (never a paid one); the new board, or null when not free now.</summary>
    Task<ArenaBoard?> RefreshTagFreeAsync(bool dryRun, CancellationToken ct);

    /// <summary>Tag Team tokens waiting in the inbox collected; how many the account gained.</summary>
    Task<int> CollectInboxTagTokensAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
}

/// <summary>
/// Tag Team Arena (Auto Play, plan/tag-arena.md): the Classic Arena's rules on the 3-team arena. A token above the ones kept: the weakest
/// opponent under the power limit not fought yet; nobody left: the free refresh when the game offers it (whatever the tokens; Ehsan
/// 2026-10-31: "do the refresh even with no token; the only time you don't is when there is an opponent you have not played"); else a
/// look again later. Off unless switched on.
/// </summary>
public sealed class TagArenaActivity(ITagArenaGame game) : IActivity
{
    public const string AreaId = "tag-arena";
    public string Id => AreaId;
    public string Name => "Tag Team Arena";

    private static readonly TimeSpan Recheck = TimeSpan.FromMinutes(20);
    private ArenaBoard? _board;
    private double? _tokens;
    private DateTime _checkedAt = DateTime.MinValue;
    private readonly HashSet<long> _skip = [];

    /// <summary>Opponents fought before a restart since the last refresh, by name: the events hold no user id.</summary>
    private readonly HashSet<string> _foughtBefore = [];
    private bool _dryShown;
    private int _battles, _wins, _losses, _refreshes;

    public bool IsEnabled(AutoplaySettings settings) => settings.TagArena.Enabled;

    /// <summary>
    /// Tag Team fights now (an opponent to fight, not only the free refresh) with the tokens to finish the quest's <paramref name="left"/> battles; else false, and
    /// <paramref name="why"/> says what is missing (2026-11-20: 3 tokens for a quest of 5 held Faction Wars back for nothing).
    /// </summary>
    public bool CanFinishQuest(PlayContext ctx, double left, out string why)
    {
        var s = ctx.Settings.TagArena;
        if (_board is null || _tokens is null) { why = ""; return true; } // not looked at yet: its look comes first, then this is asked again
        var spend = ArenaRules.SpendableTokens(_tokens ?? 0, s);
        if (Eligible(s).Count == 0) { why = "Tag Team has nobody to fight (only a refresh)"; return false; }
        if (spend < left) { why = $"Tag Team has {spend:0.#} token(s) for the quest's {left:0.#} battle(s)"; return false; }
        why = "";
        return true;
    }

    private List<ArenaOpponentInfo> Eligible(ClassicArenaSettings s) =>
        _board is null ? [] : [.. ArenaRules.Eligible(_board.Opponents, s).Where(o => !_skip.Contains(o.UserId) && !_foughtBefore.Contains(o.Name))];

    public void Restore(IEnumerable<AutoplayEvent> events)
    {
        foreach (var e in events.Where(e => e.Area == AreaId))
        {
            if (e.Kind == "refresh") _foughtBefore.Clear();
            if (e.Kind == "battle" && System.Text.RegularExpressions.Regex.Match(e.Text, @" vs (.+) \([\d,]+\)") is { Success: true } m) _foughtBefore.Add(m.Groups[1].Value);
        }
    }

    public bool Urgent(PlayContext ctx) => ctx.Settings.TagArena.UseFreeRefresh && _board is { FreeRefreshAvailable: true } && Eligible(ctx.Settings.TagArena).Count == 0;

    private DateTime _inboxAfter = DateTime.MinValue;
    private DateTime _skipToldAt = DateTime.MinValue;

    public bool Full(PlayContext ctx) => _tokens >= 10 - ctx.Settings.Rules.TokenMargin;

    /// <summary>The tokens have been read (a look done, in this run or saved from the last one).</summary>
    public bool TokensKnown => _tokens is not null;

    private readonly RefillTaker _refill = new("Arena3x3Token");

    public Decision Decide(PlayContext ctx)
    {
        var d = DecideCore(ctx);
        // Bot round 22: an inbox refill in its last day waits for a token below the cap; the arena that would wait with the tokens full says why it cannot spend one.
        if (!d.Act && _tokens is { } held && RefillGate.Wants(ctx.Day, "Arena3x3Token", held)) RefillGate.Cannot(ctx, "Arena3x3Token", d.Why);
        return d;
    }

    private Decision DecideCore(PlayContext ctx)
    {
        if (_dryShown) return Decision.Off("shown in this dry run");
        var s = ctx.Settings.TagArena;
        // Out of tokens with the board known: an hour before looking again, not 20 minutes (Ehsan 2026-11-06: "no token: no point going to the arena").
        var recheck = _board is not null && ArenaRules.SpendableTokens(_tokens ?? 0, s) == 0 && !(Eligible(s).Count == 0 && s.UseFreeRefresh && _board.FreeRefreshAvailable)
            ? TimeSpan.FromHours(1) : Recheck;
        if (_board is null || ctx.Utc - _checkedAt >= recheck) return Decision.Now("looking at the Tag Team Arena");
        if (Eligible(s).Count > 0 && ArenaRules.SpendableTokens(_tokens ?? 0, s) > 0) return Decision.Now("an opponent to fight");
        if (Eligible(s).Count == 0 && s.UseFreeRefresh && _board.FreeRefreshAvailable) return Decision.Now("nobody left to fight: free refresh");
        return Decision.Wait(_checkedAt + recheck, Eligible(s).Count > 0 ? "waiting for a token" : "nobody left to fight: waiting for the free refresh");
    }

    private sealed record Saved(ArenaBoard? Board, double? Tokens, DateTime CheckedAt, List<long> Skip);

    public string? SaveState() => _board is null ? null : System.Text.Json.JsonSerializer.Serialize(new Saved(_board, _tokens, _checkedAt, [.. _skip]), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { } s || s.Board is null) return;
        (_board, _tokens, _checkedAt) = (s.Board, s.Tokens, s.CheckedAt);
        _skip.UnionWith(s.Skip);
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var s = ctx.Settings.TagArena;
        _tokens = await game.ReadTagTokensAsync(ct);
        // Out of tokens: the inbox's first (Ehsan 2026-11-08: "all arena tokens must be used by default, classic, live and tag team"); a visit that finds
        // nothing is not repeated for 4 hours (bot round 4; was every hour).
        var inboxDue = ArenaRules.SpendableTokens(_tokens.Value, s) == 0 && s.CollectInboxTokens && ctx.Utc >= _inboxAfter;
        if (inboxDue)
        {
            var got = await game.CollectInboxTagTokensAsync(ctx.DryRun, ct);
            _inboxAfter = KeyGate.InboxNext(ctx.Utc, got);
            if (got > 0)
            {
                ctx.Event(AreaId, "inbox", $"took {got} Tag Team token(s) from the inbox");
                _tokens = await game.ReadTagTokensAsync(ct);
            }
        }
        // No token in the account (read from the village) and none from the inbox: the arena is opened only for a free refresh that may be due.
        if (_board is not null && KeyGate.NothingToDo("Tag Team Arena", _tokens.Value, ArenaRules.SpendableTokens(_tokens.Value, s), false,
                s.UseFreeRefresh && Eligible(s).Count == 0 && KeyGate.FreeRefreshMayBeDue(_board, ctx.Utc)) is { } nothing)
        {
            _checkedAt = ctx.Utc;
            if (ctx.Utc >= _skipToldAt) { _skipToldAt = ctx.Utc + TimeSpan.FromHours(1); ctx.Event(AreaId, "skip", nothing); }
            return "";
        }
        _board = await game.OpenTagArenaAsync(ct);
        _checkedAt = ctx.Utc;
        var pick = Eligible(s);
        if (pick.Count > 0 && ArenaRules.SpendableTokens(_tokens.Value, s) > 0)
        {
            var o = s.Order == ArenaOrder.StrongestFirst ? pick.MaxBy(x => x.Power)! : s.Order == ArenaOrder.BoardOrder ? pick[0] : pick.MinBy(x => x.Power)!;
            await ctx.ThinkAsync(ct);
            // Noted before the fight: a series that times out must not be picked again (2026-11-01: a stalling opponent, twice).
            _skip.Add(o.UserId);
            var outcome = await game.FightTagOpponentAsync(o.UserId, ctx.DryRun, ct);
            if (outcome.Result is BattleResult.NotStarted)
            {
                _dryShown = ctx.DryRun;
                ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{o.Name} ({o.Power:N0}): {outcome.Text}");
                return "";
            }
            _battles++;
            if (outcome.Result == BattleResult.Victory) _wins++; else _losses++;
            ctx.Event(AreaId, "battle", $"{outcome.Result} vs {o.Name} ({o.Power:N0}). {outcome.Text}");
            // The Tag Team quest's battle counted (the next quest read has the real progress): at the last one the quests are read at once, so the
            // reward (the crypt keys) is claimed before Faction Wars starts (Ehsan 2026-11-20).
            if (ctx.QuestLeft(QuestNeedKind.TagArena) > 0)
            {
                ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(n => n.Kind == QuestNeedKind.TagArena ? n with { Remaining = n.Remaining - 1 } : n).Where(n => n.Remaining > 0)];
                if (ctx.QuestLeft(QuestNeedKind.TagArena) == 0) ctx.QuestsStale = true;
            }
            _checkedAt = DateTime.MinValue; // the board again next turn
            // A refill that waited at the cap (bot round 22): a token is spent now, so the game takes it.
            await _refill.TryAsync(ctx, game, game.ReadTagTokensAsync, ct);
            return $"{outcome.Result} vs {o.Name}";
        }
        if (pick.Count == 0 && s.UseFreeRefresh && _board.FreeRefreshAvailable)
        {
            var fresh = await game.RefreshTagFreeAsync(ctx.DryRun, ct);
            if (ctx.DryRun) { _dryShown = true; ctx.Event(AreaId, "dry-run", "would use the free refresh (not pressed)"); return ""; }
            if (fresh is null) return "";
            _board = fresh;
            _skip.Clear();
            _foughtBefore.Clear();
            _refreshes++;
            ctx.Event(AreaId, "refresh", $"free refresh: {Eligible(s).Count} opponent(s) under {s.MaxOpponentPower:N0} now");
            return "free refresh";
        }
        return "";
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx) =>
        [DayItemKit.Fights(ctx, Id, "Arenas", "Tag Team Arena", _tokens is { } t ? ArenaRules.SpendableTokens(t, ctx.Settings.TagArena) : null, _tokens is { } t0 && ArenaRules.SpendableTokens(t0, ctx.Settings.TagArena) == 0 ? "no token now" : null)];

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.TagArena;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles, ["Wins"] = _wins, ["Losses"] = _losses, ["Refreshes"] = _refreshes };
        if (_tokens is { } t) counters["Tokens"] = (int)Math.Floor(t);
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next look"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, decision.Why, decision.UntilUtc, counters, timers);
    }
}
