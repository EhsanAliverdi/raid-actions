using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.Tests;

/// <summary>The gear optimiser (raid-extractor plan/gear-optimiser.md) behind the bot: policy per area, mode, the failure loop's trigger and cache, real losses, the stage economics.</summary>
public class OptimizerWiringTests
{
    // ---- 1. the content policy per gear-up ----------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("faction-wars", null, "factionwars")]
    [InlineData("cursed-city", null, "cursedcity")]
    [InlineData("clan-boss", null, "clanboss")]
    [InlineData("hydra", null, "hydra")]
    [InlineData("chimera", null, "hydra")]
    [InlineData("doom-tower", null, "doomtower")]
    [InlineData("classic-arena", null, "arena")]
    [InlineData("energy", "DragonsLair", "dragon")]
    [InlineData("energy", "IceGolemCave", "icegolem")]
    [InlineData("energy", "FireGolemCave", "fireknight")]
    [InlineData("energy", "SpiderCave", "spider")]
    [InlineData("energy", "ArtifactAscendDungeon", "sanddevil")]
    [InlineData("energy", "AccessoryAscendDungeon", "shogun")]
    [InlineData("energy", "VoidDoubleAscendDungeon", "irontwins")]
    [InlineData("energy", "AnyIronTwins", "irontwins")]
    [InlineData("energy", "ArcaneKeep", "dragon")]
    [InlineData("energy", "AnyAffinityKeep", "dragon")]
    [InlineData("energy", "MinotaurCave", "dragon")]
    [InlineData("energy", "Region12", "campaign")]
    [InlineData("Story", null, "campaign")]
    [InlineData("something-new", null, "default")]
    public void Every_area_the_bot_gears_for_maps_to_a_policy_the_core_defines(string area, string? region, string id)
    {
        Assert.Equal(id, OptimizerWiring.PolicyId(area, region));
        Assert.True(id == "default" || ContentPolicies.Defaults.ContainsKey(id), $"{id} is not a Core policy");
        Assert.Equal(id, OptimizerWiring.Policy(null, area, region).Id == "default" ? "default" : OptimizerWiring.Policy(null, area, region).Id);
    }

    [Fact]
    public void The_scarab_king_has_its_own_policy_and_the_clan_boss_is_not_a_dragon()
    {
        Assert.Equal("dt-scarabking", OptimizerWiring.PolicyId("doom-tower", boss: "dt-scarabking"));
        Assert.Equal("doomtower", OptimizerWiring.PolicyId("doom-tower", boss: "dt-griffin"));
        // Core's IdFor reads the teams file's content areas, where the Clan Boss is "demonlord": that name would give Dragon.
        Assert.Equal("dragon", ContentPolicies.IdFor("demonlord"));
        Assert.Equal("clanboss", OptimizerWiring.PolicyId("clan-boss"));
    }

    [Fact]
    public void The_policy_weights_are_ehsans_table()
    {
        var fw = OptimizerWiring.Policy(null, "faction-wars");
        Assert.Equal(1.4, fw.Sustain);
        Assert.Equal(1.4, fw.Control);
        Assert.Equal(1.0, fw.Damage);
        var campaign = OptimizerWiring.Policy(null, "energy", "Region12");
        Assert.Equal(1.4, campaign.Damage);
        Assert.Equal(0.7, campaign.Protection);
    }

    [Fact]
    public void A_config_file_overrides_a_policy_field()
    {
        var root = Path.Combine(Path.GetTempPath(), "rawire-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "config"));
        try
        {
            File.WriteAllText(Path.Combine(root, "config", "content-policies.json"), "{ \"dragon\": { \"minWinRate\": 0.75 } }");
            Assert.Equal(0.75, OptimizerWiring.Policy(root, "energy", "DragonsLair").MinWinRate);
            Assert.Equal(0.9, OptimizerWiring.Policy(root, "energy", "SpiderCave").MinWinRate);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_beaten_stage_farms_and_a_new_one_is_progression()
    {
        var pol = OptimizerWiring.Policy(null, "energy", "DragonsLair");
        var (beaten, _) = ModeChooser.Choose(pol, true, 0.97, 1.0);
        var (fresh, _) = ModeChooser.Choose(pol, false, null, null);
        Assert.Equal(ContentMode.Farming, beaten);
        Assert.Equal(ContentMode.Progression, fresh);
        Assert.Contains("mode farming", OptimizerWiring.PolicyLine(pol, beaten, "reliable", true));
        Assert.Contains("stage new", OptimizerWiring.PolicyLine(pol, fresh, null, false));
    }

    // ---- 2. the failure loop -----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_loop_runs_after_two_real_defeats_or_a_low_forecast_and_not_otherwise()
    {
        Assert.True(OptimizerWiring.LoopWanted(2, 0.9, 0.5).Run);
        Assert.True(OptimizerWiring.LoopWanted(0, 0.45, 0.5).Run);
        Assert.True(OptimizerWiring.LoopWanted(0, 0.5, 0.5).Run);       // not above the threshold
        Assert.False(OptimizerWiring.LoopWanted(1, 0.8, 0.5).Run);
        Assert.False(OptimizerWiring.LoopWanted(0, null, 0.5).Run);
    }

    [Fact]
    public void Real_defeats_are_counted_back_until_the_first_win()
    {
        string[] fw =
        [
            "Victory vs Demonspawn stage 3 (x1), keys 17 -> 16. 120 s, normal run [team 1,2]",
            "Defeat vs Demonspawn stage 3 (x1), keys 16 -> 15. 134 s, normal run [team 1,2]",
            "Defeat vs Undead Hordes stage 3 (x1), keys 15 -> 14. 90 s, normal run [team 1,2]",
            "Defeat vs Demonspawn stage 3 (x1), keys 14 -> 13. 134 s, normal run [team 1,2]",
        ];
        Assert.Equal(2, OptimizerWiring.RealLosses(fw, "Demonspawn stage 3"));
        Assert.Equal(1, OptimizerWiring.RealLosses(fw, "Undead Hordes stage 3"));
        Assert.Equal(0, OptimizerWiring.RealLosses(fw, "Demonspawn stage 4"));
        string[] energy =
        [
            "Defeat Dragon's Lair Normal stage 11: 16 Energy [row a]. 200 s",
            "Victory Dragon's Lair Normal stage 11 (Super Raid x2): 32 Energy [row a]. 400 s",
            "Defeat Dragon's Lair Normal stage 11: 16 Energy [row a]. 210 s",
        ];
        Assert.Equal(1, OptimizerWiring.RealLosses(energy, "Dragon's Lair Normal stage 11"));
    }

    [Fact]
    public void The_loop_result_is_kept_for_the_day_and_the_same_gear()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rawire-" + Guid.NewGuid().ToString("N"));
        try
        {
            var key = OptimizerWiring.LoopKey("gear-abc", [3, 1, 2], "2026-12-05");
            Assert.Equal("1,2,3|gear-abc|2026-12-05", key);
            Assert.Null(OptimizerWiring.LoadLoop(dir, 5109007, key));
            OptimizerWiring.SaveLoop(dir, 5109007, new OptimizerWiring.LoopEntry(key, "2026-12-05", "sets+control", 0.64, "poor crowd control", "converged"));
            Assert.Equal("sets+control", OptimizerWiring.LoadLoop(dir, 5109007, key)!.Variant);
            Assert.Null(OptimizerWiring.LoadLoop(dir, 5109007, OptimizerWiring.LoopKey("gear-xyz", [3, 1, 2], "2026-12-05")));   // the gear changed
            Assert.Null(OptimizerWiring.LoadLoop(dir, 5109007, OptimizerWiring.LoopKey("gear-abc", [3, 1, 2], "2026-12-06")));   // a new day
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_loop_budget_is_a_few_minutes()
    {
        Assert.InRange(OptimizerWiring.LoopBudgetForBot.MaxSeconds, 120, 300);
        Assert.InRange(OptimizerWiring.LoopBudgetForBot.MaxRounds, 1, 3);
    }

    // ---- 3. the stage of a farming row -------------------------------------------------------------------------------------------------------------------------

    private static EnergyWorld DragonWorld(Func<int, (int Wins, int Defeats)> record, int top = 25)
    {
        var results = Enumerable.Range(1, top).Select(n => new StageResultOut(5_206_000 + n, n, true, 3, record(n).Wins, record(n).Defeats)).ToList();
        var progress = new List<AreaProgressOut> { new("Dungeon", "Dungeons", [new("DragonsLair", "Dragon's Lair", [new("None", 25, top, 75, top, null, results)])]) };
        var costs = Enumerable.Range(1, 25).Select(n => new StageCostOut(5_206_000 + n, "Dungeon", "DragonsLair", "Dragon's Lair", "None", n, new() { ["Energy"] = 8 + n })).ToList();
        return new EnergyWorld(new Dictionary<string, double> { ["Energy"] = 100 }, costs, progress, new Dictionary<string, int>());
    }

    private static EnergyTarget DragonRow(int? stage = null) => new() { Id = "dragon", Area = "Dungeon", Region = "DragonsLair", Difficulty = "Normal", Stage = stage };

    [Fact]
    public void The_economics_play_the_highest_stage_at_the_policy_minimum_and_step_down_where_the_record_is_below_it()
    {
        var w = DragonWorld(n => n == 25 ? (5, 1) : n == 24 ? (9, 0) : (5, 0));      // 25: 83%, the older rule's 80% accepts it; the policy's 90% does not
        var pol = OptimizerWiring.Policy(null, "energy", "DragonsLair");
        var pick = OptimizerWiring.ChooseFarmStage(DragonRow(), w, pol, null)!;
        Assert.Equal(24, pick.Number);
        Assert.Equal(25, pick.CoreNumber);
        Assert.Contains("older 80% rule would have played stage 25", pick.Why);
        Assert.Contains(pick.Table, l => l.Contains("below the minimum", StringComparison.Ordinal));
        Assert.Contains("energy per success", pick.Table[0]);
    }

    [Fact]
    public void A_stage_the_player_chose_a_push_row_food_and_a_group_are_left_alone()
    {
        var w = DragonWorld(_ => (5, 0));
        var pol = OptimizerWiring.Policy(null, "energy", "DragonsLair");
        Assert.Null(OptimizerWiring.ChooseFarmStage(DragonRow(stage: 20), w, pol, null));
        Assert.Null(OptimizerWiring.ChooseFarmStage(DragonRow() with { Progress = true }, w, pol, null));
        Assert.Null(OptimizerWiring.ChooseFarmStage(DragonRow() with { Food = true }, w, pol, null));
        Assert.Null(OptimizerWiring.ChooseFarmStage(DragonRow() with { Region = EnergyPlaces.AnyKeep }, w, pol, null));
        Assert.Null(OptimizerWiring.ChooseFarmStage(DragonRow() with { Enabled = false }, w, pol, null));
    }

    [Fact]
    public void Nothing_reliable_leaves_the_planner_s_own_rule()
    {
        var w = DragonWorld(_ => (1, 3), top: 3);
        Assert.Null(OptimizerWiring.ChooseFarmStage(DragonRow(), w, OptimizerWiring.Policy(null, "energy", "DragonsLair"), null));
    }

    [Fact]
    public void The_bot_s_timed_fights_give_measured_durations_in_the_table()
    {
        var w = DragonWorld(_ => (5, 0));
        var fights = new List<BotFight> { new("Dragon's Lair Normal stage 25", true, 33, 210, 1), new("Dragon's Lair Normal stage 25", true, 33, 190, 1) };
        var pick = OptimizerWiring.ChooseFarmStage(DragonRow(), w, OptimizerWiring.Policy(null, "energy", "DragonsLair"), fights)!;
        Assert.Equal(25, pick.Number);
        Assert.Contains("successes per hour", pick.Table[0]);
    }

    [Fact]
    public void A_policy_with_a_lower_minimum_from_the_config_plays_the_higher_stage()
    {
        var w = DragonWorld(n => n == 25 ? (5, 1) : (5, 0));
        var pol = OptimizerWiring.Policy(null, "energy", "DragonsLair") with { MinWinRate = 0.8 };
        Assert.Equal(25, OptimizerWiring.ChooseFarmStage(DragonRow(), w, pol, null)!.Number);
    }

    private static readonly DateTime Start = new(2026, 12, 5, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_energy_activity_plays_the_economics_stage_and_tells_why_once()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, Energy = new EnergyPlaySettings { Enabled = true, Targets = [DragonRow()] }, Rules = new BotRules { SmartSuperRaid = false } } };
        var game = new FakeEnergyGame(() => host.UtcNow) { Energy = 100, DragonNormal = [.. Enumerable.Range(1, 25).Select(n => new StageResultOut(5_206_000 + n, n, true, 3, 5, n == 25 ? 1 : 0))] };
        var engine = new AutoplayEngine([new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Contains(game.Calls, c => c.StartsWith("run Normal 24", StringComparison.Ordinal));
        Assert.Single(host.Events, e => e.Kind == "farm" && e.Text.Contains("stage economics pick", StringComparison.Ordinal));
        Assert.Contains(host.Events, e => e.Text.Contains("older 80% rule would have played stage 25", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_row_with_its_own_stage_is_not_overridden_by_the_economics()
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, Energy = new EnergyPlaySettings { Enabled = true, Targets = [DragonRow(stage: 19)] }, Rules = new BotRules { SmartSuperRaid = false } } };
        var game = new FakeEnergyGame(() => host.UtcNow) { Energy = 100 };
        var engine = new AutoplayEngine([new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Contains(game.Calls, c => c.StartsWith("run Normal 19", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Events, e => e.Text.Contains("stage economics pick", StringComparison.Ordinal));
    }
}
