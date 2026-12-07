using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Chores ask of the game.</summary>
public interface IChoresGame : IRefillGame
{
    /// <summary>The Market opened, what <see cref="ChoreRules.Buy"/> picks bought; returns what was bought, by name.</summary>
    Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct);

    /// <summary>One Tavern level-up with level-1 food; false when there is no food for it.</summary>
    Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct);

    /// <summary>Arena and Tag Team tokens in the inbox expiring within a day claimed; how many items.</summary>
    Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct);

    /// <summary>The Forge Pass's and the Challenges' rewards claimed; how many claims.</summary>
    Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct);

    /// <summary>True when the app has asked for masteries to be learned.</summary>
    bool MasteryRequested();

    /// <summary>The request carried out; what was done.</summary>
    Task<string> ApplyMasteriesAsync(CancellationToken ct);

    /// <summary>The Sparring Pit's free slot kept filled; who was put in, or null when it was already training.</summary>
    Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct);

    /// <summary>The Shop's offers the game marks free; returns how many offers came (the gem Mine has its own job since bot round 29: <see cref="CollectGemMineAsync"/>).</summary>
    Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct);

    /// <summary>
    /// The gem Mine (bot round 29): its state read from the game (gems waiting, the bubble's place), the bubble tapped when gems wait, the gem count checked to have
    /// risen. "Not supported" in the fakes.
    /// </summary>
    Task<GemMineOutcome> CollectGemMineAsync(bool dryRun, CancellationToken ct) => Task.FromResult(GemMineOutcome.NotSupported);

    /// <summary>The champion list's clean-up (<see cref="VaultCleanup"/>): food to its vault, unused champions to theirs; what was moved, "" when nothing.</summary>
    Task<string> TidyVaultsAsync(AutoplaySettings settings, bool dryRun, CancellationToken ct) => Task.FromResult("");

    /// <summary>
    /// When the Market refreshes next, from the game (the last refresh time in the account's Market data plus the static refresh period, UTC): a memory read, no
    /// input. Null when it cannot be read (the fixed interval of the settings is used then).
    /// </summary>
    DateTime? MarketNextRefreshUtc() => null;

    /// <summary>
    /// The game's Quick Join when the account has no clan (the "no clan" screen behind the Clan Boss card); what happened ("joined DEFCON-ONE", "already in
    /// a clan", "no Quick Join on the screen: ..."). Never creates a clan or spends anything.
    /// </summary>
    Task<string> JoinClanAsync(bool dryRun, CancellationToken ct) => Task.FromResult("not supported");

    /// <summary>The gear clean-up: the pieces <see cref="GearSale.Cleanup"/> picks sold through the sell command; how many (a dry run: 0, the sale shown).</summary>
    Task<int> CleanupGearAsync(GearCleanupSettings s, bool dryRun, CancellationToken ct) => Task.FromResult(0);

    /// <summary>The champions waiting to go back to their vault (put-back.json) since at least this long: their ids (Ehsan 2026-11-13).</summary>
    IReadOnlyList<int> PutBackDue(TimeSpan after) => [];

    /// <summary>Those champions' gear off and each back in the vault it came from; what was done.</summary>
    Task<string> PutBackAsync(TimeSpan after, bool dryRun, CancellationToken ct) => Task.FromResult("");

    /// <summary>Clan vs Clan: every Claim the tournament shows (clan milestones; personal milestones and the Versus chest when the clan won); what was done.</summary>
    Task<string> ClaimCvcAsync(bool dryRun, CancellationToken ct) => Task.FromResult("not supported");

    /// <summary>The mission "Get a Referral Link": village → Referral Programs → Get Referral Link; what was done ("not supported" in the fakes).</summary>
    Task<string> GetReferralLinkAsync(bool dryRun, CancellationToken ct) => Task.FromResult("not supported");

    /// <summary>The clan's Members page: Check in, and the stars' activity chests; what was done ("not supported" until the screen is explored).</summary>
    Task<string> ClanCheckInAsync(bool dryRun, CancellationToken ct) => Task.FromResult("not supported");

    /// <summary>The red dots on the village now (the game at the village first); empty when not read.</summary>
    Task<IReadOnlyList<(string Button, string Dot)>> VillageRedDotsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, string)>>([]);

    /// <summary>One piece upgraded (the choice from the gear advice); null when nothing is worth upgrading.</summary>
    /// <param name="minLevel">A quest's level.</param>
    /// <param name="attempts">A quest counting attempts: the next level only.</param>
    /// <param name="keepSilver">No upgrade below this much silver (0 for a quest).</param>
    Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct, int attemptsLeft = 1);
}

/// <param name="Attempts">Upgrade attempts made.</param>
public sealed record ArtifactOutcome(string Text, int Attempts, int Level);

/// <summary>
/// Chores (Auto Play, plan/chores.md): the Market every half hour; what a quest asks in the Tavern and on artifacts; a piece the gear
/// advice says to upgrade while the silver is above the floor. One job a turn; a job that fails waits an hour, the others go on.
/// </summary>
public sealed class ChoresActivity(IChoresGame game) : IActivity
{
    public const string AreaId = "chores";
    public string Id => AreaId;
    public string Name => "Chores";

    private static readonly TimeSpan Pause = TimeSpan.FromHours(1);

    /// <summary>The Mine is looked at least this often when no red dot brought the job (a look is a read of the village; it taps only when gems wait).</summary>
    public static readonly TimeSpan GemsLookEvery = TimeSpan.FromHours(3);

    /// <summary>The Market's refresh period and offset: the game's static MagicShopData (RefreshSec 3600, OffsetRefreshSec 5), build 11.90 and 11.95.</summary>
    public static readonly TimeSpan MarketRefreshEvery = TimeSpan.FromSeconds(3600), MarketRefreshOffset = TimeSpan.FromSeconds(5);

    /// <summary>The next refresh from the last one the game stored for the account (what its own MarketContext.TimeToRefresh counts to).</summary>
    public static DateTime MarketNextRefresh(DateTime lastRefreshUtc) => lastRefreshUtc + MarketRefreshEvery + MarketRefreshOffset;

    /// <summary>
    /// Bot round 29: the Market's next check follows the game's own refresh time (a memory read, at most every 2 minutes) instead of a fixed interval; a changed time
    /// (a refresh, a visit by hand) moves the check. The fixed interval (<see cref="ChoresSettings.MarketEveryMinutes"/>) stays for an account whose time cannot be read.
    /// </summary>
    private void SyncMarket(PlayContext ctx)
    {
        if (!ctx.Settings.Chores.MarketShards || ctx.Utc < _marketSyncAt) return;
        _marketSyncAt = ctx.Utc + TimeSpan.FromMinutes(2);
        DateTime? next;
        try { next = game.MarketNextRefreshUtc(); }
        catch (Exception e) when (e is not OperationCanceledException) { next = null; }
        if (next is not { } n || n == _marketGameNext) return;
        _marketGameNext = n;
        _marketAt = n;
    }
    private DateTime _clanAt = DateTime.MinValue;
    private DateTime _gemsAt = DateTime.MinValue, _marketSyncAt, _marketGameNext;
    private int _gems;
    private DateTime _marketAt = DateTime.MinValue, _upgradeAt = DateTime.MinValue, _freeAt = DateTime.MinValue, _inboxAt = DateTime.MinValue, _passAt = DateTime.MinValue, _pitAt = DateTime.MinValue;
    private readonly Dictionary<string, DateTime> _paused = [];
    private int _bought, _levelUps, _upgrades, _free;
    private string _last = "";

    public bool IsEnabled(AutoplaySettings settings) => settings.Chores.Enabled;

    /// <summary>A mastery request from the app goes first: someone is waiting for it.</summary>
    // The red-dot round, the clan check-in and the jobs a red dot brought forward go first like a full resource (2026-11-16: Chores only played on
    // the fair turns, spent them on quest jobs, and the dots and the check-in never came in a whole rotation).
    public bool Full(PlayContext ctx) => game.MasteryRequested() || CleanupDue(ctx) || RewardsDue(ctx);

    /// <summary>The app asked for masteries: that goes first whatever else sits.</summary>
    public bool MasteryAsked => game.MasteryRequested();

    private readonly HashSet<string> _brought = [];

    /// <summary>The quest dot was handed to Free rewards; again only after a look without it (a dot that stays lit is not sent every 3 minutes).</summary>
    private bool _questDotSent;

    // Bot round 6 (2026-11-25, Ehsan: "lots of red dots in the village means a lot of things to claim, and that is priority over everything"): the flat
    // 60-minute gap between a dot's jobs is gone (the Shop job ran at 10:04, the dot stayed lit, and the next look said "ran 3 min ago: later" while the
    // claims were still there). Now a job that claimed something runs again at once while its dot stays lit (up to MaxDotRepeats), and a job that claimed
    // nothing while its dot stayed lit marks that dot "not claimable" until the dot goes out and comes back, or NotClaimableFor.
    /// <summary>Runs in a row that claimed something while the dot stayed lit, by job.</summary>
    private readonly Dictionary<string, int> _dotClaims = [];

    /// <summary>Jobs whose dot stays lit with nothing to claim: not brought again before this time (or before the dot goes out).</summary>
    private readonly Dictionary<string, DateTime> _notClaimable = [];

    /// <summary>Jobs run for a dot that claimed nothing: judged at the next look (a dot that went out meanwhile was a claim).</summary>
    private readonly HashSet<string> _emptyRun = [];

    /// <summary>Jobs now brought by a dot (judged when they end).</summary>
    private readonly HashSet<string> _byDot = [];

    private readonly HashSet<string> _notedStuck = [];

    public const int MaxDotRepeats = 3;

    /// <summary>
    /// Bot round 43 (round 42's review: Free Shop, Sparring Pit and Pass dots that stay lit with nothing to claim: 24 item-days, each a visit again after 4 to 12 hours): the screen's own state is the
    /// proof (the job ran for the dot and claimed nothing, or claimed <see cref="MaxDotRepeats"/> times and the dot is still lit), so the dot is not visited again until it goes out and comes back
    /// (a changed dot). This is the safety net only, for a dot that never goes out.
    /// </summary>
    public static readonly TimeSpan NotClaimableUntilChange = TimeSpan.FromDays(3);
    public static readonly TimeSpan NotClaimableFor = TimeSpan.FromHours(4);

    /// <summary>
    /// Bot round 15 (time audit 2026-11-25): a dot that stays lit for ever (the Shop's: 19 of 22 sweeps claimed nothing, 107 s each) was looked at again every
    /// <see cref="NotClaimableFor"/>, 6 empty sweeps a day on each account. Each further empty run in a row doubles the wait, up to this; a run that claims,
    /// or the dot going out, starts again at <see cref="NotClaimableFor"/>.
    /// </summary>
    public static readonly TimeSpan NotClaimableMax = TimeSpan.FromHours(12);

    /// <summary>How long a dot is left after <paramref name="emptyRuns"/> runs in a row that claimed nothing (the first: <see cref="NotClaimableFor"/>).</summary>
    public static TimeSpan NotClaimableAfter(int emptyRuns)
    {
        var wait = NotClaimableFor;
        for (var i = 1; i < emptyRuns && wait < NotClaimableMax; i++) wait *= 2;
        return wait < NotClaimableMax ? wait : NotClaimableMax;
    }

    /// <summary>Until when a dot that stays lit with nothing to claim is not visited again: the next UTC reset (after the day's first empty check).</summary>
    public static DateTime DeadDotHoldUntil(DateTime utc) => utc.Date.AddDays(1);

    /// <summary>Runs in a row that claimed nothing while the dot stayed lit, by job (kept across bots).</summary>
    private readonly Dictionary<string, int> _emptyStreak = [];

    /// <summary>The look at the village's red dots ends a chain of runs only when it is this late (it is due every 20 minutes otherwise).</summary>
    private static readonly TimeSpan DotsLookLate = TimeSpan.FromMinutes(40);

    private bool RewardsDue(PlayContext ctx)
    {
        var s = ctx.Settings.Chores;
        return (s.RedDots && ctx.Utc >= _dotsAt + DotsLookLate && Open(ctx, "dots"))
            || (s.ClanCheckIn && ctx.Utc >= _checkInNext && Open(ctx, "checkin"))
            || _brought.Any(j => Open(ctx, j));
    }

    /// <summary>The clean-up first at the start of a run (Ehsan 2026-11-12: "at the start, after the game synced, you know if anything is to sell").</summary>
    private bool CleanupDue(PlayContext ctx) => ctx.Settings.Chores is { Enabled: true, Cleanup.Enabled: true } c
        && (c.Cleanup.EveryRun ? !_cleanedThisRun : _cleanupDay != CleanupToday(ctx)) && Open(ctx, "cleanup");

    /// <summary>The clean-up's day is Ehsan's own (local) day, not the game's UTC day (2026-11-13: at UTC+11 the UTC day only starts at 11:00).</summary>
    private static DateOnly CleanupToday(PlayContext ctx) => DateOnly.FromDateTime(DateTime.SpecifyKind(ctx.Utc, DateTimeKind.Utc).ToLocalTime());

    /// <summary>How long a champion taken out of a vault stays out before it goes back.</summary>
    public static readonly TimeSpan PutBackAfter = TimeSpan.FromHours(1);

    /// <summary>The Forge Pass is claimed once per run (2026-11-20: it came again and again between battles).</summary>
    private bool _passRun;

    private bool Open(PlayContext ctx, string job) => !(job == "pass" && _passRun && !_brought.Contains("pass")) && (!_paused.TryGetValue(job, out var until) || ctx.Utc >= until);

    /// <summary>The job due now, or null; the quests' first.</summary>
    private static string JobLabel(string job) => job switch
    {
        "masteries" => "champion masteries", "cleanup" => "gear clean-up", "vaults" => "champion list clean-up", "putback" => "champions back to the vault", "market" => "market shards",
        "referral" => "referral link", "level" => "Tavern level-up", "attempts" or "piece" or "advised" => "gear upgrades", "dots" => "red dots in the village",
        "clan" => "joining a clan", "checkin" => "clan check-in", "inbox" => "inbox items about to expire", "pass" => "pass rewards", "pit" => "Sparring Pit",
        "free" => "free items", "gems" => "gem Mine", "cvc" => "Clan vs Clan rewards", _ => job,
    };

    private string? Next(PlayContext ctx)
    {
        var s = ctx.Settings.Chores;
        if (game.MasteryRequested()) return "masteries";
        if (CleanupDue(ctx)) return "cleanup";
        // Champions the bot took out of a vault for a fight go back an hour after (their area played meanwhile; Ehsan 2026-11-13).
        if (Open(ctx, "putback") && game.PutBackDue(PutBackAfter).Count > 0) return "putback";
        // The red dots and the rewards they brought come before the quest jobs (2026-11-24, Ehsan: "lots of red dots on the screen, a lot of things to
        // collect"; the quest jobs came first on every turn and the red-dot look never ran in a bot's first 18 minutes).
        if (s.RedDots && ctx.Utc >= _dotsAt && Open(ctx, "dots")) return "dots";
        foreach (var (job, on) in BroughtJobs(s))
            if (on && _brought.Contains(job) && Open(ctx, job)) return job;
        if (ctx.QuestLeft(QuestNeedKind.Market) > 0 && Open(ctx, "market")) return "market";
        if (ctx.QuestLeft(QuestNeedKind.ReferralLink) > 0 && Open(ctx, "referral")) return "referral";
        if (s.TavernLevelUps && ctx.QuestLeft(QuestNeedKind.LevelUp) > 0 && Open(ctx, "level")) return "level";
        if (s.ArtifactUpgrades && ctx.QuestLeft(QuestNeedKind.ArtifactAttempts) > 0 && Open(ctx, "attempts")) return "attempts";
        if (s.ArtifactUpgrades && ctx.QuestLeft(QuestNeedKind.ArtifactLevel) > 0 && Open(ctx, "piece")) return "piece";
        // The village's red dots (Ehsan 2026-11-16): looked at every 20 minutes; each one brings its job forward, one nothing handles is a warning.
        if (s.RedDots && ctx.Utc >= _dotsAt && Open(ctx, "dots")) return "dots";
        if (s.AutoJoinClan && ctx.Utc >= _clanAt && Open(ctx, "clan")) return "clan";
        // The clan's day does not start at 00:00 UTC (Ehsan: "at the clan's reset"): looked at every 4 hours; the Members page's Check In says whether it is due.
        if (s.ClanCheckIn && ctx.Utc >= _checkInNext && Open(ctx, "checkin")) return "checkin";
        // Reward screens only on a red dot (Ehsan 2026-11-24: "whenever on the village and there is a red dot for any reward screen, event,
        // tournament ... claim the reward"; "there is no red dot in any of the rewards section and it wastes time checking them"): with the red-dot
        // round on, the inbox, the passes/events/tournaments, the Sparring Pit and the free items run only when a dot brought them; the inbox keeps a
        // 12-hour fallback for items in their last day.
        if (s.InboxExpiringTokens && ctx.Utc >= _inboxAt && Open(ctx, "inbox") && DotOrFallback(ctx, "inbox", TimeSpan.FromHours(12))) return "inbox";
        if (s.PassRewards && ctx.Utc >= _passAt && Open(ctx, "pass") && DotOrFallback(ctx, "pass", null)) return "pass";
        if (s.SparringPit && ctx.Utc >= _pitAt && Open(ctx, "pit") && DotOrFallback(ctx, "pit", null)) return "pit";
        // The gem Mine (bot round 29): its own job, when its red dot shows, or a look every few hours (the visit taps only when the game says gems wait).
        if (s.FreeItems && ctx.Utc >= _gemsAt && Open(ctx, "gems")) return "gems";
        if (s.FreeItems && ctx.Utc >= _freeAt && Open(ctx, "free") && DotOrFallback(ctx, "free", null)) return "free";
        if (s.MarketShards && ctx.Utc >= _marketAt && Open(ctx, "market")) return "market";
        if (s.ArtifactUpgrades && ctx.Utc >= _upgradeAt && Open(ctx, "advised")) return "advised";
        // Clan vs Clan rewards (Ehsan 2026-11-19: "there are Clan vs Clan rewards you can collect"): looked at every 6 hours, after the other jobs.
        if (ctx.Utc >= _cvcAt && Open(ctx, "cvc")) return "cvc";
        // The champion list's clean-up (Ehsan 2026-12-07): food to the Master Vault, unused champions to the Reserve Vault, once a day by default.
        if (ctx.Settings.Vaults.Enabled && ctx.Utc >= _vaultsAt && Open(ctx, "vaults")) return "vaults";
        return null;
    }

    private static (string Job, bool On)[] BroughtJobs(ChoresSettings s) =>
        [("pass", s.PassRewards), ("free", s.FreeItems), ("gems", s.FreeItems), ("inbox", s.InboxExpiringTokens), ("pit", s.SparringPit), ("market", s.MarketShards), ("checkin", s.ClanCheckIn)];

    /// <summary>A job a village red dot brought is waiting: it goes before every other area's next action (Ehsan 2026-11-25).</summary>
    public bool RewardsBrought(PlayContext ctx) => ctx.Settings.Chores is { Enabled: true, RedDots: true } s && BroughtJobs(s).Any(j => j.On && _brought.Contains(j.Job) && Open(ctx, j.Job));

    /// <summary>A reward job runs when the red-dot round is off, when a dot brought it, or (with a fallback) when it has not run for that long.</summary>
    /// <remarks>Only the inbox has a fallback; its last run is read from its saved timer (set to the run + its interval), so it holds across bots.</remarks>
    private bool DotOrFallback(PlayContext ctx, string job, TimeSpan? fallback) =>
        !ctx.Settings.Chores.RedDots || _brought.Contains(job)
        || fallback is { } f && (_inboxAt == DateTime.MinValue || ctx.Utc - _inboxAt + TimeSpan.FromMinutes(Math.Max(30, ctx.Settings.Chores.InboxEveryMinutes)) >= f);

    /// <summary>
    /// Bot round 22: the token kinds whose last-day inbox entry sits at the cap are put into the day record for the arena to spend a token first
    /// (<see cref="RefillGate"/>); one whose arena is switched off cannot be used (logged once); a kind with no such entry any more is closed.
    /// </summary>
    public static void NoteCappedRefills(PlayContext ctx, IReadOnlyCollection<string> capped)
    {
        foreach (var k in RefillGate.Kinds)
        {
            var on = k.Resource switch { "Token" => ctx.Settings.ClassicArena.Enabled, "Arena3x3Token" => ctx.Settings.TagArena.Enabled, _ => ctx.Settings.LiveArena.Enabled };
            if (capped.Contains(k.Resource))
            {
                if (ctx.Day.Get(RefillGate.Id(k.Resource))?.State is null or DayState.Done) RefillGate.Mark(ctx, k.Resource, "the game refuses it while the tokens are at the cap");
                if (!on) RefillGate.Cannot(ctx, k.Resource, $"{k.Label} is switched off");
            }
            else if (RefillGate.Pending(ctx.Day, k.Resource)) RefillGate.Done(ctx, k.Resource);
        }
    }

    private sealed record Saved(DateTime Market, DateTime Upgrade, DateTime Free, DateTime Inbox, DateTime Pass, DateTime Pit, Dictionary<string, DateTime> Paused, DateTime Clan = default,
        DateOnly? CheckIn = null, DateOnly? Cleanup = null, DateTime CheckInNext = default, DateTime CvcAt = default, Dictionary<string, DateTime>? NotClaimable = null,
        Dictionary<string, int>? DotClaims = null, List<string>? EmptyRun = null, DateOnly? DotsNotedDay = null, Dictionary<string, int>? EmptyStreak = null, DateTime GemsAt = default, DateTime VaultsAt = default);

    private DateOnly? _checkInDay, _cleanupDay;
    private DateTime _cvcAt, _vaultsAt;
    private DateTime _checkInNext, _dotsAt;
    private readonly Dictionary<string, DateOnly> _dotsNoted = [];

    /// <summary>The clean-up's pieces per sale (the live game's batch).</summary>
    public const int CleanupBatch = 100;
    private bool _cleanedThisRun;

    // The checks' next times kept for the next bot on the account (2026-11-06: each rotation restarted the bot and every reward page was opened again).
    public string? SaveState() => System.Text.Json.JsonSerializer.Serialize(new Saved(_marketAt, _upgradeAt, _freeAt, _inboxAt, _passAt, _pitAt, new(_paused), _clanAt, _checkInDay, _cleanupDay,
        _checkInNext, _cvcAt, new(_notClaimable), new(_dotClaims), [.. _emptyRun], null, new(_emptyStreak), _gemsAt, _vaultsAt), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { } s) return;
        (_marketAt, _upgradeAt, _freeAt, _inboxAt, _passAt, _pitAt, _clanAt) = (s.Market, s.Upgrade, s.Free, s.Inbox, s.Pass, s.Pit, s.Clan);
        (_checkInDay, _cleanupDay) = (s.CheckIn, s.Cleanup);
        foreach (var (k, v) in s.Paused) _paused[k] = v;
        // Bot round 7: what the last bot learnt about the dots and the timed visits (a restart used to forget them: the Pass, the clan check-in and the
        // Clan vs Clan page were opened again at every start, 9 of 29 starts the pass visit claimed nothing).
        (_checkInNext, _cvcAt, _gemsAt, _vaultsAt) = (s.CheckInNext, s.CvcAt, s.GemsAt, s.VaultsAt);
        // A hold never runs past the next UTC reset now (2026-11-29); one that does was saved under the old 3-day rule: dropped, the dot is visited again.
        foreach (var (k, v) in s.NotClaimable ?? []) if (v <= utc.Date.AddDays(1)) _notClaimable[k] = v;
        foreach (var (k, v) in s.DotClaims ?? []) _dotClaims[k] = v;
        foreach (var j in s.EmptyRun ?? []) _emptyRun.Add(j);
        foreach (var (k, v) in s.EmptyStreak ?? []) _emptyStreak[k] = v;
        foreach (var j in _notClaimable.Keys) _notedStuck.Add(j);   // already said by the last bot
    }

    public Decision Decide(PlayContext ctx)
    {
        SyncMarket(ctx);
        if (Next(ctx) is { } job) return Decision.Now(job);
        var at = new[] { _marketAt, _upgradeAt, _freeAt, _inboxAt, _passAt, _pitAt, _gemsAt }.Where(t => t > ctx.Utc).DefaultIfEmpty(ctx.Utc + TimeSpan.FromMinutes(10)).Min();
        return Decision.Wait(at, "nothing due");
    }

    private static void Spend(PlayContext ctx, QuestNeedKind kind, int n) =>
        ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(q => q.Kind == kind ? q with { Remaining = q.Remaining - n } : q).Where(q => q.Remaining > 0)];

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var s = ctx.Settings.Chores;
        SyncMarket(ctx);
        var job = Next(ctx);
        if (job is not null) { _brought.Remove(job); ctx.Report("Chores: " + JobLabel(job), "daily upkeep and quests", 1, 1, ""); }
        try
        {
            switch (job)
            {
                case "cvc":
                {
                    _cvcAt = ctx.Utc + TimeSpan.FromHours(6);
                    var done = await game.ClaimCvcAsync(ctx.DryRun, ct);
                    return done is "not supported" || done.StartsWith("nothing", StringComparison.Ordinal) ? "" : Report(ctx, "cvc", done);
                }
                case "referral":
                {
                    // Once: the mission counts on the next read; tried again after a day if it did not.
                    _paused["referral"] = ctx.Utc + TimeSpan.FromDays(1);
                    var done = await game.GetReferralLinkAsync(ctx.DryRun, ct);
                    if (done == "got the referral link") Spend(ctx, QuestNeedKind.ReferralLink, 1);
                    return done == "not supported" ? "" : Report(ctx, "referral", done);
                }
                case "clan":
                    // At most every 6 hours (in a clan, the account read answers at once and nothing is opened).
                    _clanAt = ctx.Utc + TimeSpan.FromHours(6);
                    var joined = await game.JoinClanAsync(ctx.DryRun, ct);
                    return joined.StartsWith("already", StringComparison.Ordinal) ? "" : Report(ctx, "clan", joined);
                case "checkin":
                {
                    _checkInDay = DateOnly.FromDateTime(ctx.Utc);
                    var done = await game.ClanCheckInAsync(ctx.DryRun, ct);
                    _checkInNext = ctx.Utc + TimeSpan.FromHours(done == "checked in" ? 12 : 4);
                    Judge("checkin", done == "checked in" ? 1 : 0);
                    if (!ctx.DryRun && (done == "checked in" || done.StartsWith("already", StringComparison.Ordinal))) ctx.Day.Bump($"{AreaId}:checkin", 1);
                    return done == "not supported" || done.StartsWith("already", StringComparison.Ordinal) ? "" : Report(ctx, "checkin", done);
                }
                case "putback":
                {
                    _paused["putback"] = ctx.Utc + TimeSpan.FromMinutes(30);
                    var done = await game.PutBackAsync(PutBackAfter, ctx.DryRun, ct);
                    return done.Length == 0 ? "" : Report(ctx, "putback", done);
                }
                case "vaults":
                {
                    // A failed run is tried again in 2 hours (never every turn); a run that went through, after its interval.
                    _vaultsAt = ctx.Utc + TimeSpan.FromHours(2);
                    var moved = await game.TidyVaultsAsync(ctx.Settings, ctx.DryRun, ct);
                    _vaultsAt = ctx.Utc + TimeSpan.FromHours(Math.Max(1, ctx.Settings.Vaults.EveryHours));
                    return moved.Length == 0 ? "" : Report(ctx, "vaults", moved);
                }
                case "cleanup":
                {
                    // Marked done only once it went through: a stopped sale is tried again after the job's pause.
                    var sold = await game.CleanupGearAsync(s.Cleanup, ctx.DryRun, ct);
                    (_cleanupDay, _cleanedThisRun) = (CleanupToday(ctx), true);
                    // A full batch: more may be left; the next batch in 20 minutes, not tomorrow.
                    if (sold >= CleanupBatch) { (_cleanupDay, _cleanedThisRun) = (null, false); _paused["cleanup"] = ctx.Utc + TimeSpan.FromMinutes(20); }
                    return sold > 0 ? Report(ctx, "cleanup", $"gear clean-up: sold {sold} piece(s)") : Report(ctx, "cleanup", ctx.DryRun ? "gear clean-up shown (dry run)" : "gear clean-up: nothing to sell");
                }
                case "dots":
                {
                    _dotsAt = ctx.Utc + TimeSpan.FromMinutes(3);   // 2026-11-24 (Ehsan: "every time it goes back to the village it should check the red dots"): every 3 minutes between other areas; a chain of runs is cut only when 40 minutes late
                    LookAtDots(ctx, await game.VillageRedDotsAsync(ct), fromArrival: false);
                    return "";
                }
                case "inbox":
                    _inboxAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(30, s.InboxEveryMinutes));
                    var tokens = await game.CollectExpiringTokensAsync(ctx.DryRun, ct);
                    Judge("inbox", tokens);
                    ctx.Day.Bump($"{AreaId}:inbox", tokens);
                    if (!ctx.DryRun) NoteCappedRefills(ctx, game.TakeCappedRefills());
                    return tokens > 0 ? Report(ctx, "inbox", $"claimed {tokens} inbox item(s) in their last day (tokens, gifts)") : "";
                case "masteries":
                    return Report(ctx, "masteries", await game.ApplyMasteriesAsync(ct));
                case "pit":
                    _pitAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(15, s.PitEveryMinutes));
                {
                    var trained = await game.FillSparringPitAsync(ctx.DryRun, ct);
                    Judge("pit", trained is null ? 0 : 1);
                    ctx.Day.Bump($"{AreaId}:pit", trained is null ? 0 : 1);
                    return trained is not null ? Report(ctx, "pit", $"Sparring Pit: {trained} training") : "";
                }
                case "pass":
                    _passRun = true;
                    _passAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(15, s.PassEveryMinutes));
                    var claims = await game.ClaimPassRewardsAsync(ctx.DryRun, ct);
                    Judge("pass", claims);
                    ctx.Day.Bump($"{AreaId}:pass", claims);
                    return claims > 0 ? Report(ctx, "pass", $"claimed {claims} pass, challenge or event reward(s)") : "";
                case "free":
                    _freeAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(10, s.FreeEveryMinutes));
                    var free = await game.CollectFreeAsync(ctx.DryRun, ct);
                    _free += free;
                    Judge("free", free);
                    ctx.Day.Bump($"{AreaId}:free", free);
                    return free > 0 ? Report(ctx, "free", $"claimed {free} free Shop offer(s)") : "";
                case "gems":
                {
                    _gemsAt = ctx.Utc + GemsLookEvery;
                    var mine = await game.CollectGemMineAsync(ctx.DryRun, ct);
                    Judge("gems", mine.Gems);
                    // Bot round 38: the next look follows the Mine's own state (read through VillageContext._gemMine), not only the 3-hour timer; a collect starts it empty.
                    if (mine.Before is { } seen && !mine.Collected && !ctx.DryRun) _gemsAt = ctx.Utc + seen.NextLook(GemsLookEvery);
                    if (mine.Text == GemMineOutcome.NotSupported.Text) return "";
                    _gems += mine.Gems;
                    if (mine.Collected) return Report(ctx, "gems", mine.Text);
                    // A look with nothing to collect: kept in the day record for the banner, no event (it is every few hours).
                    if (!ctx.DryRun) ctx.Day.Jobs["gems"] = new DayJob(mine.Text, ctx.Utc);
                    return "";
                }
                case "market":
                    var quest = ctx.QuestLeft(QuestNeedKind.Market) > 0;
                    var bought = await game.BuyAtMarketAsync(s, quest, ctx.DryRun, ct);
                    {
                        // The game's own next refresh when it can be read (and is ahead), else the fixed interval.
                        DateTime? gameNext;
                        try { gameNext = game.MarketNextRefreshUtc(); } catch (Exception e) when (e is not OperationCanceledException) { gameNext = null; }
                        _marketGameNext = gameNext ?? _marketGameNext;
                        _marketAt = gameNext is { } g && g > ctx.Utc ? g : ctx.Utc + TimeSpan.FromMinutes(Math.Max(5, s.MarketEveryMinutes));
                    }
                    if (bought.Count > 0) Spend(ctx, QuestNeedKind.Market, bought.Count);
                    else if (quest) _paused["market"] = ctx.Utc + Pause;
                    _bought += bought.Count;
                    Judge("market", bought.Count);
                    return Report(ctx, "market", bought.Count > 0 ? $"bought {string.Join(", ", bought)}" : "nothing to buy");
                case "level":
                    var farmers = ctx.Settings.Energy.Targets.SelectMany(t => t.Team).ToList();
                    if (!await game.LevelUpFoodAsync(ctx.Settings.Energy.Food, farmers, ctx.DryRun, ct))
                    {
                        _paused["level"] = ctx.Utc + Pause;
                        return Report(ctx, "level", "no food for a level-up");
                    }
                    _levelUps++;
                    if (ctx.DryRun) _paused["level"] = ctx.Utc + Pause;
                    else Spend(ctx, QuestNeedKind.LevelUp, 1);
                    return Report(ctx, "level", "a 1-star levelled with food");
                case "attempts" or "piece" or "advised":
                    var minLevel = job == "piece" ? ctx.QuestNeeds.FirstOrDefault(q => q.Kind == QuestNeedKind.ArtifactLevel)?.MinStage : null;
                    if (job == "advised") _upgradeAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(5, s.UpgradeEveryMinutes));
                    var outcome = await game.UpgradeArtifactAsync(minLevel, job == "attempts", job == "advised" ? s.UpgradeKeepSilver : Math.Max(0, ctx.Settings.KeepSilver), ctx.DryRun, ct,
                        attemptsLeft: Math.Max(1, ctx.QuestLeft(QuestNeedKind.ArtifactAttempts)));
                    if (outcome is null || ctx.DryRun)
                    {
                        _paused[job] = ctx.Utc + Pause;
                        return Report(ctx, "upgrade", outcome?.Text ?? "no piece to upgrade now");
                    }
                    _upgrades++;
                    if (job == "attempts") Spend(ctx, QuestNeedKind.ArtifactAttempts, Math.Max(1, outcome.Attempts));
                    if (job == "piece" && outcome.Level >= (minLevel ?? 0)) Spend(ctx, QuestNeedKind.ArtifactLevel, 1);
                    return Report(ctx, "upgrade", outcome.Text);
            }
            return "";
        }
        catch (PlayStopException)
        {
            // This job waits; the rest of the game goes on.
            if (job is not null) _paused[job] = ctx.Utc + Pause;
            if (job == "market") _marketAt = ctx.Utc + Pause;
            throw;
        }
    }

    /// <summary>
    /// The village's red dots read (on every arrival at the village, no taps, or by the dots job): each lit dot brings its job; a job whose dot went out is
    /// forgotten (a dot that comes back is new); one that claimed nothing while its dot stayed lit, or claimed <see cref="MaxDotRepeats"/> times and it is
    /// still lit, is marked not claimable (logged once) until the dot goes out or <see cref="NotClaimableFor"/> passes.
    /// </summary>
    public void LookAtDots(PlayContext ctx, IReadOnlyList<(string Button, string Dot)> dots, bool fromArrival)
    {
        if (fromArrival) _dotsAt = ctx.Utc + TimeSpan.FromMinutes(20);   // the arrival look does the dots job's work: no trip for it soon
        var acted = new List<string>();
        // A dot on Quests or Missions (2026-11-24, Ehsan): the Free rewards area reads and claims them on its next turn (QuestsStale makes it urgent).
        var questDot = dots.Any(d => d.Button is "QuestButton" or "RecommendedQuestButton_h");
        if (questDot && !_questDotSent)
        {
            ctx.QuestsStale = true;
            _questDotSent = true;
            acted.Add("QuestButton → quests (claimed next)");
        }
        else if (!questDot) _questDotSent = false;
        var lit = dots.Select(d => (d.Button, d.Dot, Job: RedDots.For(d.Button, d.Dot).Job)).ToList();
        var litJobs = lit.Where(d => d.Job is not null).Select(d => d.Job!).ToHashSet();
        // A dot that went out: the job's memory goes with it.
        foreach (var gone in _dotClaims.Keys.Concat(_notClaimable.Keys).Concat(_emptyRun).Concat(_notedStuck).Concat(_emptyStreak.Keys).Where(j => !litJobs.Contains(j)).Distinct().ToList())
        {
            _dotClaims.Remove(gone); _notClaimable.Remove(gone); _emptyRun.Remove(gone); _notedStuck.Remove(gone); _emptyStreak.Remove(gone);
        }
        foreach (var job in litJobs)
        {
            var buttons = string.Join("/", lit.Where(d => d.Job == job).Select(d => d.Button).Distinct());
            if (_notClaimable.TryGetValue(job, out var until))
            {
                if (ctx.Utc < until) continue;                       // left until the dot goes out
                _notClaimable.Remove(job); _dotClaims.Remove(job); _notedStuck.Remove(job);   // the hours passed: tried afresh
            }
            var empty = _emptyRun.Remove(job);
            if (empty) _emptyStreak[job] = _emptyStreak.GetValueOrDefault(job) + 1;
            var stuck = empty ? $"the {JobLabel(job)} job claimed nothing"
                : _dotClaims.GetValueOrDefault(job) >= MaxDotRepeats ? $"the {JobLabel(job)} job claimed {_dotClaims[job]} times and it is still lit" : null;
            if (stuck is not null)
            {
                // Ehsan 2026-11-29 ("lots of red dots and free rewards in the village and the bot still does not claim them"): a 3-day hold meant every
                // reward that came after one empty visit waited days. Now 4 h (doubling to 12 h while visits stay empty), and never past the UTC reset.
                // 2026-12-05 (Ehsan: "you miss so much content"): a dead dot (Free Shop, Sparring Pit, Pass: 124 notes in the logs of one account, a 100 s visit each time it was
                // looked at again) costs one check a day: held to the UTC reset, or until the dot goes out and comes back (a changed dot).
                _notClaimable[job] = DeadDotHoldUntil(ctx.Utc);
                if (_notedStuck.Add(job)) ctx.Event(AreaId, "reddot", $"{buttons} dot stays lit but {stuck}: not opened again until the dot goes out and comes back");
                continue;
            }
            // Its job now: the timer that would have waited is cleared.
            switch (job)
            {
                case "inbox": _inboxAt = ctx.Utc; break;
                case "market": _marketAt = ctx.Utc; break;
                case "free": _freeAt = ctx.Utc; break;
                case "gems": _gemsAt = ctx.Utc; break;
                case "checkin": _checkInNext = ctx.Utc; break;
                case "pass": _passAt = ctx.Utc; break;
                case "pit": _pitAt = ctx.Utc; break;
            }
            if (_brought.Add(job)) acted.Add($"{buttons} → {job}");
            _byDot.Add(job);
        }
        foreach (var (button, dot, _) in lit.Where(d => d.Job is null))
        {
            if (_dotsNoted.GetValueOrDefault(button) == DateOnly.FromDateTime(ctx.Utc)) continue;
            // Logged once a day per button: by rule (no warning), or not handled (a warning to fix the code).
            _dotsNoted[button] = DateOnly.FromDateTime(ctx.Utc);
            var what = RedDots.For(button, dot);
            if (what.Ignore is { } why) ctx.Event(AreaId, "reddot", $"red dot on {button} ({dot}): left ({why})");
            else ctx.Event(AreaId, "warning", $"red dot on {button} ({dot}): the bot does not handle it yet");
        }
        if (acted.Count > 0) ctx.Event(AreaId, "reddot", $"red dots: {string.Join(", ", acted)}");
    }

    /// <summary>A job a dot brought has ended: claimed something (it may run again while the dot stays lit) or nothing (judged at the next look).</summary>
    private void Judge(string job, int claimed)
    {
        if (!_byDot.Remove(job)) return;
        if (claimed > 0) { _dotClaims[job] = _dotClaims.GetValueOrDefault(job) + 1; _emptyRun.Remove(job); _emptyStreak.Remove(job); }
        else _emptyRun.Add(job);
    }

    /// <summary>The day's chores as the record shows them (bot round 7): a reward job a dot brought is to do; the others are done (nothing waits) with what they claimed today.</summary>
    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        var s = ctx.Settings.Chores;
        var today = DateOnly.FromDateTime(ctx.Utc);
        var items = new List<DayItem>();
        void Reward(string job, string label, bool on)
        {
            if (!on) return;
            var n = ctx.Day.Count($"{AreaId}:{job}");
            var waiting = _brought.Contains(job) && Open(ctx, job);
            var stuck = _notClaimable.ContainsKey(job);
            items.Add(new DayItem($"{AreaId}:{job}", "Chores", label, waiting ? DayState.Todo : stuck ? DayState.Cannot : DayState.Done, n, waiting ? 1 : 0,
                waiting ? "a red dot is lit" : stuck ? "the dot stays lit but nothing can be claimed" : null,
                Status: waiting ? "a red dot is lit: not done yet" : stuck ? null : Did(ctx, job) is { } did ? did : n > 0 ? $"claimed {n} today" : "nothing waits"));
        }
        // Recurring jobs with a result of their own (market shards, gear upgrades): done with the last result and when the next look is.
        void Recurring(string job, string label, bool on, DateTime next)
        {
            if (!on) return;
            var did = Did(ctx, job);
            items.Add(new DayItem($"{AreaId}:{job}", "Chores", label, did is null ? DayState.Todo : DayState.Done, did is null ? 0 : 1, did is null ? 1 : 0, null,
                Status: did ?? "not done yet", NextUtc: next > ctx.Utc ? next : null));
        }
        Reward("pass", "Pass and challenge rewards", s.PassRewards);
        Reward("free", "Free Shop offers", s.FreeItems);
        Reward("inbox", "Inbox items about to expire", s.InboxExpiringTokens);
        Reward("pit", "Sparring Pit", s.SparringPit);
        Recurring("gems", "Gem Mine", s.FreeItems, _gemsAt);
        Recurring("market", "Market shards", s.MarketShards, _marketAt);
        Recurring("upgrade", "Gear upgrades", s.ArtifactUpgrades, _upgradeAt);
        if (s.ClanCheckIn)
        {
            var did = _checkInDay == today && ctx.Day.Count($"{AreaId}:checkin") > 0;
            items.Add(new DayItem($"{AreaId}:checkin", "Chores", "Clan check-in", did ? DayState.Done : DayState.Todo,
                ctx.Day.Count($"{AreaId}:checkin"), did ? 0 : 1, null, Status: did ? Did(ctx, "checkin") ?? "checked in" : "not done yet", NextUtc: !did && _checkInNext > ctx.Utc ? _checkInNext : null));
        }
        if (s.Cleanup.Enabled)
        {
            var did = _cleanupDay == CleanupToday(ctx);
            items.Add(new DayItem($"{AreaId}:cleanup", "Chores", "Gear clean-up", did ? DayState.Done : DayState.Todo, 0, did ? 0 : 1, null,
                Status: did ? Did(ctx, "cleanup")?.Replace("gear clean-up: ", "") ?? "done" : "not done yet",
                NextUtc: !did && _paused.TryGetValue("cleanup", out var at) && at > ctx.Utc ? at : null));
        }
        return items;
    }

    /// <summary>What a job last did today ("sold 4 piece(s)"), or null when it has not reported today.</summary>
    private static string? Did(PlayContext ctx, string job) => ctx.Day.Jobs.TryGetValue(job, out var j) && ctx.Day.IsDay(j.AtUtc) ? j.Text : null;

    private string Report(PlayContext ctx, string kind, string text)
    {
        _last = text;
        if (!ctx.DryRun) ctx.Day.Jobs[kind] = new DayJob(text, ctx.Utc);
        ctx.Event(AreaId, kind, text);
        return text;
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.Chores;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Bought"] = _bought, ["Level-ups"] = _levelUps, ["Upgrades"] = _upgrades, ["Free offers"] = _free, ["Mine gems"] = _gems };
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, _last.Length > 0 ? $"{decision.Why} · last: {_last}" : decision.Why, decision.UntilUtc, counters, timers);
    }
}
