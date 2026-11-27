using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 24 (docs/resource-check-2026-11-26.md): energy no row wants is farmed instead of piling over its cap.</summary>
public class BotRound24Tests
{
    private static EnergyTarget Climb(string id = "brutal-push") => new()
    {
        Id = id, Area = "Story", Region = "Region12", Difficulty = "Brutal", Stage = 3, Progress = true, Food = true, Team = [1],
        LossWaitHours = 24, RetryPowerPercent = 10, RunsPerDay = null,
    };

    private static EnergyTarget Keep(string id) => new() { Id = id, Area = "Dungeon", Region = "ArcaneKeep", Difficulty = "Normal", Stage = 11 };

    [Fact]
    public void An_account_with_only_a_finished_climb_farms_it_when_energy_is_over_its_cap()
    {
        var row = EnergyActivity.SurplusFarmRow([Keep("keep-arcane"), Climb()], energy: 381, cap: 130, campaignWinsAsked: false);
        Assert.NotNull(row);
        Assert.Equal("brutal-push-surplus", row!.Id);
        Assert.False(row.Progress);
        Assert.Null(row.RunsPerDay);
        Assert.Null(row.LossWaitHours);
        Assert.False(row.Food);   // 28 Nov: a food copy stops again when the food runs out
        Assert.Equal(new[] { 1 }, row.Team);
        Assert.Equal(("Region12", "Brutal", 3), (row.Region, row.Difficulty, row.Stage ?? 0));
    }

    [Fact]
    public void Below_the_cap_nothing_is_added()
        => Assert.Null(EnergyActivity.SurplusFarmRow([Climb()], energy: 120, cap: 130, campaignWinsAsked: false));

    [Fact]
    public void A_quest_for_campaign_wins_adds_the_farm_below_the_cap()
        => Assert.NotNull(EnergyActivity.SurplusFarmRow([Climb()], energy: 40, cap: 130, campaignWinsAsked: true));

    [Fact]
    public void An_account_that_already_farms_gets_nothing_extra()
    {
        var farm = Climb("farm-12-3") with { Progress = false, Food = false };
        Assert.Null(EnergyActivity.SurplusFarmRow([Climb(), farm], energy: 400, cap: 130, campaignWinsAsked: true));
    }

    [Fact]
    public void A_food_farm_out_of_food_does_not_keep_the_surplus_farm_away()
    {
        // 165001576, 28 Nov: the only unlimited row was the food farm; out of food, 547 of 130 Energy and "every row is done for today".
        var food = Climb("farm-11-7") with { Progress = false };
        var row = EnergyActivity.SurplusFarmRow([food], energy: 547, cap: 130, campaignWinsAsked: false);
        Assert.NotNull(row);
        Assert.False(row!.Food);
        Assert.Equal("farm-11-7-surplus", row.Id);
    }

    [Fact]
    public void A_farm_with_a_runs_limit_does_not_count_as_a_farm()
    {
        var limited = Climb("aa0b8fff") with { Progress = false, RunsPerDay = 7 };
        Assert.NotNull(EnergyActivity.SurplusFarmRow([limited], energy: 200, cap: 130, campaignWinsAsked: false));
    }

    [Fact]
    public void A_switched_off_or_missing_campaign_row_gives_nothing()
    {
        Assert.Null(EnergyActivity.SurplusFarmRow([Climb() with { Enabled = false }], energy: 400, cap: 130, campaignWinsAsked: true));
        Assert.Null(EnergyActivity.SurplusFarmRow([Keep("a")], energy: 400, cap: 130, campaignWinsAsked: true));
        Assert.Null(EnergyActivity.SurplusFarmRow([], energy: 400, cap: 130, campaignWinsAsked: true));
    }
}
