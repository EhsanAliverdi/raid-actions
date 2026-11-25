using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;
using RaidExtractor;

namespace RaidActions.Tests;

/// <summary>Bot round 13 (2026-11-25): the Iron Twins' open days come from the game's data, so a shut fortress is never opened.</summary>
public class BotRound13Tests
{
    [Theory]
    [InlineData("VoidDoubleAscendDungeon", DayOfWeek.Sunday, true)]
    [InlineData("VoidDoubleAscendDungeon", DayOfWeek.Wednesday, false)]
    [InlineData("SpiritDoubleAscendDungeon", DayOfWeek.Monday, true)]
    [InlineData("SpiritDoubleAscendDungeon", DayOfWeek.Thursday, true)]
    [InlineData("SpiritDoubleAscendDungeon", DayOfWeek.Wednesday, false)]
    [InlineData("MagicDoubleAscendDungeon", DayOfWeek.Wednesday, true)]
    [InlineData("MagicDoubleAscendDungeon", DayOfWeek.Saturday, true)]
    [InlineData("ForceDoubleAscendDungeon", DayOfWeek.Tuesday, true)]
    [InlineData("ForceDoubleAscendDungeon", DayOfWeek.Friday, true)]
    [InlineData("ForceDoubleAscendDungeon", DayOfWeek.Sunday, false)]
    public void The_game_data_says_which_fortress_is_open_on_a_weekday(string region, DayOfWeek day, bool open) =>
        Assert.Equal(open, DungeonOpenDays.IsOpen(region, day));

    [Fact]
    public void Regions_without_open_days_in_the_table_are_unknown()
    {
        Assert.Null(DungeonOpenDays.IsOpen("DragonsLair", DayOfWeek.Monday));
        Assert.Null(DungeonOpenDays.IsOpen("VoidKeep", DayOfWeek.Monday));
    }

    [Fact]
    public void On_a_wednesday_only_the_magic_fortress_is_open()
    {
        var closed = DungeonOpenDays.ClosedOn(new DateTime(2026, 11, 25, 3, 44, 0, DateTimeKind.Utc));
        Assert.Equal(["ForceDoubleAscendDungeon", "SpiritDoubleAscendDungeon", "VoidDoubleAscendDungeon"], closed.Order().ToArray());
    }

    [Fact]
    public async Task The_any_fortress_row_goes_straight_to_the_open_one_without_visiting_shut_ones()
    {
        var start = new DateTime(2026, 11, 25, 3, 40, 0, DateTimeKind.Utc);   // Wednesday
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Energy = new EnergyPlaySettings { Enabled = true, Targets = [new EnergyTarget { Id = "ironany", Area = "Dungeon", Region = EnergyPlaces.AnyIronTwins, Difficulty = "Normal", Stage = 5, RunsPerDay = 1 }] },
            },
        };
        var game = new FakeEnergyGame(() => host.UtcNow) { FortressKeys = 20 };
        game.Costs =
        [
            .. new[] { "Void", "Spirit", "Magic", "Force" }.SelectMany((a, i) => Enumerable.Range(1, 15).Select(n =>
                new StageCostOut(2_110_000 + i * 10_000 + n, "Dungeon", $"{a}DoubleAscendDungeon", $"Iron Twins ({a})", "None", n, new() { ["DoubleAscend_FortressKey"] = 1 }))),
        ];
        var engine = new AutoplayEngine([new EnergyActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: true, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Contains(host.Events, e => e.Kind == "battle" && e.Text.Contains("Iron Twins (Magic)", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Events, e => e.Text.Contains("(Void)", StringComparison.Ordinal) || e.Text.Contains("(Spirit)", StringComparison.Ordinal) || e.Text.Contains("(Force)", StringComparison.Ordinal));
    }
}
