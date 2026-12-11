using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What an activity wants now: to act, to wait until a time (and why), or nothing (off, done for today).</summary>
public sealed record Decision(bool Act, DateTime? UntilUtc, string Why)
{
    public static Decision Now(string why) => new(true, null, why);
    public static Decision Wait(DateTime untilUtc, string why) => new(false, untilUtc, why);
    public static Decision Off(string why) => new(false, null, why);
}

/// <summary>
/// One area of the game the bot plays (Classic Arena now; energy, quests, inbox, ... later). <see cref="Decide"/> is quick and reads
/// nothing from the game (only what the activity learned and the clocks); <see cref="RunTurnAsync"/> does one short turn (one
/// battle, one refresh) so the engine can check the settings, the stop request and the person between turns.
/// </summary>
public interface IActivity
{
    string Id { get; }
    string Name { get; }
    bool IsEnabled(AutoplaySettings settings);
    Decision Decide(PlayContext ctx);

    /// <summary>What this area spends is at its cap, so it has stopped regenerating (Ehsan 2026-11-01: nothing may stay full): the area goes before all others.</summary>
    bool Full(PlayContext ctx) => false;
    /// <summary>
    /// A chance that comes and goes with the clock is here now (an arena's free refresh with nobody left to fight): a chain of runs elsewhere ends for it
    /// (<see cref="PlayContext.ChainBreak"/>). Wanting to act is not enough (2026-11-06: the arena's routine look ended every 3-star chain after one run).
    /// </summary>
    bool Urgent(PlayContext ctx) => false;

    /// <summary>
    /// What this area spends is lost at a fixed time and the time left is short (bot round 25: Faction Wars crypt keys come back at 12 each at the UTC reset and are not kept):
    /// the area goes before the plain order (after the Chores window, below urgent areas), without breaking other areas' chains.
    /// </summary>
    bool KeysExpiring(PlayContext ctx) => false;

    /// <summary>What this area knows that a new bot on the account should not have to look up again (JSON); null: nothing.</summary>
    string? SaveState() => null;

    /// <summary>Takes back <see cref="SaveState"/>'s JSON from the last bot on this account (at <paramref name="utc"/>, the new bot's start).</summary>
    void LoadState(string json, DateTime utc) { }

    /// <summary>
    /// What this area has planned for the game day and how far it is (the day record, bot round 7): one item per thing ("Arcane Keep Hard stage 3": 2 done, 1 left;
    /// "Clan check-in": done; "Tag Team": cannot, no tokens). Cheap, reads nothing from the game. Null: the engine writes one item from the area's decision.
    /// </summary>
    IReadOnlyList<DayItem>? DayItems(PlayContext ctx) => null;

    Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct);
    AreaStatus Status(PlayContext ctx, Decision decision);
}

/// <summary>What the engine gives an activity: settings, the game, time, clocks, the event log, and the person-like pause.</summary>
public sealed class PlayContext(AutoplaySettings settings, IPlayGame game, IAutoplayHost host, bool dryRun, Action<AutoplayEvent>? events = null)
{
    public AutoplaySettings Settings { get; internal set; } = settings;
    public IPlayGame Game => game;
    public IAutoplayHost Host => host;

    /// <summary>Time left in this account's turn (bot round 43); null: no limit known.</summary>
    public TimeSpan? TurnLeft => host.TurnLeft();
    public bool DryRun => dryRun;
    public DateTime Utc => host.UtcNow;
    public DateTime Local => host.UtcNow.ToLocalTime();

    /// <summary>The regenerating resources, by the game's resource name (Token, Energy).</summary>
    public Dictionary<string, ResourceClock> Clocks { get; } = new()
    {
        ["Token"] = new ResourceClock("Token", 10, TimeSpan.FromMinutes(60)),
        ["Energy"] = new ResourceClock("Energy", 130, TimeSpan.FromMinutes(3)),
    };

    public GameResources? LastResources { get; private set; }

    /// <summary>The first account read of this turn (bot round 43): the resources "at the turn's start" in the turn review.</summary>
    public GameResources? StartResources { get; private set; }

    /// <summary>
    /// The open quests as needs (plan/quests.md), read by Free rewards' quest pass; the other areas play them first. Empty when quests are
    /// switched off or not read yet.
    /// </summary>
    public List<QuestNeed> QuestNeeds { get; set; } = [];

    /// <summary>A quest row was won: read the quests at the next chance.</summary>
    public bool QuestsStale
    {
        get => _questsStale;
        set
        {
            _questsStale = value;
            if (value && Day is { } d) d.QuestsDirty = true;   // the board no longer matches the record: the next bot must read it too
        }
    }
    private bool _questsStale;

    /// <summary>The day record of this account and game day (bot round 7); the engine keeps it, the areas read it and report into it.</summary>
    public DayRecord Day { get; set; } = DayRecord.New(host.UtcNow);

    /// <summary>What is left of a quest kind now (0: no open quest asks it, or quests are off).</summary>
    public int QuestLeft(QuestNeedKind kind) => !Settings.Quests.Enabled ? 0
        : kind == StepPlan.LiveArenaQuest ? Math.Max(QuestPlanner.Left(QuestNeeds.Where(StepPlan.IsLiveArena), QuestNeedKind.ArenaBattle), QuestPlanner.Left(QuestNeeds.Where(StepPlan.IsLiveArena), QuestNeedKind.ArenaWin))
        : QuestPlanner.Left(QuestNeeds.Where(n => !StepPlan.IsLiveArena(n)), kind);

    /// <summary>Reads the resources and feeds the clocks.</summary>
    public async Task<GameResources> ReadResourcesAsync(CancellationToken ct)
    {
        var r = await game.ReadResourcesAsync(ct);
        Clocks["Token"].Observe(r.Utc, r.Tokens, r.TokenTimer, r.TokenCap);
        Clocks["Energy"].Observe(r.Utc, r.Energy, r.EnergyTimer, r.EnergyCap);
        LastResources = r;
        StartResources ??= r;
        return r;
    }

    /// <summary>A resource of the account at the last read (an area's keys), from memory; null when not read or not known.</summary>
    public double? Resource(string name) => LastResources?.All is { } all ? all.GetValueOrDefault(name) : null;

    /// <summary>The amount a clock expects now (null: never read).</summary>
    public double? Expected(string resource) => Clocks[resource].Out()?.ValueAt(Utc);

    public void Event(string area, string kind, string text) => (events ?? host.Event)(new AutoplayEvent(Utc, area, kind, text));

    private readonly Dictionary<string, (DateTime Until, string Why)> _holds = [];

    /// <summary>
    /// Nothing to try at <paramref name="key"/> before <paramref name="until"/> (no key, no team left, a floor lost with the same team): kept as an event,
    /// so a restart remembers it (Ehsan 2026-11-03: "every time it starts it does the same thing"). The key is an area's id, or "area:thing".
    /// </summary>
    /// <param name="record">False: the hold stands for this run only, with no event (a hold that is renewed every turn, such as a background battle's: one event per battle is written by the caller).</param>
    public void Hold(string key, DateTime until, string why, bool record = true)
    {
        _holds[key] = (until, why);
        if (record) Event(key.Split(':')[0], "hold", $"{key}|{until:O}|{why}");
    }

    /// <summary>The hold on a key while it lasts.</summary>
    public (DateTime Until, string Why)? Held(string key) => _holds.TryGetValue(key, out var h) && h.Until > Utc ? h : null;

    /// <summary>Lifts a hold (the thing changed: a key came, the team won).</summary>
    public void Release(string key) => _holds.Remove(key);

    /// <summary>The holds from earlier runs' events; the latest per key.</summary>
    public void RestoreHolds(IEnumerable<AutoplayEvent> events)
    {
        foreach (var e in events.Where(e => e.Kind == "hold").OrderBy(e => e.Utc))
        {
            var parts = e.Text.Split('|', 3);
            if (parts.Length == 3 && DateTime.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var until))
                _holds[parts[0]] = (until.ToUniversalTime(), parts[2]);
        }
    }

    /// <summary>
    /// Why the area with this id should hand its turn back now (an area that cannot wait wants to act, or the account's turn is over); null: it may go on
    /// with another run in the same turn (Ehsan 2026-11-06: "the only time you go back to base is when something more critical is due"). Set by the engine.
    /// </summary>
    public Func<string, string?>? ChainBreak { get; set; }

    /// <summary>
    /// Why the area with this id should wait for another before it starts (Faction Wars waits for the daily Tag Team quest: its reward is the day's crypt keys); null: go on. Set by the engine.
    /// </summary>
    public Func<string, string?>? YieldTo { get; set; }

    /// <summary>The task under way as an activity reported it (null: nothing reported this turn); the engine puts it in status.json for the app's banner.</summary>
    public BotTask? Task { get; private set; }

    internal Action? Reported { get; set; }

    /// <summary>
    /// Tells the banner what this turn is doing (Ehsan 2026-11-20): <paramref name="task"/> ("Faction Wars (Dark Elves): gearing up Kael"),
    /// <paramref name="why"/> ("crypt stage 6, sim 64%"), step <paramref name="step"/> of <paramref name="steps"/>, and <paramref name="detail"/>
    /// (what this step does). Cheap: call it at each step; an area that never calls it shows its name and "step 1 of 1".
    /// </summary>
    public void Report(string task, string why, int step, int steps, string detail = "")
    {
        Task = new BotTask(task, why, step, Math.Max(1, steps), detail);
        Reported?.Invoke();
    }

    internal void ClearTask(BotTask? initial) => Task = initial;

    /// <summary>A person's pause before an action (the pacing settings' range).</summary>
    public Task ThinkAsync(CancellationToken ct)
    {
        var p = Settings.Pacing;
        return host.DelayAsync(TimeSpan.FromMilliseconds(host.Random.Next(Math.Max(0, p.ThinkMinMs), Math.Max(p.ThinkMinMs, p.ThinkMaxMs) + 1)), ct);
    }
}
