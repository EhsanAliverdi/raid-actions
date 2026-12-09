using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Clan Boss needs from the account: keys now, the best damage per difficulty, the highest Quick Battle difficulty.</summary>
public sealed record ClanBossAccount(double Keys, IReadOnlyDictionary<string, long> BestDamage, string? MaxQuick);

/// <summary>A difficulty's standing today, as the game shows it.</summary>
/// <param name="Damage">My damage on it today.</param>
/// <param name="KeysSpent">My keys on it today.</param>
/// <param name="TopChest">The damage of its top chest; null when it could not be read.</param>
public sealed record ClanStanding(long Damage, int KeysSpent, long? TopChest)
{
    public bool Full => TopChest is { } t && Damage > t;
}

/// <summary>What Clan Boss asks of the game (the live game: village → Battle → Clan Boss → Demon Lord → difficulty → team → Start).</summary>
public interface IClanBossGame
{
    Task<ClanBossAccount> ReadClanBossAsync(CancellationToken ct);

    /// <summary>One key spent on the difficulty with the team the game shows (Quick Battle when asked); a dry run shows Start only.</summary>
    Task<BattleOutcome> FightClanBossAsync(string difficulty, bool quick, bool dryRun, CancellationToken ct);

    /// <summary>No key left: the keys' "+" on the Clan Boss screen, the inbox's keys only (never gems); how many came.</summary>
    Task<int> RefillClanBossKeysAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);

    /// <summary>The difficulty's standing today (its list and chest list opened, nothing spent); null when it cannot be read.</summary>
    Task<ClanStanding?> ReadClanStandingAsync(string difficulty, CancellationToken ct) => Task.FromResult<ClanStanding?>(null);

    /// <summary>The Hydra's keys and best damage (the same alliance map).</summary>
    Task<ClanBossAccount> ReadHydraAsync(CancellationToken ct);

    /// <summary>One Hydra key spent on the difficulty with the team the game shows; a dry run shows Start only.</summary>
    Task<BattleOutcome> FightHydraAsync(string difficulty, bool dryRun, CancellationToken ct);

    /// <summary>The Chimera's keys and best damage.</summary>
    Task<ClanBossAccount> ReadChimeraAsync(CancellationToken ct);

    /// <summary>One Chimera key spent on the difficulty.</summary>
    Task<BattleOutcome> FightChimeraAsync(string difficulty, bool dryRun, CancellationToken ct);
}

/// <summary>
/// Hydra (Auto Play, plan/clan-boss.md): every Hydra key above the ones kept goes to one difficulty (the setting, else the best damage
/// so far); off unless switched on. Keys come weekly, so it checks again every half hour; a turn is one battle.
/// </summary>
public sealed class HydraActivity(IClanBossGame game) : IActivity
{
    public const string AreaId = "hydra";
    public string Id => AreaId;
    public string Name => "Hydra";

    private static readonly TimeSpan Recheck = TimeSpan.FromMinutes(30);
    private ClanBossAccount? _account;
    private DateTime _readAt = DateTime.MinValue;
    private bool _dryShown;
    private int _battles;
    private string _last = "";

    public bool IsEnabled(AutoplaySettings settings) => settings.Hydra.Enabled;

    private bool HasKey(PlayContext ctx) => _account is { } a && Math.Floor(a.Keys) >= 1 + Math.Max(0, ctx.Settings.Hydra.KeepKeys);

    /// <summary>A battle that could not start (no team saved, ...): not tried again before this (2026-10-31: it looped and held the areas after it).</summary>
    private DateTime _retryAt = DateTime.MinValue;

    public Decision Decide(PlayContext ctx)
    {
        if (_dryShown) return Decision.Off("shown in this dry run");
        if (ctx.Utc < _retryAt) return Decision.Wait(_retryAt, _last.Length > 0 ? _last : "could not start: tried again later");
        if (_account is null || ctx.Utc - _readAt >= Recheck) return Decision.Now("reading the keys");
        if (HasKey(ctx)) return Decision.Now($"{Math.Floor(_account.Keys)} key(s): {HydraRules.Pick(ctx.Settings.Hydra, _account.BestDamage)}");
        return Decision.Wait(_readAt + Recheck, $"no key to spend ({_account.Keys:0.##}, keeping {ctx.Settings.Hydra.KeepKeys})");
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        _account = await game.ReadHydraAsync(ct);
        _readAt = ctx.Utc;
        if (!HasKey(ctx))
        {
            // Keys come with the reset: no point looking again before it, even after a restart.
            ctx.Hold(AreaId, ClanBossRules.NextReset(ctx.Utc), $"no key to spend ({_account.Keys:0.##}): next look after the reset");
            return "";
        }
        var difficulty = HydraRules.Pick(ctx.Settings.Hydra, _account.BestDamage);
        await ctx.ThinkAsync(ct);
        var outcome = await game.FightHydraAsync(difficulty, ctx.DryRun, ct);
        if (outcome.Result is BattleResult.NotStarted)
        {
            _dryShown = ctx.DryRun;
            ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{difficulty}: {outcome.Text}");
            _retryAt = ctx.Utc + TimeSpan.FromHours(6);
            // No team could be set (2026-11-02: every champion dead for this rotation): not again before the reset, even after a restart.
            if (!ctx.DryRun) ctx.Hold(AreaId, ClanBossRules.NextReset(ctx.Utc), $"{difficulty}: {outcome.Text}; tried again after the reset");
            _last = $"{difficulty}: {outcome.Text}";
            return "";
        }
        _battles++;
        _last = $"{difficulty}: {outcome.Text}";
        ctx.Event(AreaId, "battle", _last);
        _account = await game.ReadHydraAsync(ct);
        _readAt = ctx.Utc;
        return _last;
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        var keys = _account is { } a ? (int)Math.Floor(a.Keys) : (int?)null;
        return [DayItemKit.Fights(ctx, Id, "Keys", "Hydra", keys, keys == 0 ? "no key now" : null)];
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.Hydra;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles };
        if (_account is { } a) counters["Keys"] = (int)Math.Floor(a.Keys);
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next check"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, _last.Length > 0 ? $"{decision.Why} · last: {_last}" : decision.Why, decision.UntilUtc, counters, timers);
    }
}

/// <summary>The Chimera (Auto Play, plan/clan-boss.md): the Hydra's turn on its own keys and difficulties.</summary>
public sealed class ChimeraActivity(IClanBossGame game) : IActivity
{
    public const string AreaId = "chimera";
    public string Id => AreaId;
    public string Name => "Chimera";

    private static readonly TimeSpan Recheck = TimeSpan.FromMinutes(30);
    private ClanBossAccount? _account;
    private DateTime _readAt = DateTime.MinValue;
    private bool _dryShown;
    private int _battles;
    private string _last = "";

    public bool IsEnabled(AutoplaySettings settings) => settings.Chimera.Enabled;

    private bool HasKey(PlayContext ctx) => _account is { } a && Math.Floor(a.Keys) >= 1 + Math.Max(0, ctx.Settings.Chimera.KeepKeys);

    /// <summary>A battle that could not start (no team saved, ...): not tried again before this (2026-10-31: it looped and held the areas after it).</summary>
    private DateTime _retryAt = DateTime.MinValue;

    public Decision Decide(PlayContext ctx)
    {
        if (_dryShown) return Decision.Off("shown in this dry run");
        if (ctx.Utc < _retryAt) return Decision.Wait(_retryAt, _last.Length > 0 ? _last : "could not start: tried again later");
        if (_account is null || ctx.Utc - _readAt >= Recheck) return Decision.Now("reading the keys");
        if (HasKey(ctx)) return Decision.Now($"{Math.Floor(_account.Keys)} key(s): {ChimeraRules.Pick(ctx.Settings.Chimera, _account.BestDamage)}");
        return Decision.Wait(_readAt + Recheck, $"no key to spend ({_account.Keys:0.##}, keeping {ctx.Settings.Chimera.KeepKeys})");
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        _account = await game.ReadChimeraAsync(ct);
        _readAt = ctx.Utc;
        if (!HasKey(ctx))
        {
            // Keys come with the reset: no point looking again before it, even after a restart.
            ctx.Hold(AreaId, ClanBossRules.NextReset(ctx.Utc), $"no key to spend ({_account.Keys:0.##}): next look after the reset");
            return "";
        }
        var difficulty = ChimeraRules.Pick(ctx.Settings.Chimera, _account.BestDamage);
        await ctx.ThinkAsync(ct);
        var outcome = await game.FightChimeraAsync(difficulty, ctx.DryRun, ct);
        if (outcome.Result is BattleResult.NotStarted)
        {
            _dryShown = ctx.DryRun;
            ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{difficulty}: {outcome.Text}");
            _retryAt = ctx.Utc + TimeSpan.FromHours(6);
            // No team could be set (2026-11-02: every champion dead for this rotation): not again before the reset, even after a restart.
            if (!ctx.DryRun) ctx.Hold(AreaId, ClanBossRules.NextReset(ctx.Utc), $"{difficulty}: {outcome.Text}; tried again after the reset");
            _last = $"{difficulty}: {outcome.Text}";
            return "";
        }
        _battles++;
        _last = $"{difficulty}: {outcome.Text}";
        ctx.Event(AreaId, "battle", _last);
        _account = await game.ReadChimeraAsync(ct);
        _readAt = ctx.Utc;
        return _last;
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        var keys = _account is { } a ? (int)Math.Floor(a.Keys) : (int?)null;
        return [DayItemKit.Fights(ctx, Id, "Keys", "Chimera", keys, keys == 0 ? "no key now" : null)];
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.Chimera;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles };
        if (_account is { } a) counters["Keys"] = (int)Math.Floor(a.Keys);
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next check"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, _last.Length > 0 ? $"{decision.Why} · last: {_last}" : decision.Why, decision.UntilUtc, counters, timers);
    }
}

/// <summary>
/// Clan Boss (Auto Play, plan/clan-boss.md): every key above the ones kept goes to one difficulty (the setting, else the best damage so
/// far). Keys regenerate slowly, so it checks again every half hour; a turn is one battle.
/// </summary>
public sealed class ClanBossActivity(IClanBossGame game) : IActivity
{
    public const string AreaId = "clan-boss";
    /// <summary>Today's battles per difficulty (the key plan's counts), restored from today's events.</summary>
    private readonly Dictionary<string, int> _today = [];
    private readonly HashSet<string> _topChest = [];

    /// <summary>Each difficulty's top chest as last read, kept over restarts (2026-11-01: the read failed once, and the value was only in memory).</summary>
    private readonly Dictionary<string, long> _knownTop = [];
    /// <summary>Quick Battle's result is about the game's stored best damage (10 Dec: 34M from 35.5M stored, 96%): it surely passes when 90% of it reaches
    /// the top chest from today's damage.</summary>
    public const double QuickShare = 0.9;

    private bool QuickSurelyPasses(string difficulty, out string why)
    {
        var best = _account.BestDamage.FirstOrDefault(kv => ClanBossRules.Same(kv.Key, difficulty)).Value;
        if (!_knownTop.TryGetValue(difficulty, out var top)) { why = "the top chest is not read"; return false; }
        var need = top - _damageRead.GetValueOrDefault(difficulty);
        var sure = best * QuickShare;
        why = $"stored best {best:N0}, 90% {sure:N0} vs {need:N0} to the top chest";
        return best > 0 && sure > need;
    }

    /// <summary>My damage today per difficulty, from the last standing read (for the Quick Battle check).</summary>
    private readonly Dictionary<string, long> _damageRead = [];
    private DateOnly? _day;
    private DateOnly? _refillDay;
    private int _lockedSteps;

    private void NewDay(PlayContext ctx)
    {
        var d = ClanBossRules.Day(ctx.Utc);
        if (_day == d) return;
        if (_day is not null)
        {
            _today.Clear();
            _topChest.Clear();
        }
        _day = d;
    }
    public string Id => AreaId;
    public string Name => "Clan Boss";

    private static readonly TimeSpan Recheck = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan ResetWindow = TimeSpan.FromHours(4);
    private ClanBossAccount? _account;
    private DateTime _readAt = DateTime.MinValue;
    private DateTime _retryAt = DateTime.MinValue;
    private bool _dryShown;
    private int _battles;
    private string _last = "";

    public bool IsEnabled(AutoplaySettings settings) => settings.ClanBoss.Enabled;

    /// <summary>The Clan Boss settings with push applied (the hardest difficulty unlocked first).</summary>
    private static ClanBossSettings Cb(PlayContext ctx) => ClanBossRules.WithPush(ctx.Settings.ClanBoss, ctx.Settings.Push);

    public void Restore(IEnumerable<AutoplayEvent> events, DateTime utc)
    {
        var day = ClanBossRules.Day(utc);
        _day = day;
        foreach (var e in events.Where(e => e.Area == AreaId && e.Kind == "standing"))
            if (System.Text.RegularExpressions.Regex.Match(e.Text, @"^(\w+):.*top chest ([\d,]+)") is { Success: true } m)
                _knownTop[m.Groups[1].Value] = long.Parse(m.Groups[2].Value.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
        // Today's locked difficulties and the ones past their top chest, kept across the rotation's restarts (2026-11-12: four locked rows checked
        // again on every turn, 25 s each time).
        foreach (var e in events.Where(e => e.Area == AreaId && ClanBossRules.Day(e.Utc) == day
            && (e.Kind == "skip" && e.Text.Contains("is locked in the game", StringComparison.Ordinal) || e.Kind == "full")))
            if (ClanBossRules.Difficulties.FirstOrDefault(d => e.Text.StartsWith(d + ":", StringComparison.Ordinal)) is { } locked) _topChest.Add(locked);
        foreach (var e in events.Where(e => e.Area == AreaId && e.Kind == "battle" && ClanBossRules.Day(e.Utc) == day))
        {
            _battles++;
            var d = e.Text.Split(':', ' ')[0];
            _today[d] = _today.GetValueOrDefault(d) + 1;
        }
    }

    private bool HasKey(PlayContext ctx) => _account is { } a && Math.Floor(a.Keys) >= 1 + Math.Max(0, Cb(ctx).KeepKeys);

    public Decision Decide(PlayContext ctx)
    {
        NewDay(ctx);
        if (_dryShown) return Decision.Off("shown in this dry run");
        if (ctx.Utc < _retryAt) return Decision.Wait(_retryAt, "could not start: tried again later");
        if (_account is not null && ClanBossRules.Next(Cb(ctx), _account.BestDamage, _today, _topChest) is null)
            return Decision.Wait(ClanBossRules.NextReset(ctx.Utc), "the key plan is done for today");
        if (_account is null || ctx.Utc - _readAt >= Recheck) return Decision.Now("reading the keys");
        if (HasKey(ctx)) return Decision.Now($"{Math.Floor(_account.Keys)} key(s): {ClanBossRules.Next(Cb(ctx), _account.BestDamage, _today, _topChest)}");
        return Decision.Wait(_readAt + Recheck, $"no key to spend ({_account.Keys:0.##}, keeping {Cb(ctx).KeepKeys})");
    }

    public Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        _lockedSteps = 0;
        return Turn(ctx, ct);
    }

    private async Task<string> Turn(PlayContext ctx, CancellationToken ct)
    {
        _account = await game.ReadClanBossAsync(ct);
        _readAt = ctx.Utc;
        NewDay(ctx);
        // No key while the day's plan still wants one: the inbox's keys (once a day; the switch on the Auto Play page).
        if (!HasKey(ctx) && _refillDay != ClanBossRules.Day(ctx.Utc) && ClanBossRules.Next(Cb(ctx), _account.BestDamage, _today, _topChest) is not null)
        {
            _refillDay = ClanBossRules.Day(ctx.Utc);
            if (await game.RefillClanBossKeysAsync(ctx.DryRun, ct) is > 0 and var got)
            {
                ctx.Event(AreaId, "keys", $"took {got} Clan Boss key(s) from the inbox");
                _account = await game.ReadClanBossAsync(ct);
            }
        }
        if (!HasKey(ctx)) return "";
        var s = Cb(ctx);
        // The boss's real reset moves (Ehsan 2026-11-02): in the hours before the usual one, the game saying the first row has no key today is the new boss.
        if (ClanBossRules.NextReset(ctx.Utc) - ctx.Utc <= ResetWindow && s.Plan.FirstOrDefault()?.Difficulty is { } first && _today.GetValueOrDefault(first) > 0
            && await game.ReadClanStandingAsync(first, ct) is { KeysSpent: 0, Damage: 0 })
        {
            _today.Clear();
            _topChest.Clear();
            ctx.Event(AreaId, "reset", "the Clan Boss has reset: a new day of keys");
        }
        // The game's own numbers before any key (Ehsan 2026-11-01: a key past the top chest is a key thrown away): its keys spent replace the bot's
        // count, and a difficulty past its top chest gets no more. The plan's next row is then looked at in the same visit (Ehsan 2026-11-05: "why did you
        // go to clan boss and not play it": Brutal was past its top chest, the turn ended there, and a restart forgot it, so Nightmare never came).
        string? difficulty = null;
        for (var row = 0; row <= s.Plan.Count; row++)
        {
            if (ClanBossRules.Next(s, _account.BestDamage, _today, _topChest) is not { } nextRow) return "";
            difficulty = nextRow;
            if (await game.ReadClanStandingAsync(difficulty, ct) is { } read)
            {
                if (read.TopChest is { } topRead) _knownTop[difficulty] = topRead;
                var standing = _knownTop.TryGetValue(difficulty, out var known) ? read with { TopChest = known } : read;
                _damageRead[difficulty] = standing.Damage;
                _today[difficulty] = Math.Max(_today.GetValueOrDefault(difficulty), standing.KeysSpent);
                ctx.Event(AreaId, "standing", $"{difficulty}: {standing.Damage:N0} damage today, top chest {standing.TopChest?.ToString("N0") ?? "not read"}, {standing.KeysSpent} key(s)");
                if (standing.Full)
                {
                    _topChest.Add(difficulty);
                    ctx.Event(AreaId, "full", $"{difficulty}: past its top chest, no more keys there today");
                    continue;
                }
                // No cap and no top chest to stop at: a key already spent there is enough (2026-11-01: the read can fail; a key past the top is thrown away).
                if (standing is { TopChest: null, KeysSpent: > 0 } && s.Plan.FirstOrDefault(r => ClanBossRules.Same(r.Difficulty, difficulty))?.KeysPerDay is null)
                {
                    _topChest.Add(difficulty);
                    ctx.Event(AreaId, "full", $"{difficulty}: top chest not read, no more keys there today");
                    continue;
                }
                if (ClanBossRules.Next(s, _account.BestDamage, _today, _topChest) != difficulty) return "";
            }
            break;
        }
        if (difficulty is null || _topChest.Contains(difficulty)) return "";
        // Quick Battle only when one key of it surely clears the top chest (owner 2026-12-10: "always untick quick battle unless we are sure we will pass one
        // key"); else the box is unticked and the key is a real fight.
        var quick = ClanBossRules.Quick(s, difficulty, _account.MaxQuick);
        if (quick && !QuickSurelyPasses(difficulty, out var quickWhy))
        {
            quick = false;
            ctx.Event(AreaId, "quick", $"{difficulty}: a real fight, not Quick Battle: {quickWhy}");
        }
        await ctx.ThinkAsync(ct);
        var keys = Math.Floor(_account.Keys);
        BattleOutcome outcome;
        try { outcome = await game.FightClanBossAsync(difficulty, quick, ctx.DryRun, ct); }
        catch (PlayStopException e) when (!ctx.DryRun)
        {
            // Something went wrong after Start can still have spent the key (2026-11-01: a result screen the bot did not know, the key went
            // uncounted and Brutal got a second one). Counted when the key is gone, and when the keys cannot be read: a row may under-spend, never over-spend.
            ClanBossAccount? now = null;
            try { now = await game.ReadClanBossAsync(ct); }
            catch (PlayStopException) { }
            if (now is null || Math.Floor(now.Keys) < keys)
            {
                _battles++;
                _today[difficulty] = _today.GetValueOrDefault(difficulty) + 1;
                ctx.Event(AreaId, "battle", $"{difficulty}: the key is gone, the battle's end was not read: {e.Message}");
            }
            if (now is not null) _account = now;
            throw;
        }
        if (outcome.Result is BattleResult.NotStarted)
        {
            _dryShown = ctx.DryRun;
            ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{difficulty}: {outcome.Text}");
            // A difficulty the account has not unlocked: done for today, and the plan's next row is played on the next turn (2026-11-11: the referral
            // accounts never fought, every turn stopped at a locked Brutal).
            if (!ctx.DryRun && outcome.Text.Contains("locked", StringComparison.Ordinal))
            {
                _topChest.Add(difficulty);
                // The next row in the same visit (the list is open; 2026-11-12: with push each locked difficulty cost a turn of its own).
                return ++_lockedSteps <= ClanBossRules.Difficulties.Count ? await Turn(ctx, ct) : "";
            }
            _retryAt = ctx.Utc + TimeSpan.FromHours(1); // not at once: it would hold the areas after it
            return "";
        }
        _battles++;
        _today[difficulty] = _today.GetValueOrDefault(difficulty) + 1;
        _last = $"{difficulty}{(quick ? " (Quick Battle)" : "")}: {outcome.Text}";
        ctx.Event(AreaId, "battle", _last);
        _account = await game.ReadClanBossAsync(ct);
        _readAt = ctx.Utc;
        return _last;
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        var keys = _account is { } a ? (int)Math.Floor(a.Keys) : (int?)null;
        return [DayItemKit.Fights(ctx, Id, "Keys", "Clan Boss", keys, keys == 0 ? "no key now" : null)];
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = Cb(ctx);
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles };
        if (_account is { } a) counters["Keys"] = (int)Math.Floor(a.Keys);
        foreach (var (d, n) in _today) counters[$"{d} today"] = n;
        foreach (var d in _topChest) counters[$"{d} top chest"] = 1;
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next check"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, _last.Length > 0 ? $"{decision.Why} · last: {_last}" : decision.Why, decision.UntilUtc, counters, timers);
    }
}
