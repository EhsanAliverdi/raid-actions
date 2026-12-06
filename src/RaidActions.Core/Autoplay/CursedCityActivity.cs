using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Cursed City asks of the game (the live game: a fresh account read, Manage team's gear commands, the Cursed City screens).</summary>
public interface ICursedCityGame
{
    /// <summary>The raid-actions options of this account (the Cursed City cap per turn).</summary>
    BotOptions LoadBotOptions() => new();

    /// <summary>The plan from a fresh account read (<see cref="CursedCityPlanner"/>): keys, levels, the next level and its team.</summary>
    /// <param name="forQuest">A quest asks for cleared stages: a beaten level first (<see cref="CursedCityPlanner.Plan"/>).</param>
    Task<CursedCityPlan> PlanAsync(int lossesToSkip, IReadOnlySet<int> skip, bool allowRisky, string? difficulty, bool forQuest, CancellationToken ct);

    /// <summary>Gears these unused champions from the inventory (Prepare) for the level; vault members are taken out first.</summary>
    Task<string> GearAsync(CcLevel level, IReadOnlyList<int> ids, bool dryRun, CancellationToken ct);

    /// <summary>Takes all gear off these champions (they stay in the champion list).</summary>
    Task<string> RemoveGearAsync(IReadOnlyList<int> ids, bool dryRun, CancellationToken ct);

    /// <summary>One battle of the level with its team (the team screen set to exactly those champions); a dry run shows Start.</summary>
    Task<BattleOutcome> FightAsync(CcLevel level, bool dryRun, CancellationToken ct);

    /// <summary>
    /// The level's team set on its team screen without fighting (vault members taken out for real first): NotStarted when the game took
    /// every member, Retry when some cannot join (the plan is made again). So no champion gets gear for a team the game will not take.
    /// </summary>
    Task<BattleOutcome> CheckTeamAsync(CcLevel level, CancellationToken ct) => Task.FromResult(new BattleOutcome(BattleResult.NotStarted, "not checked"));

    /// <summary>
    /// The simulator's view of a level (Ehsan 2026-11-20): <paramref name="searchTeam"/> true: the best team the simulator finds over the account's champions
    /// (StageTeam.Best, vaults included, minutes: the caller caches it), simulated as the bot will gear it; false: the win rate of the level's own team.
    /// Null: no forecast (the level is not in the static data).
    /// </summary>
    Task<CcSim?> SimulateAsync(CcLevel level, bool searchTeam, CancellationToken ct) => Task.FromResult<CcSim?>(null);

    /// <summary>The level with these champions as its team, their gear / vault state read fresh from the account.</summary>
    Task<CcLevel> WithTeamAsync(CcLevel level, IReadOnlyList<int> ids, CancellationToken ct) => Task.FromResult(level);
}

/// <summary>A simulated team for a level: its champions, the simulated win rate after the bot's gear-up, and the simulator's note.</summary>
public sealed record CcSim(List<int> Ids, List<string> Names, double WinRate, string Text);

/// <summary>
/// Cursed City (Auto Play, plan/cursed-city.md, Ehsan 2026-10-29): each turn, a fresh plan (keys, levels, the next level and the team
/// built for its criterion); the gear of champions this bot geared that the next level does not use is removed; the next team's unused
/// members (no gear, not locked or frozen) are geared from the inventory; one battle. Keys used up: the remaining gear it added comes
/// off. A level lost <see cref="CursedCityPlaySettings.LossesToSkip"/> times in the rotation is skipped by the planner.
/// </summary>
public sealed class CursedCityActivity(ICursedCityGame game) : IActivity
{
    public const string AreaId = "cursed-city";
    public string Id => AreaId;
    public string Name => "Cursed City";

    private static readonly TimeSpan PlanStale = TimeSpan.FromMinutes(10);
    private CursedCityPlan? _plan;
    private DateTime _planAt;
    private bool _planForQuest;
    private string? _lastWhy;
    private readonly HashSet<int> _geared = [];
    private readonly HashSet<int> _dryShown = [];
    private int _battles, _wins, _losses, _opened;
    /// <summary>Today's simulator results per stage id (one team search per level per day, reused); a null entry: no forecast for the level.</summary>
    private readonly Dictionary<int, CcSim?> _sim = [];
    /// <summary>Levels whose simulated team the game would not take (locked champions): today they use the planner's team, simulated as it is.</summary>
    private readonly HashSet<int> _simOwnTeam = [];
    private readonly Dictionary<int, int> _simRefusals = [];
    private DateOnly _simDay;
    private bool _fromSim;

    /// <summary>Team searches run beside the bot (bot round 3): a level's search takes minutes, so it never holds a turn; the level is judged when its result is in.</summary>
    private readonly BackgroundSearch<int, CcSim?> _search = new();
    private readonly HashSet<int> _simFailed = [];
    private DateTime _searchWaitUntil = DateTime.MinValue;

    /// <summary>How long a turn waits for a search it just asked for (a quick one is used at once); tests set it to zero.</summary>
    public TimeSpan SearchGrace { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>When nothing can be played and searches are running, the area looks again after this.</summary>
    public static readonly TimeSpan SearchRecheck = TimeSpan.FromMinutes(1);

    /// <summary>Levels searched ahead at once (running and waiting): the search is CPU the live bot shares, so only the next few levels.</summary>
    public const int SearchAhead = 3;

    /// <summary>The play gate (Ehsan 2026-11-20, replacing the level-50 readiness rule and the 70% push gate): a level, beaten or not, is played when the
    /// simulator's best team for it wins over 30% after the bot's gear-up; the highest such level first.</summary>
    public const double PushThreshold = 0.30;

    public bool IsEnabled(AutoplaySettings settings) => settings.CursedCity.Enabled;

    /// <summary>The champions this bot geared and has not stripped yet (from today's events, so a restart still removes them).</summary>
    public void Restore(IEnumerable<AutoplayEvent> events)
    {
        foreach (var e in events.Where(e => e.Area == AreaId))
        {
            var ids = System.Text.RegularExpressions.Regex.Matches(e.Text, @"#(\d+)").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            if (e.Kind == "gear") foreach (var id in ids) _geared.Add(id);
            // Today's losses count after a restart too: a replay that failed is not paid for again (2026-11-02).
            if (e.Kind == "battle" && e.Text.StartsWith("Defeat", StringComparison.Ordinal)) _questLosses++;
            if (e.Kind == "remove") foreach (var id in ids) _geared.Remove(id);
        }
    }

    /// <summary>Time this bot has spent playing Cursed City for progress (a bot is one account turn); the cap is <see cref="BotOptions.CursedCityMinutesPerTurn"/>.</summary>
    private TimeSpan _spent;
    private bool _capSaid;
    /// <summary>Nothing new can be won today (the sim's verdict on every open level): not read again before this time (a new day, or 2 hours).</summary>
    private DateTime _nothingNewUntil = DateTime.MinValue;
    public static readonly TimeSpan NothingNewRecheck = TimeSpan.FromHours(2);

    private TimeSpan Cap => TimeSpan.FromMinutes(Math.Max(0, game.LoadBotOptions().CursedCityMinutesPerTurn));

    public Decision Decide(PlayContext ctx)
    {
        var s = ctx.Settings.CursedCity;
        // Owner 2026-12-07: progress only, and a share of the turn. A quest's levels are exempt (quests drive the order).
        var gearOut = s.RemoveGearAfter && _geared.Count > 0;   // gear this bot added still comes off first
        if (!gearOut && !ForQuest(ctx) && _spent >= Cap) return Decision.Wait(ctx.Utc.AddMinutes(30), $"Cursed City has had its {Cap.TotalMinutes:0} min of this turn");
        if (!gearOut && !ForQuest(ctx) && ctx.Utc < _nothingNewUntil && _plan is not null) return Decision.Wait(_nothingNewUntil, "nothing new can be won (cleared levels are not farmed)");
        if (_searchWaitUntil > DateTime.MinValue && _plan is not null)
        {
            if (ctx.Utc < _searchWaitUntil) return Decision.Wait(_searchWaitUntil, "team search running in the background");
            // Bot round 25: no search finished yet (the game's map is not walked to find that out): look again in a minute.
            if (_search.Completed == 0) { _searchWaitUntil = ctx.Utc + SearchRecheck; return Decision.Wait(_searchWaitUntil, "team search running in the background"); }
            return Decision.Now("team search ready");
        }
        if (_plan is null || ctx.Utc - _planAt > PlanStale || _planForQuest != ForQuest(ctx)) return Decision.Now("reading Cursed City");
        if (Next(s, ctx.DryRun) is { } why) return Decision.Now(why);
        return Decision.Wait(ctx.Utc + TimeSpan.FromHours(1), _plan.Next is null ? _plan.Why : $"{Math.Floor(_plan.Keys):0} key(s): waiting for keys");
    }

    /// <summary>
    /// Bot round 25 (BlackLord65, 25 Nov: searches that took seconds were judged 19 minutes to 2 hours later because the area that waits for a result sits behind
    /// every area that always has something to do, and the slice ended first): a finished search is read at the next turn, whatever the order.
    /// </summary>
    public bool Urgent(PlayContext ctx) => _plan is not null && _searchWaitUntil > DateTime.MinValue && ctx.Utc >= _searchWaitUntil && _search.Completed > 0;

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var began = ctx.Utc;
        try { return await PlayTurnAsync(ctx, ct); }
        finally
        {
            if (!_planForQuest) _spent += ctx.Utc - began;
            if (!_planForQuest && !_capSaid && _spent >= Cap)
            {
                _capSaid = true;
                ctx.Event(AreaId, "cap", $"stops for this turn: {_spent.TotalMinutes:0.#} of {Cap.TotalMinutes:0} min used");
            }
        }
    }

    private async Task<string> PlayTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var s = ctx.Settings.CursedCity;
        _planForQuest = ForQuest(ctx);
        if (_simDay != DateOnly.FromDateTime(ctx.Utc)) { _nothingNewUntil = DateTime.MinValue; _simDay = DateOnly.FromDateTime(ctx.Utc); _sim.Clear(); _simOwnTeam.Clear(); _simRefusals.Clear(); _search.Clear(); _simFailed.Clear(); }
        _searchWaitUntil = DateTime.MinValue;
        _plan = await game.PlanAsync(Math.Max(1, s.LossesToSkip), _dryShown, s.TryRisky, s.Difficulty, _planForQuest, ct);
        _planAt = ctx.Utc;
        var level = _plan.Next;
        _fromSim = false;
        string? simWhy = null;
        if (!_planForQuest && !ctx.DryRun)
        {
            // The simulator chooses (highest level first, not beaten ones before beaten ones): one new team search per turn, each level once a day.
            var (chosen, searching) = await ChooseBySimAsync(s, ctx, level, ct);
            level = chosen;
            if (level is null && !searching) _nothingNewUntil = ctx.Utc + NothingNewRecheck;
            if (searching && level is null) _searchWaitUntil = ctx.Utc + SearchRecheck;
            _plan = _plan with { Next = level };   // Decide() and the status follow the simulator's choice
            if (level is null && searching) simWhy = "team search running in the background (looking again in a minute)";
            else if (level is null) simWhy = "nothing new can be won: no open level the simulator's best team wins over " + PushThreshold.ToString("P0") + " today (cleared levels are not farmed)";
        }
        var playable = level is not null && Spendable(s) >= Cost(level) && level.Team.Feasible && !_dryShown.Contains(level.Stage.Id);
        // Nothing to play: why, once per reason (seen 2026-10-31: a whole day without one line from Cursed City).
        var whyNot = simWhy ?? _plan.Why;
        if (!playable && whyNot != _lastWhy) ctx.Event(AreaId, "plan", $"nothing to play: {whyNot}");
        _lastWhy = playable ? null : whyNot;

        // Gear this bot added that the next level does not use (or all of it when no level is played now): off again.
        var keep = playable ? level!.Team.Members.Select(m => m.Id).ToHashSet() : [];
        // Ehsan 2026-11-27 (22 min gear-up): gear came off Fleshmonger after level 3 and went back on 5 minutes later for level 4. While keys
        // remain, champions in any other level's winning team found today keep their gear too; all of it comes off when the keys run out.
        if (Spendable(s) >= 1)
            foreach (var r in _sim.Values)
                if (r is not null && r.WinRate > PushThreshold) keep.UnionWith(r.Ids);
        var strip = _geared.Where(id => !keep.Contains(id)).ToList();
        if (s.RemoveGearAfter && strip.Count > 0 && !ctx.DryRun)
        {
            var done = await game.RemoveGearAsync(strip, ctx.DryRun, ct);
            foreach (var id in strip) _geared.Remove(id);
            ctx.Event(AreaId, "remove", $"gear off {string.Join(", ", strip.Select(i => $"#{i}"))} (not in the next level's team). {done}");
            return "gear removed";
        }
        if (!playable) return "";
        ctx.Report("Cursed City: " + CursedCityPlanner.Where(level!.Stage), _plan.Why ?? "keys to spend", 1, 3, "reading the team");

        var gearNow = s.GearUnused ? level!.Team.Members.Where(m => m.GetsGear && !_geared.Contains(m.Id)).Select(m => m.Id).ToList() : [];
        // Before gear is moved: the level's team list read once end to end (no slot clicks), so gear goes only to champions the level takes
        // (2026-10-30: 21 pieces moved to three champions level 3 then refused). Then gear, then the level with the team set once.
        if (gearNow.Count > 0 && !ctx.DryRun)
        {
            var check = await game.CheckTeamAsync(level!, ct);
            if (check.Result == BattleResult.Retry)
            {
                ctx.Event(AreaId, "team", $"{CursedCityPlanner.Where(level!.Stage)}: {check.Text}");
                SimTeamRefused(level.Stage.Id);
                _planAt = DateTime.MinValue;
                return "";
            }
        }
        if (gearNow.Count > 0 && !ctx.DryRun)
        {
            // Bot round 43 (22 min of gear moves, 0 battles on 163404481): only when the turn has time for the move and the battles it serves.
            var recent = ctx.Host.RecentEvents();
            var (go, why) = GearBudget.Decide(gearNow.Count * 6, (int)Math.Max(0, Spendable(s)), ctx.TurnLeft, GearBudget.PieceSeconds(recent.Where(e => e.Kind == "timing").Select(e => e.Text)),
                GearBudget.BattleSeconds(recent, AreaId));
            if (!go)
            {
                ctx.Event(AreaId, "skip", $"gear move put off: {why}");
                ctx.Hold(AreaId, ctx.Utc + GearBudget.Defer, "a gear move was put off: no time for it and its battles in this turn", record: false);
                return "";
            }
        }
        if (gearNow.Count > 0)
        {
            await ctx.ThinkAsync(ct);
            ctx.Report("Cursed City: " + CursedCityPlanner.Where(level!.Stage), _plan.Why ?? "keys to spend", 2, 3, $"gearing up {gearNow.Count} champion(s)");
            var done = await game.GearAsync(level!, gearNow, ctx.DryRun, ct);
            if (!ctx.DryRun) foreach (var id in gearNow) _geared.Add(id);
            ctx.Event(AreaId, "gear", $"{CursedCityPlanner.Where(level!.Stage)}: {string.Join(", ", level.Team.Members.Where(m => gearNow.Contains(m.Id)).Select(m => $"{m.Name} #{m.Id}"))}. {done}");
            if (!ctx.DryRun) return "team geared";
        }

        await ctx.ThinkAsync(ct);
        var outcome = await game.FightAsync(level!, ctx.DryRun, ct);
        var where = CursedCityPlanner.Where(level!.Stage);
        if (outcome.Result == BattleResult.Retry)
        {
            // The game locks some champions in the city: plan again without them (their stand-ins get gear first).
            ctx.Event(AreaId, "team", $"{where}: {outcome.Text}");
            SimTeamRefused(level.Stage.Id);
            _planAt = DateTime.MinValue;
            return "";
        }
        if (outcome.Result == BattleResult.NotStarted)
        {
            _dryShown.Add(level.Stage.Id);
            ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{where}: {outcome.Text}");
            return "";
        }
        _battles++;
        if (outcome.Result == BattleResult.Victory)
        {
            _wins++;
            if (!level.Stage.Beaten) _opened++;
            ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(n => n.Kind == QuestNeedKind.CursedCity ? n with { Remaining = n.Remaining - 1 } : n).Where(n => n.Remaining > 0)];
        }
        else
        {
            _losses++;
            if (_planForQuest) _questLosses++;
        }
        ctx.Event(AreaId, "battle", $"{outcome.Result} {where} ({level.Criterion}; team {string.Join(", ", level.Team.Members.Select(m => m.Name))}). {outcome.Text}{outcome.TeamTag}");
        _plan = _plan with { Next = null }; // read again next turn: results and keys changed
        _planAt = DateTime.MinValue;
        return $"{outcome.Result}: {where}";
    }

    /// <summary>The game would not take the simulated team: the level falls back to the planner's team (simulated as it is) for the day.</summary>
    private void SimTeamRefused(int stageId)
    {
        if (!_fromSim) return;
        _sim.Remove(stageId);
        // The search leaves out the champions known locked (the team screen's list is learnt on the refusal), so the level is searched again once
        // with them excluded; a second refusal falls back to the planner's team.
        _simRefusals[stageId] = _simRefusals.GetValueOrDefault(stageId) + 1;
        if (_simRefusals[stageId] >= 2) _simOwnTeam.Add(stageId);
    }

    /// <summary>
    /// The level to play by the simulator: candidates are the reachable levels of the plan's difficulty (not lost too often, a team that meets the criterion
    /// possible), not beaten ones first, higher first; each is searched once a day (<see cref="ICursedCityGame.SimulateAsync"/>) and the first whose best team
    /// wins over <see cref="PushThreshold"/> is played with that team. Searching: no level is ready to play and searches are still running (looked at again in a minute).
    /// With no forecast from the game, the planner's level as it is.
    /// </summary>
    private async Task<(CcLevel? Level, bool Searching)> ChooseBySimAsync(CursedCityPlaySettings s, PlayContext ctx, CcLevel? planned, CancellationToken ct)
    {
        var plan = _plan!;
        // Owner 2026-12-07: no farming of a cleared level (BlackLord played level 25 125 times); only levels not beaten yet are candidates.
        if (planned is { Stage.Beaten: true }) planned = null;
        var candidates = plan.Levels.Where(l => !l.Stage.Beaten && l.Stage.Difficulty == plan.Difficulty && l.Reachable && !l.Unbeatable && l.Team.Feasible
                && !_dryShown.Contains(l.Stage.Id) && !_simFailed.Contains(l.Stage.Id) && Spendable(s) >= Cost(l))
            .OrderBy(l => l.Stage.Beaten).ThenBy(l => l.Stage.District.Contains("MainBoss", StringComparison.Ordinal))
            .ThenByDescending(l => l.Stage.Number).ThenByDescending(l => l.Stage.District).ToList();
        var pending = 0;
        foreach (var c in candidates)
        {
            var own = _simOwnTeam.Contains(c.Stage.Id);
            if (!_sim.TryGetValue(c.Stage.Id, out var r))
            {
                // The search runs beside the bot: a result that is not in yet skips the level for now (the next ones are searched while this one runs).
                if (pending >= SearchAhead) break;
                Task<CcSim?> Work(CancellationToken t) => game.SimulateAsync(c, !own, t);
                var state = _search.Poll(c.Stage.Id, Work, out r, out var error);
                if (state == SearchState.Pending && pending == 0)
                {
                    await _search.WaitAsync(c.Stage.Id, SearchGrace, ct);
                    state = _search.Poll(c.Stage.Id, Work, out r, out error);
                }
                if (state == SearchState.Pending) { pending++; continue; }
                if (state == SearchState.Failed)
                {
                    _simFailed.Add(c.Stage.Id);
                    ctx.Event(AreaId, "sim", $"{CursedCityPlanner.Where(c.Stage)}: the team search failed ({error?.GetType().Name}: {error?.Message}); the level is left for today");
                    continue;
                }
                _search.Remove(c.Stage.Id);
                _sim[c.Stage.Id] = r;
                if (r is null) return (planned, false);   // the game has no forecast: the planner's choice
                var verdict = r.WinRate > PushThreshold ? "played" : $"not played today (needs over {PushThreshold:P0})";
                ctx.Event(AreaId, "sim", $"{CursedCityPlanner.Where(c.Stage)}: {(c.Stage.Beaten ? "beaten" : "not beaten")}; best team {string.Join(", ", r.Names)} " +
                    $"(#{string.Join(", #", r.Ids)}): simulated win {r.WinRate:P0} after gear-up: {verdict}. {r.Text}");
            }
            if (r is null) return (planned, false);
            if (r.WinRate <= PushThreshold) continue;
            _fromSim = !own;
            return (own ? c : await game.WithTeamAsync(c, r.Ids, ct), false);
        }
        return (null, pending > 0);
    }

    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx) =>
        [DayItemKit.Fights(ctx, Id, "Keys", "Cursed City", _plan is { } p ? (int)Math.Floor(p.Keys) : null, _plan is { } p0 && Math.Floor(p0.Keys) < 1 ? "no key now" : null)];

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.CursedCity;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Battles"] = _battles, ["Wins"] = _wins, ["Losses"] = _losses, ["Levels opened"] = _opened, ["Geared now"] = _geared.Count };
        if (_plan is { } p) counters["Keys"] = (int)Math.Floor(p.Keys);
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next try"] = u;
        var detail = decision.Why + (_plan?.Next is { } n ? $"; next: {CursedCityPlanner.Where(n.Stage)} ({n.Criterion})" : "");
        return new AreaStatus(Id, Name, s.Enabled, state, detail, decision.UntilUtc, counters, timers);
    }

    /// <summary>Why to act now, or null: a level to play with keys for it, or gear to take back off.</summary>
    private string? Next(CursedCityPlaySettings s, bool dryRun)
    {
        if (_plan is null) return null;
        var level = _plan.Next;
        var playable = level is not null && Spendable(s) >= Cost(level) && level.Team.Feasible && !_dryShown.Contains(level.Stage.Id);
        if (playable) return $"{CursedCityPlanner.Where(level!.Stage)}: {level.Criterion}";
        if (s.RemoveGearAfter && !dryRun && _geared.Count > 0) return "keys used: taking the added gear back off";
        return null;
    }

    /// <summary>The quest "Clear N Stages in the Cursed City" is open (Ehsan 2026-10-31: beaten levels pass it).</summary>
    private bool ForQuest(PlayContext ctx) => ctx.QuestLeft(QuestNeedKind.CursedCity) > 0 && _questLosses < ctx.Settings.Rules.CursedCityMaxReplayLosses;

    /// <summary>
    /// Keys and nothing the spare team can play (2026-11-01: 8 keys idle; Ehsan: "nothing stays at its cap"): beaten levels with the strong team, as a quest
    /// plays them, for a while; then the plain plan again, so a new rotation's open levels come first.
    /// </summary>

    // Quest replays lost (2026-11-01: a spare team lost a beaten level, 20 minutes a try): after Rules.CursedCityMaxReplayLosses the quest is given up.
    private int _questLosses;

    private double Spendable(CursedCityPlaySettings s) => Math.Floor(_plan?.Keys ?? 0) - Math.Max(0, s.KeepKeys);

    /// <summary>Keys a battle of the level costs (start and finish price; 1 when the level names none).</summary>
    public static double Cost(CcLevel l) =>
        Math.Max(1, l.Stage.StartPrice.GetValueOrDefault("CursedCity_Key") + l.Stage.FinishPrice.GetValueOrDefault("CursedCity_Key"));
}
