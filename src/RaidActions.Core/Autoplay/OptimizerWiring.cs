using System.Globalization;
using System.Text.Json;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.Autoplay;

/// <summary>
/// The pure half of the gear optimiser's connection to the bot (raid-extractor plan/gear-optimiser.md, "Wiring into the bot"): which content policy an area uses,
/// whether a stage is already beaten (farming mode) or new (progression), when the failure loop runs and what is cached, how real losses are counted from the bot's
/// own event logs, and which stage a "highest beaten" farming row plays by the stage economics. No game, no clicks, no writes except the loop's day cache.
/// </summary>
public static class OptimizerWiring
{
    // ---- content policy per area -------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The Core content policy id (ContentPolicies.Defaults, config/content-policies.json) of what the bot gears for. The bot's own area ids and energy regions are
    /// mapped here, not through ContentPolicies.IdFor, which reads the content areas of the teams file (there "demonlord" is the Clan Boss, but IdFor sends it to
    /// Dragon). Dungeons without a row of their own (Minotaur, the Keeps) use Dragon's, as Core does; "default" (neutral weights) for anything unknown.
    /// </summary>
    public static string PolicyId(string? area, string? region = null, string? difficulty = null, string? boss = null)
    {
        var a = (area ?? "").ToLowerInvariant();
        switch (a)
        {
            case "faction-wars": return "factionwars";
            case "cursed-city": return "cursedcity";
            case "clan-boss": return "clanboss";
            case "hydra" or "chimera": return "hydra";
            case "classic-arena" or "live-arena" or "tag-arena": return "arena";
            case "story": return "campaign";
            case "doom-tower": return boss is not null && boss.Contains("scarab", StringComparison.OrdinalIgnoreCase) ? "dt-scarabking" : "doomtower";
        }
        if (a.StartsWith("doom-tower", StringComparison.Ordinal)) return boss is not null && boss.Contains("scarab", StringComparison.OrdinalIgnoreCase) ? "dt-scarabking" : "doomtower";
        if (a is "energy" or "dungeon")
        {
            var r = region ?? "";
            if (r.StartsWith("Region", StringComparison.Ordinal)) return "campaign";
            return r switch
            {
                "DragonsLair" => "dragon",
                "IceGolemCave" => "icegolem",
                "FireGolemCave" => "fireknight",
                "SpiderCave" => "spider",
                "ArtifactAscendDungeon" => "sanddevil",
                "AccessoryAscendDungeon" => "shogun",
                _ when r.Contains("DoubleAscend", StringComparison.Ordinal) || r.Contains("IronTwins", StringComparison.Ordinal) => "irontwins",
                _ when r.EndsWith("Keep", StringComparison.Ordinal) || r.Contains("Keep", StringComparison.Ordinal) || r == "MinotaurCave" => "dragon",
                _ => "default",
            };
        }
        return "default";
    }

    /// <summary>The policy of an area: the defaults with config/content-policies.json of <paramref name="repoRoot"/> on top.</summary>
    public static ContentPolicy Policy(string? repoRoot, string? area, string? region = null, string? difficulty = null, string? boss = null) =>
        ContentPolicies.For(PolicyId(area, region, difficulty, boss), repoRoot);

    // ---- stage already beaten? ---------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// True: the stage was passed before (farming mode); false: it is listed and not passed (new stage, progression mode); null: the export does not list it
    /// (the mode then follows the win rate only).
    /// </summary>
    public static bool? Cleared(SavedExport data, int stageId)
    {
        foreach (var area in data.Progress?.Areas ?? [])
            foreach (var region in area.Regions)
                foreach (var diff in region.Difficulties)
                    if (diff.Results.FirstOrDefault(r => r.StageId == stageId) is { } r) return r.Passed;
        return null;
    }

    /// <summary>The line the log carries with every gear-up: the policy, the mode and why.</summary>
    public static string PolicyLine(ContentPolicy policy, ContentMode? mode, string? modeWhy, bool? cleared) =>
        $"content policy {policy.Id} ({policy.Name}: sustain {policy.Sustain:0.#}, protection {policy.Protection:0.#}, control {policy.Control:0.#}, damage {policy.Damage:0.#}, speed {policy.Speed:0.#}; min win {policy.MinWinRate:P0}), "
        + $"stage {(cleared is null ? "not listed" : cleared == true ? "beaten" : "new")}, mode {(mode?.ToString().ToLowerInvariant() ?? "not chosen")}{(modeWhy is null ? "" : " (" + modeWhy + ")")}";

    // ---- real losses --------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Real defeats on one stage in the bot's event lines, counted back from now until the first win (a win ends the streak: the stage works again). Lines are the
    /// texts of "battle" events: energy ("Victory|Defeat &lt;label&gt;...", see <see cref="BotFight"/>) and Faction Wars ("Victory|Defeat vs &lt;Faction&gt; stage N (x1), keys ...").
    /// <paramref name="label"/>: the energy stage's label ("Dragon's Lair Normal stage 11"), or "&lt;Faction&gt; stage N" for a crypt. Case and spaces do not matter.
    /// </summary>
    public static int RealLosses(IEnumerable<string> battleTexts, string label)
    {
        static string N(string s) => new([.. s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
        var want = N(label);
        var losses = 0;
        foreach (var text in battleTexts.Reverse())
        {
            var verdict = text.StartsWith("Defeat", StringComparison.Ordinal) ? false : text.StartsWith("Victory", StringComparison.Ordinal) ? true : (bool?)null;
            if (verdict is null) continue;
            var body = text[(text.IndexOf(' ') + 1)..];
            // "vs Demonspawn stage 3 (x1), keys ..." / "Dragon's Lair Normal stage 11 (Super Raid x2): 16 Energy ..."
            var cut = body.IndexOfAny(['(', ':', ',']);
            var named = N(body.StartsWith("vs ", StringComparison.Ordinal) ? body[3..(cut < 0 ? body.Length : cut)] : body[..(cut < 0 ? body.Length : cut)]);
            if (named != want) continue;
            if (verdict == true) break;
            losses++;
        }
        return losses;
    }

    /// <summary>The "battle" event texts of the given events files (oldest first; the files are read as the bot writes them).</summary>
    public static List<string> BattleTexts(IEnumerable<string> eventFiles, params string[] areas)
    {
        var list = new List<string>();
        foreach (var f in eventFiles)
        {
            if (!File.Exists(f)) continue;
            try
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                while (sr.ReadLine() is { } line)
                {
                    if (!line.Contains("\"kind\":\"battle\"", StringComparison.Ordinal) || !areas.Any(a => line.Contains($"\"area\":\"{a}\"", StringComparison.Ordinal))) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        if (doc.RootElement.TryGetProperty("text", out var t) && t.GetString() is { } text) list.Add(text);
                    }
                    catch (JsonException) { }
                }
            }
            catch (IOException) { }
        }
        return list;
    }

    // ---- the failure loop: when it runs, what is cached ---------------------------------------------------------------------------------------------------------

    /// <summary>Real defeats in a row that start the loop (Faction Wars holds a stage after two).</summary>
    public const int LossesToLoop = 2;

    /// <summary>The loop's budget: 3 rounds, 2,400 simulated runs, 240 s (Core's default is 900 s / 6,000 runs, too long for a bot turn).</summary>
    public static LoopBudget LoopBudgetForBot { get; } = new(MaxRounds: 3, MaxSimulatedRuns: 2400, MaxSeconds: 240);

    /// <summary>The loop runs when real battles keep failing, or the forecast of the plan to be worn is not above the area's play threshold.</summary>
    public static (bool Run, string Why) LoopWanted(int realLosses, double? forecast, double threshold)
    {
        if (realLosses >= LossesToLoop) return (true, $"{realLosses} real defeats in a row on this stage");
        if (forecast is { } f && f <= threshold) return (true, $"forecast {f:P0} is not above the play threshold {threshold:P0}");
        return (false, "no failure to explain");
    }

    /// <summary>One loop outcome kept for the day, per stage: the variant to build (null: the plan in hand stays) and what was diagnosed.</summary>
    public sealed record LoopEntry(string Key, string Day, string? Variant, double? WinRate, string Cause, string Stopped);

    public static string LoopPath(string outputDir, int stageId) => Path.Combine(outputDir, "cache", $"gear-loop-{stageId}.json");

    /// <summary>The key of a loop result: the team and its gear as the simulation sees it (the roster changes: the loop is worth running again) and the day.</summary>
    public static string LoopKey(string gearKey, IReadOnlyList<int> team, string day) => $"{string.Join(",", team.Order())}|{gearKey}|{day}";

    public static LoopEntry? LoadLoop(string outputDir, int stageId, string key)
    {
        try
        {
            if (File.Exists(LoopPath(outputDir, stageId)) && JsonSerializer.Deserialize<LoopEntry>(File.ReadAllText(LoopPath(outputDir, stageId))) is { } e && e.Key == key) return e;
        }
        catch (Exception e) when (e is IOException or JsonException) { }
        return null;
    }

    public static void SaveLoop(string outputDir, int stageId, LoopEntry entry)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(outputDir, "cache"));
            File.WriteAllText(LoopPath(outputDir, stageId), JsonSerializer.Serialize(entry));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The loop's result is used only when separated from every other candidate (phase 5 confidence) and not the plan already in hand.</summary>
    public static bool UseLoopResult(Prepare.BestPlan loopBest, string inHandVariant) => loopBest.Separated == true && loopBest.Variant != inHandVariant && loopBest.Variant != GearVariants.Current;

    // ---- stage choice for a farming row -------------------------------------------------------------------------------------------------------------------------

    public sealed record FarmStage(int Number, int StageId, string Why, List<string> Table, int? CoreNumber);

    /// <summary>A row the economics may choose the stage of: a dungeon row with no stage of its own, not a push, not food, one named place (not a "whichever is open" group, not keys).</summary>
    public static bool ChoosesItsStage(EnergyTarget t) =>
        t is { Area: "Dungeon", Progress: false, Food: false, Stage: null, Enabled: true } && EnergyPlaces.Group(t.Region) is null && !t.Region.Contains("DoubleAscend", StringComparison.Ordinal);

    /// <summary>
    /// The stage a farming row plays by the stage economics (raid-extractor phase 7, <see cref="StageEconomy"/>): every beaten stage of the row's difficulty with its real
    /// record (victories, defeats from the export), its energy price and the bot's timed fights; the stages at or above the policy's farming minimum win rate are eligible
    /// and the highest of them is played (Core's assumption while rewards per stage are unknown: a stage's reward per run does not fall with the stage). The table
    /// shows energy per success, successes per hour and the time source for every stage, so the cost of the choice is in the log. The policy's minimum (Dragon etc. 90%)
    /// replaces the older "80% over 3 fights" rule, so the stage is never above what <see cref="EnergyPlanner.HighestReliable"/> would play. Null: nothing eligible (the planner's
    /// own rule stays) or the row does not choose.
    /// </summary>
    public static FarmStage? ChooseFarmStage(EnergyTarget t, EnergyWorld w, ContentPolicy policy, IReadOnlyList<BotFight>? fights)
    {
        if (!ChoosesItsStage(t)) return null;
        var results = w.Progress.FirstOrDefault(a => a.Area == t.Area)?.Regions.FirstOrDefault(r => r.Region == t.Region)?.Difficulties
            .FirstOrDefault(d => EnergyPlaces.SameDifficulty(t.Difficulty, d.Difficulty))?.Results.Where(r => r.Passed).OrderBy(r => r.Number).ToList();
        if (results is not { Count: > 0 }) return null;
        var core = EnergyPlanner.HighestReliable(t, w.Progress);
        var evidence = new List<StageEfficiency>();
        foreach (var r in results)
        {
            var cost = w.Costs.FirstOrDefault(c => c.StageId == r.StageId);
            var fightsHere = r.Victories + r.Defeats;
            var label = cost is null ? $"stage {r.Number}" : StageLadders.Label(cost);
            var ev = new StageEvidence(r.StageId, label, fightsHere == 0 ? 1 : (double)r.Victories / fightsHere, Math.Max(1, fightsHere), cost?.Price.GetValueOrDefault("Energy") ?? 0)
            { Note = fightsHere == 0 ? "beaten once, no record of fights" : $"{r.Victories} wins and {r.Defeats} defeats on record" };
            if (fights is { Count: > 0 } && cost is not null && BotFight.Summarise(fights, label, StageLadders.Matcher(cost)) is { WinSeconds: not null } m)
                ev = ev with { WinSeconds = m.WinSeconds, LossSeconds = m.LossSeconds, Source = DurationSource.Measured, WinSecondsSamples = m.WinSamples, Note = ev.Note + $"; {m.Wins} wins and {m.Losses} losses timed by the bot" };
            evidence.Add(new StageEfficiency(ev));
        }
        var ranked = StageEconomy.Rank(evidence, FarmingObjective.EnergyPerSuccess, policy);
        var eligible = ranked.Where(x => x.Eligible).Select(x => x.Option).ToList();
        var table = ranked.OrderByDescending(x => results.First(r => r.StageId == x.Option.Evidence.StageId).Number).Take(6)
            .Select(x => $"{x.Option.Describe()} [{(x.Eligible ? "eligible" : "below the minimum")}]").ToList();
        if (eligible.Count == 0) return null;
        var top = eligible.MaxBy(o => results.First(r => r.StageId == o.Evidence.StageId).Number)!;
        var number = results.First(r => r.StageId == top.Evidence.StageId).Number;
        var cheapest = eligible.OrderBy(o => o.EnergyPerSuccess ?? double.PositiveInfinity).First();
        var why = $"stage {number}: the highest stage at or above the {policy.MinWinRate:P0} farming minimum ({top.P:P0}); rewards per stage are unknown, so a stage's reward per run is assumed not to fall with the stage"
            + (cheapest.Evidence.StageId == top.Evidence.StageId ? "; it is also the cheapest per success" : $"; the cheapest per success is {cheapest.Evidence.Label} ({cheapest.EnergyPerSuccess:0.#} energy)")
            + (core is { } c && c != number ? $"; the older 80% rule would have played stage {c}" : "");
        return new FarmStage(number, top.Evidence.StageId, why, table, core);
    }

    public static string Day(DateTime now) => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
