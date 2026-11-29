using RaidActions.Autoplay;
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
