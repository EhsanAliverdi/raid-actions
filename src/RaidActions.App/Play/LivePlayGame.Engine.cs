using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Battle;
using RaidExtractor.Core.GameBattle;

namespace RaidActions.App.Play;

/// <summary>
/// Bot round 11: the gates' forecasts go through the new engine's Forecast API (raid-extractor round 42) where bot-options.json says so (<see cref="EngineChoice"/>), with the old StageSim behind it when the
/// engine does not forecast the stage (Hydra, arenas) or cannot finish. Every forecast is logged with the engine that answered: "forecast faction-wars 5011009: 92% win (new engine, 50 runs, 6 s)".
/// </summary>
public sealed partial class LivePlayGame
{
    /// <summary>Runs and time box of one gate forecast (seconds); the gates run on the bot's thread or a background search, so the box stays short.</summary>
    public const int ForecastRuns = 50;
    public const double ForecastSeconds = 20;

    /// <summary>The seconds the engine may spend ranking the search's candidate teams (shared by up to 4), after the old search's own budget.</summary>
    public const double EngineRankSeconds = 40;

    internal EngineKind EngineOf(string area, int floor = 0) { try { return EngineChoice.For(LoadBotOptions(), area, floor); } catch (Exception e) when (e is not OperationCanceledException) { return EngineKind.Old; } }

    /// <summary>The rate a gate of the area needs to play (bot round 12: the forecast stops early once it is clearly above or below it): Cursed City 30%, the rest 50%.</summary>
    public static double PlayThreshold(string area) => area == CursedCityActivity.AreaId ? CursedCityActivity.PushThreshold : area == FactionWarsActivity.AreaId ? FactionWarsActivity.PushThreshold : PushGate.Threshold;

    /// <summary>How a forecast got its runs, for the log: "cached (50 runs)", "early stop after 23 runs", "50 runs".</summary>
    public static string RunsWords(ForecastResult r) => r.Cached ? $"cached ({r.Runs} runs)" : r.EarlyStopped ? $"early stop after {r.Runs} runs" : $"{r.Runs} runs";

    /// <summary>The forecast of one team on a stage by the engine chosen for the area; the old simulator answers when the new one cannot (the score says which).</summary>
    internal EngineScore ForecastTeam(string area, int floor, SavedExport d, GameDataLookup g, int stageId, IReadOnlyList<int> team, PrepareResult? plan, int runs = ForecastRuns, double seconds = ForecastSeconds)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        EngineScore? score = null;
        var detail = "";
        if (EngineOf(area, floor) == EngineKind.New && Forecast.Supported(stageId))
        {
            try
            {
                var r = Forecast.Of(d, g, ExtractorOutput, stageId, team, new ForecastOptions(Runs: runs, MaxSeconds: seconds, Gear: plan, Fallback: true, DecisionThreshold: PlayThreshold(area), UseCache: true));
                score = new EngineScore(r.WinRate, r.Engine == "game-engine" ? "new engine" : "old engine", r.Why, r.Seconds);
                detail = $", {RunsWords(r)}{(r.Errors > 0 ? $", {r.Errors} stopped" : "")}";
            }
            catch (Exception e) when (e is not OperationCanceledException) { log($"autoplay: new engine forecast failed for {area} {stageId} ({e.GetType().Name}: {e.Message}): the old simulator answers"); }
        }
        if (score is null)
        {
            var (rate, why) = StageSim.WinRate(d, g, ExtractorOutput, stageId, team, gear: plan);
            score = new EngineScore(rate, "old engine", why, watch.Elapsed.TotalSeconds);
        }
        if (!score.Why.Contains("not in the static data", StringComparison.Ordinal))
            log($"autoplay: forecast {area} {stageId}: {score.Rate * 100:0}% win ({score.Engine}{detail}, {watch.Elapsed.TotalSeconds:0} s)");
        return score;
    }
}
