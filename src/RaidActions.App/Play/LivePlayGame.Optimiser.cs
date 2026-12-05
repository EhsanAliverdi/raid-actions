using System.Diagnostics;
using System.Globalization;
using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>
/// The gear optimiser (raid-extractor plan/gear-optimiser.md, phases 2-7) behind the bot's gear-ups: a content policy per area, farming or progression mode from whether the stage is
/// beaten, the simulated choice of the gear variant with the current gear as a candidate (<see cref="Prepare.MakeBest"/>), and, when real battles keep failing or the forecast is low,
/// the failure-driven loop once per stage and day. Everything here is simulation (read only); the plan it returns is applied by the same equip commands as before.
/// </summary>
public sealed partial class LivePlayGame
{


    private IReadOnlyList<BotFight>? _fights;
    private DateTime _fightsAt;

    /// <summary>The bot's timed energy fights of the last days (events-*.jsonl, read only; kept ten minutes).</summary>
    public IReadOnlyList<BotFight> TimedFights()
    {
        if (_fights is not null && DateTime.UtcNow - _fightsAt < TimeSpan.FromMinutes(10)) return _fights;
        _fights = BotFight.Read(EventFiles(3));
        _fightsAt = DateTime.UtcNow;
        return _fights;
    }

    /// <summary>The newest <paramref name="days"/> events files of this account (oldest first).</summary>
    private List<string> EventFiles(int days)
    {
        var folder = Path.Combine(ExtractorOutput, "autoplay");
        try { return Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "events-*.jsonl").Order().TakeLast(days)] : []; }
        catch (IOException) { return []; }
    }

    /// <summary>The content policy a dungeon row is judged by (config/content-policies.json of raid-extractor over the defaults).</summary>
    public ContentPolicy PolicyFor(string region, string difficulty) => OptimizerWiring.Policy(extractorRoot, "energy", region, difficulty);

    /// <summary>Real defeats in a row on a stage from the bot's own events (energy and Faction Wars), newest first until a win.</summary>
    internal int RealLossesOf(string? label, string? area)
    {
        if (label is null) return 0;
        try { return OptimizerWiring.RealLosses(OptimizerWiring.BattleTexts(EventFiles(2), area ?? "energy"), label); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }


    /// <summary>The gear plan of a team for what it is about to do (see <see cref="GearUpOptimiser.Make"/>); nothing is applied here.</summary>
    internal GearUpChoice MakeGearUp(SavedExport data, GameDataLookup gd, ChampionRatings ratings, Locks locks, IReadOnlyList<int> team, string fight, string tag, GearTarget target, CancellationToken ct = default) =>
        GearUpOptimiser.Make(extractorRoot, ExtractorOutput, log, RealLossesOf, data, gd, ratings, locks, team, fight, tag, target, ct);

    /// <summary>The target of an energy run's gear-up: its stage, place and difficulty; the label real defeats are counted by.</summary>
    internal GearTarget EnergyGearTarget(SavedExport data, EnergyRun run)
    {
        var cost = run.StageId is { } id ? data.Progress?.StageCosts?.FirstOrDefault(c => c.StageId == id) : null;
        return new GearTarget("energy", run.Region, run.AtDifficulty ?? run.Target.Difficulty, run.StageId, null, cost is null ? null : StageLadders.Label(cost), "energy");
    }
}
