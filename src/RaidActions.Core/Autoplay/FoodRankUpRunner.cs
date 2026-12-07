using System.Globalization;
using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>The two screens a food rank-up can go through (live: the Tavern; tests: a fake).</summary>
public interface IRankUpScreens
{
    /// <summary>Fast Rank Up for the plans of grades 1 and 2 (all Common/Uncommon food there). Returns the champions ranked up.</summary>
    Task<int> FastAsync(IReadOnlyList<RankUpPlan> plans, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct);

    /// <summary>
    /// One champion ranked up by hand: opened on its own, its food ticked (exactly the plan's), Rank Up pressed, the account checked.
    /// True when ranked up (false in a dry run); a <see cref="PlayStopException"/> when it could not be done.
    /// </summary>
    Task<bool> ManualAsync(RankUpPlan plan, bool dryRun, CancellationToken ct);

    /// <summary>The roster as it is now.</summary>
    Task<IReadOnlyList<ChampionOut>> ChampionsAsync(CancellationToken ct);

    /// <summary>Leaves the screens (home).</summary>
    Task FinishAsync(CancellationToken ct);
}

/// <summary>
/// Food rank-ups (Ehsan 2026-12-07): grades 1 and 2 (level 10 to 2 star, level 20 to 3 star) through Fast Rank Up; grades 3 and 4 (level 30 to
/// 4 star, level 40 to 5 star) by hand, champion by champion, never through Fast Rank Up (it lists only about 16 champions, its own picks first,
/// mostly Rare and Epic keepers: "nothing to rank up within the food" 20 to 127 times an account in two days).
/// </summary>
public static class FoodRankUpRunner
{
    /// <summary>The first grade that is ranked up by hand.</summary>
    public const int FirstManualGrade = 3;

    /// <summary>Failures in a row, in one pass, after which the pass stops and rank-ups pause.</summary>
    public const int MaxFailuresInARow = 3;

    /// <summary>How long rank-ups pause after a failed pass.</summary>
    public static readonly TimeSpan PauseAfterFailure = TimeSpan.FromMinutes(30);

    public static bool IsManual(int grade) => grade >= FirstManualGrade;

    /// <summary>Why a planned manual rank-up must not be tried (null: it may). Food is never Rare or better, locked, levelled, geared or kept.</summary>
    public static string? Refuse(RankUpPlan plan, IReadOnlyList<ChampionOut> champions, IReadOnlySet<int> pool)
    {
        var byId = champions.ToDictionary(c => c.Id, c => c);
        if (!byId.TryGetValue(plan.HeroId, out var hero)) return $"#{plan.HeroId} is not in the account";
        if (hero.Rank != plan.Rank) return $"#{plan.HeroId} is rank {hero.Rank}, the plan says {plan.Rank}";
        if (!pool.Contains(hero.Id)) return $"#{hero.Id} is not food";
        if (hero.Locked) return $"#{hero.Id} is locked";
        if (!FoodPlanner.Maxed(hero)) return $"#{hero.Id} is level {hero.Level}, not at its rank's maximum";
        if (plan.FoodIds.Count == 0) return $"#{hero.Id} has no food in the plan";
        if (plan.FoodIds.Distinct().Count() != plan.FoodIds.Count) return $"#{hero.Id}: a food champion is named twice";
        foreach (var id in plan.FoodIds)
        {
            if (id == hero.Id) return $"#{hero.Id} is its own food";
            if (!byId.TryGetValue(id, out var f)) return $"food #{id} is not in the account";
            if (!pool.Contains(id)) return $"food #{id} is not in the food pool";
            if (f.Locked) return $"food #{id} is locked";
            if (!IsFoodRarity(f.Rarity)) return $"food #{id} is {f.Rarity ?? "of unknown rarity"}: only Common and Uncommon are eaten";
            // Never levelled food, or (Ehsan 2026-12-07, "option 1") a champion stuck at its rank's maximum: partly levelled food is never eaten.
            if (f.Level > 1 && !FoodPlanner.Maxed(f)) return $"food #{id} is level {f.Level}: only never levelled food or food at its rank's maximum";
            if (f.Rank != plan.Rank) return $"food #{id} is rank {f.Rank}, not {plan.Rank}";
            if (f.Ascension != 0 || f.Artifacts.Count > 0) return $"food #{id} is ascended or wears gear";
        }
        return null;
    }

    /// <summary>How many rank-ups of stuck champions one pass does at most (each is about 40 seconds in the Tavern).</summary>
    public const int MaxStuckPerPass = 6;

    /// <summary>
    /// Stuck food eats stuck food (Ehsan 2026-12-07, "option 1"): Common and Uncommon food of grade 3 or 4 at its rank's maximum that the planner left
    /// (no never levelled food for it), grouped: one champion ranked up with as many others of its grade as its rank. The vaults count (the Tavern's
    /// filter lists them); champions outside a vault are ranked up first, and the highest ids (the newest) are kept as the champion of a group.
    /// </summary>
    /// <param name="training">
    /// Training stock on (<see cref="FoodSettings.Training"/>): only grade 3 (a level-40 4★ is a ready set's champion, never eaten), and the oldest
    /// <paramref name="keepMaxed3"/> level-30 3★ are kept (the held 3★ sets' champions and one more for the food on its way).
    /// </param>
    public static List<RankUpPlan> StuckPlans(IReadOnlyList<ChampionOut> champions, IReadOnlySet<int> pool, IReadOnlyCollection<RankUpPlan> planned, int max = MaxStuckPerPass,
        bool training = false, int keepMaxed3 = 0)
    {
        var taken = planned.SelectMany(p => p.FoodIds.Append(p.HeroId)).ToHashSet();
        var plans = new List<RankUpPlan>();
        foreach (var grade in training ? new[] { 3 } : new[] { 3, 4 })
        {
            var all = champions.Where(c => c.Rank == grade && FoodPlanner.Maxed(c) && pool.Contains(c.Id) && !taken.Contains(c.Id) && !c.Locked
                    && c.Ascension == 0 && c.Artifacts.Count == 0 && IsFoodRarity(c.Rarity)).ToList();
            var kept = training ? all.OrderBy(c => c.Id).Take(keepMaxed3).Select(c => c.Id).ToHashSet() : [];
            var stuck = all.Where(c => !kept.Contains(c.Id)).OrderBy(c => c.InVault || c.InBathhouse).ThenByDescending(c => c.Id).ToList();
            while (stuck.Count >= grade + 1 && plans.Count < max)
            {
                var hero = stuck[0];
                var food = stuck.Skip(1).OrderByDescending(c => c.InVault || c.InBathhouse).ThenBy(c => c.Id).Take(grade).ToList();
                plans.Add(new RankUpPlan(hero.Id, grade, [.. food.Select(c => c.Id)]));
                stuck.Remove(hero);
                foreach (var f in food) stuck.Remove(f);
            }
        }
        return plans;
    }

    public static bool IsFoodRarity(string? rarity) =>
        string.Equals(rarity, "Common", StringComparison.OrdinalIgnoreCase) || string.Equals(rarity, "Uncommon", StringComparison.OrdinalIgnoreCase);

    /// <summary>The champions of a grade standing at their rank's maximum level.</summary>
    public static int AtMax(IReadOnlyList<ChampionOut> champions, int grade) => champions.Count(c => c.Rank == grade && FoodPlanner.Maxed(c));

    /// <summary>One summary line for a grade of a pass.</summary>
    public static string Summary(int grade, string how, int atMaxBefore, int ranked, int left, IReadOnlyList<string> why, bool dryRun)
    {
        var line = string.Create(CultureInfo.InvariantCulture,
            $"autoplay: food rank-up grade {grade} ({how}): at max before {atMaxBefore}, {(dryRun ? "would rank (dry run)" : "ranked")} {ranked}, left {left}");
        return why.Count == 0 ? line : line + " (" + string.Join("; ", why) + ")";
    }

    public static async Task<int> RunAsync(IRankUpScreens screens, IReadOnlyList<RankUpPlan> plans, IReadOnlySet<int> pool, bool dryRun,
        Action<string> log, CancellationToken ct)
    {
        var done = 0;
        var fast = plans.Where(p => !IsManual(p.Rank)).ToList();
        PlayStopException? fastFailure = null;
        if (fast.Count > 0)
        {
            var before = await screens.ChampionsAsync(ct);
            try { done += await screens.FastAsync(fast, pool, dryRun, ct); }
            catch (PlayStopException e) { fastFailure = e; log($"autoplay: Fast Rank Up (grades 1 and 2) failed: {e.Message}"); }
            var after = await screens.ChampionsAsync(ct);
            foreach (var grade in fast.Select(p => p.Rank).Distinct().Order())
            {
                var ranked = fast.Count(p => p.Rank == grade && after.FirstOrDefault(c => c.Id == p.HeroId) is { } c && c.Rank > grade);
                var atMax = AtMax(before, grade);
                var why = new List<string>();
                if (fastFailure is not null) why.Add("Fast Rank Up failed");
                log(Summary(grade, "Fast Rank Up", atMax, ranked, Math.Max(0, atMax - ranked), why, dryRun));
            }
        }

        var manualGrades = plans.Where(p => IsManual(p.Rank)).Select(p => p.Rank).Distinct().Order().ToList();
        var failuresInARow = 0;
        try
        {
            foreach (var grade in manualGrades)
            {
                var roster = await screens.ChampionsAsync(ct);
                var atMax = AtMax(roster, grade);
                var ranked = 0;
                var why = new List<string>();
                var entries = plans.Where(p => p.Rank == grade).ToList();
                foreach (var plan in entries)
                {
                    roster = await screens.ChampionsAsync(ct);
                    if (Refuse(plan, roster, pool) is { } reason) { why.Add(reason); log($"autoplay: manual rank-up of #{plan.HeroId} skipped: {reason}"); continue; }
                    try
                    {
                        if (await screens.ManualAsync(plan, dryRun, ct)) { ranked++; done++; }
                        else if (dryRun) ranked++;
                        failuresInARow = 0;
                    }
                    catch (FoodKeptException e)
                    {
                        why.Add($"#{plan.HeroId} skipped: {e.Message}");
                        log($"autoplay: manual rank-up of #{plan.HeroId} skipped: {e.Message}");
                    }
                    catch (PlayStopException e)
                    {
                        failuresInARow++;
                        why.Add($"#{plan.HeroId} failed: {e.Message.Split('\n')[0]}");
                        log($"autoplay: manual rank-up of #{plan.HeroId} failed ({failuresInARow} in a row): {e.Message}");
                        if (failuresInARow >= MaxFailuresInARow)
                        {
                            log(Summary(grade, "manual", atMax, ranked, Math.Max(0, atMax - ranked), why, dryRun));
                            throw new PlayStopException($"{MaxFailuresInARow} manual rank-ups failed in a row: {e.Message}");
                        }
                    }
                }
                var notPlanned = Math.Max(0, atMax - entries.Count);
                if (notPlanned > 0) why.Add($"{notPlanned} not due (the plan keeps them or lacks food)");
                log(Summary(grade, "manual", atMax, ranked, Math.Max(0, atMax - ranked), why, dryRun));
            }
        }
        finally
        {
            if (manualGrades.Count > 0)
            try { await screens.FinishAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log($"autoplay: leaving the Tavern failed: {e.Message}"); }
        }
        if (fastFailure is not null && done == 0) throw fastFailure;
        return done;
    }
}
