using System.Diagnostics;
using System.Globalization;
using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Battle;
using RaidExtractor.Core.GameBattle;

namespace RaidActions.App.Play;

public sealed partial class LivePlayGame
{
    /// <summary>
    /// Time budget of one team search (bot round 3, 2026-11-25): StageTeam.Best has none (about 9 minutes seen for Cobblemarket Normal 20: the local search
    /// tries up to Rounds x Beam x team size x pool swaps, each at 40 runs, then confirms 8 teams at 200 runs and gear-variants 3 more). The budget ends the local
    /// search (the best teams so far go on to the confirmation); the confirmation is cut to 4 teams and 2 gear-ups.
    /// </summary>
    public const double TeamSearchBudgetSeconds = 60;
    public const int TeamSearchConfirm = 4, TeamSearchGearConfirm = 2;

    private sealed record CachedBotPick(string Key, List<int> Ids, List<string> Names, double WinRate, string Why, DateTime At);

    /// <summary>
    /// The best team for a stage after the bot's gear-up (what StageTeam.Best does) under a time budget, cached per stage under the account folder
    /// (cache/bot-team-&lt;stage&gt;.json) while the strongest champions' levels, skills and gear are unchanged. Null: nothing could be simulated. A cached pick has no
    /// gear plan (<see cref="StageTeam.Pick.FromCache"/>): the caller makes the bot's own plan. Throws InvalidOperationException when the stage is not in the static data.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, (DateTime Start, double? Best)> _searchesRunning = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _searchLabels = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _searchEngines = new();

    /// <summary>"simulating teams for stage N (42 s, best so far 63%)" for each search running now, foreground or background (the status's words).</summary>
    public string? ActivityNote => _searchesRunning.IsEmpty ? null
        : string.Join("; ", _searchesRunning.Select(kv => $"picking a team for {(_searchLabels.TryGetValue(kv.Key, out var l) ? l : "this stage")} ({(DateTime.UtcNow - kv.Value.Start).TotalSeconds:0} s{(kv.Value.Best is { } b ? $", best so far {b:P0} win ({(_searchEngines.TryGetValue(kv.Key, out var en) ? en : "old engine")})" : "")})"));

    internal StageTeam.Pick? SearchTeam(SavedExport data, GameDataLookup gd, ChampionRatings ratings, Locks locks, int stageId, double budgetSeconds = TeamSearchBudgetSeconds, IReadOnlyList<int>? pool = null, string? label = null, string? area = null, int floor = 0)
    {
        _searchesRunning[stageId] = (DateTime.UtcNow, null);
        _searchLabels[stageId] = label ?? StageNames.Of(data.Progress?.StageCosts, stageId) ?? "this stage";
        try { return SearchTeamCore(data, gd, ratings, locks, stageId, budgetSeconds, pool, area, floor); }
        finally { _searchesRunning.TryRemove(stageId, out _); _searchLabels.TryRemove(stageId, out _); _searchEngines.TryRemove(stageId, out _); }
    }

    private StageTeam.Pick? SearchTeamCore(SavedExport data, GameDataLookup gd, ChampionRatings ratings, Locks locks, int stageId, double budgetSeconds = TeamSearchBudgetSeconds, IReadOnlyList<int>? onlyFrom = null, string? area = null, int floor = 0)
    {
        const int runs = 200;
        var pool = onlyFrom is { Count: > 0 } ? [.. onlyFrom] : data.Champions.Where(c => c.Level >= 40).OrderByDescending(c => c.Power ?? 0).Take(18).Select(c => c.Id).ToList();
        var engine = area is not null && Forecast.Supported(stageId) ? EngineOf(area, floor) : EngineKind.Old;
        // The content policy (plan/gear-optimiser.md phase 2): the area weights and the mode (stage beaten = farming, new = progression) are part of what a pick means, so a pick made
        // before them is searched again. No area: no policy (the legacy search).
        var pol = area is null ? null : OptimizerWiring.Policy(extractorRoot, area);
        if (pol is { Id: "default" }) pol = null;
        var cleared = OptimizerWiring.Cleared(data, stageId);
        var key = $"{stageId}|{runs}|{(engine == EngineKind.New ? "new" : "old")}|{StageSim.GearKey(data, pool)}|{(onlyFrom is null ? "all" : string.Join(',', pool.Order()))}|{pol?.Id ?? "none"}|{(cleared is null ? "u" : cleared == true ? "b" : "n")}";
        var path = Path.Combine(ExtractorOutput, "cache", $"bot-team-{stageId}.json");
        try
        {
            if (File.Exists(path) && System.Text.Json.JsonSerializer.Deserialize<CachedBotPick>(File.ReadAllText(path)) is { } c && c.Key == key)
                return new StageTeam.Pick(c.Ids, c.Names, c.WinRate, c.Why + " (cached " + c.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ")", null, true);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        if (pol is not null) { var (m0, w0) = ModeChooser.Choose(pol, cleared, null, null); log($"autoplay: team search for stage {stageId}: {OptimizerWiring.PolicyLine(pol, m0, w0 + "; the gear choice re-judges the mode with the win rate of the gear worn now", cleared)}"); }
        var clock = Stopwatch.StartNew();
        var over = false;
        bool Allowed(IReadOnlyList<int> _)
        {
            if (clock.Elapsed.TotalSeconds < budgetSeconds) return true;
            over = true;
            return false;
        }
        var result = StageTeam.Find(data, gd, ExtractorOutput, stageId, new StageTeam.Options(Runs: runs, GearUp: true, Ratings: ratings, Locks: locks, PoolList: onlyFrom is { Count: > 0 } ? pool : null, Confirm: TeamSearchConfirm,
            GearConfirm: TeamSearchGearConfirm, Allowed: Allowed, Policy: pol, Cleared: cleared,
            Log: line => { if (line.StartsWith("gear choice:", StringComparison.Ordinal) || line.StartsWith("gear variants", StringComparison.Ordinal)) log($"autoplay: team search for stage {stageId}: {line}"); if (System.Text.RegularExpressions.Regex.Match(line, @"best .* (\d+)%") is { Success: true } m && double.TryParse(m.Groups[1].Value, out var pct)) _searchesRunning[stageId] = (_searchesRunning.TryGetValue(stageId, out var s0) ? s0.Start : DateTime.UtcNow, pct / 100); }));
        log($"autoplay: team search for stage {stageId}: {result.Simulated} team simulations in {clock.Elapsed.TotalSeconds:0} s{(over ? $" (budget of {budgetSeconds:0} s reached: best so far)" : "")}");
        if (result.Best is not { } best) return null;
        var bestWin = best.WinRate;
        var bestWhy = best.Summary.Why;
        if (engine == EngineKind.New && result.Teams.Count > 0)
        {
            // Bot round 11: the old search lists its best geared candidates; the new engine forecasts each as it will be fielded (its own gear plan) and the best forecast wins.
            var cands = result.Teams.Take(4).ToList();
            var rank = Stopwatch.StartNew();
            _searchEngines[stageId] = "new engine";
            _searchesRunning[stageId] = (_searchesRunning.TryGetValue(stageId, out var s0) ? s0.Start : DateTime.UtcNow, null);
            var (idx, sc, fromEngine) = EngineChoice.Best(cands.Count, (i, left) =>
            {
                try
                {
                    var r = Forecast.Of(data, gd, ExtractorOutput, stageId, cands[i].Ids, new ForecastOptions(Runs: ForecastRuns, MaxSeconds: left, Gear: cands[i].Gear, Fallback: false, DecisionThreshold: PlayThreshold(area ?? ""), UseCache: true));
                    if (r.Runs == 0) return null;
                    log($"autoplay: team search for stage {stageId}: candidate {i + 1}: {r.WinRate * 100:0}% win ({RunsWords(r)}, {r.Seconds:0.0} s)");
                    _searchesRunning[stageId] = (_searchesRunning.TryGetValue(stageId, out var s1) ? s1.Start : DateTime.UtcNow, Math.Max(r.WinRate, _searchesRunning.TryGetValue(stageId, out var s2) && s2.Best is { } b2 ? b2 : 0));
                    return new EngineScore(r.WinRate, "new engine", r.Why, r.Seconds);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log($"autoplay: new engine forecast failed for a team of stage {stageId} ({e.GetType().Name}: {e.Message})"); return null; }
            }, EngineRankSeconds, () => rank.Elapsed.TotalSeconds);
            if (fromEngine && sc is not null)
            {
                best = cands[idx];
                bestWin = sc.Rate;
                bestWhy = $"{sc.Why}; old simulator {best.WinRate:P0}";
                log($"autoplay: team search for stage {stageId}: {cands.Count} candidates ranked by the new engine in {rank.Elapsed.TotalSeconds:0} s: {sc.Words}");
            }
            else log($"autoplay: team search for stage {stageId}: the new engine could not rank the candidates: old simulator {best.WinRate:P0}");
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new CachedBotPick(key, best.Ids, best.Names, bestWin, bestWhy, DateTime.Now)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new StageTeam.Pick(best.Ids, best.Names, bestWin, bestWhy, best.Gear, false);
    }
}
