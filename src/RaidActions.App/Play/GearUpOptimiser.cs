using System.Diagnostics;
using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>What a gear-up is for: the stage it prepares (when known), where, and whether it is beaten.</summary>
public sealed record GearTarget(string Area, string? Region = null, string? Difficulty = null, int? StageId = null, bool? Cleared = null, string? LossLabel = null,
    string? LossArea = null, string? Boss = null);

/// <summary>A gear plan with the log line that says how it was chosen.</summary>
public sealed record GearUpChoice(PrepareResult Plan, string Variant, string Line);

/// <summary>
/// The gear optimiser (raid-extractor plan/gear-optimiser.md, phases 2-7) behind the bot's gear-ups: a content policy per area, farming or progression mode from whether the stage is
/// beaten, the simulated choice of the gear variant with the current gear as a candidate (<see cref="Prepare.MakeBest"/>), and, when real battles keep failing or the forecast is low,
/// the failure-driven loop once per stage and day. Everything here is simulation (read only); the plan it returns is applied by the same equip commands as before.
/// </summary>
public static class GearUpOptimiser
{
    /// <summary>Time the simulated variant choice may take before the plain plan is used instead (the loop has its own budget).</summary>
    public const double GearChoiceBudgetSeconds = 150;

    /// <summary>
    /// The gear plan of a team for what it is about to do. The content policy of the area and the mode (the stage beaten = farming, new = progression) go into the plan; with a stage the
    /// simulator knows, the variants and the current gear are simulated and the best (by confidence) is used, and the failure loop runs once a day when real battles keep failing or the
    /// forecast is not above the play threshold. Without a stage, or when the simulation fails or runs out of time, the plain plan with the policy's weights. Nothing is applied here.
    /// </summary>
    public static GearUpChoice Make(string extractorRoot, string output, Action<string> log, Func<string?, string?, int> realLosses, SavedExport data, GameDataLookup gd, ChampionRatings ratings, Locks locks, IReadOnlyList<int> team, string fight, string tag, GearTarget target, CancellationToken ct = default)
    {
        var pol = OptimizerWiring.Policy(extractorRoot, target.Area, target.Region, target.Difficulty, target.Boss);
        var cleared = target.Cleared ?? (target.StageId is { } sid ? OptimizerWiring.Cleared(data, sid) : null);
        var (mode0, why0) = ModeChooser.Choose(pol, cleared, null, null);
        PrepareResult Plain(string note)
        {
            var plan = Prepare.Make(data, gd, ratings, team, fight, locks: locks, options: new PrepareOptions(Policy: pol, Mode: mode0));
            return plan;
        }
        var clock = Stopwatch.StartNew();
        StageDef? stage = null;
        if (target.StageId is { } stageId && target.Area != "clan-boss")
            try { stage = StageCatalog.Get(output, stageId); }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        if (stage is null || target.StageId is not { } sId)
        {
            var plan = Plain("no simulated stage");
            return new GearUpChoice(plan, "role", $"gear-up {tag}: {OptimizerWiring.PolicyLine(pol, mode0, why0, cleared)}; no stage to simulate: the plan with the policy's weights");
        }
        try
        {
            var members = team.Select(i => new ClanBossSim.Member(i)).ToList();
            StageSummary Sim(SavedExport d, int n, int seed = 1) => StageSim.Summarize(StageSim.Build(d, gd, stage, members), n, seed);
            var ctx = StageContext.From(StageSim.Build(data, gd, stage, members), fight);
            double Win(PrepareResult p) => StageSim.Summary(data, gd, output, sId, team, StageTeam.GearVariantRuns, p)?.WinRate ?? 0;
            double Sample(PrepareResult p, int n, int seed) => Sim(StageSim.WithPlan(data, gd, p), n, seed).WinRate;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(GearChoiceBudgetSeconds));
            var best = Prepare.MakeBest(data, gd, ratings, team, fight, Win, locks: locks, stage: ctx, cancel: cts.Token, policy: pol, cleared: cleared, runs: StageTeam.GearVariantRuns, sample: Sample);
            var rate = best.Tried.FirstOrDefault(t => t.Variant == best.Variant).WinRate;
            var line = $"gear-up {tag}: {OptimizerWiring.PolicyLine(pol, best.Mode, best.ModeWhy, cleared)}; variants {string.Join(", ", best.Tried.Select(t => $"{t.Variant} {t.WinRate:P0}"))} -> {best.Variant} {rate:P0}"
                + (best.Decision is { } dec ? $" ({dec})" : "");
            var chosen = best.Plan;
            var variant = best.Variant;

            // The failure loop: real battles keep failing, or the plan to be worn is forecast at or under the play threshold. Once per stage, team, gear and day.
            var losses = realLosses(target.LossLabel, target.LossArea);
            var (runLoop, loopWhy) = OptimizerWiring.LoopWanted(losses, rate, LivePlayGame.PlayThreshold(target.Area));
            if (runLoop && !ct.IsCancellationRequested)
            {
                var key = OptimizerWiring.LoopKey(StageSim.GearKey(data, team), team, OptimizerWiring.Day(DateTime.Now));
                if (OptimizerWiring.LoadLoop(output, sId, key) is { } seen)
                {
                    line += $"; failure loop ({loopWhy}) already run today: {seen.Cause}; {seen.Stopped}";
                    if (seen.Variant is { } v && !v.StartsWith("team allocation", StringComparison.Ordinal))
                        try { chosen = Prepare.Make(data, gd, ratings, team, fight, locks: locks, options: new PrepareOptions(Stage: ctx, Variant: v, Policy: pol, Mode: best.Mode ?? mode0)); variant = v; line += $"; plan rebuilt as {v}"; }
                        catch (Exception e) when (e is not OperationCanceledException) { line += $"; ({v} could not be rebuilt: {e.Message})"; }
                }
                else
                {
                    var loopClock = Stopwatch.StartNew();
                    var loop = GearLoop.Run(data, gd, ratings, team, fight, Win, Sample, p => Sim(StageSim.WithPlan(data, gd, p), 200).Telemetry!, StageTeam.GearVariantRuns, locks: locks, stage: ctx, policy: pol, cleared: cleared,
                        budget: OptimizerWiring.LoopBudgetForBot, log: l => log($"autoplay: failure loop {tag}: {l}"), cancel: ct);
                    var cause = loop.Rounds.FirstOrDefault() is { } r1 ? r1.Diagnosis.Summary : loop.Final.Summary;
                    var use = OptimizerWiring.UseLoopResult(loop.Best, best.Variant);
                    var loopRate = loop.Best.Tried.FirstOrDefault(t => t.Variant == loop.Best.Variant).WinRate;
                    line += $"; failure loop ({loopWhy}) {loop.Seconds:0} s, {loop.SimulatedRuns} runs, stopped: {loop.Stopped}; diagnosed: {cause}; "
                        + (use ? $"separated result used: {loop.Best.Variant} {loopRate:P0} against {rate:P0}" : $"no separated improvement over {best.Variant} ({loop.Best.Decision ?? "not distinguishable"}): kept");
                    if (use) { chosen = loop.Best.Plan; variant = loop.Best.Variant; }
                    OptimizerWiring.SaveLoop(output, sId, new OptimizerWiring.LoopEntry(key, OptimizerWiring.Day(DateTime.Now), use ? loop.Best.Variant : null, use ? loopRate : null, cause, loop.Stopped));
                    _ = loopClock;
                }
            }
            return new GearUpChoice(chosen, variant, line + $" [{clock.Elapsed.TotalSeconds:0.0} s]");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new GearUpChoice(Plain("time"), "role", $"gear-up {tag}: {OptimizerWiring.PolicyLine(pol, mode0, why0, cleared)}; the simulated choice ran out of time ({GearChoiceBudgetSeconds:0} s): the plan with the policy's weights");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Where it failed (2026-12-06 21:11: an index out of range on a one-champion Ogryn Tribes team, with no place to look for it).
            var at = string.Join(" < ", (e.StackTrace ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at ", StringComparison.Ordinal)).Take(4)
                .Select(l => l[3..].Split(" in ")[0]));
            return new GearUpChoice(Plain("error"), "role", $"gear-up {tag}: {OptimizerWiring.PolicyLine(pol, mode0, why0, cleared)}; the simulated choice failed ({e.GetType().Name}: {e.Message}; at {at}; team of {team.Count}): the plan with the policy's weights");
        }
    }
}
