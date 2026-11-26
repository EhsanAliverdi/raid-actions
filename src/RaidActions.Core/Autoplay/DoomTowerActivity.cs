using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>The Doom Tower map as the game shows it: its floors, rooms and bosses, and the keys.</summary>
public sealed record DoomTowerMap(IReadOnlyList<DtStage> Stages, double Gold, double Silver);

/// <summary>What Doom Tower asks of the game (the live game: village → Battle → Doom Tower → the map → a floor → team → Start).</summary>
public interface IDoomTowerGame : IGearDropGame
{
    /// <summary>The map opened (or kept open) and read, with the keys from the account.</summary>
    Task<DoomTowerMap> ReadDoomTowerAsync(CancellationToken ct);

    /// <summary>One battle of the stage with the team the game shows there; a dry run shows Start only.</summary>
    /// <param name="superRaid">Super Raid (x2) wanted on a beaten boss: set on the team screen when the game offers it; the outcome's text carries
    /// ", normal run" when it was not set.</param>
    Task<BattleOutcome> FightDoomTowerAsync(DtStage stage, bool dryRun, CancellationToken ct, bool superRaid = false);

    /// <summary>
    /// The same stage again from the result screen the last battle left open (Replay; Ehsan 2026-11-20: "why are you going back to the village between
    /// boss floor 30 farms"), Super Raid as asked. Null when no result screen is open or Replay is not offered: the stage is then played the long way.
    /// </summary>
    Task<BattleOutcome?> ReplayDoomTowerAsync(DtStage stage, bool superRaid, CancellationToken ct);

    /// <summary>The result screen a battle left open for Replay closed (before anything else is done in the game).</summary>
    Task LeaveDoomTowerResultAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>One floor of the Normal or Hard tower, the one the game offers (its gold banner); a boss floor takes a gold key for a win.</summary>
    Task<BattleOutcome> ClimbDoomTowerAsync(bool hard, bool dryRun, CancellationToken ct);
}

/// <summary>
/// Doom Tower (Auto Play, plan/doom-tower.md): silver keys on the secret rooms, gold keys on the highest boss beaten
/// (<see cref="DoomTowerRules.Pick"/>), a free floor when climbing is on; a quest asking for silver keys takes the kept ones too. Keys
/// regenerate slowly, so it checks again every hour; a turn is one battle.
/// </summary>
public sealed class DoomTowerActivity(IDoomTowerGame game) : IActivity
{
    public const string AreaId = "doom-tower";
    public string Id => AreaId;
    public string Name => "Doom Tower";

    private static readonly TimeSpan Recheck = TimeSpan.FromHours(1);
    private DoomTowerMap? _map;
    private DateTime _readAt = DateTime.MinValue;
    private readonly HashSet<int> _skip = [];
    private int _battles, _wins, _losses;
    private string _last = "";

    /// <summary>The stage the next battle repeats from the result screen, and whether with Super Raid (set after a win while the keys cover it).</summary>
    private (DtStage Stage, bool Super)? _replay;

    /// <summary>Super Raid's multiplier on a boss floor (the team screen's box: x2).</summary>
    public const int SuperRaidMultiplier = 2;

    /// <summary>Silver keys the settings let a battle use now (the kept ones stay unless a quest asks for silver).</summary>
    private int SpendableSilver(PlayContext ctx) => _map is null ? 0 : (int)Math.Floor(_map.Silver) - (SilverQuest(ctx) ? 0 : Math.Max(0, ctx.Settings.DoomTower.KeepSilver));

    /// <summary>Super Raid for a silver-key stage when the keys cover two battles' worth (<see cref="CryptKeyPlan.MayReplay"/>).</summary>
    private bool SuperFor(PlayContext ctx, DtStage stage) => DoomTowerRules.KeyOf(stage) == DoomTowerRules.Silver && CryptKeyPlan.MayReplay(SpendableSilver(ctx), DoomTowerRules.Cost(stage), SuperRaidMultiplier);

    /// <summary>A Doom Tower team set to "the bot picks" (the area's, or one of its difficulty/kind teams): a loss tries the next team.</summary>
    private static bool BotChooses(PlayContext ctx) => ctx.Settings.Teams.Where(kv => kv.Key == AreaId || kv.Key.StartsWith(AreaId + ":", StringComparison.Ordinal))
        .Any(kv => kv.Value.Default is { Mode: TeamMode.BotChooses });

    public bool IsEnabled(AutoplaySettings settings) => settings.DoomTower.Enabled;

    private static bool SilverQuest(PlayContext ctx) => ctx.QuestLeft(QuestNeedKind.DoomTower) > 0;

    private (DtStage? Stage, string Why) Pick(PlayContext ctx)
    {
        if (_map is null) return (null, "not read");
        // Silver keys only when the climb cannot use gold now (Ehsan 2026-11-26: "silver keys should only be used when the gold keys are finished or the
        // account cannot progress with new levels"; BlackLord65 farmed floor 60 with silver while the floor 70 climb waited): a gold key and a Normal
        // climb that is due (not lost today, the tower not finished) keep the silver for later; a quest asking for silver still takes it.
        var climbOpen = !SilverQuest(ctx) && NormalDue(ctx) && ctx.Utc - _normalFinished >= TimeSpan.FromDays(7);
        var stages = _map.Stages.Where(s => !_skip.Contains(s.Id) && ctx.Held($"{AreaId}:stage:{s.Id}") is null
            && !(climbOpen && DoomTowerRules.KeyOf(s) == DoomTowerRules.Silver)).ToList();
        var pick = DoomTowerRules.Pick(stages, _map.Gold, _map.Silver, ctx.Settings.DoomTower, SilverQuest(ctx));
        return pick.Stage is null && climbOpen && _map.Stages.Any(s => DoomTowerRules.KeyOf(s) == DoomTowerRules.Silver)
            ? (null, "silver keys kept: the Normal climb can still use gold keys")
            : pick;
    }

    private sealed record Saved(DoomTowerMap? Map, DateTime ReadAt, List<int> Skip, DateTime ClimbAfter, DateTime NormalAfter = default, DateTime NormalFinished = default);

    // Kept for the next bot on the account (a rotation's restart): the map is not opened again before its hour.
    public string? SaveState() => _map is null ? null : System.Text.Json.JsonSerializer.Serialize(new Saved(_map, _readAt, [.. _skip], _climbAfter, _normalAfter, _normalFinished), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { Map: not null } s) return;
        (_map, _readAt, _climbAfter, _normalAfter, _normalFinished) = (s.Map, s.ReadAt, s.ClimbAfter, s.NormalAfter, s.NormalFinished);
        _skip.UnionWith(s.Skip);
    }

    public Decision Decide(PlayContext ctx)
    {
        // No key the settings let it use, seen from the village: the tower is not opened at all (Ehsan 2026-11-10: "you went to doom tower while there is
        // no key there"). Floors and bosses take gold keys, secret rooms silver.
        if (NoKeys(ctx) is { } none) return Decision.Wait(ctx.Utc + Recheck, none);
        if (_map is null || ctx.Utc - _readAt >= Recheck) return Decision.Now("reading the Doom Tower");
        var (stage, why) = Pick(ctx);
        if (stage is null && NormalDue(ctx)) return Decision.Now("climbing the Normal tower");
        if (stage is null && ClimbDue(ctx)) return Decision.Now("climbing the Hard tower");
        return stage is not null ? Decision.Now(why) : Decision.Wait(_readAt + Recheck, why);
    }

    /// <summary>Climbing rests after a loss until tomorrow: the next floor is too strong for now, and a loss must not repeat all day.</summary>
    private DateTime _climbAfter = DateTime.MinValue;

    private const string ClimbKey = AreaId + ":climb";

    /// <summary>When the Normal tower was last found finished (no floor left to play): Hard is climbed only after (Ehsan 2026-11-13: "finish Normal first,
    /// then Hard"); a tower's rotation starts Normal over, so "finished" counts for a week.</summary>
    private DateTime _normalFinished;

    private bool ClimbDue(PlayContext ctx) => ctx.Settings.DoomTower.Climb && ctx.Utc >= _climbAfter && ctx.Held(ClimbKey) is null && GoldFree(ctx)
        && ctx.Utc - _normalFinished < TimeSpan.FromDays(7);

    /// <summary>
    /// The Normal tower's free floors (Ehsan 2026-11-10: "on main account yesterday you did not play doomtower normal"; a new tower left BlackLord65 with
    /// nothing beaten, so its 15 silver and 10 gold keys had nothing to go on): climbed whenever Doom Tower is on, before Hard. A floor costs nothing (a boss
    /// floor a gold key, for a win only). No floor to play rests it 12 hours (the tower done, or the banner not seen); a loss a day.
    /// </summary>
    private DateTime _normalAfter = DateTime.MinValue;

    private const string NormalKey = AreaId + ":climb-normal";

    private bool NormalDue(PlayContext ctx) => ctx.Utc >= _normalAfter && ctx.Held(NormalKey) is null && GoldFree(ctx);

    /// <summary>The gold keys' cap (the map shows 10/10): at it they stop regenerating.</summary>
    public const double GoldCap = 10;

    /// <summary>
    /// Gold keys at their cap with the Normal climb due: the tower goes first (2026-11-26 live, BlackLord65: 10/10 gold keys unused for days while the floor 60
    /// Scarab King, forecast 100%, waited behind other areas for two 90-minute turns; gold keys only open the floors above it).
    /// </summary>
    /// <summary>The same climb ahead of the areas that are only full (2026-11-26 07:08 live: Energy at its cap took BlackLord65's turn with a surplus Campaign
    /// farm while the climb waited; the owner asked for the climb).</summary>
    public bool Urgent(PlayContext ctx) => Full(ctx);

    public bool Full(PlayContext ctx)
    {
        var gold = _mapFresh ? _map?.Gold : ctx.Resource(DoomTowerRules.Gold) ?? _map?.Gold;
        // Any gold key to spend (Ehsan 2026-11-26: "the bot should start climbing the normal level, we got 9 more keys"): the climb is one start, then the game's
        // auto-climb plays in the background, so it never holds other areas long; NormalDue is false after a loss (a day) or with the tower finished.
        return gold is { } g && g >= 1 && ctx.Settings.DoomTower.UseGold && (NormalDue(ctx) || _bossNow);
    }

    /// <summary>A gold key above the kept ones (a floor takes one; Ehsan 2026-11-10: with none left, Start on a floor does nothing). Unknown counts as free.</summary>
    private bool GoldFree(PlayContext ctx)
    {
        var s = ctx.Settings.DoomTower;
        var gold = _mapFresh ? _map?.Gold : ctx.Resource(DoomTowerRules.Gold) ?? _map?.Gold;
        return gold is null || s.UseGold && gold.Value - s.KeepGold >= 1;
    }

    /// <summary>Why the tower has nothing to do with the keys the account has now (from the last resources read); null when a key can be used or none was read.</summary>
    private static string? NoKeys(PlayContext ctx)
    {
        var s = ctx.Settings.DoomTower;
        if (ctx.Resource(DoomTowerRules.Gold) is not { } gold || ctx.Resource(DoomTowerRules.Silver) is not { } silver) return null;
        var goldOk = s.UseGold && gold - s.KeepGold >= 1;
        var silverOk = (s.UseSilver || SilverQuest(ctx)) && silver - (SilverQuest(ctx) ? 0 : s.KeepSilver) >= 1;
        return goldOk || silverOk ? null : $"no key to use (gold {gold:0}, silver {silver:0}): the tower is not opened until one comes";
    }

    /// <summary>How long a climb rests after the team was refused.</summary>
    public static readonly TimeSpan RefusedRest = TimeSpan.FromMinutes(15);

    /// <summary>The outcome text while the boss floor's team search runs beside the bot (bot round 3): the climb is tried again in <see cref="SimPendingRest"/>.</summary>
    public const string StageUnknownText = "auto-climb not started without a forecast";
    public const string SimPending = "team search running in the background";
    public static readonly TimeSpan SimPendingRest = TimeSpan.FromMinutes(3);

    private async Task<string> Climb(PlayContext ctx, bool hard, CancellationToken ct)
    {
        var tower = hard ? "Hard" : "Normal";
        var key = hard ? ClimbKey : NormalKey;
        void Rest(DateTime until, string why)
        {
            // A dry run rests nothing (2026-11-13: a dry run's "Start shown" rested the Normal climb for 12 hours).
            if (ctx.DryRun) return;
            if (hard) _climbAfter = until; else _normalAfter = until;
            ctx.Hold(key, until, why);
        }
        await ctx.ThinkAsync(ct);
        var outcome = await game.ClimbDoomTowerAsync(hard, ctx.DryRun, ct);
        if (outcome.Result is BattleResult.NotStarted or BattleResult.Retry)
        {
            if (!hard && outcome.Text.Contains("no gold floor", StringComparison.Ordinal)) _normalFinished = ctx.Utc;
            // A refused team (a champion of it busy or missing; 2026-11-20 Kael: floor 1's team could not be set and the tower rested 12 hours with 15 silver and
            // 10 gold keys unused) is tried again in 15 minutes, not after hours: the team is chosen again then.
            var refused = outcome.Text.Contains("refused here", StringComparison.Ordinal);
            var searching = outcome.Text.Contains(SimPending, StringComparison.Ordinal);
            var unknown = outcome.Text.Contains(StageUnknownText, StringComparison.Ordinal);
            // Bot round 36: a plain floor the engine forecasts at 50% or less (or a boss floor) is held until the reset, with the reason.
            var notWin = outcome.Text.Contains(DoomTowerRoles.NotWinText, StringComparison.Ordinal);
            Rest(notWin ? ClanBossRules.NextReset(ctx.Utc) : ctx.Utc + (searching ? SimPendingRest : refused || unknown ? RefusedRest : TimeSpan.FromHours(hard ? 6 : 12)), $"{tower} tower: {outcome.Text}");
            ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{tower} tower: {outcome.Text}");
            return "";
        }
        if (outcome.Text.StartsWith(AutoClimbStarted, StringComparison.Ordinal))
        {
            // The game climbs in the background (Ehsan 2026-11-23): the engine holds every battle area while it runs and collects its report at the end;
            // no gear step now (it would leave the tower mid-climb). The next climb comes after the run (a boss floor where it stopped: one battle).
            _last = $"{tower} tower: {outcome.Text}{outcome.TeamTag}";
            ctx.Event(AreaId, "auto-climb", _last);
            Rest(ctx.Utc + TimeSpan.FromMinutes(10), $"{tower} tower: the game's auto-climb is running");
            _readAt = DateTime.MinValue;
            return $"{tower} tower: {AutoClimbStarted}";
        }
        _battles++;
        if (outcome.Result == BattleResult.Victory) _wins++;
        else
        {
            _losses++;
            // The same team would lose again (Ehsan 2026-11-03: "it tries with exactly the same champions and loses on wave one"); when the bot
            // chooses the team (Teams card), the next team is tried soon instead (a loss costs no key: Ehsan 2026-11-12).
            if (BotChooses(ctx)) Rest(ctx.Utc + TimeSpan.FromMinutes(2), $"the {tower} floor was lost: the next team in a moment");
            else Rest(ctx.Utc + TimeSpan.FromDays(1), $"the {tower} floor was lost: tried again in a day");
        }
        _last = $"{outcome.Result} {tower} tower floor. {outcome.Text}{outcome.TeamTag}";
        ctx.Event(AreaId, "battle", _last);
        if (outcome.Result == BattleResult.Victory) await game.GearAfterAsync(ctx, AreaId, AreaId, ct);
        _readAt = DateTime.MinValue;
        return $"{outcome.Result}: {tower} tower floor";
    }

    /// <summary>A floor climb handed to the game's auto-climb: the outcome's text starts with this.</summary>
    public const string AutoClimbStarted = "auto-climb started";

    /// <summary>
    /// The game's auto-climb ended (the engine reads it at a turn start; Ehsan 2026-11-23: "it tries every new level and it stops when it loses", the result window
    /// shows e.g. 2/2): its floors count as battles, and a lost floor rests that tower's climb for a day, as a lost floor does when the bot does not choose the
    /// team (the team tries only see normal battles, so the next team is not known to be different).
    /// </summary>
    /// <summary>Bot round 33: a plain-floor auto-climb ended without a loss, so the boss floor it stopped at is fought at once (the area goes first with a gold key), not at the next rotation.</summary>
    private bool _bossNow;

    public void AutoClimbEnded(PlayContext ctx, BackgroundBattleInfo b)
    {
        var hard = DoomTowerRules.HardOf(b.StageId > 0 ? b.StageId : b.FirstStageId);
        var tower = hard ? "Hard" : "Normal";
        var lost = Math.Max(0, b.Completed - b.Won);
        _battles += b.Completed;
        _wins += b.Won;
        _losses += lost;
        var floor = b.StageId > 0 ? b.StageId % 1000 : 0;
        _last = $"{tower} tower auto-climb ended: {b.Won} of {b.Completed} floor(s) won" + (lost > 0 && floor > 0 ? $", lost at floor {floor}" : "");
        ctx.Event(AreaId, "auto-climb", _last);
        _readAt = DateTime.MinValue;
        if (lost == 0) { _bossNow = !ctx.DryRun; return; }
        var until = ctx.Utc + TimeSpan.FromDays(1);
        if (hard) _climbAfter = until; else _normalAfter = until;
        ctx.Hold(hard ? ClimbKey : NormalKey, until, $"the {tower} auto-climb lost at floor {floor}: tried again in a day");
    }

    /// <summary>Battles chained in one visit at most (a safety stop; the keys end the chain first).</summary>
    public const int MaxChain = 40;

    /// <summary>The map was read in this turn, so its key counts are newer than the resources the turn started with.</summary>
    private bool _mapFresh;

    /// <summary>
    /// A visit chains battles while keys remain (Ehsan 2026-11-20: one battle per visit left BlackLord65 with 5 silver and 10 gold keys): after a win the
    /// tower is read again (keys, map) and the next floor, boss or room is played, up to the kept keys; a loss, a skip or a dry run ends the visit.
    /// </summary>
    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var results = new List<string>();
        _replay = null;
        _bossNow = false;
        for (var i = 0; i < MaxChain; i++)
        {
            ctx.Report("Doom Tower: climbing", Pick(ctx).Why ?? "keys to spend", i + 1, MaxChain, i == 0 ? "reading the map, then fighting" : "next floor from the result screen");
            var r = await RunOnceAsync(ctx, i == 0, ct);
            if (r.Length > 0) results.Add(r);
            if (ctx.DryRun || !r.StartsWith("Victory", StringComparison.Ordinal) || ct.IsCancellationRequested) break;
        }
        _mapFresh = false;
        _replay = null;
        await game.LeaveDoomTowerResultAsync(CancellationToken.None);
        return results.Count > 1 ? $"{string.Join("; ", results)} ({results.Count} battles in a row)" : results.FirstOrDefault() ?? "";
    }

    private async Task<string> RunOnceAsync(PlayContext ctx, bool first, CancellationToken ct)
    {
        if (first) await game.GearAfterAsync(ctx, AreaId, null, ct);
        // The result screen of a won boss still open and the keys covering another battle of it: Replay, no trip to the village and the map.
        if (_replay is { } rp && !ctx.DryRun && _map is not null)
        {
            _replay = null;
            await ctx.ThinkAsync(ct);
            if (await game.ReplayDoomTowerAsync(rp.Stage, rp.Super, ct) is { } again) return await Finish(ctx, rp.Stage, again, rp.Super, ct);
        }
        _replay = null;
        _map = await game.ReadDoomTowerAsync(ct);
        _mapFresh = true;
        _readAt = ctx.Utc;
        var (stage, why) = Pick(ctx);
        if (stage is null) return NormalDue(ctx) ? await Climb(ctx, false, ct) : ClimbDue(ctx) ? await Climb(ctx, true, ct) : "";
        await ctx.ThinkAsync(ct);
        var super = SuperFor(ctx, stage);
        var outcome = await game.FightDoomTowerAsync(stage, ctx.DryRun, ct, super);
        return await Finish(ctx, stage, outcome, super, ct);
    }

    private async Task<string> Finish(PlayContext ctx, DtStage stage, BattleOutcome outcome, bool super, CancellationToken ct)
    {
        var name = DoomTowerRules.Name(stage);
        if (outcome.Result is BattleResult.NotStarted or BattleResult.Retry)
        {
            // Not found on the map (a window over it, the map moved): held for a few hours, not skipped for good (2026-11-17: a dry run's misses left
            // floors 30 and 20 skipped, and BlackLord65's silver keys went to floor 10). A dry run holds nothing.
            if (outcome.Text.Contains("not found on the", StringComparison.Ordinal))
            {
                if (!ctx.DryRun) ctx.Hold($"{AreaId}:stage:{stage.Id}", ctx.Utc + TimeSpan.FromHours(4), $"{name}: {outcome.Text}; looked for again in 4 hours");
            }
            else _skip.Add(stage.Id);
            ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{name}: {outcome.Text}");
            return "";
        }
        _battles++;
        if (outcome.Result == BattleResult.Victory) _wins++;
        else if (outcome.Result == BattleResult.Defeat) _losses++;
        if (outcome.Result != BattleResult.Victory && game.TakeStall() is { } stuck)
        {
            _skip.Add(stage.Id);
            ctx.Hold($"{AreaId}:stage:{stage.Id}", ClanBossRules.NextReset(ctx.Utc), $"{name}: the battle made no progress and was ended ({stuck}): held until the reset");
        }
        // A lost room or boss is not tried again today (the planner only picks beaten ones, so a loss means the team is not set).
        if (outcome.Result == BattleResult.Defeat && !BotChooses(ctx))
        {
            _skip.Add(stage.Id);
            ctx.Hold($"{AreaId}:stage:{stage.Id}", ClanBossRules.NextReset(ctx.Utc), $"{name} was lost");
        }
        var asSuper = super && !outcome.Text.Contains(", normal run", StringComparison.Ordinal);
        var spent = DoomTowerRules.Cost(stage) * (asSuper ? SuperRaidMultiplier : 1);
        if (DoomTowerRules.KeyOf(stage) == DoomTowerRules.Silver)
        {
            ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(n => n.Kind == QuestNeedKind.DoomTower ? n with { Remaining = n.Remaining - spent } : n).Where(n => n.Remaining > 0)];
            if (_map is not null) _map = _map with { Silver = _map.Silver - spent };
        }
        _last = $"{outcome.Result} {name}{(asSuper ? $" (Super Raid x{SuperRaidMultiplier})" : "")}. {outcome.Text}{outcome.TeamTag}";
        ctx.Event(AreaId, "battle", _last);
        // Another battle of the same silver stage while the keys cover it (the planner's pick unchanged): Replay from this result screen, and the
        // gear check waits for the chain's end (it would leave the screen).
        _replay = null;
        if (outcome.Result == BattleResult.Victory && !ctx.DryRun && DoomTowerRules.KeyOf(stage) == DoomTowerRules.Silver && Pick(ctx).Stage?.Id == stage.Id)
            _replay = (stage, SuperFor(ctx, stage));
        else
        {
            await game.LeaveDoomTowerResultAsync(ct);
            if (outcome.Result == BattleResult.Victory) await game.GearAfterAsync(ctx, AreaId, AreaId, ct);
        }
        _readAt = DateTime.MinValue; // keys and the map changed: read again next turn
        return $"{outcome.Result}: {name}";
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx) => [DayItemKit.Fights(ctx, Id, "Keys", "Doom Tower", RunsLeft(ctx, out var why), why)];

    /// <summary>
    /// The runs the keys still pay for (bot round 27; was the number of keys: a Super Raid run on a silver stage costs two battles' keys, so 10 keys are 5 runs).
    /// The next floor decides the key kind and the price; null: the map is not read yet; 0: no floor can be played now (<paramref name="why"/>).
    /// </summary>
    public int? RunsLeft(PlayContext ctx, out string? why)
    {
        why = null;
        if (_map is null) return null;
        if (Math.Floor(_map.Silver) + Math.Floor(_map.Gold) < 1) { why = "no key now"; return 0; }
        if (Pick(ctx).Stage is not { } stage) { why = "no floor to play with these keys now"; return 0; }
        var silver = DoomTowerRules.KeyOf(stage) == DoomTowerRules.Silver;
        var keys = silver ? SpendableSilver(ctx) : (int)Math.Floor(_map.Gold);
        var per = Math.Max(1, DoomTowerRules.Cost(stage) * (SuperFor(ctx, stage) ? SuperRaidMultiplier : 1));
        return Math.Max(1, keys / per);
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.DoomTower;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles, ["Wins"] = _wins, ["Losses"] = _losses };
        if (_map is { } m) { counters["Silver keys"] = (int)Math.Floor(m.Silver); counters["Gold keys"] = (int)Math.Floor(m.Gold); }
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next check"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, _last.Length > 0 ? $"{decision.Why} · last: {_last}" : decision.Why, decision.UntilUtc, counters, timers);
    }
}
