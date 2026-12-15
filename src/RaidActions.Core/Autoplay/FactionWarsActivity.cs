using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Faction Wars asks of the game (the live game: a fresh account read, Manage team's gear commands, the crypt screens).</summary>
public interface IFactionWarsGame : IGearDropGame
{
    /// <summary>Today's plan from a fresh account read (<see cref="FactionWarsPlanner"/>): open crypts with keys, teams, who to strip.</summary>
    Task<FactionWarsDay> PlanDayAsync(CancellationToken ct);

    /// <summary>Gears the crypt's team (Prepare, unequipped gear; vault members taken out first). Returns what was done.</summary>
    Task<string> GearTeamAsync(CryptPlan crypt, bool dryRun, CancellationToken ct);

    /// <summary>Takes all gear off these champions and leaves them in the Reserve Vault (remove-gear --then reserve).</summary>
    Task<string> RemoveGearAsync(IReadOnlyList<int> ids, bool dryRun, CancellationToken ct);

    /// <summary>One battle of <paramref name="stage"/> in the crypt with the crypt's team (checked on the team screen); a dry run shows Start.</summary>
    Task<BattleOutcome> FightCryptAsync(CryptPlan crypt, int stage, bool dryRun, CancellationToken ct, bool superRaid = false);

    /// <summary>
    /// Bot round 33: Replay from the crypt's result screen, which the last won battle left open: the same stage, team and Super Raid, no trip home. Null (the result left, the
    /// long way taken) when the screen is gone, Replay is missing, or the stage or Super Raid would change.
    /// </summary>
    Task<BattleOutcome?> ReplayCryptAsync(CryptPlan crypt, int stage, bool superRaid, CancellationToken ct) => Task.FromResult<BattleOutcome?>(null);

    /// <summary>The result screen a battle left open for Replay closed (before anything else is done in the game); nothing when none is open.</summary>
    Task LeaveCryptResultAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>The simulated win rate of the crypt's team (as geared by the bot) on this stage; null: no forecast (the stage is not in the static data).</summary>
    Task<StageForecast?> ForecastStageAsync(CryptPlan crypt, int stage, CancellationToken ct) => Task.FromResult<StageForecast?>(null);

    /// <summary>
    /// Faction Wars gear mode GameAutoEquip: after the crypt, every champion the game's Auto-Equip changed (the team and the ones it took pieces from) is returned to what it wore
    /// before (team-prep entries of this crypt, restored together). Null: nothing was recorded for this crypt (the bot's own gearing, or Auto-Equip was not used): the normal removal runs.
    /// </summary>
    Task<string?> RestoreAutoEquipAsync(CryptPlan crypt, bool dryRun, CancellationToken ct) => Task.FromResult<string?>(null);

    /// <summary>The village button's Clan vs Clan phase and countdown (a read of the village, no window opened); null: not known.</summary>
    Task<CvcStatus?> ReadCvcAsync(CancellationToken ct) => Task.FromResult<CvcStatus?>(null);
}

/// <summary>
/// Faction Wars (Auto Play, Ehsan 2026-10-29). Each UTC day, in this order: yesterday's crypt teams stripped (their unlocked champions
/// that still wear gear go to the Reserve Vault: the gear is free for today); each open crypt with keys: its team geared, then one battle
/// per turn at the next unbeaten stage (after a defeat there, the highest beaten stage for the rest of the day); keys used up: the team's
/// unlocked champions to the Reserve Vault without gear. Locked champions and the Clan Boss team are never touched (the planner and the
/// gear commands skip them).
/// </summary>
public sealed class FactionWarsActivity(IFactionWarsGame game) : IActivity
{
    public const string AreaId = "faction-wars";
    public string Id => AreaId;
    public string Name => "Faction Wars";

    private static readonly TimeSpan PlanStale = TimeSpan.FromMinutes(15);

    private FactionWarsDay? _day;
    private DateTime _dayAt;
    private DateOnly _date;
    private bool _stripped;
    private readonly HashSet<string> _geared = [], _removed = [], _dryShown = [];
    /// <summary>After a defeat: the stage to play for the rest of the day (one below the lost one; lower again after each defeat).</summary>
    private readonly Dictionary<string, int> _farmAt = [];
    private readonly Dictionary<string, int> _defeatsInARow = [];
    private int _battles, _wins, _losses;
    /// <summary>Crypt+stage pairs simulated today (the push gate runs once per day for each).</summary>
    private readonly HashSet<string> _forecast = [];

    /// <summary>The push gate: a new stage is tried only when the simulation gives the team more than 50%.</summary>
    public const double PushThreshold = 0.5;

    public bool IsEnabled(AutoplaySettings settings) => settings.FactionWars.Enabled;

    /// <summary>
    /// Bot round 25: the crypt keys are 12 per open crypt a day (+6 from the Tag quest) and neither regenerate nor carry over; on 25 Nov 165078741 ended its day with 30 left
    /// (the 45-minute slice reached Faction Wars after Chores, arenas and Keeps; 7 minutes of gear moving, one battle). In the last hours of the UTC day the area goes before the plain order.
    /// </summary>
    public static readonly TimeSpan ExpiryHorizon = TimeSpan.FromHours(12);

    public bool KeysExpiring(PlayContext ctx)
    {
        if (ctx.Utc.Date.AddDays(1) - ctx.Utc > ExpiryHorizon) return false;
        // The day not read yet (or an old one): the area is asked to read it now, and this turn learns whether keys are left.
        if (_day is null || _day.UtcDay != DateOnly.FromDateTime(ctx.Utc)) return true;
        return Next(ctx.Settings.FactionWars, ctx.DryRun, ctx.Settings.Teams) is { Kind: "gear" or "fight" };
    }

    /// <summary>
    /// Today's state from the events already logged today (a restarted bot keeps the day: who is geared, stripped, the stage after a
    /// defeat, the counters). Crypts are keyed by their shown name, as in the events.
    /// </summary>
    public void Restore(IEnumerable<AutoplayEvent> today, DateOnly utcDay)
    {
        _date = utcDay;
        foreach (var e in today.Where(e => e.Area == AreaId && DateOnly.FromDateTime(e.Utc) == utcDay))
        {
            var name = e.Text.Split(':')[0];
            switch (e.Kind)
            {
                case "strip": _stripped = true; break;
                case "quest" when e.Text.StartsWith("no Faction Wars boss beatable", StringComparison.Ordinal): _bossGaveUp = true; break;
                case "gear": _geared.Add(name); break;
                case "remove": _removed.Add(name); break;
                // "Sylvan Watchers stage 4: every Sylvan Watchers team tried at stage 4 lost": one stage lower after a restart too, not the crypt done
                // (12 Dec 19:01, 165078741: the 15:47 event held Sylvan Watchers' 18 keys for the rest of the day).
                case "keys" when System.Text.RegularExpressions.Regex.Match(e.Text, @"^(.+) stage (\d+): every .* team tried at stage") is { Success: true } tm:
                {
                    var stage = int.Parse(tm.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (stage > 1) _farmAt[tm.Groups[1].Value] = _farmAt.TryGetValue(tm.Groups[1].Value, out var at) ? Math.Min(at, stage - 1) : stage - 1;
                    else _dryShown.Add(tm.Groups[1].Value);
                    break;
                }
                // "Demonspawn stage 9: not enough keys ...": the crypt stays done for today after a restart too.
                case "keys": _dryShown.Add(name.Split(" stage ")[0]); break;
                // "Demonspawn stage 22: simulated win 49% ...": the crypt stays on its highest beaten stage after a restart too.
                case "sim" when System.Text.RegularExpressions.Regex.Match(e.Text, @"^(.+) stage (\d+): .*?stays at stage (\d+)") is { Success: true } sm:
                    _farmAt[sm.Groups[1].Value] = int.Parse(sm.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                    _forecast.Add($"{sm.Groups[1].Value}|{sm.Groups[2].Value}");
                    break;
                case "battle" when System.Text.RegularExpressions.Regex.Match(e.Text, @"^(\w+) vs (.+) stage (\d+)") is { Success: true } m:
                {
                    var crypt = m.Groups[2].Value;
                    var stage = int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                    _battles++;
                    if (m.Groups[1].Value == "Victory") { _wins++; _defeatsInARow[crypt] = 0; }
                    else
                    {
                        _losses++;
                        _defeatsInARow[crypt] = _defeatsInARow.GetValueOrDefault(crypt) + 1;
                        _farmAt[crypt] = Math.Max(1, stage - 1);
                    }
                    break;
                }
            }
        }
    }

    public Decision Decide(PlayContext ctx)
    {
        NewDay(ctx);
        // The daily Tag Team quest first (Ehsan 2026-11-20: its reward is the day's +6 crypt keys; gear the team once, play once).
        if (ctx.YieldTo?.Invoke(Id) is { } first) return Decision.Wait(ctx.Utc + TimeSpan.FromMinutes(1), first);
        if (_day is null || ctx.Utc - _dayAt > PlanStale || _day.UtcDay != DateOnly.FromDateTime(ctx.Utc)) return Decision.Now("reading today's crypts");
        Sync(ctx);
        if (NeedCvcRead(ctx)) return Decision.Now("reading Clan vs Clan's start");
        if (CvcWait(_cvc, ctx.Utc) is { } cvcUntil) return Decision.Wait(cvcUntil, "Clan vs Clan is on: Faction Wars after 20:00 Sydney time");
        return Next(ctx.Settings.FactionWars, ctx.DryRun, ctx.Settings.Teams) is { } step ? Decision.Now(step.Why)
            : HoldDecision(ctx) ?? (_gearDeferred.Values.Where(d => d > ctx.Utc).DefaultIfEmpty().Min() is var back && back != default ? Decision.Wait(back, "a gear move was put off: no time for it and its battles in this turn")
            : Decision.Wait(NextUtcDay(ctx.Utc), _day.Open.Count == 0 ? "no crypt open today" : "today's keys are used: next crypts at the new day (UTC)"));
    }

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        await game.GearAfterAsync(ctx, AreaId, null, ct);
        NewDay(ctx);
        _day = await game.PlanDayAsync(ct);
        _dayAt = ctx.Utc;
        Sync(ctx);
        if (!ctx.DryRun) Prefetch(ctx.Settings.FactionWars);
        if (NeedCvcRead(ctx)) await ReadCvcAsync(ctx, ct);
        var s = ctx.Settings.FactionWars;
        await ResolveBossAsync(ctx, ct);
        if (Next(s, ctx.DryRun, ctx.Settings.Teams) is not { } step) return "";
        var text = await RunStepAsync(ctx, step, s, ct);
        // The gear once, then every battle of the crypt in a row while its keys last (Ehsan 2026-11-20), back to base only when something more critical is due.
        if (ctx.DryRun || step.Crypt is not { } crypt || !(step.Kind == "gear" || step.Kind == "fight" && IsBattle(text))) return text;
        var runs = step.Kind == "fight" ? 1 : 0;
        try
        {
        while (runs < MaxChain && (runs == 0 || IsBattle(text)) && DateOnly.FromDateTime(ctx.Utc) == _date) // a new UTC day plans again
        {
            if (ctx.ChainBreak?.Invoke(Id) is { } why)
            {
                ctx.Event(AreaId, "chain", $"{crypt.Name}: back after {runs} battle(s): {why}");
                break;
            }
            if (Next(s, ctx.DryRun, ctx.Settings.Teams) is not { Kind: "fight", Crypt: { } next } more || next.Name != crypt.Name) break;
            var again = await RunStepAsync(ctx, more, s, ct);
            if (again.Length == 0) break;
            text = again;
            runs++;
        }
        }
        finally { await CloseResultAsync(ctx, CancellationToken.None); }
        return runs > 1 ? $"{text} ({runs} battles in a row)" : text;
    }

    /// <summary>The crypt run whose result screen is open for Replay (bot round 33): crypt, stage, Super Raid.</summary>
    private (string Crypt, int Stage, bool Super)? _parked;
    /// <summary>A won battle's gear check waits for the chain's end (it would leave the result screen).</summary>
    private bool _gearOwed;
    /// <summary>Replays done today (a number for the log and the tests).</summary>
    public int Replays { get; private set; }

    /// <summary>Closes the result screen left open and does the gear check that waited.</summary>
    private async Task CloseResultAsync(PlayContext ctx, CancellationToken ct)
    {
        if (_parked is not null) { _parked = null; await game.LeaveCryptResultAsync(ct); }
        if (_gearOwed && !ctx.DryRun) { _gearOwed = false; await game.GearAfterAsync(ctx, AreaId, AreaId, ct); }
        _gearOwed = false;
    }

    /// <summary>Battles in one turn, as a safety.</summary>
    public const int MaxChain = 30;

    /// <summary>In a crypt battle's text when its result screen was left open for Replay.</summary>
    public const string ResultOpenMark = ", result open";

    private static bool IsBattle(string text) => text.StartsWith("Victory", StringComparison.Ordinal) || text.StartsWith("Defeat", StringComparison.Ordinal);

    private async Task<string> RunStepAsync(PlayContext ctx, Step step, FactionWarsSettings s, CancellationToken ct)
    {
        await ctx.ThinkAsync(ct);
        var (phase, what, detail) = step.Kind switch
        {
            "strip" => (1, "freeing yesterday's gear", "taking the gear off yesterday's teams, champions to the Reserve Vault"),
            "gear" => (2, $"gearing up the {step.Crypt?.Name} team", step.Crypt is null ? "" : $"{string.Join(", ", step.Crypt.TeamNames)}: moving and upgrading gear"),
            "remove" => (4, $"taking the gear off the {step.Crypt?.Name} team", "the crypt's keys are used"),
            _ => (3, $"fighting the {step.Crypt?.Name} crypt", step.Crypt is null ? "" : $"{step.Crypt.Keys} key(s) left, battles in a row"),
        };
        ctx.Report($"Faction Wars ({step.Crypt?.Name ?? "all crypts"}): {what}", step.Why, phase, 4, detail);
        switch (step.Kind)
        {
            case "strip":
            {
                var ids = _day.Strip.Select(x => x.Id).ToList();
                var done = await game.RemoveGearAsync(ids, ctx.DryRun, ct);
                _stripped = true;
                // Earlier days' return tasks are done by the strip (it takes every champion of those teams still wearing gear).
                if (!ctx.DryRun && ctx.Host.Tasks is { } book)
                    foreach (var t in book.OpenTasks().Where(t => t.Area == AreaId && t.Kind == "return" && t.DeadlineUtc <= ctx.Utc))
                        book.Set(t.Key, TodoState.Done, $"done by the new day's strip: {done}");
                ctx.Event(AreaId, "strip", $"yesterday's teams: {string.Join(", ", _day.Strip.Select(x => $"{x.Name} ({x.Pieces})"))} → Reserve Vault without gear. {done}");
                return $"stripped {ids.Count} of yesterday's champions";
            }
            case "gear":
            {
                if (!ctx.DryRun && await GearWorthStartingAsync(ctx, step.Crypt!, s, ct) is { } skip) return skip;
                var book = ctx.DryRun ? null : ctx.Host.Tasks;
                var day = DateOnly.FromDateTime(ctx.Utc);
                var gearKey = $"fw-gear:{step.Crypt!.Name}:{day:yyyy-MM-dd}";
                book?.Put(new TaskRow(0, gearKey, "gear", AreaId, $"Gear the {step.Crypt.Name} team: {string.Join(", ", step.Crypt.TeamNames)}", AreaId,
                    TodoState.InProgress, DeadlineUtc: NextUtcDay(ctx.Utc), Checkpoint: $"team {string.Join(",", step.Crypt.Team)}; out of a vault {string.Join(",", step.Crypt.InVault)}"));
                string done;
                try { done = await game.GearTeamAsync(step.Crypt, ctx.DryRun, ct); }
                catch (Exception e) when (book is not null && e is not OperationCanceledException)
                {
                    // Stopped half way: the task stays in progress with why, so the next turn (or the next bot) knows and gears again.
                    book.Set(gearKey, TodoState.InProgress, $"stopped: {e.Message}");
                    throw;
                }
                book?.Set(gearKey, TodoState.Done, done);
                // The follow-up: the champions taken out of a vault (and the gear lent to the team) go back when the keys are used or the day ends.
                if (book is not null && step.Crypt.Removable.Count > 0)
                    book.Put(new TaskRow(0, $"fw-return:{step.Crypt.Name}:{day:yyyy-MM-dd}", "return", AreaId,
                        $"Back to the Reserve Vault without gear: {Names(step.Crypt, step.Crypt.Removable)}", "follow-up", TodoState.Blocked,
                        DeadlineUtc: NextUtcDay(ctx.Utc), Parent: gearKey, Trigger: "the crypt's keys are used, or its day ends (then the next day's strip)",
                        Checkpoint: string.Join(",", step.Crypt.Removable)));
                _geared.Add(step.Crypt!.Name);
                _removed.Remove(step.Crypt!.Name);
                _farmAt.Remove(step.Crypt!.Name); // defeats before (gear) do not count against it
                _defeatsInARow[step.Crypt!.Name] = 0;
                ctx.Event(AreaId, "gear", $"{step.Crypt.Name}: {string.Join(", ", step.Crypt.TeamNames)}. {done}");
                return $"{step.Crypt.Name} team geared";
            }
            case "remove":
            {
                var c = step.Crypt!;
                var restored = AutoEquipPlan.Uses(s) && !ctx.DryRun ? await game.RestoreAutoEquipAsync(c, ctx.DryRun, ct) : null;
                var done = restored ?? (!s.RemoveGearAfter ? "Auto-Equip: nothing recorded to put back" : c.Removable.Count == 0 ? "every member is locked: gear kept" : await game.RemoveGearAsync(c.Removable, ctx.DryRun, ct));
                _removed.Add(c.Name);
                if (!ctx.DryRun) ctx.Host.Tasks?.Set($"fw-return:{c.Name}:{DateOnly.FromDateTime(ctx.Utc):yyyy-MM-dd}", TodoState.Done, $"keys used: {done}");
                ctx.Event(AreaId, "remove", $"{c.Name}: keys used; the team's gear off, into the Reserve Vault. {done}");
                return $"{c.Name}: gear removed";
            }
            default:
            {
                var c = step.Crypt!;
                var (stage, super) = Run(c, s) ?? (Stage(c, s), false);
                if (_recordSaid.Add(c.Name) && c.HighestPassed >= 1 && stage < c.HighestPassed && !Record.Holds(c.Name, c.HighestPassed))
                    ctx.Event(AreaId, "record", $"{c.Name}: farms stage {stage}, not {c.HighestPassed} ({Record.Text(c.Name, c.HighestPassed)})");
                // A quest asks for a Faction Wars boss (stages 7, 14, 21): the highest boss any open crypt's team is simulated to beat (ResolveBossAsync).
                if (_bossPick is { } bp && bp.Crypt == c.Name && ctx.QuestLeft(QuestNeedKind.FactionWarsBoss) > 0)
                {
                    (stage, super) = (bp.Stage, false);
                    ctx.Event(AreaId, "quest", $"{c.Name}: a quest asks for a boss: stage {stage} ({bp.Rate:P0})");
                }
                if (!ctx.DryRun && stage > c.HighestPassed && c.HighestPassed >= 1 && _forecast.Add($"{c.Name}|{stage}"))
                {
                    var fc = await ForecastAsync(c, stage, ct);
                    // No forecast is no push (2026-11-20, KaelStormVex: the crypt had no team set, the forecast came back empty and Barbarians
                    // stage 5 was pushed and lost again and again, a key each): a new stage is tried only on a simulated win over the threshold.
                    if (fc is null || fc.WinRate <= PushThreshold)
                    {
                        _farmAt[c.Name] = c.HighestPassed;
                        ctx.Event(AreaId, "sim", fc is null
                            ? $"{c.Name} stage {stage}: no simulation (no team to simulate): stays at stage {c.HighestPassed} today"
                            : $"{c.Name} stage {stage}: simulated win {fc.WinRate:P0} (needs over {PushThreshold:P0}), stays at stage {c.HighestPassed} today. {fc.Text}");
                        return "";
                    }
                }
                BattleOutcome? outcome = null;
                if (_parked is { } pk && !ctx.DryRun)
                {
                    _parked = null;
                    if (pk.Crypt == c.Name && pk.Stage == stage && pk.Super == super && !_noSuper.Contains(c.Name))
                    {
                        outcome = await game.ReplayCryptAsync(c, stage, super, ct);
                        if (outcome is not null) Replays++;
                    }
                    else await game.LeaveCryptResultAsync(ct);
                }
                outcome ??= await game.FightCryptAsync(c, stage, ctx.DryRun, ct, super);
                // Every team the bot tried lost at this stage: one stage lower, not the crypt left for the day (owner 2026-12-12: "lower the level playing in
                // faction war after 1 lose"; 12 Dec 13:19, MoneyMaker001: Sylvan Watchers' 12 keys left unplayed at stage 2).
                if (outcome.Result == BattleResult.NotStarted && !ctx.DryRun && stage > 1 && outcome.Text.Contains("team tried at stage", StringComparison.Ordinal))
                {
                    _farmAt[c.Name] = stage - 1;
                    ctx.Event(AreaId, "keys", $"{c.Name} stage {stage}: {outcome.Text}: stage {stage - 1} now");
                    // The quest's boss pick lost here too: not picked again today (14 Dec 11:31, BlackLord65: Banner Lords boss stage 14 lost, then the boss
                    // pick set stage 14 and the step-down stage 13 in turn, every 13 s, no battle).
                    if (_bossPick is { } lost && lost.Crypt == c.Name && lost.Stage == stage)
                    {
                        _bossLost.Add($"{c.Name}|{stage}");
                        _bossPick = null;
                        ctx.Event(AreaId, "quest", $"{c.Name}: the quest's boss at stage {stage} lost: not picked again today");
                    }
                    return "";
                }
                if (outcome.Result == BattleResult.NotStarted && super && !ctx.DryRun && !outcome.Text.Contains("no team today", StringComparison.Ordinal)
                    && !outcome.Text.Contains("team tried at stage", StringComparison.Ordinal))   // stage 1 lost by every team: done, not a normal run (15 Dec 13:10, killer8465)
                {
                    // The keys did not pay for a Super Raid (a cost not read right): normal runs for this crypt today.
                    _noSuper.Add(c.Name);
                    ctx.Event(AreaId, "keys", $"{c.Name} stage {stage}: no Super Raid ({outcome.Text}); normal runs from now on today");
                    return "";
                }
                if (outcome.Result == BattleResult.NotStarted)
                {
                    // A dry run's shown Start, or (real) not enough keys for the stage: the crypt is done for today either way.
                    _dryShown.Add(c.Name);
                    ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "keys", ctx.DryRun ? $"would fight {c.Name} stage {stage}: {outcome.Text}" : $"{c.Name} stage {stage}: {outcome.Text}");
                    return "";
                }
                _battles++;
                ctx.Day.Bump(KeyCount(ctx.Utc, c.Faction, "runs"), 1);
                // The keys the battle used and the stage beaten, for the next battle of this turn (the next turn plans the day again).
                var keysBefore = c.Keys;
                var spent = c.Cost(stage) * (super && !outcome.Text.Contains(", normal run", StringComparison.Ordinal) ? SuperRaidMultiplier : 1);
                if (_day!.Open.IndexOf(c) is var at and >= 0)
                    _day.Open[at] = c with { Keys = Math.Max(0, c.Keys - spent), HighestPassed = outcome.Result == BattleResult.Victory ? Math.Max(c.HighestPassed, stage) : c.HighestPassed };
                if (outcome.Result == BattleResult.Victory)
                {
                    _wins++;
                    _defeatsInARow[c.Name] = 0;
                    // Bot round 42: "Use 12 Crypt Keys in Faction Wars" counts the keys spent; the need and the board follow each win (a loss costs no key) instead of waiting for a quest read.
                    ctx.Day.Bump(KeyCount(ctx.Utc, c.Faction, "keys"), spent);
                    ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(n => n.Kind == QuestNeedKind.FactionWars ? n with { Remaining = n.Remaining - spent } : n).Where(n => n.Remaining > 0)];
                    // The quest is met for now (the next quest pass reads the real progress).
                    if (stage % 7 == 0) ctx.QuestNeeds.RemoveAll(n => n.Kind == QuestNeedKind.FactionWarsBoss && n.Remaining <= 1);
                }
                else
                {
                    _losses++;
                    _defeatsInARow[c.Name] = _defeatsInARow.GetValueOrDefault(c.Name) + 1;
                    // A defeat (it costs no key, seen 2026-10-29): one stage lower for the rest of the day (Ehsan: after a defeat at the next
                    // stage, farm the highest beaten one; it can still lose, so each defeat steps down again until one is won).
                    // The bot choosing the team (Teams card): the same stage again with the next team (a loss costs no key; Ehsan 2026-11-12).
                    var botHere = ctx.Settings.Teams.GetValueOrDefault($"faction-wars:{c.Faction}")?.Default is { } own ? own.Mode == TeamMode.BotChooses
                        : ctx.Settings.Teams.GetValueOrDefault("faction-wars")?.Default is { Mode: TeamMode.BotChooses };
                    // Real results beat the forecast (2026-12-04 BlackLord: Banner Lords stage 14, forecast 56%, six defeats in a row with six teams): after MaxLossesAtAStage
                    // defeats in a row the stage is left for the day, whoever chooses the team, and the highest stage really beaten is played.
                    if (!botHere || StepDown(_defeatsInARow[c.Name]))
                        _farmAt[c.Name] = Math.Max(1, Math.Min(stage - 1, Math.Max(1, c.HighestPassed)));
                }
                var asSuper = super && !outcome.Text.Contains(", normal run", StringComparison.Ordinal);
                var keysAfter = Math.Max(0, keysBefore - spent);
                var battleText = $"{outcome.Result} vs {c.Name} stage {stage}{(asSuper ? $" (Super Raid x{SuperRaidMultiplier})" : " (x1)")}, keys {keysBefore} -> {keysAfter}. {outcome.Text}{outcome.TeamTag}";
                ctx.Event(AreaId, "battle", battleText);
                if (!ctx.DryRun) Record.Add(battleText);
                // The result screen stays open for a Replay of the same run; the gear check waits for the chain's end (RunTurnAsync closes it).
                if (outcome.Result == BattleResult.Victory && !ctx.DryRun && outcome.Text.Contains(ResultOpenMark, StringComparison.Ordinal))
                {
                    _parked = (c.Name, stage, super && !outcome.Text.Contains(", normal run", StringComparison.Ordinal));
                    _gearOwed = true;
                }
                else if (outcome.Result == BattleResult.Victory) await game.GearAfterAsync(ctx, AreaId, AreaId, ct);
                return $"{outcome.Result}: {c.Name} stage {stage}";
            }
        }
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        if (_day?.Open is not { Count: > 0 } open) return [DayItemKit.Fights(ctx, Id, "Keys", "Faction Wars", _day is null ? null : 0, _day is null ? null : "no crypt open")];
        var s = ctx.Settings.FactionWars;
        return [.. open.Select(c => CryptItem(ctx, c, s))];
    }

    /// <summary>
    /// One crypt's item in the game's own unit (bot round 27): runs, not keys and not the two battles a Super Raid is. A Super Raid is one run that costs
    /// <see cref="SuperRaidMultiplier"/> times the keys; "left" is the runs the keys still pay for (keys kept for Clan vs Clan not counted), not the keys.
    /// </summary>
    public DayItem CryptItem(PlayContext ctx, CryptPlan c, FactionWarsSettings s)
    {
        var runs = ctx.Day.Count(KeyCount(ctx.Utc, c.Faction, "runs"));
        var left = RunsLeft(c, s, out var superRaid);
        var keys = CryptKeyPlan.KeyWords(ctx.Day.Count(KeyCount(ctx.Utc, c.Faction, "keys")), c.Keys);
        var label = $"Faction Wars: {c.Name}" + (superRaid ? " (Super Raid)" : "");
        if (left > 0) return new DayItem($"{Id}:{c.Faction}", "Keys", label, DayState.Todo, runs, left, null, Status: keys);
        var used = c.Keys <= 0;   // the keys come back at the reset: none left is the day's allowance used (bot round 30), whether or not this bot counted the runs
        var why = used ? "all keys used today" : "the keys left are kept back";
        return new DayItem($"{Id}:{c.Faction}", "Keys", label, runs > 0 || used ? DayState.Done : DayState.Cannot, runs, 0, why, Status: keys);
    }

    /// <summary>The runs the crypt's keys still pay for at the stage the next run plays (0: none; a Super Raid run costs the multiplier times the stage's keys).</summary>
    public int RunsLeft(CryptPlan c, FactionWarsSettings s, out bool superRaid)
    {
        superRaid = false;
        if (c.Team.Count == 0 || _dryShown.Contains(c.Name)) return 0;
        if (Run(c, s) is not { } run) return 0;
        superRaid = run.SuperRaid;
        var spendable = c.Keys - Math.Max(0, KeepFor(c, s));
        var cost = Math.Max(1, c.Cost(run.Stage) * (run.SuperRaid ? SuperRaidMultiplier : 1));
        return Math.Max(1, spendable / cost);
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.FactionWars;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles, ["Wins"] = _wins, ["Losses"] = _losses };
        foreach (var c in _day?.Open ?? []) counters[$"{c.Name} keys"] = c.Keys;
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next try"] = u;
        timers["New day (UTC)"] = NextUtcDay(ctx.Utc);
        var detail = decision.Why + (_day?.Open.Count > 0 ? "; open: " + string.Join(", ", _day.Open.Select(c => $"{c.Name} {c.Keys} keys, stage {Stage(c, s)}")) : "");
        return new AreaStatus(Id, Name, s.Enabled, state, detail, decision.UntilUtc, counters, timers);
    }

    /// <summary>The names of these team members (the crypt's team order), for a task's title.</summary>
    private static string Names(CryptPlan c, IEnumerable<int> ids)
    {
        var name = c.Team.Zip(c.TeamNames).ToDictionary(x => x.First, x => x.Second);
        return string.Join(", ", ids.Select(id => name.GetValueOrDefault(id, $"#{id}")));
    }

    private sealed record Step(string Kind, CryptPlan? Crypt, string Why);

    /// <summary>What to do next, in the day's order; null when nothing is left today.</summary>
    private Step? Next(FactionWarsSettings s, bool dryRun, IReadOnlyDictionary<string, AreaTeams>? teams = null)
    {
        if (_day is null) return null;
        var playable = _day.Open.Where(c => c.Keys > KeepFor(c, s) && Run(c, s) is not null && c.Team.Count > 0 && !_dryShown.Contains(c.Name)
            && !(_gearDeferred.TryGetValue(c.Name, out var deferred) && deferred > _now)
            && _defeatsInARow.GetValueOrDefault(c.Name) < 6).OrderByDescending(c => _bossPick?.Crypt == c.Name).ToList();
        if (s.StripYesterdaysTeams && !_stripped && _day.Strip.Count > 0 && playable.Count > 0)
            return new("strip", null, $"freeing yesterday's gear: {_day.Strip.Count} champion(s) to the Reserve Vault");
        foreach (var c in playable)
        {
            // Not geared yet, or its gear came off earlier and keys came back (they regenerate): gear it (again).
            // The card's "gear the team", or the faction's own team set to gear up (Ehsan 2026-11-13).
            // The faction's team on the page decides (Ehsan 2026-11-13: one team setup for every area): "the bot picks" with "gear up".
            var choice = teams?.GetValueOrDefault($"faction-wars:{c.Faction}")?.Default ?? teams?.GetValueOrDefault("faction-wars")?.Default;
            if (choice is { Mode: TeamMode.BotChooses, GearUp: true } && (!_geared.Contains(c.Name) || _removed.Contains(c.Name))) return new("gear", c, $"{c.Name}: preparing the team");
            return new("fight", c, $"{c.Name}: stage {Run(c, s)!.Value.Stage}{(Run(c, s)!.Value.SuperRaid ? " Super Raid" : "")} ({c.Keys} keys)");
        }
        if ((s.RemoveGearAfter || AutoEquipPlan.Uses(s)) && !dryRun)   // Auto-Equip changed other champions too: its restore always runs
            foreach (var c in _day.Open.Where(c => _geared.Contains(c.Name) && !_gearSkipped.Contains(c.Name) && !_removed.Contains(c.Name) && (c.Keys <= KeepFor(c, s) || Run(c, s) is null || _dryShown.Contains(c.Name))))
                return new("remove", c, $"{c.Name}: keys used, removing the team's gear");
        return null;
    }

    /// <summary>The next run with the keys there are (<see cref="CryptKeys"/>); null: no stage the keys pay for.</summary>
    private (int Stage, bool SuperRaid)? Run(CryptPlan c, FactionWarsSettings s)
    {
        var newLevel = !_farmAt.ContainsKey(c.Name) && s.Stage != CryptStage.FarmHighest && c.HighestPassed < c.StageCount && !Record.NeverWon(c.Name, c.NextStage);
        var run = CryptKeyPlan.Next(c, c.Keys - Math.Max(0, KeepFor(c, s)), newLevel ? c.NextStage : Stage(c, s), newLevel,
            s.SuperRaid && !_noSuper.Contains(c.Name) ? SuperRaidMultiplier : 1);
        return run is null ? null : (run.Stage, run.SuperRaid);
    }

    private readonly HashSet<string> _noSuper = [];

    /// <summary>Defeats in a row at one stage after which it is given up for the day even when the bot tries a new team each time (owner 2026-12-12: "lower
    /// the level playing in faction war after 1 lose"; was 2).</summary>
    public const int MaxLossesAtAStage = 1;

    /// <summary>
    /// While Clan vs Clan runs, Faction Wars plays after 20:00 Sydney time (owner 2026-12-12: "the only exception is when clan vs clan is open. in that case
    /// faction wars should be played after 8pm sydney time"); the keys come back at 11:00 Sydney (00:00 UTC), so 11:00 to 20:00 waits. Null: no wait.
    /// </summary>
    public static DateTime? CvcWait(CvcStatus? cvc, DateTime utc)
    {
        if (cvc is not { Phase: CvcPhase.Started }) return null;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, Sydney);
        if (local.Hour < 11 || local.Hour >= 20) return null;
        return TimeZoneInfo.ConvertTimeToUtc(local.Date.AddHours(20), Sydney);
    }

    private static readonly TimeZoneInfo Sydney = FindSydney();

    private static TimeZoneInfo FindSydney()
    {
        foreach (var id in new[] { "Australia/Sydney", "AUS Eastern Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { } catch (InvalidTimeZoneException) { }
        return TimeZoneInfo.CreateCustomTimeZone("Sydney+11", TimeSpan.FromHours(11), "Sydney", "Sydney");
    }

    /// <summary>The push gate: a new stage with this simulated win rate is not tried.</summary>
    public static bool PushHeld(double winRate) => winRate <= PushThreshold;

    /// <summary>Whether <paramref name="defeatsInARow"/> defeats in a row call for the next lower stage.</summary>
    public static bool StepDown(int defeatsInARow) => defeatsInARow >= MaxLossesAtAStage;

    private readonly Dictionary<string, StageForecast?> _rates = [];
    private (string Crypt, int Stage, double Rate)? _bossPick;

    /// <summary>Boss stages ("crypt|stage") the quest's pick lost at today: not picked again.</summary>
    private readonly HashSet<string> _bossLost = [];
    private bool _bossGaveUp;

    /// <summary>The simulated win rate of a crypt's team at a stage, asked once a day for each pair.</summary>
    /// <summary>Crypts whose gear move was left out today because the forecast already wins (they fight with what the team wears; nothing was lent, nothing to take back).</summary>
    private readonly HashSet<string> _gearSkipped = [];

    /// <summary>Crypts whose gear move was put off to a later turn: the turn had no time for it and the battles it serves (bot round 43), and until when.</summary>
    private readonly Dictionary<string, DateTime> _gearDeferred = [];

    /// <summary>
    /// Bot round 43 (round 42's review: 16 min of gear moves for 1 battle): a gear move starts only when the turn's time left holds it and the battles it serves (<see cref="GearBudget"/>,
    /// pieces from the logged per-piece timing), and not when the forecast already wins with the current gear. Null: go on and gear; else the reason it was left out (logged).
    /// </summary>
    private async Task<string?> GearWorthStartingAsync(PlayContext ctx, CryptPlan c, FactionWarsSettings s, CancellationToken ct)
    {
        var stage = Run(c, s)?.Stage ?? Stage(c, s);
        var fc = c.HighestPassed >= 1 ? await ForecastAsync(c, stage, ct) : null;
        // A new stage the forecast does not win is not pushed (the push gate in the fight step), so no gear move is made for it (2026-12-05 09:38, Undead Hordes: forecast 0%,
        // a gear prep of 10 minutes that failed and was put off): the crypt plays the highest stage really beaten instead, and the gear move is judged for that one.
        if (!ctx.DryRun && fc is { } low && stage > c.HighestPassed && c.HighestPassed >= 1 && PushHeld(low.WinRate))
        {
            _farmAt[c.Name] = c.HighestPassed;
            _forecast.Add($"{c.Name}|{stage}");
            ctx.Event(AreaId, "sim", $"{c.Name} stage {stage}: simulated win {low.WinRate:P0} (needs over {PushThreshold:P0}), stays at stage {c.HighestPassed} today: no gear move for it. {low.Text}");
            stage = c.HighestPassed;
            fc = await ForecastAsync(c, stage, ct);
        }
        // Wins with the gear it wears now (13 Dec 11:38, 165001576: Dwarves forecast 100% with the gear-up's gear, the gear move left out as "already wins", the team
        // fought bare at levels 1-40 and lost 5 Super Raids in a row, 10 keys): the rate without a gear move decides that, not the gear-up's.
        var winsNow = fc is { } now && (now.NowRate ?? now.WinRate) >= GearBudget.ForecastWins;
        // The gear-up only for a fight it should win (owner 2026-12-11: 08:13 on 165181897, 16 min of gear moves for one Demonspawn battle, lost): the forecast (with the
        // gear the move would put on) over the push gate, else no gear move; the crypt plays with what the team wears.
        if (!ctx.DryRun && fc is { } weak && !winsNow && PushHeld(weak.WinRate))
        {
            _gearSkipped.Add(c.Name);
            _geared.Add(c.Name);
            ctx.Event(AreaId, "skip", $"{c.Name}: gear move left out: simulated win {weak.WinRate:P0} at stage {stage} with the gear-up (needs over {PushThreshold:P0}): not worth its time. {weak.Text}");
            // A beaten stage the forecast loses is not farmed (owner 2026-12-08: stages by win rate; 12 Dec 00:02, BlackLord: Undead Hordes stage 13 at 15%, Super Raids
            // lost 2 keys a battle): down to the highest of the next three lower stages the forecast wins; none: the stage stays and losses step it down.
            if (stage <= c.HighestPassed)
                for (var lower = stage - 1; lower >= Math.Max(1, stage - 3); lower--)
                    if (await ForecastAsync(c, lower, ct) is { } down && !PushHeld(down.WinRate))
                    {
                        _farmAt[c.Name] = lower;
                        ctx.Event(AreaId, "sim", $"{c.Name}: stage {stage} simulated {weak.WinRate:P0}, stage {lower} {down.WinRate:P0}: farms stage {lower} today. {down.Text}");
                        break;
                    }
            return "";
        }
        var pieces = Math.Max(1, c.Team.Count) * (AutoEquipPlan.Uses(s) ? 2 : 6);   // Auto-Equip: two presses a champion
        var recent = ctx.Host.RecentEvents();
        // The whole prep counts, not only the pieces: the vault, the gear upgrade and the level push come with it (measured a champion from the logged gear-ups).
        var prep = GearBudget.PrepSecondsPerChampion(recent, AreaId, Name) * Math.Max(1, c.Team.Count);
        var (go, why) = GearBudget.Decide(pieces, RunsLeft(c, s, out _), ctx.TurnLeft, GearBudget.PieceSeconds(recent.Where(e => e.Kind == "timing").Select(e => e.Text)),
            GearBudget.BattleSeconds(recent, AreaId), winsNow, GearBudget.FactionWarsMinBattles, prep);
        if (go) return null;
        if (winsNow) { _gearSkipped.Add(c.Name); _geared.Add(c.Name); }
        else _gearDeferred[c.Name] = ctx.Utc + GearBudget.Defer;
        ctx.Event(AreaId, "skip", $"{c.Name}: gear move " + (winsNow ? "left out: " : "put off: ") + why);
        return "";
    }

    private async Task<StageForecast?> ForecastAsync(CryptPlan c, int stage, CancellationToken ct)
    {
        var key = $"{c.Name}|{stage}";
        if (_rates.TryGetValue(key, out var fc)) return fc;
        // From the background forecasts (Prefetch) when there is one: ready, or awaited here (as long as it takes, as before).
        var state = _ahead.Poll(key, t => game.ForecastStageAsync(c, stage, t), out fc, out _);
        while (state == SearchState.Pending)
        {
            await _ahead.WaitAsync(key, TimeSpan.FromSeconds(5), ct);
            state = _ahead.Poll(key, t => game.ForecastStageAsync(c, stage, t), out fc, out _);
        }
        _ahead.Remove(key);
        _rates[key] = fc = state == SearchState.Done ? fc : await game.ForecastStageAsync(c, stage, ct);
        return fc;
    }

    /// <summary>
    /// The day's crypt forecasts run beside the bot (10 Dec 13:22-13:24, BlackLord65: the village stood still for 80 s while Sylvan Watchers' stages 17 and 16 were
    /// simulated, 20 s each, and so at every crypt; Ehsan: "black lord is on village doing nothing"): once the day's crypts are read, every open crypt's stages the
    /// fight step asks (the next stage and the highest beaten) are simulated one after the other on a worker thread, in the crypts' order.
    /// </summary>
    private readonly BackgroundSearch<string, StageForecast?> _ahead = new(maxAge: TimeSpan.FromHours(12));

    private void Prefetch(FactionWarsSettings s)
    {
        if (_day is null) return;
        foreach (var c in _day.Open.Where(c => c.Keys > 0 && c.Team.Count > 0 && c.HighestPassed >= 1))
            foreach (var stage in new[] { Run(c, s)?.Stage ?? Stage(c, s), c.HighestPassed }.Distinct())
            {
                var key = $"{c.Name}|{stage}";
                if (_rates.ContainsKey(key) || _ahead.Has(key)) continue;
                var (crypt, st) = (c, stage);
                _ahead.Poll(key, t => game.ForecastStageAsync(crypt, st, t), out _, out _);
            }
    }

    /// <summary>
    /// A quest asks for a Faction Wars boss: the highest boss stage (7, 14, 21) over every open crypt whose simulated win rate passes the push gate
    /// (a boss already beaten with no forecast counts too). None does: the quest is given up for the day, logged. Quests that only need keys or materials
    /// take the normal choice.
    /// </summary>
    private async Task ResolveBossAsync(PlayContext ctx, CancellationToken ct)
    {
        if (ctx.QuestLeft(QuestNeedKind.FactionWarsBoss) <= 0) { _bossPick = null; return; }
        if (_bossGaveUp || _day is null || ctx.DryRun || _bossPick is not null) return;
        (string Crypt, int Stage, double Rate)? best = null;
        (string Crypt, int Stage, double Rate)? nearest = null;
        foreach (var c in _day.Open.Where(c => c.Team.Count > 0 && c.Keys > 0))
            for (var stage = 7; stage <= c.StageCount; stage += 7)
            {
                if (stage > c.HighestPassed + 1) break; // not unlocked yet
                if (_bossLost.Contains($"{c.Name}|{stage}")) continue;
                var fc = await ForecastAsync(c, stage, ct);
                var rate = fc?.WinRate ?? (stage <= c.HighestPassed ? 1.0 : 0.0);
                if (nearest is null || stage > nearest.Value.Stage || stage == nearest.Value.Stage && rate > nearest.Value.Rate) nearest = (c.Name, stage, rate);
                if (rate > PushThreshold && (best is null || stage > best.Value.Stage || stage == best.Value.Stage && rate > best.Value.Rate)) best = (c.Name, stage, rate);
            }
        if (best is not null) { _bossPick = best; return; }
        _bossGaveUp = true;
        ctx.Event(AreaId, "quest", nearest is { } n ? $"no Faction Wars boss beatable (best: {n.Crypt} stage {n.Stage}, {n.Rate:P0})" : "no Faction Wars boss beatable (no boss stage open)");
    }

    /// <summary>A Super Raid's keys: twice the stage's (the game's DoubleRun, as in Campaign and dungeons).</summary>
    public const int SuperRaidMultiplier = 2;

    /// <summary>The real results per crypt and stage of the last days (loaded at the start; each battle added).</summary>
    public CryptRecord Record { get; } = new();

    private readonly HashSet<string> _recordSaid = [];

    /// <summary>
    /// The stage to play: the day's farm stage or the next unbeaten one, then the real results (<see cref="CryptRecord"/>): a beaten stage lost too often
    /// gives way to the highest one below that holds; a new stage never won after two tries is not played again (the farm stage instead).
    /// </summary>
    private int Stage(CryptPlan c, FactionWarsSettings s)
    {
        var st = _farmAt.TryGetValue(c.Name, out var farm) ? farm : s.Stage == CryptStage.FarmHighest ? Math.Max(1, c.HighestPassed) : c.NextStage;
        if (st > c.HighestPassed) return Record.NeverWon(c.Name, st) ? Record.FarmStage(c.Name, Math.Max(1, c.HighestPassed)) : st;
        return Record.FarmStage(c.Name, st);
    }

    private void NewDay(PlayContext ctx)
    {
        var today = DateOnly.FromDateTime(ctx.Utc);
        if (today == _date) return;
        _date = today;
        _stripped = false;
        _geared.Clear(); _gearSkipped.Clear(); _gearDeferred.Clear(); _removed.Clear(); _forecast.Clear(); _farmAt.Clear(); _noSuper.Clear(); _rates.Clear(); _ahead.Clear(); _bossPick = null; _bossLost.Clear(); _bossGaveUp = false; _dryShown.Clear(); _defeatsInARow.Clear(); _recordSaid.Clear();
        _battles = _wins = _losses = 0;
        _day = null;
    }

    private CvcStatus? _cvc;
    private DateTime _cvcAt;
    private DateTime _now;
    private bool _questKeys, _tagQuest;
    private DateTime _holdLogged;

    private void Sync(PlayContext ctx)
    {
        _now = ctx.Utc;
        _tagQuest = ctx.QuestLeft(QuestNeedKind.TagArena) > 0;
        _questKeys = ctx.QuestLeft(QuestNeedKind.FactionWars) > 0 || ctx.QuestLeft(QuestNeedKind.FactionWarsBoss) > 0;
    }

    /// <summary>The cached Clan vs Clan state is missing or old, and a crypt has keys to decide about.</summary>
    private bool NeedCvcRead(PlayContext ctx) =>
        _day is not null && _day.Open.Any(c => c.Keys > ctx.Settings.FactionWars.KeepKeys) && ctx.Utc - _cvcAt > TimeSpan.FromMinutes(1)
        && (_cvc is null ? ctx.Utc - _cvcAt > TimeSpan.FromMinutes(30) : _cvc.Stale(ctx.Utc));

    private async Task ReadCvcAsync(PlayContext ctx, CancellationToken ct)
    {
        _cvcAt = ctx.Utc;
        _cvc = await game.ReadCvcAsync(ct);
        if (_cvc is not null) ctx.Event(AreaId, "cvc", _cvc.StartUtc is { } s ? $"Clan vs Clan starts in {CvcKeyHold.Hours(s - ctx.Utc)}" : $"Clan vs Clan: {_cvc.Phase}");
    }

    /// <summary>The keys to leave in this crypt: Clan vs Clan about to start holds them (<see cref="CvcKeyHold"/>).</summary>
    private int KeepFor(CryptPlan c, FactionWarsSettings s)
    {
        var keep = CvcKeyHold.Keep(_cvc, _now, c.Keys, s.KeepKeys, _questKeys, _tagQuest, NextUtcDay(_now), out _);
        return keep;
    }

    /// <summary>Nothing to play because the keys are held for Clan vs Clan: wait for its start, saying so (logged at most every 2 hours).</summary>
    private Decision? HoldDecision(PlayContext ctx)
    {
        if (_day is null || _cvc is not { Phase: CvcPhase.NotStarted, StartUtc: { } start } || start <= ctx.Utc) return null;
        var s = ctx.Settings.FactionWars;
        if (!_day.Open.Any(c => CvcKeyHold.Keep(_cvc, ctx.Utc, c.Keys, s.KeepKeys, _questKeys, _tagQuest, NextUtcDay(ctx.Utc), out _) > s.KeepKeys)) return null;
        var why = $"keeping crypt keys for Clan vs Clan, starts in {CvcKeyHold.Hours(start - ctx.Utc)}";
        if (ctx.Utc - _holdLogged > TimeSpan.FromHours(2)) { _holdLogged = ctx.Utc; ctx.Event(AreaId, "hold-cvc", why); }
        var until = start + TimeSpan.FromMinutes(1);
        return Decision.Wait(until < ctx.Utc + TimeSpan.FromMinutes(31) ? until : ctx.Utc + TimeSpan.FromMinutes(31), why);
    }

    /// <summary>
    /// Bot round 43: the crypt keys come back at 00:00 UTC (the account snapshots: 0 to 12 at 11:00:17 local, UTC+11, on three accounts and several crypts), not at the day record's 10:00 UTC
    /// reset. The runs and keys used today are counted per UTC date (the day record spans 00:00 to 10:00 UTC of the previous key day, which showed "6 of 18 keys used" after the keys were back).
    /// </summary>
    public static string KeyCount(DateTime utc, string faction, string what) => $"{AreaId}:{faction}:{what}@{utc:yyyyMMdd}";

    /// <summary>The moment the crypt keys next come back (00:00 UTC plus the bot's margin).</summary>
    public static DateTime NextKeyReset(DateTime utc) => NextUtcDay(utc);

    private static DateTime NextUtcDay(DateTime utc) => utc.Date.AddDays(1).AddMinutes(3);
}
