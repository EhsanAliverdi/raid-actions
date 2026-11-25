using System.Globalization;

namespace RaidActions.Autoplay;

/// <summary>Which simulator judges a stage (bot round 11).</summary>
public enum EngineKind { New, Old }

/// <summary>What a gate's forecast says and which engine said it: Engine is "new engine" or "old engine" (the words of the log and the banner).</summary>
public sealed record EngineScore(double Rate, string Engine, string Why, double Seconds = 0)
{
    /// <summary>"(new engine, 92% win)", the tail of "picking a team ... (new engine, 92% win)".</summary>
    public string Words => EngineChoice.Words(Engine, Rate);
}

/// <summary>Bot round 11: the engine per area from bot-options.json, and the ranking of candidate teams under a shared time budget (pure, tested with fakes).</summary>
public static class EngineChoice
{
    public const string Dungeon = "dungeon", Campaign = "campaign";

    /// <summary>The area keys of the options: the activities' area ids, plus "dungeon" and "campaign" for the energy rows.</summary>
    public static EngineKind For(BotOptions o, string area, int floor = 0)
    {
        var (setting, def) = area switch
        {
            Dungeon => (o.EngineDungeon, EngineKind.New),
            Campaign => (o.EngineCampaign, EngineKind.New),
            CursedCityActivity.AreaId => (o.EngineCursedCity, EngineKind.New),
            FactionWarsActivity.AreaId => (o.EngineFactionWars, EngineKind.New),
            "clan-boss" => (o.EngineClanBoss, EngineKind.New),
            DoomTowerActivity.AreaId => (o.EngineDoomTower, EngineKind.New),
            _ => ("old", EngineKind.Old),
        };
        return setting?.Trim().ToLowerInvariant() switch
        {
            "new" => EngineKind.New,
            "old" => EngineKind.Old,
            "auto" when area == DoomTowerActivity.AreaId => floor > 0 && o.DoomTowerOldFloors.Contains(floor) ? EngineKind.Old : EngineKind.New,
            _ => def,
        };
    }

    public static string Words(string engine, double rate) => string.Create(CultureInfo.InvariantCulture, $"({engine}, {rate * 100:0}% win)");

    /// <summary>
    /// The best of candidates by the new engine's forecast. <paramref name="forecast"/> gets the candidate's index and the seconds it may use (null: no budget) and returns its score, or null when the
    /// engine could not answer for it. The budget is shared as in Forecast.Rank: each candidate gets what is left divided by the candidates still to do (at least 0.5 s). Candidates with no answer are
    /// left out; none answered: index 0 (the old search's best) with FromEngine false.
    /// </summary>
    public static (int Index, EngineScore? Score, bool FromEngine) Best(int count, Func<int, double?, EngineScore?> forecast, double? budgetSeconds, Func<double> elapsed)
    {
        var best = -1; EngineScore? bestScore = null;
        for (var i = 0; i < count; i++)
        {
            double? left = budgetSeconds is { } b ? Math.Max(0.5, (b - elapsed()) / (count - i)) : null;
            var s = forecast(i, left);
            if (s is null) continue;
            if (bestScore is null || s.Rate > bestScore.Rate) { best = i; bestScore = s; }
        }
        return best < 0 ? (0, null, false) : (best, bestScore, true);
    }
}
