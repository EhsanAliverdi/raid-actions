using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor;
using RaidExtractor.Autoplay;
using Xunit;

namespace RaidActions.Tests;

/// <summary>Ehsan 2026-11-29: too much energy is burnt on one chosen row (the 12-3 Brutal food farm on every account).</summary>
public sealed class EnergyOverflowTests
{
    private static EnergyTarget Row(string id, bool food = false, bool progress = false) =>
        new() { Id = id, Area = "Story", Region = "Region12", Difficulty = "Brutal", Stage = 3, Food = food, Progress = progress };

    [Fact]
    public void The_named_row_burns_else_the_first_food_farm_else_the_first_farm()
    {
        var rows = new List<EnergyTarget> { Row("push", progress: true), Row("keep"), Row("food", food: true) };
        Assert.Equal("keep", EnergyActivity.OverflowRow(new EnergyPlaySettings { Targets = rows, Overflow = new() { RowId = "keep" } })!.Id);
        Assert.Equal("food", EnergyActivity.OverflowRow(new EnergyPlaySettings { Targets = rows })!.Id);
        Assert.Equal("keep", EnergyActivity.OverflowRow(new EnergyPlaySettings { Targets = [Row("push", progress: true), Row("keep")] })!.Id);
        Assert.Null(EnergyActivity.OverflowRow(new EnergyPlaySettings { Targets = [Row("push", progress: true)] }));
    }

    [Fact]
    public void The_defaults_are_off_twice_the_cap_down_to_the_cap()
    {
        var o = new EnergyOverflowSettings();
        Assert.False(o.Enabled);
        Assert.Equal(200, o.TriggerPercent);
        Assert.Equal(100, o.TargetPercent);
        Assert.Equal(15, o.ExtraMinutes);
    }
}

public sealed class EnergyOverflowOrderTests
{
    [Fact]
    public void The_copy_without_food_ranks_after_the_food_farm()
    {
        var food = new EnergyTarget { Id = "farm-12-3", Area = "Story", Region = "Region12", Difficulty = "Brutal", Stage = 3, Food = true };
        var copy = food with { Id = "farm-12-3-overflow-surplus", Food = false };
        Assert.True(EnergyPlanOrder.Rank(food) < EnergyPlanOrder.Rank(copy));
    }
}

public sealed class FeatureLevelTests
{
    [Theory]
    [InlineData("live-arena", 49, true)]
    [InlineData("live-arena", 50, false)]
    [InlineData("tag-arena", 34, true)]
    [InlineData("cursed-city", 52, false)]
    [InlineData("energy", 1, false)]
    public void An_area_below_its_unlock_level_is_not_tried(string area, int level, bool closed) =>
        Assert.Equal(closed, FeatureLevels.NotYet(area, level) is not null);

    [Fact]
    public void An_unknown_account_level_closes_nothing() => Assert.Null(FeatureLevels.NotYet("live-arena", null));
}

public sealed class EnergyOverflowKeysFirstTests
{
    // Ehsan 2026-12-10: "energy consumption should be smart": the burn played the food farm alone, down to 40% of the cap, and left too little energy
    // for the Iron Twins keys (18 energy a run besides the key). Rows with their own keys and quest rows go before the burn.
    [Fact]
    public async Task The_overflow_burn_plays_the_iron_twins_keys_before_the_farm()
    {
        var start = new DateTime(2026, 11, 25, 3, 40, 0, DateTimeKind.Utc);   // Wednesday: the Magic fortress is open
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Energy = new EnergyPlaySettings
                {
                    Enabled = true,
                    Overflow = new() { Enabled = true, TriggerPercent = 200, TargetPercent = 40, RowId = "farm" },
                    Targets =
                    [
                        new EnergyTarget { Id = "farm", Area = "Story", Region = "Region12", Difficulty = "Brutal", Stage = 3 },
                        new EnergyTarget { Id = "ironany", Area = "Dungeon", Region = EnergyPlaces.AnyIronTwins, Difficulty = "Normal", Stage = 5, RunsPerDay = 1 },
                    ],
                },
            },
        };
        var game = new FakeEnergyGame(() => host.UtcNow) { FortressKeys = 6, Energy = 300 };
        game.Costs =
        [
            .. new[] { "Void", "Spirit", "Magic", "Force" }.SelectMany((a, i) => Enumerable.Range(1, 15).Select(n =>
                new StageCostOut(2_110_000 + i * 10_000 + n, "Dungeon", $"{a}DoubleAscendDungeon", $"Iron Twins ({a})", "None", n, new() { ["Energy"] = 12 + n / 2 }))),
            new StageCostOut(1_012_003, "Story", "Region12", "Brimstone Path", "Brutal", 3, new() { ["Energy"] = 8 }),
        ];
        var engine = new AutoplayEngine([new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow) { Energy = 300 }, host, false);
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        var battles = host.Events.Where(e => e.Kind == "battle").ToList();
        Assert.NotEmpty(battles);
        Assert.Contains("Iron Twins (Magic)", battles[0].Text, StringComparison.Ordinal);
    }
}

public sealed class EnergyOverflowAllToFoodTests
{
    // 10 Dec 15:24, Eli1990 ("all energy to food"): the burn's quest rows sent it to a dungeon stage it could not play. With that rule the burn plays the food farm only.
    [Fact]
    public async Task With_all_energy_to_food_the_burn_takes_no_quest_row()
    {
        var start = new DateTime(2026, 11, 25, 3, 40, 0, DateTimeKind.Utc);
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Rules = new BotRules { AllEnergyToFood = true },
                Quests = new QuestSettings { Enabled = true },
                Energy = new EnergyPlaySettings
                {
                    Enabled = true,
                    Overflow = new() { Enabled = true, TriggerPercent = 200, TargetPercent = 40, RowId = "farm" },
                    Targets = [new EnergyTarget { Id = "farm", Area = "Story", Region = "Region12", Difficulty = "Brutal", Stage = 3 }],
                },
            },
        };
        var game = new FakeEnergyGame(() => host.UtcNow) { Energy = 300 };
        game.Costs = [new StageCostOut(1_012_003, "Story", "Region12", "Brimstone Path", "Brutal", 3, new() { ["Energy"] = 8 })];
        var engine = new AutoplayEngine([new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow) { Energy = 300 }, host, false)
            { StartNeeds = [new QuestNeed(QuestNeedKind.DungeonBoss, 5, "Beat a Dungeon Boss 5 times", "Advanced", true)] };
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        var battles = host.Events.Where(e => e.Kind == "battle").ToList();
        Assert.NotEmpty(battles);
        Assert.All(battles, b => Assert.DoesNotContain("quest-", b.Text, StringComparison.Ordinal));
        Assert.All(battles, b => Assert.DoesNotContain("Shogun", b.Text, StringComparison.Ordinal));
    }
}
