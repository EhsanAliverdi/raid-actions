using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>The rotation as the banner shows it: this account's name, the next account, when this turn ends (UTC).</summary>
public sealed record TurnView(string Who, string? To, DateTime? EndsUtc);

/// <summary>Where the engine runs: time, waiting, the settings and stop files, the person's input, the status and the event log.</summary>
public interface IAutoplayHost
{
    DateTime UtcNow { get; }
    Random Random { get; }
    int ProcessId { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken ct);
    AutoplaySettings LoadSettings();
    bool StopRequested();

    /// <summary>When the app asked for a pause (UTC); null: not paused. While it is set the bot sends no input.</summary>
    DateTime? PausedSince() => null;

    /// <summary>The banner's "Resume now" was asked while the bot waits for the person's input to go quiet: true once (the request is consumed).</summary>
    bool TakeResumeNow() => false;

    /// <summary>The banner's "Next account" was asked (next-account.request, bot round 12): the turn ends after the current action. Not consumed here: the command removes it when it switches.</summary>
    bool NextAccountAsked() => false;

    /// <summary>The pause begins: the host lets go of any held input.</summary>
    void PauseBegan() { }

    /// <summary>
    /// The pause ended after <paramref name="pausedFor"/>: the host moves the rotation slice's clock on by it and re-reads the game. Null: go on with the
    /// account the bot plays; else why this run ends (<see cref="PauseGate.NowOn"/>, <see cref="PauseGate.SwitchBack"/>, <see cref="PauseGate.GameClosed"/>).
    /// </summary>
    string? PauseEnded(TimeSpan pausedFor) => null;

    /// <summary>The last time the person (not the bot) used the mouse or keyboard; null when unknown.</summary>
    DateTime? PersonLastInputUtc();

    /// <summary>Why no input can reach the game now (a disconnected or locked Windows session); null when it can.</summary>
    string? InputBlocked() => null;

    void WriteStatus(AutoplayStatus status);
    void Event(AutoplayEvent e);

    /// <summary>Yesterday's and today's events, for what earlier runs learned (holds).</summary>
    IReadOnlyList<AutoplayEvent> RecentEvents() => [];

    /// <summary>Why this account's turn ends now, to play another one (raid-extractor's account pool); null: it goes on. Asked between turns only.</summary>
    string? RotateDue(DateTime? nextUsefulUtc) => null;

    /// <summary>The areas that want to act now (this loop): only their open tasks can hold the turn past its time (2026-11-20: a vault put-back of an area that was waiting held the turn for nothing).</summary>
    void Acting(IReadOnlySet<string> areaIds) { }

    /// <summary>The game is stuck on a screen the bot cannot leave: restart it and start a new bot (the live host does not return).</summary>
    void RestartStuckGame(string why) { }

    /// <summary>For the banner: this account's name, the account the rotation goes to next, and when this turn ends (UTC); null: no rotation.</summary>
    TurnView? BannerTurn() => null;

    /// <summary>How long this account waits after its turn while the others play (the other enabled accounts' turns); null: no rotation.</summary>
    TimeSpan? AwayAfterTurn() => null;
    /// <summary>Another account of the pool can be played now, whatever this turn's time or hold (the account taken by another device).</summary>
    bool CanRotate() => false;

    /// <summary>Bot round 43: the time left in this account's turn (a gear move is started only when it fits); null: no rotation or not known (no limit).</summary>
    TimeSpan? TurnLeft() => null;

    /// <summary>What each area knew when the last bot on this account stopped (<see cref="IActivity.SaveState"/>), by area id; empty: nothing saved.</summary>
    IReadOnlyDictionary<string, string> LoadActivityState() => new Dictionary<string, string>();

    /// <summary>Keeps what each area knows for the next bot on this account (rotation restarts the bot every turn).</summary>
    void SaveActivityState(IReadOnlyDictionary<string, string> states) { }

    /// <summary>This account's tasks (raid-extractor plan/todo-list.md step 2: follow-ups, checkpoints); null without a store.</summary>
    ITaskBook? Tasks => null;

    /// <summary>The dungeons (Energy regions: "SpiritKeep") known to be closed on this UTC day from the schedule (seen closed on this weekday); empty when unknown.</summary>
    IReadOnlySet<string> ClosedBySchedule(DateTime utc) => new HashSet<string>();

    /// <summary>Keeps the last quest read for the app's To-do page (every open quest and what the bot does about it).</summary>
    void SaveQuests(QuestSnapshot snapshot) { }

    /// <summary>The last quest read kept by <see cref="SaveQuests"/> (by an earlier bot on this account too); null when none.</summary>
    QuestSnapshot? LoadQuests() => null;

    /// <summary>The day record kept for this game day (UTC date), by an earlier bot on this account too; null when none (a new record starts).</summary>
    DayRecord? LoadDay(DateTime utc) => null;

    /// <summary>Keeps the day record (today-&lt;date&gt;.json) for the next bot and the banner.</summary>
    void SaveDay(DayRecord day) { }

    /// <summary>Keeps the turn review (review-&lt;game day&gt;.jsonl, bot round 42) for the banner's "Last turn" tab and the owner.</summary>
    void SaveReview(TurnReviewRecord review) { }

    /// <summary>The turns already reviewed for a game day (bot round 43: the day's resource totals add to them); empty when none.</summary>
    List<TurnReviewRecord> ReviewsOf(string day) => [];

    /// <summary>The account's last reviewed turn from before this one (its end read: what regenerated and was lost while the account waited); null when none.</summary>
    TurnReviewRecord? LastReview() => null;

    /// <summary>Keeps the energy plan of the day (energy-today.json, bot round 30) for the app's "Energy today" page.</summary>
    void SaveEnergyToday(RaidExtractor.Autoplay.EnergyToday plan) { }

    /// <summary>Every quest of the read, done ones too (the app's quest table).</summary>
    void SaveQuestBoard(QuestBoard board) { }
}

/// <summary>
/// The scheduler: before every turn it re-reads the settings (master switch, area switches) and the stop request, keeps to the
/// active hours and breaks, keeps its hands off while the person uses the PC, asks each enabled activity what it wants, runs one
/// turn of the first that wants to act now (activities are in priority order), else waits until the earliest time one wants.
/// An error sends the game home and backs off (30 s, 60 s, ...); too many in a row stop the bot. The status file is written on
/// every pass (at least every 5 s).
/// </summary>
public sealed class AutoplayEngine(IReadOnlyList<IActivity> activities, IPlayGame game, IAutoplayHost host, bool dryRun)
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    private readonly List<AutoplayEvent> _recent = [];
    private readonly List<AutoplayEvent> _turnEvents = [];
    private DateTime _turnStart;
    private TurnReviewRecord? _lastReview;
    private const int MaxTurnsInARow = 3;
    private string? _lastArea;
    private int _sameArea;
    private readonly Dictionary<string, int> _playedAt = [];
    private readonly DueTracker _due = new();
    private int _turnNumber;
    private bool _fairOwed;
    // Energy at its cap played no run twice in this bot run: it no longer takes every pick (owner 2026-12-10 rule, guarded against starving the other areas).
    private bool _energyStalled;
    /// <summary>Picks in a row that went to another area while the energy sat at its cap with something to play.</summary>
    private int _energyPassedOver;
    // A chain at the cap is under way: only Clan Boss, Tag Team Arena, Classic Arena near its cap and overdue content end it.
    private bool _protectedChain;
    // Energy turns at the cap that played no run in this bot run.
    private int _energyNoRun;
    /// <summary>When each area last had a turn on this account, kept across bots (each account's 30 minutes is a new bot, so the turn numbers start over).</summary>
    private Dictionary<string, DateTime> _lastPlayedUtc = [];
    private const string PlayedKey = "engine:played";
    private DateTime _resourcesAt = DateTime.MinValue;

    /// <summary>Quests as if read (autoplay --test-quest): to try an area's quest on the live game when no such quest is open.</summary>
    public IReadOnlyList<QuestNeed> StartNeeds { get; init; } = [];
    private string _engine = "starting", _detail = "";
    private string? _now;
    private DateTime _nowWritten;
    private DateTime? _next;
    private PlayContext? _ctx;
    private List<IActivity> _enabledOrder = [];
    private IActivity? _current;
    private Dictionary<string, Decision> _decisions = [];

    /// <summary>Turns run (one battle, one refresh, ...).</summary>
    public int Turns { get; private set; }

    /// <param name="once">Stop when no activity wants to act now (instead of waiting): a dry run, a test, a single session.</param>
    /// <returns>Why the engine stopped.</returns>
    /// <summary>A locked area is tried again after this.</summary>
    public static readonly TimeSpan LockedHold = TimeSpan.FromHours(6);

    /// <summary>A read failing because the game's model is gone (it reloaded: logged out, e.g. the account opened on another device).</summary>
    public static bool GameReloaded(string error) => error.Contains("AppModel", StringComparison.Ordinal) && error.Contains("implausible pointer 0x0", StringComparison.Ordinal);

    /// <summary>An error that names the game's Re-log in button (its message box offers no other way out).</summary>
    public static bool ReloginBox(string error) => error.Contains("Re-log in", StringComparison.OrdinalIgnoreCase);

    /// <summary>How the host's block reason starts when the account is open on another device (LivePlayGame.SessionTaken).</summary>
    public const string AnotherDevice = "the account is open on another device";
    /// <summary>The input layer's message when Windows keeps the game behind another window (MouseInput.EnsureForeground).</summary>
    public const string NoFront = "Could not bring the game window to the front.";

    /// <summary>An area that failed this many turns in a row waits <see cref="AreaErrorHold"/>; the others go on.</summary>
    public const int AreaErrorsToHold = 2;

    public static readonly TimeSpan AreaErrorHold = TimeSpan.FromHours(1);

    private readonly Dictionary<string, int> _areaErrors = [];

    private string? _blockedSaid;

    /// <summary>The area the plan puts first (an open follow-up, then a daily quest due soon), among those that want to act; null: none.</summary>
    private IActivity? PlanFirst(PlannerSettings p, List<IActivity> enabled, DateTime now)
    {
        if (host.Tasks is not { } book || !(p.FollowUpsFirst || p.QuestTasks)) return null;
        IReadOnlyList<TaskRow> open;
        try { open = book.OpenTasks(); }
        catch (Exception e) when (e is InvalidOperationException or System.Data.Common.DbException) { return null; }
        var wanting = enabled.Where(a => _decisions[a.Id].Act).ToList();
        if (p.FollowUpsFirst && wanting.FirstOrDefault(a => open.Any(t => t.Area == a.Id && t.FollowUpDue(now))) is { } followUp) return followUp;
        if (p.QuestTasks && p.QuestDeadlineHours > 0 && wanting.FirstOrDefault(a => QuestTasks.DueSoon(open, a.Id, now, p.QuestDeadlineHours) is not null) is { } quest) return quest;
        return null;
    }

    private DateTime? _yieldSaidFor;

    /// <summary>
    /// The same last input of the person: the host works it out as now minus the milliseconds since it (GetLastInputInfo against the tick count), so each call
    /// differs by a few milliseconds (2026-11-25 17:08: the "hands off" line came every 5 s for two minutes, 17 times, for one input). Within two seconds is the same one.
    /// </summary>
    /// <summary>
    /// Where a bug in our own code threw (2026-11-25 13:44: "Index was out of range" three times in a row stopped the bot and nothing in the logs said where): the first
    /// frame of the stack inside the bot's namespaces, for the exception types that are never the game's doing. Empty for everything else.
    /// </summary>
    public static string CodeSite(Exception e)
    {
        if (e is not (ArgumentException or IndexOutOfRangeException or NullReferenceException or InvalidOperationException or KeyNotFoundException or InvalidCastException or FormatException)) return "";
        foreach (var line in (e.StackTrace ?? "").Split((char)10))
        {
            var t = line.Trim();
            if (!t.StartsWith("at Raid", StringComparison.Ordinal)) continue;
            var cut = t.IndexOf(" in ", StringComparison.Ordinal);
            if (cut > 0) t = t[..cut];
            return " [" + t + "]";
        }
        return "";
    }

    public static bool SameInput(DateTime? said, DateTime now) => said is { } d && (now - d).Duration() < TimeSpan.FromSeconds(2);

    public async Task<string> RunAsync(bool once, CancellationToken ct)
    {
        _once = once;
        var settings = host.LoadSettings();
        // The quests read first in every run (Ehsan 2026-11-09: the player may finish a mission on another device while the bot is away, e.g. the
        // Spirit Keep potions on Monday at 11:10; the bot coming at 14:00 must not act on the old read): the read closes the tasks of quests gone.
        var ctx = _ctx = new PlayContext(settings, game, host, dryRun, Remember) { QuestNeeds = [.. StartNeeds], QuestsStale = StartNeeds.Count == 0 };
        ctx.Reported = () => { if (host.UtcNow - _nowWritten >= TimeSpan.FromSeconds(2) || _now is null) WriteStatus(); };
        // The day record (bot round 7): what the account's earlier bots did today; a new bot carries on from it.
        ctx.Day = host.LoadDay(host.UtcNow) is { } kept && kept.IsDay(host.UtcNow) ? kept : DayRecord.New(host.UtcNow);
        // The game's daily quests reset at 00:00 UTC, inside the record's day (12 Dec 11:02 Sydney, BlackLord65: yesterday's read had no Tag Team quest and
        // Faction Wars went first): a read from before today's 00:00 UTC is not used.
        if (StartNeeds.Count == 0 && ctx.Day.QuestsKnown && ctx.Day.QuestsReadUtc?.Date == host.UtcNow.Date) ctx.QuestNeeds = [.. ctx.Day.Needs];   // known today: planned on from the record (the read itself is skipped when no dot says otherwise)
        ctx.RestoreHolds(host.RecentEvents());
        // What the areas knew when the last bot here stopped (Ehsan 2026-11-06: "track stuff, don't just check them": the arena's board and refresh, the
        // reward checks' times), so a rotation's new bot does not go and look again.
        var saved = host.LoadActivityState();
        foreach (var a in activities)
            if (saved.TryGetValue(a.Id, out var state))
                try { a.LoadState(state, host.UtcNow); }
                catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or InvalidOperationException) { }
        if (saved.TryGetValue(PlayedKey, out var played))
            try { _lastPlayedUtc = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, DateTime>>(played) ?? []; }
            catch (System.Text.Json.JsonException) { }
        _turnStart = host.UtcNow;
        _lastReview = host.LastReview();   // before this turn's own line is written
        var errors = 0;
        var sessionEnd = host.UtcNow + Jitter(settings.Pacing.SessionMinutes);
        try
        {
            Remember(new AutoplayEvent(host.UtcNow, "engine", "start", dryRun ? "Auto Play started (dry run: nothing is spent or pressed for real)" : "Auto Play started"));
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                settings = ctx.Settings = host.LoadSettings();
                if (host.StopRequested()) return Stop("stopped from the app");
                if (!settings.Enabled) return Stop("Auto Play is switched off");
                if (host.PausedSince() is not null)
                {
                    var held = await HoldWhilePaused(false, ct);
                    sessionEnd += held.Span;
                    if (held.Reason is not null) return held.Reason;
                    continue;
                }
                var now = host.UtcNow;
                var p = settings.Pacing;
                // The banner's "Next account" (round 12): the turn ends here, between two actions (never inside a battle); the command holds the minutes left.
                if (!once && host.NextAccountAsked() && host.CanRotate()) return Stop("rotation: " + HeldTurns.Reason);

                if (p.NextActive(now.ToLocalTime()) is { } wake)
                {
                    await Idle("resting", $"outside the active hours ({p.ActiveFrom}–{p.ActiveTo})", wake.ToUniversalTime(), ct);
                    if (once) return Stop("outside the active hours");
                    continue;
                }
                if (p.SessionMinutes > 0 && p.BreakMinutes > 0 && now >= sessionEnd)
                {
                    var until = now + Jitter(p.BreakMinutes);
                    Remember(new AutoplayEvent(now, "engine", "break", $"a break until {until.ToLocalTime():HH:mm}"));
                    while (host.UtcNow < until && !host.StopRequested() && host.LoadSettings().Enabled && host.PausedSince() is null && !NextAsked()) await Idle("resting", "taking a break, like a person", until, ct);
                    sessionEnd = host.UtcNow + Jitter(p.SessionMinutes);
                    continue;
                }
                if (host.InputBlocked() is { } blocked)
                {
                    // The account is open on another device (Ehsan 2026-11-09: "if it is logged in from another device you switch account to the next
                    // and come back after the next account"): with other accounts to play, this account's turn ends now instead of waiting.
                    if (!once && blocked.StartsWith(AnotherDevice, StringComparison.Ordinal) && host.CanRotate())
                        return Stop("rotation: " + blocked);
                    // Nothing can be clicked (Remote Desktop disconnected, PC locked): wait, look again every minute, carry on after. Logged once per reason
                    // (2026-11-10 16:05-16:53: the bot waited 48 minutes and the log said nothing).
                    if (blocked != _blockedSaid) Remember(new AutoplayEvent(now, "engine", "wait", "no input reaches the game: " + blocked));
                    _blockedSaid = blocked;
                    // The game closed (crashed, or closed by hand to get past a stuck screen) is not waited out forever: after 5 minutes the game is started
                    // again (2026-12-02 21:14, 165181897: the bot waited with "Raid.exe is not running" until it was restarted by hand).
                    if (blocked.Contains(GameNotRunning, StringComparison.Ordinal))
                    {
                        _noGameSince ??= now;
                        if (now - _noGameSince >= NoGameRestartAfter)
                        {
                            _noGameSince = null;
                            Remember(new AutoplayEvent(now, "engine", "restart", $"the game has not been running for {NoGameRestartAfter.TotalMinutes:0} minutes: starting it again"));
                            host.RestartStuckGame(blocked);
                        }
                    }
                    else _noGameSince = null;
                    await Idle("waiting", "no input reaches the game: " + blocked, now + TimeSpan.FromMinutes(1), ct, untilOnly: true);
                    continue;
                }
                if (p.YieldToPersonMinutes > 0 && host.PersonLastInputUtc() is { } person && now - person < TimeSpan.FromMinutes(p.YieldToPersonMinutes) && now >= _noYieldUntil)
                {
                    // "Resume now" on the banner (not the app's pause): the person's input is ignored for a while, so the bot goes on at once.
                    if (host.TakeResumeNow())
                    {
                        _noYieldUntil = now + ResumeNowGrace;
                        Remember(new AutoplayEvent(now, "engine", "resume", $"Resume now from the banner: the bot goes on though the PC is in use (for {ResumeNowGrace.TotalMinutes:0} min)"));
                        continue;
                    }
                    // Said once per input (round 16: the bot's first read waited 75 to 128 s after a switch and nothing in the logs said why).
                    if (!SameInput(_yieldSaidFor, person))
                    {
                        _yieldSaidFor = person;
                        Remember(new AutoplayEvent(now, "engine", "yield", $"hands off: the last input on the PC was {(now - person).TotalSeconds:0} s ago; waiting until {person.AddMinutes(p.YieldToPersonMinutes).ToLocalTime():HH:mm:ss}"));
                    }
                    await Idle("yielding", "you are using the PC: hands off", person.AddMinutes(p.YieldToPersonMinutes), ct);
                    continue;
                }

                // The order set on the page; an area not in it keeps its place after those that are.
                var order = settings.AreaOrder;
                if (now >= _resourcesAt && activities.Any(a => a.IsEnabled(settings)))
                {
                    _resourcesAt = now + TimeSpan.FromMinutes(2);
                    // A game still logging in cannot be read (2026-11-01: this ended the bot): the next read tries again.
                    try { await ctx.ReadResourcesAsync(ct); }
                    catch (Exception e) when (e is not OperationCanceledException) { }
                }
                await CheckBackgroundBattles(ctx, ct);
                await LookAtVillageDots(ctx, ct);
                var enabled = activities.Where(a => a.IsEnabled(settings)).OrderBy(a => order.IndexOf(a.Id) is >= 0 and var at ? at : int.MaxValue).ToList();
                _enabledOrder = enabled;
                ctx.ChainBreak = self => ChainBreak(ctx, enabled, self, once);
                ctx.YieldTo = self => YieldTo(ctx, enabled, self);
                var accountLevel = ctx.LastResources?.Level is > 0 ? ctx.LastResources.Level : ctx.Day.Level;
                _decisions = activities.ToDictionary(a => a.Id, a => !a.IsEnabled(settings) ? Decision.Off("switched off")
                    : FeatureLevels.NotYet(a.Id, accountLevel) is { } closed ? Decision.Off(closed)
                    : ctx.Held(a.Id) is { } held ? Decision.Wait(held.Until, held.Why) : a.Decide(ctx));
                host.Acting(enabled.Where(a => _decisions[a.Id].Act).Select(a => a.Id).ToHashSet());
                if (enabled.Count == 0)
                {
                    if (once) return Stop("no area is switched on");
                    await Idle("waiting", "no area is switched on", null, ct);
                    continue;
                }
                // The step plan (bot round 32; owner 26 Nov: "the bot should handle these like a dynamic graph which is constantly changing, one step to the next"):
                // rebuilt before every step from the areas that want to act now. A step that advances an open quest goes first (energy ones first), a producer of keys
                // or energy before its consumer, a capped resource, a resource that expires at a fixed time, then the rest by value (the page's order).
                var wanting = enabled.Where(a => _decisions[a.Id].Act).ToList();
                _due.Update(wanting.Select(a => a.Id), now);
                var plan = StepPlan.Build(wanting, a => _decisions[a.Id], ctx.QuestLeft, PlanFirst(settings.Planner, enabled, now), a => a.Full(ctx), a => a.KeysExpiring(ctx),
                    a => a is ClassicArenaActivity arena && arena.NearCap(ctx), _lastArea);
                _plan = plan;
                var top = plan.FirstOrDefault();
                var act = top?.Area;
                var reason = top?.Why;
                // The low tiers (capped, expiring, the rest) step aside after three turns in a row so short-lived chances do not wait for a long area (2026-11-01); a quest
                // step may go twice as long (its work is bounded by the quest) before the next step of the plan gets a turn.
                var lowTier = top is not null && top.Tier >= StepTier.Expiring;
                var stepAside = act is not null && _sameArea >= (lowTier ? MaxTurnsInARow : 2 * MaxTurnsInARow);
                if (stepAside)
                {
                    // The one waiting longest among the low tiers, not the next in line: that one and the leader would take turns and the rest never play (2026-11-02);
                    // after a long quest chain, the plan's next step.
                    // Energy is last (owner 2026-12-07): a step aside goes to the limited content first and to energy only when nothing else is left.
                    var others = plan.Where(s => s.Area.Id != _lastArea).ToList();
                    if (others.Any(s => s.Tier != StepTier.Energy)) others = others.Where(s => s.Tier != StepTier.Energy).ToList();
                    act = (lowTier ? others.OrderBy(s => _playedAt.GetValueOrDefault(s.Area.Id)).FirstOrDefault() : others.FirstOrDefault()) is { } other ? other.Area : act;
                    reason = plan.FirstOrDefault(s => s.Area == act)?.Why ?? reason;
                }
                // Every fourth turn the area that has waited longest (never played in this run first, in the order): each account's turn is a new bot of
                // 30 minutes, and the areas at the end of the order never came (2026-11-10). A fair turn taken by an urgent one is owed, not lost.
                if (_turnNumber % 4 == 3) _fairOwed = true;
                // Longest by the clock, across this account's bots; only over the low tiers (a quest step, a producer and the rest of the plan's top come first).
                var waited = !stepAside && lowTier && _fairOwed ? wanting.Where(a => !StepPlan.SpendsEnergy(a.Id) || wanting.Count == 1).OrderBy(a => _lastPlayedUtc.GetValueOrDefault(a.Id)).FirstOrDefault() : null;
                if (waited is not null) { act = waited; reason = "it has waited longest (a fair turn)"; }
                // The Chores window: Chores with a job due play before full areas (an urgent one still goes first, below).
                if (!stepAside && ChoresMayPlay(now) && enabled.FirstOrDefault(a => a.Id == ChoresActivity.AreaId && _decisions[a.Id].Act) is { } chores) { act = chores; reason = "its window is open: " + _decisions[chores.Id].Why; }
                // An urgent one (a free arena refresh due with nobody to fight) before anything: what a chain of runs was broken for.
                if (!stepAside && enabled.FirstOrDefault(a => _decisions[a.Id].Act && a.Urgent(ctx)) is { } urgent) { act = urgent; reason = "a chance that comes and goes is here: " + _decisions[urgent.Id].Why; }
                if (waited is not null && act == waited) _fairOwed = false;
                // Chores never hold back resources that sit (2026-11-20), but they get a window (2026-11-23): inside it only an urgent area goes first,
                // outside it every area with something to do does.
                // The rewards a village red dot brought go before everything else (Ehsan 2026-11-25), the urgent areas and a full resource included.
                var dotChores = enabled.OfType<ChoresActivity>().FirstOrDefault(c => _decisions[c.Id].Act && c.RewardsBrought(ctx));
                if (dotChores is not null) { act = dotChores; reason = "village red dots bring rewards to claim"; }
                if (act?.Id == ChoresActivity.AreaId && dotChores is null && !enabled.OfType<ChoresActivity>().Any(c => c.MasteryAsked))
                {
                    var spender = enabled.FirstOrDefault(a => a.Id != ChoresActivity.AreaId && _decisions[a.Id].Act && a.Urgent(ctx))
                        ?? (ChoresMayPlay(now) ? null : plan.FirstOrDefault(s => s.Area.Id != ChoresActivity.AreaId && s.Tier != StepTier.Energy)?.Area);   // the daily chores go before energy (owner 2026-12-07)
                    if (spender is not null) { act = spender; reason = plan.FirstOrDefault(s => s.Area == spender)?.Why ?? _decisions[spender.Id].Why; }
                }
                // No account sits at its energy cap (owner 2026-12-10: "no account should stuck at max energy, never the less over the cap"; MoneyMaker001 sat at
                // 339 of 130 for five turns, killer8465 at 914): energy at or over its cap takes every pick until it is under the cap. Only Clan Boss, Tag Team Arena
                // and overdue key and token content go first, and Classic Arena near its token cap (below).
                _protectedChain = false;
                // Clan Boss or Tag Team wanting to act take the pick themselves (10 Dec 08:42, 165001576: energy took each pick, the Tag Team look ended its turn
                // after a rank-up and before a run, and Tag Team never got the pick).
                // Tag Team only with its tokens near the cap or for a quest (10 Dec 09:52-10:21, 165078741 at 326 of 130: 7 Tag Team battles took the turn, energy none).
                var firstAnyway = enabled.FirstOrDefault(a => (a is ClanBossActivity || a is TagArenaActivity && TagGoesFirst(a, ctx) || a is LiveArenaActivity && a.Urgent(ctx)) && _decisions[a.Id].Act && ctx.Held(a.Id) is null);
                if (firstAnyway is not null && act != firstAnyway && act is not ClanBossActivity && enabled.Any(a => a.Id == EnergyActivity.AreaId && a.Full(ctx)))
                {
                    act = firstAnyway;
                    reason = "it goes before the energy at its cap: " + _decisions[firstAnyway.Id].Why;
                }
                if (!_energyStalled && act is not null && act.Id != EnergyActivity.AreaId && act is not ClanBossActivity && !(act is TagArenaActivity && TagGoesFirst(act, ctx)) && !(act is LiveArenaActivity && act.Urgent(ctx))
                    && enabled.FirstOrDefault(a => a.Id == EnergyActivity.AreaId && _decisions[a.Id].Act && ctx.Held(a.Id) is null && a.Full(ctx)) is { } energy)
                {
                    var before = dotChores is not null ? "the red dots" : act.Name;
                    act = energy;
                    reason = $"energy is at its cap: spent under the cap before {before}";
                    _protectedChain = true;
                }
                // Key and token content that has waited too long (DueTracker) goes before the urgent areas, the chores window and the red-dot rewards: it kept losing every pick.
                if (_due.Overdue(now) is { } overdueId && wanting.FirstOrDefault(a => a.Id == overdueId) is { } overdue && act != overdue
                    && !(_protectedChain && act?.Id == EnergyActivity.AreaId && DeepChainKeeps(ctx, EnergyActivity.AreaId, overdueId)))
                {
                    act = overdue;
                    reason = $"it was due for {_due.WaitedMinutes(overdueId, now):0} min and lost every pick to the urgent areas: " + _decisions[overdueId].Why;
                }
                // Energy at its cap is passed over at most twice in a row (11 Dec 15:13-15:44, 165078741 at 194 of 130: Classic Arena, Tag Team twice, then
                // overdue Clan Boss and Faction Wars took every pick of the turn, energy none, 69 lost over the cap). Clan Boss, Tag Team with its tokens near their cap and
                // Classic Arena near its cap keep their place (owner 2026-12-10).
                var energyCapped = _energyStalled ? null : enabled.FirstOrDefault(a => a.Id == EnergyActivity.AreaId && _decisions[a.Id].Act && ctx.Held(a.Id) is null && a.Full(ctx));
                if (energyCapped is not null && act is not null && act != energyCapped && act is not ClanBossActivity && !(act is TagArenaActivity && TagGoesFirst(act, ctx)) && _energyPassedOver >= 2)
                {
                    act = energyCapped;
                    reason = $"energy is at its cap and was passed over {_energyPassedOver} times in a row: spent under the cap now";
                }
                // Classic Arena tokens at the cap or within two of it go before everything else (owner 2026-12-07), the urgent areas and the chores window included.
                if (plan.FirstOrDefault(s => s.Tier == StepTier.NearCap) is { } nearCapStep && act != nearCapStep.Area) { act = nearCapStep.Area; reason = nearCapStep.Why; }
                // A Doom Tower auto-climb holds every battle area the game stops while it runs (2026-12-08 20:38-21:30 live, BlackLord65: a full Clan Boss key
                // waited a whole turn behind two climbs): the keyed areas it would hold, with something to play now, go first.
                if (act is DoomTowerActivity && _decisions[act.Id].Why.StartsWith("climbing", StringComparison.Ordinal)
                    && wanting.FirstOrDefault(a => HeldByClimb.Contains(a.Id) && _decisions[a.Id].Act) is { } keyed)
                {
                    act = keyed;
                    reason = "it goes before the Doom Tower auto-climb, which would hold it: " + _decisions[keyed.Id].Why;
                }
                // The day's order (owner 2026-12-12): first the 5 Tag Team battles, won or lost ("at the start of each day play 5 tag team arena, even if you
                // lose. that gives the key to faction wars"), then every crypt ("5 tag team and finish faction wars"), then the rest; Tag Team past its 5 only
                // when nothing else wants the pick ("limit tag team arena to max 5 when there is something else to do"). The 5 are the game's daily quest,
                // read from the quests (it resets with them); with no Tag token, Faction Wars does not wait.
                // The new day's quests not read yet (none read since 00:00 UTC, the game's quest reset): their read first, before the energy at its cap too
                // (12 Dec 11:09, BlackLord65: the energy chain went before the read and the Tag Team quest was not known). Other runs keep the owner's
                // 10 Dec order (one energy chain before the read), unless the last read still had the Tag Team quest open (12 Dec 11:23, BlackLord65: after
                // a restart the energy chain went first and the Tag Team quest waited).
                var tagQuestUnknown = ctx.Settings.Quests.Enabled && ctx.QuestsStale
                    && (ctx.Day.QuestsReadUtc?.Date != now.Date || ctx.Day.Needs.Any(n => n.Kind == QuestNeedKind.TagArena && n.Remaining > 0));
                if (tagQuestUnknown && act is not FreeRewardsActivity
                    && enabled.FirstOrDefault(a => a is FreeRewardsActivity && _decisions[a.Id].Act && ctx.Held(a.Id) is null
                        && _decisions[a.Id].Why.Contains("reading the quests", StringComparison.Ordinal)) is { } questRead)
                {
                    act = questRead;
                    reason = "the day's quests are read first: " + _decisions[questRead.Id].Why;
                }
                var tagArea = enabled.FirstOrDefault(a => a is TagArenaActivity && _decisions[a.Id].Act && ctx.Held(a.Id) is null);
                var tagPending = ctx.QuestLeft(QuestNeedKind.TagArena) > 0;
                if (tagPending && tagArea is not null && act != tagArea && act is not FreeRewardsActivity)
                {
                    act = tagArea;
                    reason = $"the day's Tag Team quest comes first ({ctx.QuestLeft(QuestNeedKind.TagArena)} battles left; it pays the crypt keys): " + _decisions[tagArea.Id].Why;
                }
                // Not while the Tag Team quest may be open and unread (12 Dec 11:02, BlackLord65: Faction Wars first after the reset, the new Tag Team quest not read
                // yet); any stale read blocked it too and Faction Wars got no pick for a whole turn (12 Dec 12:03-12:21, 165078741).
                else if (act is not FactionWarsActivity && !(tagPending && tagArea is not null) && !tagQuestUnknown
                    && enabled.FirstOrDefault(a => a is FactionWarsActivity && _decisions[a.Id].Act && ctx.Held(a.Id) is null) is { } fwNext)
                {
                    act = fwNext;
                    reason = "Faction Wars is finished before the other areas: " + _decisions[fwNext.Id].Why;
                }
                else if (act is TagArenaActivity && !tagPending
                    && plan.Select(s => s.Area).Concat(enabled).FirstOrDefault(a => a != act && a.Id != ChoresActivity.AreaId && _decisions[a.Id].Act && ctx.Held(a.Id) is null) is { } besidesTag)
                {
                    act = besidesTag;
                    reason = "Tag Team has played its quest's battles today and waits while other areas have work: " + _decisions[besidesTag.Id].Why;
                }
                _energyPassedOver = energyCapped is null || act == energyCapped ? 0 : _energyPassedOver + 1;
                // Any energy chain that starts at the cap is protected, however it got the pick (the plan's own order included).
                _protectedChain = !_energyStalled && act?.Id == EnergyActivity.AreaId && act.Full(ctx);
                if (act is not null) SayChoice(act, reason ?? _decisions[act.Id].Why);
                if (act?.Id == ChoresActivity.AreaId) ChoresPlayed(now);
                if (act is not null)
                {
                    _sameArea = act.Id == _lastArea ? _sameArea + 1 : 1;
                    _playedAt[act.Id] = ++_turnNumber;
                    _due.Played(act.Id);
                    _lastPlayedUtc[act.Id] = now;
                    _lastArea = act.Id;
                }
                // Another account's turn (its slice used, or nothing due here for a while): this run ends, the next account's starts.
                var nextUseful = act is null ? enabled.Select(a => _decisions[a.Id].UntilUtc).Where(t => t is not null).Min() : null;
                if (!once && host.RotateDue(nextUseful) is { } rotate) return Stop("rotation: " + rotate);
                if (act is null)
                {
                    var wait = enabled.Select(a => _decisions[a.Id].UntilUtc).Where(t => t is not null).Min();
                    if (once) return Stop("nothing to do now" + (wait is { } w ? $" (next at {w.ToLocalTime():HH:mm:ss})" : ""));
                    var first = enabled.FirstOrDefault(a => _decisions[a.Id].UntilUtc == wait) ?? enabled[0];
                    await Idle("waiting", $"{Say(first.Name)}: {_decisions[first.Id].Why}", wait, ct);
                    continue;
                }

                (_engine, _detail, _next) = ("playing", $"{Say(act.Name)}: {_decisions[act.Id].Why}", null);
                _now = null;
                _current = act;
                ctx.ClearTask(new BotTask(act.Name, _decisions[act.Id].Why, 1, 1, ""));
                WriteStatus();
                try
                {
                    await ctx.ThinkAsync(ct);
                    // The last turn's closing read is this turn's opening one when it is fresh (bot round 1, 2026-11-25: each read of the whole account takes
                    // 2-3 s and two were made per turn: 84 minutes in three days over four accounts).
                    var before = ReusableHoldings() ?? await Holdings(ct);
                    _lastHoldings = null;
                    var battlesBefore = BattlesOf(act, ctx);
                    var done = await act.RunTurnAsync(ctx, ct);
                    // A battle ended as stuck that the area did not take (bot round 32): logged, so a stalemate is never silent.
                    if (game.TakeStall() is { } stalled) Remember(new AutoplayEvent(host.UtcNow, act.Id, "stall", $"a battle made no progress and was ended ({stalled})"));
                    // The day record counts the area's battles whatever bot fights them (bot round 7); the area's own counter starts at 0 in each bot.
                    ctx.Day.Bump(act.Id + ":battles", BattlesOf(act, ctx) - battlesBefore);
                    // What the turn brought in, and from where (the rewards log; nothing in a dry run).
                    Holdings? afterHoldings = null;
                    if (!dryRun && before is not null)
                    {
                        afterHoldings = await Holdings(ct);
                        if (afterHoldings is not null && Gains.Describe(before, afterHoldings) is { } got)
                            Remember(new AutoplayEvent(host.UtcNow, act.Id, "reward", $"{act.Name}{(done.Length > 0 ? $" ({(done.Length > 80 ? done[..80] + "…" : done)})" : "")}: {got}"));
                    }
                    _lastHoldings = afterHoldings is null ? null : (afterHoldings, host.UtcNow);
                    Turns++;
                    errors = 0;
                    _areaErrors.Remove(act.Id);
                    _homeFailures = 0;
                    if (done.Length > 0) Remember(new AutoplayEvent(host.UtcNow, act.Id, "turn", done));
                    // An energy turn at the cap that played no run, twice in this bot run (an empty rank-up, a row that cannot start): energy stops taking every
                    // pick until the next bot run, so the other areas are not starved by an energy that cannot be spent.
                    // Groundwork that did something (food summoned or ranked up) is progress, not a stall (12 Dec 23:18, killer8465: a summon and a rank-up,
                    // each cut before its run by Tag Team past its quest, stopped energy going first for the rest of the run).
                    if (_protectedChain && act.Id == EnergyActivity.AreaId && StalledAtCap(done) && ++_energyNoRun >= 2)
                    {
                        _energyStalled = true;
                        Remember(new AutoplayEvent(host.UtcNow, act.Id, "warn", "energy at its cap played no run twice: it no longer goes before the other areas this run"));
                    }
                    if (game.TakeClickTiming() is { } timing) Remember(new AutoplayEvent(host.UtcNow, act.Id, "timing", timing));
                    SaveStates();
                }
                catch (AreaLockedException e)
                {
                    // Not open on this account yet: tried again later, never counted as an error.
                    ctx.Hold(act.Id, host.UtcNow + LockedHold, "not open yet: " + e.Message);
                    try { await game.LeaveAfterHoldAsync(ct); }
                    catch (Exception home) when (home is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        HomeFailed(home);
                    }
                }
                catch (AreaInterruptedException e)
                {
                    // Bot round 40: a gear move ended between pieces on a Stop / Next account request: no error; the loop's own checks act on it.
                    Remember(new AutoplayEvent(host.UtcNow, act.Id, "wait", e.Message));
                    continue;
                }
                catch (AreaHoldException e)
                {
                    // A game message the bot answered no (MessageBoxTable): not an error; the area rests, the full text is logged.
                    if (e.Hold > TimeSpan.Zero) ctx.Hold(act.Id, host.UtcNow + e.Hold, e.Message);
                    Remember(new AutoplayEvent(host.UtcNow, act.Id, "wait", e.Message));
                    try { await game.LeaveAfterHoldAsync(ct); }
                    catch (Exception home) when (home is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        HomeFailed(home);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // Paused from the app: the click step finished, the next input refused; held here, then on with the plan (not an error).
                    if (host.PausedSince() is not null || e.Message.Contains(PauseGate.Refusal, StringComparison.Ordinal))
                    {
                        var held = await HoldWhilePaused(true, ct);
                        sessionEnd += held.Span;
                        if (held.Reason is not null) return held.Reason;
                        continue;
                    }
                    // Windows would not let the game come to the front (someone working at the PC, 2026-11-11 17:22: three of these stopped Auto Play
                    // for good): nothing is wrong with the area or the game, so it is not counted; the bot waits a minute and tries again.
                    // A battle running in the background (the game's background battles, e.g. Doom Tower's auto-climb, 2026-11-12 22:56): a Start shows
                    // its status window instead of a battle. Not an error: the area waits 15 minutes; the background battle is never stopped by the bot.
                    // Its rewards' list when it is over (BackgroundBattleRewardListOverlay, 2026-11-13 01:14): closed on the way home, the area again in 2 minutes.
                    if (e.Message.Contains("BackgroundBattle", StringComparison.Ordinal))
                    {
                        var over = e.Message.Contains("BackgroundBattleRewardListOverlay", StringComparison.Ordinal);
                        // Only the battle areas wait the long time; chores and free rewards (no battle) try again in 2 minutes (2026-11-21: Chores held for a run it never touched).
                        var wait = over || !BattleAreas.Contains(act.Id) ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(15);
                        ctx.Hold(act.Id, host.UtcNow + wait, over ? "a background battle's rewards came up: closed, tried again in 2 minutes"
                            : "a background battle is running (the game's status window came up): tried again in 15 minutes");
                        Remember(new AutoplayEvent(host.UtcNow, act.Id, "wait", over ? "a background battle's rewards came up: tried again in 2 minutes"
                            : "a background battle is running: tried again in 15 minutes"));
                        try { await game.GoHomeAsync(ct); }
                        catch (Exception home) when (home is not OperationCanceledException || !ct.IsCancellationRequested)
                        {
                            HomeFailed(home);
                        }
                        continue;
                    }
                    if (e.Message.Contains(NoFront, StringComparison.Ordinal))
                    {
                        Remember(new AutoplayEvent(host.UtcNow, "engine", "wait", "the game could not come to the front: trying again in a minute"));
                        await Idle("waiting", "the game could not come to the front", host.UtcNow + TimeSpan.FromMinutes(1), ct, untilOnly: true);
                        continue;
                    }
                    errors++;
                    Remember(new AutoplayEvent(host.UtcNow, act.Id, "error", e.Message + CodeSite(e)));
                    // A screen that ignores its close button inside an area's work counts toward the stuck-game restart too (2026-12-02 21:12, 165181897:
                    // a Daily upkeep job left the champion screen open, its HideButton did nothing, and only the engine's own way home was counted).
                    if (e.Message.Contains(StuckScreen, StringComparison.Ordinal)) HomeFailed(e, CodeSite(e));
                    // The game dropped its data mid-turn (its AppModel gone): it was logged out and came back by itself, with no "another device" box
                    // (2026-11-10 15:38: Ehsan logged in on another device, the game here reloaded and the bot played on and took the account back). With
                    // other accounts to play, this one's turn ends and the next account is played (Ehsan: "if I logged in from another device you should
                    // move to the next account in rotation").
                    if (!once && GameReloaded(e.Message) && host.CanRotate())
                        return Stop($"rotation: {AnotherDevice} (the game reloaded mid-turn: {e.Message})");
                    // A box whose only way out is Re-log in (11 Dec 03:07, 165001576: the session lost after a server outage, energy held an hour and the turn
                    // sat behind the box): the account's turn ends; Re-log in is never pressed.
                    if (!once && ReloginBox(e.Message) && host.CanRotate())
                        return Stop($"rotation: {AnotherDevice} (a Re-log in box: {e.Message})");
                    // The same area failing again: it alone waits an hour, so one area that cannot be played never stops the others (2026-11-04).
                    _areaErrors[act.Id] = _areaErrors.GetValueOrDefault(act.Id) + 1;
                    if (_areaErrors[act.Id] >= AreaErrorsToHold && enabled.Count > 1)
                    {
                        ctx.Hold(act.Id, host.UtcNow + AreaErrorHold, $"paused after {_areaErrors[act.Id]} errors in a row: {e.Message}");
                        _areaErrors.Remove(act.Id);
                    }
                    if (errors >= Math.Max(1, p.MaxErrorsInARow)) return Stop($"{errors} errors in a row; last: {e.Message}", error: true);
                    try { await game.GoHomeAsync(ct); }
                    catch (Exception home) when (home is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        HomeFailed(home, CodeSite(home));
                    }
                    var backoff = TimeSpan.FromSeconds(30 * Math.Pow(2, errors - 1));
                    await Idle("waiting", $"after an error ({errors} in a row), trying again at {(host.UtcNow + backoff).ToLocalTime():HH:mm:ss}", host.UtcNow + backoff, ct, untilOnly: true);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Stop("aborted (Ctrl+Alt+Esc or Ctrl+C)");
        }
    }

    private List<PlanStep> _plan = [];
    private string? _choiceSaid;

    /// <summary>One line per choice, with its reason ("next: Faction Wars because it advances an open quest"); the same choice again in a row is not repeated.</summary>
    private void SayChoice(IActivity act, string why)
    {
        var line = $"next: {Say(act.Name)} because {why}";
        if (line == _choiceSaid) return;
        _choiceSaid = line;
        Remember(new AutoplayEvent(host.UtcNow, "engine", "order", line));
    }

    private DateTime _dotPeekAt = DateTime.MinValue;

    /// <summary>After "Resume now" the person's input is not waited for this long.</summary>
    public static readonly TimeSpan ResumeNowGrace = TimeSpan.FromMinutes(5);
    private DateTime _noYieldUntil = DateTime.MinValue;

    /// <summary>
    /// The village's red dots read on every arrival at the village (no taps; the game says by a null that it is elsewhere), and handed to Chores, whose jobs
    /// the dots bring go before every other area's next action (bot round 6, Ehsan 2026-11-25).
    /// </summary>
    private async Task LookAtVillageDots(PlayContext ctx, CancellationToken ct)
    {
        var now = host.UtcNow;
        if (now < _dotPeekAt) return;
        if (ctx.Settings.Chores is not { Enabled: true, RedDots: true }) return;
        var sink = activities.OfType<ChoresActivity>().FirstOrDefault();
        if (sink is null) return;
        _dotPeekAt = now + TimeSpan.FromSeconds(15);
        try
        {
            if (await game.PeekVillageRedDotsAsync(ct) is { } dots) sink.LookAtDots(ctx, dots, fromArrival: true);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
    }

    /// <summary>Chores and free rewards start no battle: they go on while a background battle runs.</summary>
    public static readonly IReadOnlySet<string> NonBattleAreas = new HashSet<string> { ChoresActivity.AreaId, FreeRewardsActivity.AreaId };

    /// <summary>
    /// The areas the game stops while a background battle runs (bot round 29: <see cref="BackgroundRules"/>; the arenas, Live Arena and Cursed City run beside it,
    /// the owner's live proof of 26 Nov). They are held; the others are not touched.
    /// </summary>
    private IEnumerable<string> BattleAreas => activities.Select(a => a.Id).Where(BackgroundRules.Blocks);

    /// <summary>The keyed areas played before a Doom Tower auto-climb starts (the climb holds them; their keys regenerate to a cap).</summary>
    private static readonly HashSet<string> HeldByClimb = [ClanBossActivity.AreaId, HydraActivity.AreaId, ChimeraActivity.AreaId, FactionWarsActivity.AreaId];
    // The areas this engine holds for a background battle (their holds are lifted when the battle is over), the battle keys already said, and whether one ran at the last look.
    private readonly HashSet<string> _bgHeld = [];
    private readonly HashSet<string> _bgSaid = [];
    private bool _bgRunning;

    /// <summary>Lifts the holds a background battle put on (it is over or collected): its areas may start at once.</summary>
    private void ReleaseBackgroundHolds(PlayContext ctx)
    {
        foreach (var id in _bgHeld.ToList())
            if (ctx.Held(id) is { } h && h.Why.StartsWith("a background battle", StringComparison.Ordinal)) ctx.Release(id);
        _bgHeld.Clear();
    }

    private void HoldForBackground(PlayContext ctx, BackgroundBattleInfo b, string note, TimeSpan span)
    {
        // Renewed at each look without an event (a 5-second event is what filled the log, 26 Nov); one event for each background battle.
        foreach (var id in BattleAreas)
        {
            ctx.Hold(id, host.UtcNow + span, BackgroundRules.BlockedWhy(note), record: false);
            _bgHeld.Add(id);
        }
        if (_bgSaid.Add(BackgroundRules.Key(b)))
            Remember(new AutoplayEvent(host.UtcNow, "engine", "hold",
                $"battle areas the game stops ({string.Join(", ", BattleAreas)}) wait while the background battle goes on ({note}); the arenas and Cursed City run beside it"));
    }

    /// <summary>The background battle ended since the last look (read again now): a chain of runs ends so the results are collected at once, not after the next battle.</summary>
    private string? BackgroundEnded(PlayContext ctx)
    {
        if (!_bgRunning) return null;
        try
        {
            var list = ctx.Game.ReadBackgroundBattlesAsync(CancellationToken.None).GetAwaiter().GetResult();
            if (list.Any(b => b.Running)) return null;
            return "the background battle ended: its results are collected next";
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    private string? _lastBackgroundNote;
    private DateTime _backgroundCollectAfter;
    // A finished Doom Tower auto-climb report that stays "Finished" after its collect found nothing to press (2026-11-22: stage 7031002 from 08:10
    // still read Finished at 16:07 and held every battle area): the game keeps the last climb's report; ignored after one collect try.
    private readonly HashSet<string> _staleBackground = [];

    /// <summary>
    /// At each turn start (a cheap memory read): a finished background battle has its results collected from its stage list; a running one is logged
    /// (stage, runs done) and holds only the battle areas for a few minutes (the read is repeated each turn, so the hold follows the run's end).
    /// </summary>
    private async Task CheckBackgroundBattles(PlayContext ctx, CancellationToken ct)
    {
        IReadOnlyList<BackgroundBattleInfo> list;
        try { list = await ctx.Game.ReadBackgroundBattlesAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return; }
        if (list.Count == 0) { _lastBackgroundNote = null; _bgRunning = false; ReleaseBackgroundHolds(ctx); return; }
        _bgRunning = list.Any(b => b.Running);
        if (!_bgRunning) ReleaseBackgroundHolds(ctx);
        foreach (var b in list)
        {
            var note = b.ToString();
            if (b.Finished && _staleBackground.Contains(note)) continue;
            if (b.Finished)
            {
                // A finished Doom Tower auto-climb (Ehsan 2026-11-23: "it tries every new level and it stops when it loses"; the result window says 2/2): its count of
                // floors won and lost goes to the tower, once, so a lost floor rests the climb instead of starting the same climb again every 10 minutes.
                if (b.AutoClimb && !dryRun && _climbReported.Add(note))
                    foreach (var dt in activities.OfType<DoomTowerActivity>()) dt.AutoClimbEnded(ctx, b);
                if (dryRun || host.UtcNow < _backgroundCollectAfter)
                {
                    if (note != _lastBackgroundNote) Remember(new AutoplayEvent(host.UtcNow, "engine", "wait", $"background battle finished, results waiting ({note})" + (dryRun ? ": a real run collects them" : "")));
                    _lastBackgroundNote = note;
                    HoldForBackground(ctx, b, $"results waiting, {note}", TimeSpan.FromMinutes(1));
                    continue;
                }
                try
                {
                    var before = await Holdings(ct);
                    _lastHoldings = null;
                    var got = await ctx.Game.CollectBackgroundBattleAsync(b, ct);
                    if (b.AutoClimb && got.Contains("still waiting", StringComparison.Ordinal))
                    {
                        _staleBackground.Add(note);
                        got += "; nothing to press: the game's last auto-climb report, ignored from now on";
                    }
                    var gain = before is not null && await Holdings(ct) is { } after ? Gains.Describe(before, after) : null;
                    Remember(new AutoplayEvent(host.UtcNow, "engine", "reward", $"background battle collected ({got})" + (gain is null ? "" : ": " + gain)));
                    _backgroundCollectAfter = host.UtcNow + TimeSpan.FromMinutes(5);
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    if (e is OperationCanceledException) throw;
                    Remember(new AutoplayEvent(host.UtcNow, "engine", "error", "collecting the background battle failed: " + e.Message));
                    _backgroundCollectAfter = host.UtcNow + TimeSpan.FromMinutes(5);
                    try { await game.GoHomeAsync(ct); } catch (Exception) when (!ct.IsCancellationRequested) { }
                }
            }
            else if (b.Running)
            {
                _lastBackgroundNote = note;
                HoldForBackground(ctx, b, note, TimeSpan.FromMinutes(1));
            }
        }
    }

    private bool _once;

    /// <summary>
    /// The banner's "Next account" stands and another account can be played (bot round 32, owner 26 Nov: "it takes forever to take effect"): the request was read only
    /// at the top of the loop, so every wait that loops inside itself (a break, "no input reaches the game", the error back-off, a hold until a time) ignored it for
    /// up to the whole wait. Every wait now looks at it each second.
    /// </summary>
    private bool NextAsked() => !_once && host.NextAccountAsked() && host.CanRotate();

    /// <summary>Waits (in short slices, re-checking stop, settings and the "Next account" request) until <paramref name="until"/>, at most one tick unless untilOnly.</summary>
    private async Task Idle(string engine, string detail, DateTime? until, CancellationToken ct, bool untilOnly = false)
    {
        (_engine, _detail, _next) = (engine, detail, until);
        WriteStatus();
        var end = until ?? host.UtcNow + Tick;
        if (!untilOnly && end - host.UtcNow > Tick) end = host.UtcNow + Tick;
        // A time already past (a clock's estimate): still a short wait, never a busy loop.
        if (end - host.UtcNow < TimeSpan.FromSeconds(1)) end = host.UtcNow + TimeSpan.FromSeconds(1);
        var lastStatus = host.UtcNow;
        while (host.UtcNow < end)
        {
            var slice = end - host.UtcNow < OneSecond ? end - host.UtcNow : OneSecond;
            await host.DelayAsync(slice, ct);
            if (NextAsked()) break;
            if (!untilOnly) continue;
            if (host.StopRequested() || !host.LoadSettings().Enabled || host.PausedSince() is not null) break;
            if (host.UtcNow - lastStatus >= Tick) { lastStatus = host.UtcNow; WriteStatus(); }
        }
    }

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Holds while the app's pause stands: no input, status "paused", every state kept. After it the host moves the slice clock and re-reads the game
    /// (<see cref="IAutoplayHost.PauseEnded"/>), the game goes home (the person may have left a screen open) and the turn goes on from its plan.
    /// </summary>
    private async Task<(string? Reason, TimeSpan Span)> HoldWhilePaused(bool refused, CancellationToken ct)
    {
        var began = host.UtcNow;
        var since = host.PausedSince() ?? began;
        if (host.PausedSince() is not null)
        {
            host.PauseBegan();
            Remember(new AutoplayEvent(began, "engine", "pause", $"Paused since {since.ToLocalTime():HH:mm}"));
        }
        while (host.PausedSince() is not null && !host.StopRequested() && host.LoadSettings().Enabled)
        {
            (_engine, _detail, _next) = ("paused", $"Paused since {since.ToLocalTime():HH:mm}", null);
            WriteStatus();
            await host.DelayAsync(TimeSpan.FromSeconds(1), ct);
        }
        var span = host.UtcNow - began;
        if (host.StopRequested() || !host.LoadSettings().Enabled) return (null, span); // the loop's top stops it
        Remember(new AutoplayEvent(host.UtcNow, "engine", "resume", $"Resumed after {span.TotalMinutes:0.#} min"));
        if (host.PauseEnded(span) is { } end) return (Stop(end), span);
        try { await game.GoHomeAsync(ct); }
        catch (Exception home) when (home is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Remember(new AutoplayEvent(host.UtcNow, "engine", "error", "going home after the pause failed: " + home.Message));
        }
        return (null, span);
    }

    /// <summary>How long a turn's closing read of the holdings stands in for the next turn's opening one.</summary>
    public static readonly TimeSpan HoldingsReuse = TimeSpan.FromSeconds(40);

    private (Holdings Read, DateTime At)? _lastHoldings;

    /// <summary>The last turn's closing holdings when they are fresh and nothing since has moved the account (a background battle's collection clears them).</summary>
    private Holdings? ReusableHoldings() => _lastHoldings is { } last && host.UtcNow - last.At <= HoldingsReuse ? last.Read : null;

    /// <summary>The account's holdings, or null (not readable now: the rewards log skips this turn).</summary>
    private async Task<Holdings?> Holdings(CancellationToken ct)
    {
        try { return await game.ReadHoldingsAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    private void SaveStates()
    {
        var states = new Dictionary<string, string>();
        foreach (var a in activities)
            if (a.SaveState() is { } s) states[a.Id] = s;
        states[PlayedKey] = System.Text.Json.JsonSerializer.Serialize(_lastPlayedUtc);
        try { host.SaveActivityState(states); }
        catch (IOException) { }
        RefreshDay();
    }

    private string _daySaved = "";

    private int BattlesOf(IActivity a, PlayContext ctx)
    {
        try { return a.Status(ctx, _decisions.GetValueOrDefault(a.Id) ?? Decision.Off("")).Counters.GetValueOrDefault("Battles"); }
        catch (Exception e) when (e is not OperationCanceledException) { return 0; }
    }

    /// <summary>A hold this long is more than a wait: the area cannot play today (not open yet, no team, errors).</summary>
    public static readonly TimeSpan LongHold = TimeSpan.FromHours(2);

    /// <summary>
    /// The day record brought up to date (bot round 7): each enabled area's items (<see cref="IActivity.DayItems"/>, else one item from its decision), a new record
    /// when the game day (UTC) has turned, saved only when something changed.
    /// </summary>
    /// <summary>The driver's words when a screen stays after its close was pressed 3 times (NavigatingDriver).</summary>
    public const string StuckScreen = "The game may be stuck";

    /// <summary>The input check's words when Raid.exe is gone (MouseInput / LiveAutoplayHost.InputBlocked).</summary>
    public const string GameNotRunning = "Raid.exe is not running";
    private static readonly TimeSpan NoGameRestartAfter = TimeSpan.FromMinutes(5);
    private DateTime? _noGameSince;

    private int _homeFailures;

    /// <summary>
    /// A failed way home, logged; three in a row restart the game (2026-12-02 06:40, 165181897: the Fast Rank Up screen ignored its close button and the
    /// bot clicked it about 50 times over 15 minutes). A way home that works (an area's turn that ends normally) starts the count again.
    /// </summary>
    private void HomeFailed(Exception home, string site = "")
    {
        Remember(new AutoplayEvent(host.UtcNow, "engine", "error", "going home failed: " + home.Message + site));
        if (++_homeFailures < 3) return;
        _homeFailures = 0;
        Remember(new AutoplayEvent(host.UtcNow, "engine", "restart", "going home failed 3 times in a row: restarting the game"));
        host.RestartStuckGame(home.Message);
    }

    private void RefreshDay()
    {
        if (_ctx is not { } ctx) return;
        var now = host.UtcNow;
        if (!ctx.Day.IsDay(now))
        {
            ctx.Day = host.LoadDay(now) is { } kept && kept.IsDay(now) ? kept : DayRecord.New(now);
            ctx.QuestsStale = true;   // a new game day: new quests
        }
        if (ctx.Day.QuestsReadUtc is not null)
        {
            // Bot round 42: the board's progress follows what the areas spent since the read (the banner showed 5/12 crypt keys after 18 were used).
            QuestProgress.Sync(ctx.Day.Board, ctx.Day.Needs, ctx.QuestNeeds);
            ctx.Day.Needs = [.. ctx.QuestNeeds];
        }
        if (ctx.LastResources?.Level is { } level and > 0) ctx.Day.Level = level;
        // The account read is a daily job too (bot round 28, Daily chores): done once the account has been read today.
        if (ctx.LastResources is { } read && ctx.Day.IsDay(read.Utc))
            ctx.Day.Upsert(new DayItem("account:read", "Chores", "Account read", DayState.Done, 1, 0, null, Kind: DayKinds.Chores,
                Status: ctx.Day.Level > 0 ? $"read, account level {ctx.Day.Level}" : "read"), now);
        // Bot round 28: an area that is switched off shows as "unable" (the four groups: Endless, Limited, Missions, Quests); back on, the item goes.
        foreach (var off in activities.Where(a => !a.IsEnabled(ctx.Settings)))
        {
            ctx.Day.Upsert(DayKinds.Off(off, now), now);
        }
        foreach (var a in activities.Where(a => a.IsEnabled(ctx.Settings)))
        {
            ctx.Day.Items.RemoveAll(x => x.Id == a.Id + ":off");
            IReadOnlyList<DayItem>? items;
            try { items = a.DayItems(ctx) ?? DayItemFor(a, ctx); }
            catch (Exception e) when (e is not OperationCanceledException) { items = null; }
            items = items?.Select(x => DayKinds.Stamp(x, a, ctx)).ToList();
            foreach (var i in items ?? []) ctx.Day.Upsert(i, now);
            DayItemKit.Retire(ctx.Day, a.Id, items ?? []);
            // Held for hours (locked, no team, repeated errors): to the day's list as "cannot", with the reason.
            if (DayKinds.AreaKind(a.Id) == DayKinds.Limited && ctx.Held(a.Id) is { } held && held.Until - now >= LongHold)   // an Endless area says "unable" in its own status
            {
                // The area's own to-do item would say the same thing twice (Hydra waiting for the Clash: "to do" and "cannot"): the held item replaces it.
                var plain = ctx.Day.Get(a.Id);
                if (plain is { State: DayState.Todo }) ctx.Day.Items.Remove(plain);
                ctx.Day.Upsert(new DayItem(a.Id + ":held", "Areas", Say(a.Name), DayState.Cannot, plain?.Done ?? 0, 0, DayKinds.LockedWords(held.Why, ctx.Day.Level), Kind: DayKinds.AreaKind(a.Id)), now);
            }
            else if (ctx.Day.Get(a.Id + ":held") is not null)
                ctx.Day.Items.RemoveAll(x => x.Id == a.Id + ":held");
        }
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(ctx.Day);
            if (json == _daySaved) return;
            _daySaved = json;
            host.SaveDay(ctx.Day);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
    }

    /// <summary>An area that reports no items of its own: one item from what it wants now (to do), or from having nothing left (done).</summary>
    private IReadOnlyList<DayItem>? DayItemFor(IActivity a, PlayContext ctx)
    {
        var d = a.Decide(ctx);
        var state = d.Act || d.UntilUtc is not null ? DayState.Todo : DayState.Done;
        return [new DayItem(a.Id, "Areas", Say(a.Name), state, 0, state == DayState.Todo ? -1 : 0, d.Why)];
    }

    private string Stop(string why, bool error = false)
    {
        SaveStates();
        Remember(new AutoplayEvent(host.UtcNow, "engine", error ? "error" : "stop", "Auto Play stopped: " + why));
        ReviewTurn(why);
        (_engine, _detail, _next) = (error ? "error" : "stopped", why, null);
        WriteStatus();
        return why;
    }

    /// <summary>
    /// Bot round 42 (owner 27 Nov): at the end of every turn, what was done, what is left and why, and what would have been better; one line in review-&lt;day&gt;.jsonl and the words in bot.log.
    /// </summary>
    private void ReviewTurn(string why)
    {
        if (_ctx is not { } ctx || _once || dryRun) return;
        try
        {
            var full = activities.Where(a => a.IsEnabled(ctx.Settings) && a.Full(ctx)).Select(a => a.Id).ToHashSet();
            var regen = ctx.Clocks.ToDictionary(c => c.Key, c => new Regen(c.Value.Cap, c.Value.Period.TotalSeconds));
            var previous = _lastReview is { EndReadUtc: { } at, EndValues: { } vals } ? new ResourceReading(at, vals) : null;
            var facts = new ReviewFacts(ctx.Resource("Energy"), ctx.Clocks["Energy"].Cap, full, ResourceReading.From(ctx.StartResources), ResourceReading.From(ctx.LastResources), previous, regen,
                host.ReviewsOf(DayRecord.DateOf(host.UtcNow)));
            var r = TurnReview.Build("", _turnEvents, _turnStart, host.UtcNow, why, ctx.Day.Items, facts);
            host.SaveReview(r);
            foreach (var line in r.Lines) host.Event(new AutoplayEvent(host.UtcNow, "review", "summary", line));
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or KeyNotFoundException or ArgumentException) { }
    }

    private void Remember(AutoplayEvent e)
    {
        if (e.Area != "review") _turnEvents.Add(e);
        _recent.Add(e);
        if (_recent.Count > 50) _recent.RemoveAt(0);
        host.Event(e);
    }

    /// <summary>
    /// The step the bot is on, in its own words (each "STEP …" it logs; Ehsan 2026-11-18): shown as "now" on the app's page; written at most every
    /// 2 seconds so a burst of steps does not flood the status file.
    /// </summary>
    public void Now(string step)
    {
        var first = _now is null; // the turn's first step is always shown
        _now = step.Length > 220 ? step[..217] + "…" : step;
        if (!first && host.UtcNow - _nowWritten < TimeSpan.FromSeconds(2)) return;
        WriteStatus();
    }

    /// <summary>The area due next (the earliest waiting decision of another area) and when.</summary>
    private string? NextText()
    {
        if (_ctx is not { } ctx) return null;
        var current = _detail;
        var waiting = activities.Where(a => a.IsEnabled(ctx.Settings) && _decisions.TryGetValue(a.Id, out var d) && d.UntilUtc is not null && !current.StartsWith(Say(a.Name) + ":", StringComparison.Ordinal))
            .OrderBy(a => _decisions[a.Id].UntilUtc).FirstOrDefault();
        if (waiting is null) return null;
        var d0 = _decisions[waiting.Id];
        return $"{Say(waiting.Name)} at {d0.UntilUtc!.Value.ToLocalTime():HH:mm}: {d0.Why}";
    }

    /// <summary>The plan after the current step: the steps due now in the plan's order with their reasons (the banner's Today tab shows three), then the areas waiting by their time.</summary>
    internal List<string>? NextTasks()
    {
        if (_ctx is null || _enabledOrder.Count == 0) return null;
        var current = _engine == "playing" ? _current : null;
        var due = _plan.Where(s => s.Area != current && _decisions.ContainsKey(s.Area.Id)).Select(s => $"{Say(s.Area.Name)}: {s.Why}").ToList();
        var rest = _enabledOrder.Where(a => a != current && _decisions.ContainsKey(a.Id) && !_plan.Any(s => s.Area == a)).ToList();
        var later = rest.Where(a => !_decisions[a.Id].Act && _decisions[a.Id].UntilUtc is not null).OrderBy(a => _decisions[a.Id].UntilUtc)
            .Select(a => $"{Say(a.Name)} at {_decisions[a.Id].UntilUtc!.Value.ToLocalTime():HH:mm}");
        return [.. due.Concat(later).Take(3)];
    }

    /// <summary>Why this turn exists and how far it is: tasks done this run, and about as many more as areas are due now.</summary>
    private TurnGoal? GoalNow()
    {
        if (host.BannerTurn() is not { } t) return null;
        var dueNow = _decisions.Values.Count(d => d.Act);
        return new TurnGoal(t.Who, Turns, Turns + dueNow);
    }

    private SwitchInfo? SwitchNow() => host.BannerTurn() is { To: { } to, EndsUtc: { } ends } ? new SwitchInfo(to, ends, true) : null;

    /// <summary>
    /// The status in more exact words (bot round 4; the fields are the same, only fuller): a step names its area, a running team search says its stage, time and
    /// best so far, a wait says until when. Pure.
    /// </summary>
    /// <summary>An area's name as a player says it (bot round 5): the bot's own words for its jobs are turned into plain ones; game areas keep the game's names.</summary>
    public static string Say(string areaName) => areaName switch
    {
        "Chores" => "Daily upkeep",
        "Energy" => "Spending energy",
        _ => areaName,
    };

    /// <summary>The bot's step text without its log prefixes ("STEP ", "autoplay: ").</summary>
    public static string PlainStep(string step)
    {
        var x = step.Trim();
        if (x.StartsWith("autoplay:", StringComparison.OrdinalIgnoreCase)) x = x[9..].TrimStart();
        if (x.StartsWith("STEP ", StringComparison.Ordinal)) x = x[5..];
        return x;
    }

    public static (string? Now, string Detail) StatusWords(string engine, string? now, string detail, DateTime? until, string? area, string? searchNote)
    {
        if (now is not null) now = PlainStep(now);
        if (engine == "playing")
        {
            if (searchNote is not null) now = now is null ? searchNote : $"{now} | {searchNote}";
            if (now is not null && area is not null && !now.Contains(area, StringComparison.OrdinalIgnoreCase)) now = $"{area}: {now}";
        }
        else if (until is { } u && !detail.Contains(" until ", StringComparison.Ordinal) && !detail.Contains(" at ", StringComparison.Ordinal))
            detail = $"{detail} (until {u.ToLocalTime():HH:mm})";
        if (searchNote is not null && engine != "playing" && !detail.Contains("simulating", StringComparison.Ordinal)) detail = $"{detail} | {searchNote}";
        return (now, detail);
    }

    private void WriteStatus()
    {
        _nowWritten = host.UtcNow;
        var ctx = _ctx;
        var areas = ctx is null ? [] : activities.Select(a => a.Status(ctx, _decisions.GetValueOrDefault(a.Id) ?? Decision.Off(a.IsEnabled(ctx.Settings) ? "starting" : "switched off"))).ToList();
        var clocks = ctx is null ? [] : ctx.Clocks.Values.Select(c => c.Out()).OfType<ClockOut>().ToList();
        var (now, detail) = StatusWords(_engine, _now, _detail, _next, _current is null ? null : Say(_current.Name), game.ActivityNote);
        host.WriteStatus(new AutoplayStatus(host.UtcNow, host.ProcessId, dryRun, _engine, detail, _next, clocks, areas, [.. _recent.TakeLast(20)])
            { Now = _engine == "playing" ? now : null, Next = NextText(), Task = _engine == "playing" ? ctx?.Task : null, NextTasks = NextTasks(), Goal = GoalNow(), Switch = SwitchNow() });
    }

    private TimeSpan Jitter(int minutes) => TimeSpan.FromMinutes(Math.Max(0, minutes) * (0.75 + 0.5 * host.Random.NextDouble()));


    /// <summary>
    /// Faction Wars after Tag Team (Ehsan 2026-11-20: the daily "5 Tag Team Arena battles" quest pays the +6 crypt keys, so it comes first): while that quest is
    /// open and Tag Team can play now (tokens), Faction Wars waits. No tokens, or Tag Team off or held: Faction Wars plays.
    /// </summary>
    private static string? _yieldSaid;

    /// <summary>The finished auto-climbs already handed to the tower (one report per climb).</summary>
    private readonly HashSet<string> _climbReported = [];

    /// <summary>
    /// The Chores window: open at the start of a run and again <see cref="ChoresGap"/> after the last one opened; while it is open Chores work through their due
    /// jobs (one per turn) for <see cref="ChoresWindow"/>. The turn's pick and the chain break use the same rule (2026-11-23: the chain break stopped Energy for
    /// Chores 106 times in three days and the pick gave the turn straight back to full Energy, so Energy played one run at a time and Chores never came).
    /// </summary>
    public static readonly TimeSpan ChoresWindow = TimeSpan.FromMinutes(6), ChoresGap = TimeSpan.FromMinutes(30);
    private DateTime _choresWindowStart = DateTime.MinValue, _choresWindowEnd = DateTime.MinValue;
    private bool ChoresMayPlay(DateTime now) => now < _choresWindowEnd || now - _choresWindowStart >= ChoresGap;
    private void ChoresPlayed(DateTime now)
    {
        if (now < _choresWindowEnd) return;
        _choresWindowStart = now;
        _choresWindowEnd = now + ChoresWindow;
    }
    private static string? YieldTo(PlayContext ctx, IReadOnlyList<IActivity> enabled, string self)
    {
        if (self != FactionWarsActivity.AreaId || ctx.QuestLeft(QuestNeedKind.TagArena) <= 0) return null;
        if (enabled.FirstOrDefault(a => a.Id == TagArenaActivity.AreaId) is not { } tag || ctx.Held(tag.Id) is not null) return null;
        if (tag.Decide(ctx) is not { Act: true } d) return null;
        // Wait only while Tag Team really fights this turn and has the tokens to finish the quest (2026-11-20: 3 tokens of 5, only a free refresh).
        if (tag is TagArenaActivity ta && !ta.CanFinishQuest(ctx, ctx.QuestLeft(QuestNeedKind.TagArena), out var why))
        {
            if (why != _yieldSaid) { ctx.Event(self, "order", $"Faction Wars plays now: {why}"); _yieldSaid = why; }
            return null;
        }
        return $"the Tag Team quest first (its reward is the crypt keys): {d.Why}";
    }

    /// <summary>
    /// What ends a chain of runs (Ehsan 2026-11-06: "the only time you go back to base is when something more critical is due, e.g. the Arena refresh"):
    /// an area that wants to act and is urgent (<see cref="IActivity.Urgent"/>) or at its cap (<see cref="IActivity.Full"/>), or the account's turn is over.
    /// </summary>
    /// <summary>
    /// The turn's energy chain at the cap (owner 2026-12-10: "one chain of runs per turn ahead of chores, quest reads and red dots; arena tokens, Clan Boss and Tag Team still
    /// first") goes on past this area: only Clan Boss, Tag Team Arena and Classic Arena with its tokens near the cap end it (overdue content is checked before this).
    /// Live 10 Dec 06:10, 165078741: the first such chain ended after 1 run for Classic Arena "looking at the arena".
    /// </summary>
    /// <summary>An energy turn's result that played at least one run ("Victory: ...", "Defeat: ...", or groundwork followed by "(N runs from the result screen)").</summary>
    public static bool PlayedARun(string done) =>
        done.Contains("Victory", StringComparison.Ordinal) || done.Contains("Defeat", StringComparison.Ordinal) || done.Contains("runs from the result screen", StringComparison.Ordinal);

    /// <summary>An energy turn at the cap that neither played a run nor did groundwork (a summon, a rank-up that ranked someone): a stall.</summary>
    public static bool StalledAtCap(string done) =>
        !PlayedARun(done) && !(EnergyActivity.IsGroundwork(done) && !done.Contains("none done", StringComparison.Ordinal));

    private bool ChainKeeps(IActivity a, PlayContext ctx, string self) =>
        // Tag Team past its quest does not end a chain (owner 2026-12-12: past its 5 only when nothing else wants the pick).
        a is TagArenaActivity && ctx.QuestLeft(QuestNeedKind.TagArena) == 0 ||
        _protectedChain && self == EnergyActivity.AreaId
        && a is not ClanBossActivity && !(a is TagArenaActivity && TagGoesFirst(a, ctx)) && !(a is ClassicArenaActivity arena && arena.NearCap(ctx));

    /// <summary>Energy at twice its cap or more: how far over the cap a protected chain goes on past overdue content (owner 2026-12-10).</summary>
    public const double DeepOverCap = 2.0;

    /// <summary>
    /// A protected energy chain with the energy at <see cref="DeepOverCap"/> times its cap or more goes on past overdue key content (owner 2026-12-10: "yes, but
    /// keep quests and key rows first"; 10 Dec 10:36-11:08, killer8465 at 914 of 130: Faction Wars, overdue after 6 min, cut each chain after 3-4 runs, 46 net
    /// energy down in a turn), except when that content serves an open quest or its keys are lost soon (the plan's Quest and Expiring tiers).
    /// Inside the energy, quest rows and own-key rows (Iron Twins) still go first: the energy planner's order.
    /// </summary>
    private bool DeepChainKeeps(PlayContext ctx, string self, string dueId) =>
        _protectedChain && self == EnergyActivity.AreaId
        && ctx.LastResources is { } r && r.Energy >= (r.EnergyCap ?? 124) * DeepOverCap
        && !_plan.Any(s => s.Area.Id == dueId && s.Tier is StepTier.Quest or StepTier.Expiring or StepTier.NearCap);

    /// <summary>Tag Team goes before the energy at its cap only with its tokens near their cap or for an open quest (owner 2026-12-10: no account sits at its energy cap).</summary>
    private bool TagGoesFirst(IActivity tag, PlayContext ctx) =>
        tag is TagArenaActivity { TokensKnown: false } || tag.Full(ctx) || _plan.Any(s => s.Area.Id == tag.Id && s.Tier == StepTier.Quest);   // not read yet: one look

    private string? ChainBreak(PlayContext ctx, IReadOnlyList<IActivity> enabled, string self, bool once)
    {
        // Stop asked (2026-11-14 07:41: a Dragon's Lair chain started run after run while the app asked it to stop).
        if (host.StopRequested()) return "stop asked";
        if (host.PausedSince() is not null) return "paused";
        if (!once && host.NextAccountAsked() && host.CanRotate()) return "rotation: " + HeldTurns.Reason;
        if (!once && host.RotateDue(null) is { } rotate) return "rotation: " + rotate;
        // A background battle that was running has ended (the Doom Tower climb's end is read at once: its results wait and the held areas may start).
        if (BackgroundEnded(ctx) is { } over) return over;
        // A crypt is finished before anything else (Ehsan 2026-11-23: "when you gear up champions and do the battle you must finish that faction and then move to
        // something else"; 23 Nov: Barbarians, 17 keys, back after 5 battles for the Classic Arena): only a stop, a pause or the rotation ends its chain (the crypt's
        // gear task holds the account's turn while it plays).
        if (self == FactionWarsActivity.AreaId) return null;
        // Key and token content that has waited too long ends any other chain (DueTracker; Energy chains of 20 minutes kept Faction Wars from a single battle on 4 Dec).
        // Tag Team past its quest's battles is not overdue for a chain (owner 2026-12-12: past its 5 only when nothing else wants the pick).
        if (_due.Overdue(ctx.Utc, self) is { } dueId && _decisions.TryGetValue(dueId, out var dueDecision) && dueDecision.Act && enabled.FirstOrDefault(a => a.Id == dueId) is { } dueArea
            && !DeepChainKeeps(ctx, self, dueId) && !(dueArea is TagArenaActivity && ctx.QuestLeft(QuestNeedKind.TagArena) == 0))
            return $"{dueArea.Name}: due for {_due.WaitedMinutes(dueId, ctx.Utc):0} min";
        // Only an area the next turn would really give to (2026-11-06: arena tokens full broke every Campaign chain, and the next turn went to Energy again,
        // full too and first in the order): an urgent one, or a full one while this area is not full or comes after it.
        var me = enabled.FirstOrDefault(a => a.Id == self);
        // Energy is last (owner 2026-12-07): its chain ends for any limited area that wants to act, not only a capped or urgent one.
        if (StepPlan.SpendsEnergy(self))
            foreach (var a in enabled.Where(a => a.Id != self && StepPlan.IsLimited(a.Id) && a.Id != ChoresActivity.AreaId && !ChainKeeps(a, ctx, self)))
                if (ctx.Held(a.Id) is null && a.Decide(ctx) is { Act: true } limited) return $"{a.Name}: {limited.Why} (limited content goes before energy)";
        var meFull = me?.Full(ctx) == true;
        // An urgent chain (energy piled far over its cap) is broken only by another urgent area, not by a full one.
        var meUrgent = me?.Urgent(ctx) == true;
        var myIndex = me is null ? int.MaxValue : enabled.ToList().IndexOf(me);
        foreach (var (a, i) in enabled.Select((a, i) => (a, i)).Where(x => x.a.Id != self))
        {
            if (ctx.Held(a.Id) is not null) continue;
            // The turn's energy chain at the cap (owner 2026-12-10) goes before chores, quest reads and red dots: they do not end it.
            if (ChainKeeps(a, ctx, self)) continue;
            // Rewards a village red dot brought end any chain (Ehsan 2026-11-25).
            if (a is ChoresActivity dotted && dotted.RewardsBrought(ctx) && a.Decide(ctx) is { Act: true } brought) return $"{a.Name}: {brought.Why}";
            // Chores break a chain only when the pick would give them the turn: their window is open (masteries asked from the app always do).
            if (a is ChoresActivity { MasteryAsked: false } && !ChoresMayPlay(ctx.Utc) && !a.Urgent(ctx)) continue;
            var d = a.Decide(ctx);
            // A full energy never ends another area's chain (energy is last). (From 7 Dec to 10 Dec the return sat inside this comment: urgent and full areas never ended a chain.)
            if (d.Act && (a.Urgent(ctx) || !meUrgent && !StepPlan.SpendsEnergy(a.Id) && a.Full(ctx) && (!meFull || i < myIndex))) return $"{a.Name}: {d.Why}";
            // The Chores window open and a job due: the pick gives Chores the next turn, so the chain ends (an urgent chain goes on).
            if (d.Act && !meUrgent && a is ChoresActivity && ChoresMayPlay(ctx.Utc)) return $"{a.Name}: {d.Why}";
        }
        return null;
    }
}
