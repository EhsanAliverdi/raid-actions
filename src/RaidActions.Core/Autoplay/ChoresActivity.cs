using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>What Chores ask of the game.</summary>
public interface IChoresGame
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

    /// <summary>The gem Mine's bubble and the Shop's offers the game marks free; returns how many offers came.</summary>
    Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct);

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
    Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct);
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
    private DateTime _clanAt = DateTime.MinValue;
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

    /// <summary>When each job last ran: a red dot brings a job back only after <see cref="DotJobGap"/> (2026-11-16: the Shop's dot stays lit, so every
    /// look brought the free-offer job again and it broke each chain of runs; Ehsan: "you play one level then go back and check market??").</summary>
    private readonly Dictionary<string, DateTime> _ranAt = [];

    private static readonly TimeSpan DotJobGap = TimeSpan.FromMinutes(60);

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

    private bool Open(PlayContext ctx, string job) => !(job == "pass" && _passRun) && (!_paused.TryGetValue(job, out var until) || ctx.Utc >= until);

    /// <summary>The job due now, or null; the quests' first.</summary>
    private static string JobLabel(string job) => job switch
    {
        "masteries" => "champion masteries", "cleanup" => "gear clean-up", "putback" => "champions back to the vault", "market" => "market shards",
        "referral" => "referral link", "level" => "Tavern level-up", "attempts" or "piece" or "advised" => "gear upgrades", "dots" => "red dots in the village",
        "clan" => "joining a clan", "checkin" => "clan check-in", "inbox" => "inbox items about to expire", "pass" => "pass rewards", "pit" => "Sparring Pit",
        "free" => "free items", "cvc" => "Clan vs Clan rewards", _ => job,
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
        foreach (var (job, on) in new[] { ("pass", s.PassRewards), ("free", s.FreeItems), ("inbox", s.InboxExpiringTokens), ("pit", s.SparringPit) })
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
        if (s.FreeItems && ctx.Utc >= _freeAt && Open(ctx, "free") && DotOrFallback(ctx, "free", null)) return "free";
        if (s.MarketShards && ctx.Utc >= _marketAt && Open(ctx, "market")) return "market";
        if (s.ArtifactUpgrades && ctx.Utc >= _upgradeAt && Open(ctx, "advised")) return "advised";
        // Clan vs Clan rewards (Ehsan 2026-11-19: "there are Clan vs Clan rewards you can collect"): looked at every 6 hours, after the other jobs.
        if (ctx.Utc >= _cvcAt && Open(ctx, "cvc")) return "cvc";
        return null;
    }

    /// <summary>A reward job runs when the red-dot round is off, when a dot brought it, or (with a fallback) when it has not run for that long.</summary>
    /// <remarks>Only the inbox has a fallback; its last run is read from its saved timer (set to the run + its interval), so it holds across bots.</remarks>
    private bool DotOrFallback(PlayContext ctx, string job, TimeSpan? fallback) =>
        !ctx.Settings.Chores.RedDots || _brought.Contains(job)
        || fallback is { } f && (_inboxAt == DateTime.MinValue || ctx.Utc - _inboxAt + TimeSpan.FromMinutes(Math.Max(30, ctx.Settings.Chores.InboxEveryMinutes)) >= f);

    private sealed record Saved(DateTime Market, DateTime Upgrade, DateTime Free, DateTime Inbox, DateTime Pass, DateTime Pit, Dictionary<string, DateTime> Paused, DateTime Clan = default,
        DateOnly? CheckIn = null, DateOnly? Cleanup = null);

    private DateOnly? _checkInDay, _cleanupDay;
    private DateTime _cvcAt;
    private DateTime _checkInNext, _dotsAt;
    private readonly Dictionary<string, DateOnly> _dotsNoted = [];

    /// <summary>The clean-up's pieces per sale (the live game's batch).</summary>
    public const int CleanupBatch = 100;
    private bool _cleanedThisRun;

    // The checks' next times kept for the next bot on the account (2026-11-06: each rotation restarted the bot and every reward page was opened again).
    public string? SaveState() => System.Text.Json.JsonSerializer.Serialize(new Saved(_marketAt, _upgradeAt, _freeAt, _inboxAt, _passAt, _pitAt, new(_paused), _clanAt, _checkInDay, _cleanupDay), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { } s) return;
        (_marketAt, _upgradeAt, _freeAt, _inboxAt, _passAt, _pitAt, _clanAt) = (s.Market, s.Upgrade, s.Free, s.Inbox, s.Pass, s.Pit, s.Clan);
        (_checkInDay, _cleanupDay) = (s.CheckIn, s.Cleanup);
        foreach (var (k, v) in s.Paused) _paused[k] = v;
    }

    public Decision Decide(PlayContext ctx)
    {
        if (Next(ctx) is { } job) return Decision.Now(job);
        var at = new[] { _marketAt, _upgradeAt, _freeAt, _inboxAt, _passAt, _pitAt }.Where(t => t > ctx.Utc).DefaultIfEmpty(ctx.Utc + TimeSpan.FromMinutes(10)).Min();
        return Decision.Wait(at, "nothing due");
    }

    private static void Spend(PlayContext ctx, QuestNeedKind kind, int n) =>
        ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(q => q.Kind == kind ? q with { Remaining = q.Remaining - n } : q).Where(q => q.Remaining > 0)];

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        var s = ctx.Settings.Chores;
        var job = Next(ctx);
        if (job is not null) { _brought.Remove(job); _ranAt[job] = ctx.Utc; ctx.Report("Chores: " + JobLabel(job), "daily upkeep and quests", 1, 1, ""); }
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
                    return done == "not supported" || done.StartsWith("already", StringComparison.Ordinal) ? "" : Report(ctx, "checkin", done);
                }
                case "putback":
                {
                    _paused["putback"] = ctx.Utc + TimeSpan.FromMinutes(30);
                    var done = await game.PutBackAsync(PutBackAfter, ctx.DryRun, ct);
                    return done.Length == 0 ? "" : Report(ctx, "putback", done);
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
                    var dots = await game.VillageRedDotsAsync(ct);
                    var acted = new List<string>();
                    // A dot on Quests or Missions (2026-11-24, Ehsan: "there is a red dot on quests but it doesn't go there to collect it"): the Free
                    // rewards area reads and claims them on its next turn (QuestsStale makes it urgent), not at its own interval.
                    if (dots.Any(d => d.Button is "QuestButton" or "RecommendedQuestButton_h") && !_questDotSent)
                    {
                        ctx.QuestsStale = true;
                        _questDotSent = true;
                        acted.Add("QuestButton → quests (claimed next)");
                    }
                    else if (!dots.Any(d => d.Button is "QuestButton" or "RecommendedQuestButton_h")) _questDotSent = false;
                    foreach (var (button, dot) in dots)
                    {
                        var what = RedDots.For(button, dot);
                        if (what.Job is { } dotJob)
                        {
                            if (_ranAt.TryGetValue(dotJob, out var ran) && ctx.Utc - ran < DotJobGap)
                            {
                                acted.Add($"{button} → {dotJob} (ran {(ctx.Utc - ran).TotalMinutes:0} min ago: later)");
                                continue;
                            }
                            // Its job now: the timer that would have waited is cleared.
                            switch (dotJob)
                            {
                                case "inbox": _inboxAt = ctx.Utc; break;
                                case "market": _marketAt = ctx.Utc; break;
                                case "free": _freeAt = ctx.Utc; break;
                                case "checkin": _checkInNext = ctx.Utc; break;
                                case "pass": _passAt = ctx.Utc; break;
                                case "pit": _pitAt = ctx.Utc; break;
                            }
                            _brought.Add(dotJob);
                            acted.Add($"{button} → {dotJob}");
                        }
                        else if (_dotsNoted.GetValueOrDefault(button) != DateOnly.FromDateTime(ctx.Utc))
                        {
                            // Logged once a day per button: by rule (no warning), or not handled (a warning to fix the code).
                            _dotsNoted[button] = DateOnly.FromDateTime(ctx.Utc);
                            if (what.Ignore is { } why) ctx.Event(AreaId, "reddot", $"red dot on {button} ({dot}): left ({why})");
                            else ctx.Event(AreaId, "warning", $"red dot on {button} ({dot}): the bot does not handle it yet");
                        }
                    }
                    if (acted.Count > 0) ctx.Event(AreaId, "reddot", $"red dots: {string.Join(", ", acted)}");
                    return "";
                }
                case "inbox":
                    _inboxAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(30, s.InboxEveryMinutes));
                    var tokens = await game.CollectExpiringTokensAsync(ctx.DryRun, ct);
                    return tokens > 0 ? Report(ctx, "inbox", $"claimed {tokens} inbox item(s) in their last day (tokens, gifts)") : "";
                case "masteries":
                    return Report(ctx, "masteries", await game.ApplyMasteriesAsync(ct));
                case "pit":
                    _pitAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(15, s.PitEveryMinutes));
                    return await game.FillSparringPitAsync(ctx.DryRun, ct) is { } trained ? Report(ctx, "pit", $"Sparring Pit: {trained} training") : "";
                case "pass":
                    _passRun = true;
                    _passAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(15, s.PassEveryMinutes));
                    var claims = await game.ClaimPassRewardsAsync(ctx.DryRun, ct);
                    return claims > 0 ? Report(ctx, "pass", $"claimed {claims} Forge Pass or Challenges reward(s)") : "";
                case "free":
                    _freeAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(10, s.FreeEveryMinutes));
                    var free = await game.CollectFreeAsync(ctx.DryRun, ct);
                    _free += free;
                    return free > 0 ? Report(ctx, "free", $"claimed {free} free Shop offer(s)") : "";
                case "market":
                    var quest = ctx.QuestLeft(QuestNeedKind.Market) > 0;
                    var bought = await game.BuyAtMarketAsync(s, quest, ctx.DryRun, ct);
                    _marketAt = ctx.Utc + TimeSpan.FromMinutes(Math.Max(5, s.MarketEveryMinutes));
                    if (bought.Count > 0) Spend(ctx, QuestNeedKind.Market, bought.Count);
                    else if (quest) _paused["market"] = ctx.Utc + Pause;
                    _bought += bought.Count;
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
                    var outcome = await game.UpgradeArtifactAsync(minLevel, job == "attempts", job == "advised" ? s.UpgradeKeepSilver : Math.Max(0, ctx.Settings.KeepSilver), ctx.DryRun, ct);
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

    private string Report(PlayContext ctx, string kind, string text)
    {
        _last = text;
        ctx.Event(AreaId, kind, text);
        return text;
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.Chores;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Bought"] = _bought, ["Level-ups"] = _levelUps, ["Upgrades"] = _upgrades, ["Free offers"] = _free };
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next"] = u;
        return new AreaStatus(Id, Name, s.Enabled, state, _last.Length > 0 ? $"{decision.Why} · last: {_last}" : decision.Why, decision.UntilUtc, counters, timers);
    }
}
