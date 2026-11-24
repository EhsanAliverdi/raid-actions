using System.Diagnostics;
using System.Globalization;
using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Battle;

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

    /// <summary>"simulating teams for stage N (42 s, best so far 63%)" for each search running now, foreground or background (the status's words).</summary>
    public string? ActivityNote => _searchesRunning.IsEmpty ? null
        : string.Join("; ", _searchesRunning.Select(kv => $"picking a team for {(_searchLabels.TryGetValue(kv.Key, out var l) ? l : "this stage")} ({(DateTime.UtcNow - kv.Value.Start).TotalSeconds:0} s{(kv.Value.Best is { } b ? $", best so far {b:P0} win" : "")})"));

    internal StageTeam.Pick? SearchTeam(SavedExport data, GameDataLookup gd, ChampionRatings ratings, Locks locks, int stageId, double budgetSeconds = TeamSearchBudgetSeconds, IReadOnlyList<int>? pool = null, string? label = null)
    {
        _searchesRunning[stageId] = (DateTime.UtcNow, null);
        _searchLabels[stageId] = label ?? StageNames.Of(data.Progress?.StageCosts, stageId) ?? "this stage";
        try { return SearchTeamCore(data, gd, ratings, locks, stageId, budgetSeconds, pool); }
        finally { _searchesRunning.TryRemove(stageId, out _); _searchLabels.TryRemove(stageId, out _); }
    }

    private StageTeam.Pick? SearchTeamCore(SavedExport data, GameDataLookup gd, ChampionRatings ratings, Locks locks, int stageId, double budgetSeconds = TeamSearchBudgetSeconds, IReadOnlyList<int>? onlyFrom = null)
    {
        const int runs = 200;
        var pool = onlyFrom is { Count: > 0 } ? [.. onlyFrom] : data.Champions.Where(c => c.Level >= 40).OrderByDescending(c => c.Power ?? 0).Take(18).Select(c => c.Id).ToList();
        var key = $"{stageId}|{runs}|{StageSim.GearKey(data, pool)}|{(onlyFrom is null ? "all" : string.Join(',', pool.Order()))}";
        var path = Path.Combine(ExtractorOutput, "cache", $"bot-team-{stageId}.json");
        try
        {
            if (File.Exists(path) && System.Text.Json.JsonSerializer.Deserialize<CachedBotPick>(File.ReadAllText(path)) is { } c && c.Key == key)
                return new StageTeam.Pick(c.Ids, c.Names, c.WinRate, c.Why + " (cached " + c.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ")", null, true);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        var clock = Stopwatch.StartNew();
        var over = false;
        bool Allowed(IReadOnlyList<int> _)
        {
            if (clock.Elapsed.TotalSeconds < budgetSeconds) return true;
            over = true;
            return false;
        }
        var result = StageTeam.Find(data, gd, ExtractorOutput, stageId, new StageTeam.Options(Runs: runs, GearUp: true, Ratings: ratings, Locks: locks, PoolList: onlyFrom is { Count: > 0 } ? pool : null, Confirm: TeamSearchConfirm,
            GearConfirm: TeamSearchGearConfirm, Allowed: Allowed,
            Log: line => { if (System.Text.RegularExpressions.Regex.Match(line, @"best .* (\d+)%") is { Success: true } m && double.TryParse(m.Groups[1].Value, out var pct)) _searchesRunning[stageId] = (_searchesRunning.TryGetValue(stageId, out var s0) ? s0.Start : DateTime.UtcNow, pct / 100); }));
        log($"autoplay: team search for stage {stageId}: {result.Simulated} team simulations in {clock.Elapsed.TotalSeconds:0} s{(over ? $" (budget of {budgetSeconds:0} s reached: best so far)" : "")}");
        if (result.Best is not { } best) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new CachedBotPick(key, best.Ids, best.Names, best.WinRate, best.Summary.Why, DateTime.Now)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new StageTeam.Pick(best.Ids, best.Names, best.WinRate, best.Summary.Why, best.Gear, false);
    }
}
