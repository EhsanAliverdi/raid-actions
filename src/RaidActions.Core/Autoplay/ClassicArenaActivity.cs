using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// Classic Arena (Auto Play phase 1, Ehsan 2026-10-29): fight every opponent on the board whose power is under the limit (default
/// 100,000), on auto, one battle per turn; out of tokens, collect arena tokens from the inbox if any, else wait for the next token;
/// nobody left to fight, use the free refresh when the game offers it, else wait for it. Never spends gems.
/// </summary>
public sealed class ClassicArenaActivity : IActivity
{
    public const string AreaId = "classic-arena";
    public string Id => AreaId;
    public string Name => "Classic Arena";

    private static readonly TimeSpan BoardStale = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RefreshUnknown = TimeSpan.FromMinutes(15);

    private ArenaBoard? _board;
    private DateTime _inboxCheckAfter = DateTime.MinValue;
    private DateTime? _freeRefreshAt;
    private DateTime? _dryRefreshShown;
    private readonly HashSet<long> _skip = []; // opponents that failed to start on this board
    private readonly Dictionary<long, ArenaForecast> _forecasts = []; // simulated win rates of this board (only with the forecast switch on)
    private DateOnly _day;
    private int _battles, _wins, _losses, _draws, _refreshes, _inboxTokens;
    private ArenaAdjust _adjust = new();

    public bool IsEnabled(AutoplaySettings settings) => settings.ClassicArena.Enabled;

    /// <summary>Today's counters from the events already logged today (a restarted bot keeps counting the day).</summary>
    public void Restore(IEnumerable<AutoplayEvent> today, DateOnly day)
    {
        _day = day;
        foreach (var e in today.Where(e => e.Area == AreaId && e.Kind == "battle" && DateOnly.FromDateTime(e.Utc) == day))
        {
            _battles++;
            if (e.Text.StartsWith("Victory", StringComparison.Ordinal)) _wins++;
            else if (e.Text.StartsWith("Defeat", StringComparison.Ordinal)) _losses++;
            else if (e.Text.StartsWith("Draw", StringComparison.Ordinal)) _draws++;
        }
    }

    /// <summary>Tokens this close to the cap (owner 2026-12-07: "Classic Arena tokens at cap" was left undone 14 times in 8 turns) put the arena before everything else.</summary>
    public const int NearCapMargin = 2;

    public bool NearCap(PlayContext ctx) => ctx.LastResources is { } r && r.Tokens >= (r.TokenCap ?? 10) - NearCapMargin;

    public bool Full(PlayContext ctx) => ctx.LastResources is { } r && r.Tokens >= (r.TokenCap ?? 10) - ctx.Settings.Rules.TokenMargin;

    /// <summary>
    /// The board read is out of date: its list only changes with a refresh (or a fight, which reads it again), so it holds until the free refresh is due when
    /// that is known (at most two hours), else <see cref="BoardStale"/>.
    /// </summary>
    private bool Stale(PlayContext ctx) =>
        _board is not { } b || ctx.Utc - b.Utc > (_freeRefreshAt is { } fr && fr > b.Utc ? TimeSpan.FromTicks(Math.Min((fr - b.Utc).Ticks, TimeSpan.FromHours(2).Ticks)) : BoardStale);

    private sealed record Saved(ArenaBoard? Board, DateTime? FreeRefreshAt, DateTime InboxCheckAfter, List<long> Skip, ArenaAdjust? Adjust = null);

    public string? SaveState() => _board is null ? null : System.Text.Json.JsonSerializer.Serialize(new Saved(_board, _freeRefreshAt, _inboxCheckAfter, [.. _skip], _adjust), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { } s || s.Board is null) return;
        (_board, _freeRefreshAt, _inboxCheckAfter) = (s.Board, s.FreeRefreshAt, s.InboxCheckAfter);
        _skip.UnionWith(s.Skip);
        _adjust = s.Adjust ?? new();
    }

    public bool Urgent(PlayContext ctx) =>
        ctx.Settings.ClassicArena.UseFreeRefresh && _board is { } b && Eligible(ctx.Settings.ClassicArena).Count == 0
        && (b.FreeRefreshAvailable || _freeRefreshAt is { } due && due <= ctx.Utc);

    private readonly RefillTaker _refill = new("Token");

    public Decision Decide(PlayContext ctx)
    {
        var d = DecideCore(ctx);
        // Bot round 22: an inbox refill in its last day waits for a token below the cap; the arena that would wait with the tokens full says why it cannot spend one.
        if (!d.Act && ctx.Expected("Token") is { } held && RefillGate.Wants(ctx.Day, "Token", held)) RefillGate.Cannot(ctx, "Token", d.Why);
        return d;
    }

    private Decision DecideCore(PlayContext ctx)
    {
        NewDay(ctx);
        var s = ctx.Settings.ClassicArena;
        if (s.MaxBattlesPerDay > 0 && _battles >= s.MaxBattlesPerDay)
            return Decision.Wait(ctx.Utc.Date.AddDays(1), $"{_battles} battles today: the daily limit");
        var tokens = ctx.Expected("Token");
        // No token to spend: nothing to look at (Ehsan 2026-11-06: "you know you have no arena token ... there is no point going to the arena"); the
        // board known is enough for the free-refresh rule below. Else the board is looked at when it is not known or out of date.
        // Never seen (no board, nothing saved by the last bot): one look, to learn the opponents and the refresh time.
        if (tokens is null || _board is null || Stale(ctx) && ArenaRules.SpendableTokens(tokens.Value, s) > 0) return Decision.Now("looking at the arena");
        if (ArenaRules.SpendableTokens(tokens.Value, s) == 0)
        {
            if (s.CollectInboxTokens && ctx.Utc >= _inboxCheckAfter) return Decision.Now("out of tokens: checking the inbox");
            var at = ctx.Clocks["Token"].Out()?.WhenAt(s.KeepTokens + 1) ?? ctx.Utc + RefreshUnknown;
            // Ehsan (2026-10-30): with no token and nobody to fight under the limit, refresh anyway (free) so an opponent is there when the
            // next token comes; never refresh while someone is there to fight.
            if (s.UseFreeRefresh && Eligible(s).Count == 0 && !ctx.DryRun)
            {
                if (_board.FreeRefreshAvailable || _freeRefreshAt is { } due && due <= ctx.Utc)
                    return Decision.Now("out of tokens, nobody to fight: free refresh for the next token");
                if (_freeRefreshAt is { } fr && fr < at) return Decision.Wait(fr, "out of tokens, nobody to fight: waiting for the free refresh");
            }
            return Decision.Wait(at, "out of tokens: waiting for the next one");
        }
        var eligible = Eligible(s);
        if (eligible.Count > 0) return Decision.Now($"{eligible.Count} opponent{(eligible.Count == 1 ? "" : "s")} under {Limit(s):N0}");
        if (!s.UseFreeRefresh) return Decision.Wait(_board.Utc + BoardStale, "nobody to fight under the power limit (free refresh is off)");
        if (_board.FreeRefreshAvailable && ctx.DryRun && _dryRefreshShown == _board.Utc)
            return Decision.Wait(_board.Utc + BoardStale, "dry run: the free refresh was shown, not pressed");
        if (_board.FreeRefreshAvailable) return Decision.Now("nobody left to fight: free refresh");
        return Decision.Wait(_freeRefreshAt ?? _board.Utc + RefreshUnknown, "nobody left to fight: waiting for the free refresh");
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        NewDay(ctx);
        var s = ctx.Settings.ClassicArena;
        var r = await ctx.ReadResourcesAsync(ct);
        if (ArenaRules.SpendableTokens(r.Tokens, s) == 0)
        {
            if (!s.CollectInboxTokens || ctx.Utc < _inboxCheckAfter)
            {
                // Read the board anyway when it is unknown (timers for the page); nobody to fight on it: the free refresh, so an opponent
                // waits for the next token.
                // Bot round 4: no token in the account read and none from the inbox: the arena is opened only when never seen or a free refresh is due
                // (an out-of-date board alone is no reason to leave the village).
                var seen = _board is null || s.UseFreeRefresh && _freeRefreshAt is { } due && due <= ctx.Utc
                    ? Seen(ctx, await ctx.Game.OpenClassicArenaAsync(ct)) : _board;
                if (s.UseFreeRefresh && !ctx.DryRun && seen.FreeRefreshAvailable && Eligible(s).Count == 0) return await FreeRefresh(ctx, seen, s, ct);
                return "";
            }
            var got = await ctx.Game.CollectInboxTokensAsync(ctx.DryRun, ct);
            _inboxCheckAfter = KeyGate.InboxNext(ctx.Utc, got);
            if (got > 0)
            {
                _inboxTokens += got;
                await ctx.ReadResourcesAsync(ct);
                ctx.Event(AreaId, "inbox", $"collected {got} arena token{(got == 1 ? "" : "s")} from the inbox");
                return $"collected {got} token{(got == 1 ? "" : "s")} from the inbox";
            }
            ctx.Event(AreaId, "inbox", "no arena tokens in the inbox");
            return "";
        }

        var board = Seen(ctx, await ctx.Game.OpenClassicArenaAsync(ct));
        var eligible = await ForecastAsync(ctx, board, Eligible(s), ct);
        if (eligible.Count == 0)
        {
            if (!s.UseFreeRefresh || !board.FreeRefreshAvailable) return "";
            return await FreeRefresh(ctx, board, s, ct);
        }

        var target = eligible[0];
        await ctx.ThinkAsync(ct);
        BattleOutcome outcome;
        // The quest "a team from 4 different Affinities": this fight with a team the bot builds (win or lose, the fight is what counts).
        var variant = ctx.QuestLeft(QuestNeedKind.ArenaAffinities) > 0 ? TeamVariant.Affinities : TeamVariant.Default;
        try { outcome = variant != TeamVariant.Default ? await ctx.Game.FightArenaVariantAsync(target.UserId, variant, ctx.DryRun, ct) : await ctx.Game.FightArenaOpponentAsync(target.UserId, ctx.DryRun, ct); }
        catch (PlayStopException)
        {
            _skip.Add(target.UserId); // do not try the same one again on this board
            throw;
        }
        var who = $"{target.Name ?? "?"} ({target.Power:N0})";
        if (outcome.Result == BattleResult.Retry)
        {
            // Nothing fought (the 4-affinity team's champions just came out of a vault): the fight next turn.
            ctx.Event(AreaId, "quest", outcome.Text);
            return "";
        }
        if (outcome.Result == BattleResult.Refused)
        {
            // The game took no notice of the Battle tap (bot round 17): this opponent is left for the board, the others are tried next turn.
            _skip.Add(target.UserId);
            ctx.Event(AreaId, "warning", $"Battle vs {who}: {outcome.Text}");
            return "";
        }
        if (outcome.Result == BattleResult.NotStarted)
        {
            _skip.Add(target.UserId);
            ctx.Event(AreaId, "dry-run", $"would fight {who}: {outcome.Text}");
            return "";
        }
        _battles++;
        switch (outcome.Result)
        {
            case BattleResult.Victory: _wins++; break;
            case BattleResult.Defeat: _losses++; break;
            case BattleResult.Draw: _draws++; break;
        }
        _board = _board is null ? null : _board with { Utc = DateTime.MinValue }; // the board changed: read it again next turn
        ctx.Event(AreaId, "battle", $"{outcome.Result} vs {who}. {outcome.Text}");
        if (variant == TeamVariant.Default)
        {
            var (adjust, change) = ArenaRules.After(_adjust, s, _board?.MyPower, outcome.Result switch { BattleResult.Victory => true, BattleResult.Defeat => false, _ => null });
            _adjust = adjust;
            if (change is not null) ctx.Event(AreaId, "limit", change);
        }
        if (variant != TeamVariant.Default)
        {
            // Only when the team really fought (2026-11-16: "fought with the Affinities team" was logged four times a day while the normal team fought).
            if (ctx.Game.TookAffinityTeam())
            {
                ctx.QuestNeeds = [.. ctx.QuestNeeds.Where(n => n.Kind != QuestNeedKind.ArenaAffinities)];
                ctx.Event(AreaId, "quest", $"fought with the {variant} team ({outcome.Result}); the arena team goes back before the next fight");
            }
            else ctx.Event(AreaId, "warning", $"the {variant} team could not be built (vaults included): the normal team fought; the quest stays open");
        }
        // A refill that waited at the cap (bot round 22): a token is spent now, so the game takes it.
        await _refill.TryAsync(ctx, ctx.Game, async c => (await ctx.ReadResourcesAsync(c)).Tokens, ct);
        return $"{outcome.Result} vs {who}";
    }

    /// <summary>
    /// The Classic Arena forecast (Ehsan 2026-11-23), only with <see cref="ArenaForecastSwitch.Enabled"/>: among the opponents already under the power cap
    /// (<paramref name="eligible"/>, so the cap is never touched), the best forecast first, those under the threshold (ArenaForecastSwitch.MinRate, 90%) skipped for this board. No forecast: today's pick.
    /// </summary>
    private async Task<List<ArenaOpponentInfo>> ForecastAsync(PlayContext ctx, ArenaBoard board, List<ArenaOpponentInfo> eligible, CancellationToken ct)
    {
        if (!ArenaForecastSwitch.Enabled && !ArenaForecastSwitch.Observe || eligible.Count == 0) return eligible;
        var fresh = eligible.Where(o => !_forecasts.ContainsKey(o.UserId)).Select(o => o.UserId).ToHashSet();
        foreach (var o in eligible.Where(o => fresh.Contains(o.UserId)))
        {
            if (board.Teams is null || !board.Teams.TryGetValue(o.UserId, out var team) || team.Heroes.Count == 0)
            {
                _forecasts[o.UserId] = new ArenaForecast(null, 0, "the board did not give his team");
                continue;
            }
            try { _forecasts[o.UserId] = await ctx.Game.ForecastArenaAsync(team, ArenaForecastSwitch.Runs, ct); }
            catch (Exception e) when (e is not OperationCanceledException and not PlayStopException)
            {
                _forecasts[o.UserId] = new ArenaForecast(null, 0, $"{e.GetType().Name}: {e.Message}");
            }
        }
        var pick = ArenaForecastPick.Choose(eligible, o => _forecasts.GetValueOrDefault(o.UserId));
        var observing = !ArenaForecastSwitch.Enabled;
        for (var i = 0; i < eligible.Count; i++) if (fresh.Contains(eligible[i].UserId)) ctx.Event(AreaId, "forecast", (observing ? "observe: " : "") + pick.Lines[i]); // one line per opponent, when first computed
        // The trial: logged only, today's pick unchanged (the battle event that follows names the opponent and the result).
        if (observing) return eligible;
        foreach (var o in pick.Skipped) _skip.Add(o.UserId); // not fought on this board; the skips clear with the board
        return pick.Order;
    }

    /// <summary>The arena's free refresh (nobody to fight under the power limit): the new board read, the skips cleared.</summary>
    private async Task<string> FreeRefresh(PlayContext ctx, ArenaBoard board, ClassicArenaSettings s, CancellationToken ct)
    {
        await ctx.ThinkAsync(ct);
        var fresh = await ctx.Game.RefreshArenaFreeAsync(ctx.DryRun, ct);
        if (ctx.DryRun) _dryRefreshShown = board.Utc;
        if (fresh is null)
        {
            if (ctx.DryRun) ctx.Event(AreaId, "dry-run", "would use the free refresh (not pressed)");
            return "";
        }
        _refreshes++;
        _skip.Clear(); _forecasts.Clear();
        Seen(ctx, fresh);
        ctx.Event(AreaId, "refresh", ctx.DryRun ? "would use the free refresh (dry run: not pressed)" : $"free refresh: {Eligible(s).Count} opponent(s) under {Limit(s):N0} now{Skipped(s)}");
        return ctx.DryRun ? "" : "free refresh";
    }

    /// <summary>Why the rest of the board is skipped ("; skipped: 6 already beaten, 4 the game does not offer the battle").</summary>
    private string Skipped(ClassicArenaSettings s)
    {
        if (_board is null) return "";
        var why = _board.Opponents.Select(o => _skip.Contains(o.UserId) ? "skipped this turn" : ArenaRules.Why(o, s, _board.MyPower)).OfType<string>()
            .Select(w => w.StartsWith("power ", StringComparison.Ordinal) ? $"above {Limit(s):N0}" : w)
            .GroupBy(w => w).Select(g => $"{g.Count()} {g.Key}").ToList();
        return why.Count == 0 ? "" : "; skipped: " + string.Join(", ", why) + $" (powers {string.Join(", ", _board.Opponents.Select(o => o.Power.ToString("N0")))})";
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        var s = ctx.Settings.ClassicArena;
        var spend = ctx.Expected("Token") is { } t ? ArenaRules.SpendableTokens(t, s) : (int?)null;
        var item = DayItemKit.Fights(ctx, Id, "Arenas", "Classic Arena", spend is { } n ? (int)n : null, spend == 0 ? "no token now" : null);
        if (s.MaxBattlesPerDay > 0 && ctx.Day.Count(Id + ":battles") >= s.MaxBattlesPerDay) item = item with { State = DayState.Done, Left = 0, Reason = "the daily limit" };
        return [item];
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.ClassicArena;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var timers = new Dictionary<string, DateTime>();
        if (_freeRefreshAt is { } fr && fr > ctx.Utc) timers["Free refresh"] = fr;
        if (ctx.Clocks["Token"].Out() is { NextUtc: { } nt }) timers["Next token"] = nt;
        if (decision.UntilUtc is { } u) timers["Next try"] = u;
        var counters = new Dictionary<string, int>
        {
            ["Battles"] = _battles, ["Wins"] = _wins, ["Losses"] = _losses, ["Draws"] = _draws, ["Refreshes"] = _refreshes, ["Inbox tokens"] = _inboxTokens, ["Power limit"] = Limit(s),
        };
        if (_board is { } b)
        {
            counters["On the board"] = b.Opponents.Count;
            counters["To fight"] = Eligible(s).Count;
        }
        return new AreaStatus(Id, Name, s.Enabled, state, decision.Why, decision.UntilUtc, counters, timers);
    }

    private List<ArenaOpponentInfo> Eligible(ClassicArenaSettings s) =>
        _board is null ? [] : ArenaRules.Eligible(_board.Opponents.Where(o => !_skip.Contains(o.UserId)), s, _board.MyPower, _adjust);

    /// <summary>The power limit now: my defense team's power when asked for and known, else the setting's number.</summary>
    private int Limit(ClassicArenaSettings s) => ArenaRules.Limit(s, _board?.MyPower, _adjust);

    private ArenaBoard Seen(PlayContext ctx, ArenaBoard b)
    {
        if (_board is null || !_board.Opponents.Select(o => o.UserId).OrderBy(x => x).SequenceEqual(b.Opponents.Select(o => o.UserId).OrderBy(x => x))) { _skip.Clear(); _forecasts.Clear(); }
        _board = b;
        _freeRefreshAt = b.FreeRefreshAvailable ? null : b.FreeRefreshIn is { } left ? b.Utc + left : _freeRefreshAt;
        return b;
    }

    private void NewDay(PlayContext ctx)
    {
        var today = DateOnly.FromDateTime(ctx.Utc);
        if (today == _day) return;
        _day = today;
        _battles = _wins = _losses = _draws = _refreshes = _inboxTokens = 0;
    }
}
