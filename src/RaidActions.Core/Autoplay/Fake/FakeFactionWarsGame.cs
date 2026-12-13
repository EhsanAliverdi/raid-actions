using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay.Fake;

/// <summary>
/// Made-up Faction Wars for tests: crypts with keys and stages beaten, teams, yesterday's champions to strip; battles won up to a stage
/// (<see cref="WinsUpTo"/>), a key spent per battle. Records every call.
/// </summary>
public sealed class FakeFactionWarsGame(Func<DateTime> now) : IFactionWarsGame
{
    public sealed class Crypt
    {
        public required string Faction { get; init; }
        public int Keys { get; set; }
        public int HighestPassed { get; set; }
        public List<int> Team { get; init; } = [];
        public List<int> Locked { get; init; } = [];
        public int WinsUpTo { get; set; } = 99;
    }

    public List<Crypt> Open { get; } = [];

    /// <summary>The village button's Clan vs Clan: the phase and the start (null: not known); ReadCvc counts the reads.</summary>
    public CvcPhase CvcPhase { get; set; } = CvcPhase.None;
    public DateTime? CvcStart { get; set; }
    public int CvcReads { get; private set; }

    public Task<CvcStatus?> ReadCvcAsync(CancellationToken ct)
    {
        CvcReads++;
        return Task.FromResult<CvcStatus?>(new CvcStatus(CvcPhase, now(), CvcPhase == CvcPhase.NotStarted ? CvcStart : null));
    }
    public List<StripChampion> Strip { get; set; } = [];
    public List<string> Calls { get; } = [];
    public TimeSpan BattleTime { get; set; } = TimeSpan.FromSeconds(60);
    public Func<TimeSpan, CancellationToken, Task>? Delay { get; set; }

    /// <summary>The simulated win rate the push gate sees (null: no forecast, which is no push). Default: a sure win.</summary>
    public double? Forecast { get; set; } = 0.8;   // bot round 43: under GearBudget.ForecastWins (0.9), so a fake team is still geared
    /// <summary>A rate per crypt and stage (overrides Forecast): faction, stage.</summary>
    public Func<string, int, double?>? ForecastFor { get; set; }
    /// <summary>The rate with the gear worn now (null: not simulated).</summary>
    public double? NowForecast { get; set; }
    public List<string> Forecasts { get; } = [];

    public Task<StageForecast?> ForecastStageAsync(CryptPlan crypt, int stage, CancellationToken ct)
    {
        lock (Forecasts) Forecasts.Add($"{crypt.Faction} {stage}");   // the bot runs a day's forecasts on a worker thread
        return Task.FromResult((ForecastFor?.Invoke(crypt.Faction, stage) ?? Forecast) is { } r ? new StageForecast(r, "fake", NowForecast) : null);
    }

    public Task<FactionWarsDay> PlanDayAsync(CancellationToken ct) => Task.FromResult(new FactionWarsDay(DateOnly.FromDateTime(now()),
        [.. Open.Select(c => new CryptPlan(c.Faction, c.Faction, c.Keys, c.HighestPassed, 21, [.. c.Team], [.. c.Team.Select(i => $"#{i}")], "yours", [],
            [.. c.Team.Except(c.Locked)]))], [.. Strip], []));

    /// <summary>The next N gear runs stop half way (a test of the gear task kept in progress).</summary>
    public int FailGear { get; set; }

    public Task<string> GearTeamAsync(CryptPlan crypt, bool dryRun, CancellationToken ct)
    {
        Calls.Add($"{(dryRun ? "show-" : "")}gear {crypt.Faction}");
        if (!dryRun && FailGear-- > 0) throw new PlayStopException("a piece was not selected (step 23)");
        return Task.FromResult("geared");
    }

    public Task<string> RemoveGearAsync(IReadOnlyList<int> ids, bool dryRun, CancellationToken ct)
    {
        Calls.Add($"{(dryRun ? "show-" : "")}remove {string.Join(",", ids)}");
        if (!dryRun) Strip = [.. Strip.Where(s => !ids.Contains(s.Id))];
        return Task.FromResult("removed");
    }

    public async Task<BattleOutcome> FightCryptAsync(CryptPlan crypt, int stage, bool dryRun, CancellationToken ct, bool superRaid = false)
    {
        var c = Open.Single(x => x.Faction == crypt.Faction);
        if (c.Keys < 1) throw new PlayStopException("no key");
        if (dryRun)
        {
            Calls.Add($"show-fight {c.Faction} {stage}");
            return new BattleOutcome(BattleResult.NotStarted, "Start shown");
        }
        if (AllTeamsLostFrom is { } lostFrom && stage >= lostFrom)
        {
            Calls.Add($"all-tried {c.Faction} {stage}");
            return new BattleOutcome(BattleResult.NotStarted, $"every {c.Faction} team tried at stage {stage} lost");
        }
        var cost = crypt.Cost(stage) * (superRaid ? 2 : 1);
        if (c.Keys < cost) return new BattleOutcome(BattleResult.NotStarted, "not enough keys for this stage (Start did nothing)");
        Calls.Add($"fight {c.Faction} {stage}{(superRaid ? " super" : "")}");
        if (Delay is { } d) await d(BattleTime, ct);
        c.Keys -= cost;
        var won = stage <= c.WinsUpTo;
        if (won) c.HighestPassed = Math.Max(c.HighestPassed, stage);
        _open = won && ResultStaysOpen ? (c.Faction, stage, superRaid) : null;
        return new BattleOutcome(won ? BattleResult.Victory : BattleResult.Defeat, "on auto" + (_open is not null ? FactionWarsActivity.ResultOpenMark : ""), c.Team);
    }

    /// <summary>A won battle leaves its result screen open (Replay is offered); round 33.</summary>
    public bool ResultStaysOpen { get; set; }
    /// <summary>From this stage up, the bot's team tries are used up: the game reports "every ... team tried at stage N lost" (no battle, no key).</summary>
    public int? AllTeamsLostFrom { get; set; }
    private (string Faction, int Stage, bool Super)? _open;

    public async Task<BattleOutcome?> ReplayCryptAsync(CryptPlan crypt, int stage, bool superRaid, CancellationToken ct)
    {
        if (_open is not { } o || o.Faction != crypt.Faction || o.Stage != stage || o.Super != superRaid) return null;
        _open = null;
        var c = Open.Single(x => x.Faction == crypt.Faction);
        var cost = crypt.Cost(stage) * (superRaid ? 2 : 1);
        if (c.Keys < cost) { Calls.Add("leave-result"); return null; }
        Calls.Add($"replay {c.Faction} {stage}{(superRaid ? " super" : "")}");
        if (Delay is { } d) await d(BattleTime, ct);
        c.Keys -= cost;
        var won = stage <= c.WinsUpTo;
        if (won) c.HighestPassed = Math.Max(c.HighestPassed, stage);
        _open = won && ResultStaysOpen ? (c.Faction, stage, superRaid) : null;
        return new BattleOutcome(won ? BattleResult.Victory : BattleResult.Defeat, "on auto" + (_open is not null ? FactionWarsActivity.ResultOpenMark : ""), c.Team);
    }

    public Task LeaveCryptResultAsync(CancellationToken ct)
    {
        if (_open is not null) { _open = null; Calls.Add("leave-result"); }
        return Task.CompletedTask;
    }
}
