using System.Globalization;
using System.Text.RegularExpressions;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// Whether a gear move is worth starting now (bot round 43; round 42's review: 22 min of Cursed City gear moves for 0 battles, 16 min for 1, 14 min for 2). A move is started only when
/// the turn has time for it and for the battles it serves, estimated from the logged per-piece timing ("step 6 timing: #1362 Boots 28.6 s"), and not when the forecast already
/// wins with the gear the team has. Pure.
/// </summary>
public static class GearBudget
{
    /// <summary>Seconds a piece took on the live runs of 26 Nov (round 39's measure) when no timing is logged yet.</summary>
    public const double DefaultPieceSeconds = 20.4;

    /// <summary>One battle with the overhead around it, when no battle timing is logged yet.</summary>
    public const double DefaultBattleSeconds = 110;

    /// <summary>A forecast win rate at or over this wins with the gear as it is (no move needed).</summary>
    public const double ForecastWins = 0.9;

    /// <summary>A gear move put off for lack of time is asked again after this (the next turn has its own minutes).</summary>
    public static readonly TimeSpan Defer = TimeSpan.FromMinutes(30);

    /// <summary>At least this many battles must fit after the move (in the turn's time left), or it buys nothing.</summary>
    public const int MinBattles = 1;

    /// <summary>Faction Wars: a gear-up starts only when the turn's time left fits at least this many battles after it (owner 2026-12-10: a 15-min gear-up for 1 battle
    /// used half a 30-min turn).</summary>
    public const int FactionWarsMinBattles = 4;

    /// <summary>The move may cost up to this many times the time of the battles it serves (a move for a few keys is not worth a long climb of gear).</summary>
    public const double CostRatio = 3;

    private static readonly Regex Timing = new(@"timing: #\S+ \S+ (\d+(?:\.\d+)?) s", RegexOptions.Compiled);
    private static readonly Regex BattleSec = new(@"(\d+) s\b", RegexOptions.Compiled);

    /// <summary>The mean seconds a piece took, from the "timing:" lines of the log (recent first, up to 40); the default when there are none.</summary>
    public static double PieceSeconds(IEnumerable<string> logLines)
    {
        var xs = new List<double>();
        foreach (var l in logLines.Reverse())
            if (Timing.Match(l) is { Success: true } m && double.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var v) && v is > 1 and < 300) { xs.Add(v); if (xs.Count >= 40) break; }
        return xs.Count >= 3 ? xs.Average() : DefaultPieceSeconds;
    }

    /// <summary>The mean seconds of an area's battles in the turn's events (the "N s" the battle text ends with); the default when fewer than 2.</summary>
    public static double BattleSeconds(IEnumerable<AutoplayEvent> events, string area)
    {
        var xs = events.Where(e => e.Kind == "battle" && e.Area == area).Select(e => BattleSec.Matches(e.Text).LastOrDefault()).Where(m => m is { Success: true })
            .Select(m => double.Parse(m!.Groups[1].Value, CultureInfo.InvariantCulture)).Where(v => v > 5).ToList();
        return xs.Count >= 2 ? xs.Average() + 15 : DefaultBattleSeconds;
    }

    /// <param name="pieces">Pieces the move would place (each costs <paramref name="pieceSeconds"/>); the put-back is not counted (it can wait).</param>
    /// <param name="battlesServed">The battles the area can play with its resource after the move.</param>
    /// <param name="turnLeft">Time left in the turn; null: no limit known.</param>
    /// <param name="forecastWinsNow">The simulated win rate with the current gear is already over the threshold.</param>
    /// <param name="minFit">Battles the turn's time left must hold after the move (<see cref="MinBattles"/>; Faction Wars <see cref="FactionWarsMinBattles"/>).</param>
    public static (bool Start, string Why) Decide(int pieces, int battlesServed, TimeSpan? turnLeft, double pieceSeconds, double battleSeconds, bool forecastWinsNow = false, int minFit = MinBattles)
    {
        if (pieces <= 0) return (true, "no piece to move");
        if (forecastWinsNow) return (false, "the forecast already wins with the gear the team has: no gear move needed");
        var gear = TimeSpan.FromSeconds(pieces * pieceSeconds);
        var battle = TimeSpan.FromSeconds(battleSeconds);
        var serve = Math.Max(0, battlesServed);
        if (turnLeft is { } left)
        {
            var fit = (int)Math.Floor((left - gear).TotalSeconds / battle.TotalSeconds);
            if (fit < Math.Max(MinBattles, minFit)) return (false, $"the gear move ({gear.TotalMinutes:0} min for {pieces} piece(s)) leaves room for {Math.Max(0, fit)} battle(s) in the {left.TotalMinutes:0} min of the turn that are left (needs {Math.Max(MinBattles, minFit)})");
            serve = Math.Min(serve, fit);
        }
        if (serve < MinBattles) return (false, $"only {serve} battle(s) would follow the {gear.TotalMinutes:0}-min gear move");
        if (gear > serve * battle * CostRatio) return (false, $"the gear move ({gear.TotalMinutes:0} min) costs more than {CostRatio:0} times the {serve} battle(s) it serves ({(serve * battle).TotalMinutes:0} min)");
        return (true, $"{gear.TotalMinutes:0} min of gear for {serve} battle(s)");
    }
}
