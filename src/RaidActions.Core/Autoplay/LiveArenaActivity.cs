using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <param name="Active">The arena is open now (it has hours).</param>
/// <param name="CanPlay">The game offers Find Opponent: a token is there.</param>
public sealed record LiveArenaState(bool Active, bool CanPlay);

/// <summary>What Live Arena asks of the game.</summary>
public interface ILiveArenaGame : IRefillGame
{
    Task<LiveArenaState> ReadLiveArenaAsync(CancellationToken ct);

    /// <summary>One match: Find Opponent, the draft turn by turn, Start, auto, the result. A dry run stops at Find Opponent.</summary>
    Task<BattleOutcome> PlayLiveArenaAsync(LiveArenaSettings s, bool dryRun, CancellationToken ct);

    /// <summary>The dialog opened only for its ready rewards (quests, daily-wins chests), then home; how many were taken.</summary>
    Task<int> CollectLiveArenaRewardsAsync(bool dryRun, CancellationToken ct);

    /// <summary>
    /// Out of tokens (Ehsan 2026-11-12: "pressed + next to 0/5 token and confirm ... the refill is the one I collected"): the tokens' "+", and the
    /// refill window's Confirm only with the inbox's items selected (never gems); true when tokens were taken.
    /// </summary>
    Task<bool> RefillLiveArenaTokensAsync(bool dryRun, CancellationToken ct) => Task.FromResult(false);

    /// <summary>Live Arena tokens in the account read (memory, no navigation; bot round 4); null when the read does not know them.</summary>
    Task<double?> ReadLiveTokensAsync(CancellationToken ct) => Task.FromResult<double?>(null);
}

/// <summary>Live Arena (Auto Play, plan/live-arena.md): while it is open and a token is there, one match a turn; checked again every half hour.</summary>
public sealed class LiveArenaActivity(ILiveArenaGame game, LiveArenaSchedule? hours = null) : IActivity
{
    public const string AreaId = "live-arena";
    public string Id => AreaId;
    public string Name => "Live Arena";

    private DateTime _checkAt = DateTime.MinValue;
    // Open without a token: its rewards looked at, at most once an hour (2026-11-10: rewards were taken only before a match, so those of a window's last
    // matches waited for the next window).
    private DateTime _rewardsAt = DateTime.MinValue;
    private DateTime _skipToldAt = DateTime.MinValue;
    private bool _dryShown;
    private int _battles, _wins, _losses;
    private string _last = "";

    private readonly LiveArenaSchedule _hours = hours ?? LiveArenaSchedule.Default;
    // Does the game agree with the static schedule? Learned from the first read of a bot (open or closed as the schedule says): null not yet, false a mismatch
    // (the schedule is then not used and the area polls as before). A time within two minutes of a change of the schedule says nothing.
    private bool? _hoursKnown;
    /// <summary>A moment after an opening, so the game has opened too.</summary>
    private static readonly TimeSpan OpenSlack = TimeSpan.FromSeconds(30);

    private DateTime OnSchedule(DateTime until, DateTime utc) =>
        _hoursKnown == true && !_hours.IsOpen(utc) && _hours.NextOpen(utc) is { } next && next + OpenSlack > until ? next + OpenSlack : until;

    private void Learn(bool active, DateTime utc)
    {
        var near = TimeSpan.FromMinutes(2);
        if (_hours.IsOpen(utc - near) != _hours.IsOpen(utc + near)) return;
        _hoursKnown = _hours.IsOpen(utc) == active;
    }

    /// <summary>The window is open by the schedule (and the game agreed, or has not been asked yet): Live Arena goes before the plain order of the plan.</summary>
    public bool KeysExpiring(PlayContext ctx) => _hoursKnown != false && _hours.IsOpen(ctx.Utc);

    /// <summary>
    /// The window is open and a Live Arena quest is still open (12 Dec 18:14, BlackLord65: the Advanced quests' 250 energy waited while energy over its cap
    /// took every pick, and the window closes before the account's next turn): Live Arena ends a chain and goes before the energy at its cap.
    /// </summary>
    public bool Urgent(PlayContext ctx) => KeysExpiring(ctx) && ctx.QuestLeft(StepPlan.LiveArenaQuest) > 0;

    private readonly RefillTaker _refill = new("LiveArenaToken");

    public bool IsEnabled(AutoplaySettings settings) => settings.LiveArena.Enabled;

    private sealed record Saved(DateTime CheckAt, string Last);

    // Kept for the next bot on the account (a rotation's restart): it does not open Live Arena again before its time.
    public string? SaveState() => System.Text.Json.JsonSerializer.Serialize(new Saved(_checkAt, _last), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is { } s) (_checkAt, _last) = (s.CheckAt, s.Last ?? "");
    }

    public Decision Decide(PlayContext ctx)
    {
        if (_dryShown) return Decision.Off("shown in this dry run");
        var until = OnSchedule(_checkAt, ctx.Utc);
        return ctx.Utc >= until ? Decision.Now(_hours.CloseAt(ctx.Utc) is { } close && _hoursKnown != false ? $"Live Arena is open until {close:HH:mm} UTC" : "looking at Live Arena")
            : Decision.Wait(until, _last.Length > 0 && _hoursKnown != true ? _last : _hoursKnown == true ? $"Live Arena {_hours.Say(ctx.Utc)}" : "waiting for tokens or its hours");
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var s = ctx.Settings.LiveArena;
        var wait = TimeSpan.FromMinutes(Math.Max(5, s.CheckEveryMinutes));
        try
        {
            // No token in the account read and no inbox or rewards visit due: not opened (bot round 4; Ehsan 2026-11-25).
            if (await game.ReadLiveTokensAsync(ct) is { } have && have < 1 && ctx.Utc < _rewardsAt)
            {
                _checkAt = ctx.Utc + wait;
                _last = "no Live Arena token";
                if (ctx.Utc >= _skipToldAt) { _skipToldAt = ctx.Utc + TimeSpan.FromHours(1); ctx.Event(AreaId, "skip", KeyGate.NothingToDo("Live Arena", have, 0, false, false)!); }
                return "";
            }
            var state = await game.ReadLiveArenaAsync(ct);
            Learn(state.Active, ctx.Utc);
            if (!state.Active || !state.CanPlay)
            {
                // Bot round 22: an inbox refill in its last day cannot be used while Live Arena is closed or has no match for us.
                if (await game.ReadLiveTokensAsync(ct) is { } held && RefillGate.Wants(ctx.Day, "LiveArenaToken", held)) RefillGate.Cannot(ctx, "LiveArenaToken", state.Active ? "no match could be played" : "Live Arena is closed now");
                _checkAt = OnSchedule(ctx.Utc + wait, ctx.Utc);
                _last = state.Active ? "open, no token" : _hoursKnown == true ? _hours.Say(ctx.Utc) : "closed now";
                // Read as closed inside its usual hours, or open with no match while the account holds tokens: told (once an hour), never silent.
                if (ctx.Utc >= _skipToldAt && (!state.Active && _hours.IsOpen(ctx.Utc) || state.Active && await game.ReadLiveTokensAsync(ct) is >= 1))
                {
                    _skipToldAt = ctx.Utc + TimeSpan.FromHours(1);
                    ctx.Event(AreaId, "skip", state.Active ? "Live Arena is open and the account has tokens, but the game offers no Find Opponent" : "Live Arena reads closed inside its usual hours");
                }
                if (state.Active && ctx.Utc >= _rewardsAt)
                {
                    _rewardsAt = ctx.Utc + KeyGate.InboxTookRecheck;
                    var taken = await game.CollectLiveArenaRewardsAsync(ctx.DryRun, ct);
                    // Tokens from the rewards (or already in the inbox) go in through the tokens' "+"; then a match is played at once.
                    if (await game.RefillLiveArenaTokensAsync(ctx.DryRun, ct) && !ctx.DryRun)
                    {
                        ctx.Event(AreaId, "tokens", "Live Arena tokens taken from the inbox");
                        _checkAt = ctx.Utc;
                        return taken > 0 ? $"took {taken} Live Arena reward(s) and the tokens" : "took Live Arena tokens from the inbox";
                    }
                    if (taken > 0) return $"took {taken} Live Arena reward(s)";
                    _rewardsAt = ctx.Utc + KeyGate.InboxEmptyRecheck; // nothing taken: not again for 4 hours
                }
                return "";
            }
            // Ehsan 2026-12-03: "live arena should be played in row ... should not take more than 15 minutes to play 5 in row": up to 5 matches in a row
            // while a token is there (each match first takes the ready rewards: the 1 / 3 / 5 daily-wins chests and the quest box, whose 5-match reward
            // gives 5 more tokens); then Live Arena is looked at again at once for the next 5, never half an hour later.
            var played = new List<string>();
            for (var row = 0; row < MatchesInARow; row++)
            {
                if (row > 0 && (await game.ReadLiveTokensAsync(ct) is { } left && left < 1)) break;
                var one = await PlayOneAsync(ctx, s, wait, ct);
                if (one is null) break;
                played.Add(one);
            }
            // The next row (or, out of tokens, the rewards and the 5 tokens of the 5-match quest) at once: the rewards' hourly gate is opened too.
            if (played.Count > 0) (_checkAt, _rewardsAt) = (ctx.Utc, DateTime.MinValue);
            var closes = _hoursKnown != false && _hours.CloseAt(ctx.Utc) is { } c ? $" (the window closes {c:HH:mm} UTC)" : "";
            return played.Count == 0 ? "" : (played.Count == 1 ? played[0] : $"{played.Count} matches in a row; last: {played[^1]}") + closes;
        }
        catch (PlayStopException)
        {
            _checkAt = OnSchedule(ctx.Utc + wait, ctx.Utc); // Live Arena waits; the rest of the game goes on
            throw;
        }
    }

    /// <summary>Matches played in a row in one turn of the area (Ehsan 2026-12-03: 5 in a row, under 15 minutes).</summary>
    public const int MatchesInARow = 5;

    /// <summary>One match; null when none was played (no token, closed, a dry run): the row ends.</summary>
    private async Task<string?> PlayOneAsync(PlayContext ctx, LiveArenaSettings s, TimeSpan wait, CancellationToken ct)
    {
        {
            await ctx.ThinkAsync(ct);
            var outcome = await game.PlayLiveArenaAsync(s, ctx.DryRun, ct);
            if (outcome.Result is BattleResult.NotStarted or BattleResult.Retry)
            {
                _dryShown = ctx.DryRun;
                // Tokens just taken from the inbox: a match at once.
                _checkAt = outcome.Text.StartsWith("took ", StringComparison.Ordinal) && outcome.Text.Contains("Live Arena token", StringComparison.Ordinal) ? ctx.Utc : ctx.Utc + wait;
                // No token: one comes back about an hour later; restarts keep to it.
                if (!ctx.DryRun && outcome.Text.StartsWith("out of Live Arena tokens", StringComparison.Ordinal)) ctx.Hold(AreaId, ctx.Utc + TimeSpan.FromHours(1), outcome.Text);
                ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", outcome.Text);
                return null;
            }
            _battles++;
            if (outcome.Result == BattleResult.Victory) _wins++;
            else if (outcome.Result == BattleResult.Defeat) _losses++;
            _last = $"{outcome.Result}. {outcome.Text}";
            ctx.Event(AreaId, "battle", _last);
            // A refill that waited at the cap (bot round 22): a token is spent now, so the game takes it.
            await _refill.TryAsync(ctx, game, async c => await game.ReadLiveTokensAsync(c) ?? double.MaxValue, ct);
            return _last;
        }
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx) => [DayItemKit.Fights(ctx, Id, "Arenas", "Live Arena", null)];

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.LiveArena;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles, ["Wins"] = _wins, ["Losses"] = _losses };
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next check"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, decision.Why, decision.UntilUtc, counters, timers);
    }
}
