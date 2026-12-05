using System.Diagnostics;
using System.Text;
using RaidActions.App.Play;
using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Battle;

namespace RaidActions.Tests;

/// <summary>
/// The wired gear-up on pinned real snapshots (read only; skipped when RAID_EXTRACTOR_ROOT does not name a raid-extractor folder holding the 2026-12-04 history snapshots and game data).
/// The loop's cache and the stage cache are written to a temporary output folder, never to the account's. RAID_WIRING_OUT names a folder for the timing report.
/// </summary>
[Trait("Category", "Slow")]
public sealed class GearUpOptimiserTests
{
    private static readonly Dictionary<long, string> Pinned = new() { [165742678] = "20261204-072549", [165001576] = "20261204-072813" };

    private static (SavedExport Data, GameDataLookup Gd, string Output, string Temp)? Load(long account)
    {
        var root = Environment.GetEnvironmentVariable("RAID_EXTRACTOR_ROOT");
        if (string.IsNullOrEmpty(root)) return null;
        var output = Path.Combine(root, "output");
        var path = Path.Combine(OutputLayout.AccountDir(output, account), "history", Pinned[account] + ".json.gz");
        if (!File.Exists(path) || !Directory.Exists(Path.Combine(output, "gamedata"))) return null;
        var gd = GameDataLookup.Load(output);
        if (!gd.IsLoaded || gd.StatRules is null) return null;
        var temp = Path.Combine(Path.GetTempPath(), "rawire-" + Guid.NewGuid().ToString("N"));
        CopyDir(Path.Combine(output, "gamedata"), Path.Combine(temp, "gamedata"));
        return (History.Load(path), gd, output, temp);
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private static void Report(string text)
    {
        if (Environment.GetEnvironmentVariable("RAID_WIRING_OUT") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "gearup-timing.txt"), text + Environment.NewLine);
        }
    }

    private static void Measure(long account, string label, int stageId, List<int>? team, bool useBotLocks, string area, string? region, int? losses = null)
    {
        if (Load(account) is not var (data, gd, output, temp)) { Assert.Skip("needs RAID_EXTRACTOR_ROOT with the pinned snapshots and game data"); return; }
        try
        {
            var ratings = ChampionRatings.Load(RepoLocator.FindRoot());
            team ??= data.Teams!.Presets["2065"].Where(i => i != 0).ToList();
            var locks = useBotLocks ? Prepare.LocksFor(data, LockStore.Empty) : Locks.None;
            var sw = Stopwatch.StartNew();
            var plain = Prepare.Make(data, gd, ratings, team, label, locks: locks);
            var before = sw.Elapsed.TotalSeconds;
            var lines = new List<string>();
            sw.Restart();
            var target = new GearTarget(area, region, "Normal", stageId, LossLabel: "Test stage 1", LossArea: area);
            var chosen = GearUpOptimiser.Make(RepoLocator.FindRoot() ?? "", temp, lines.Add, (_, _) => losses ?? 0, data, gd, ratings, locks, team, label, label, target);
            var after = sw.Elapsed.TotalSeconds;
            sw.Restart();
            var again = GearUpOptimiser.Make(RepoLocator.FindRoot() ?? "", temp, lines.Add, (_, _) => losses ?? 0, data, gd, ratings, locks, team, label, label, target);
            var second = sw.Elapsed.TotalSeconds;
            var sb = new StringBuilder();
            sb.AppendLine($"== {label} (stage {stageId}, {(useBotLocks ? "bot locks" : "no locks")})");
            sb.AppendLine($"before (Prepare.Make, role variant): {before:0.0} s, {plain.Members.Sum(m => m.Moves.Count)} pieces");
            sb.AppendLine($"after (policy + simulated variants + current gear + loop when due): {after:0.0} s, {chosen.Plan.Members.Sum(m => m.Moves.Count)} pieces, variant {chosen.Variant}; again in the same process: {second:0.0} s");
            sb.AppendLine(chosen.Line);
            foreach (var l in lines) sb.AppendLine("  log: " + l);
            Report(sb.ToString());
            Assert.Contains("content policy", chosen.Line);
            Assert.NotNull(chosen.Plan);
            // The locks always win: a locked champion's gear is not touched by any plan.
            if (useBotLocks)
                foreach (var m in chosen.Plan.Members.Where(m => locks.IsFrozen(m.ChampionId))) Assert.Empty(m.Moves);
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }


    [Fact]
    public void Team_search_with_and_without_the_policy_takes_this_long()
    {
        if (Load(165001576) is not var (data, gd, output, temp)) { Assert.Skip("needs RAID_EXTRACTOR_ROOT with the pinned snapshots and game data"); return; }
        try
        {
            var ratings = ChampionRatings.Load(RepoLocator.FindRoot());
            var locks = Prepare.LocksFor(data, LockStore.Empty);
            var pol = OptimizerWiring.Policy(RepoLocator.FindRoot(), "energy", "DragonsLair");
            var cleared = OptimizerWiring.Cleared(data, 2069013);
            var sb = new StringBuilder("== team search, Dragon's Lair 13 (KaelStormVex), pool = the saved dungeon team plus the strongest, budget 60 s as in the bot\n");
            foreach (var withPolicy in new[] { false, true })
            {
                var clock = Stopwatch.StartNew();
                bool Allowed(IReadOnlyList<int> _) => clock.Elapsed.TotalSeconds < 60;
                var result = StageTeam.Find(data, gd, temp, 2069013, new StageTeam.Options(Runs: 200, GearUp: true, Ratings: ratings, Locks: locks, Confirm: 4, GearConfirm: 2, Allowed: Allowed,
                    Policy: withPolicy ? pol : null, Cleared: withPolicy ? cleared : null, GearCache: false));
                sb.AppendLine($"{(withPolicy ? "with policy and families" : "legacy (no policy)")}: {clock.Elapsed.TotalSeconds:0.0} s, {result.Simulated} team simulations, best {result.Best?.WinRate:P0} {string.Join("+", result.Best?.Names ?? [])}");
            }
            Report(sb.ToString());
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }
    [Fact]
    public void Faction_wars_crypt_gear_up_with_policy_and_simulated_variants()
        => Measure(165742678, "FW Undead crypt (Eli1990)", 5109007, [1, 6, 61, 66, 71], false, "faction-wars", null);

    [Fact]
    public void Dragon_farming_gear_up_with_the_bots_locks()
        => Measure(165001576, "Dragon's Lair 13 (KaelStormVex)", 2069013, null, true, "energy", "DragonsLair");

    [Fact]
    public void A_failing_stage_runs_the_loop_once_and_the_second_call_reuses_it()
        => Measure(165742678, "FW Undead crypt with two real defeats (Eli1990)", 5109007, [1, 6, 61, 66, 71], false, "faction-wars", null, losses: 2);
}
