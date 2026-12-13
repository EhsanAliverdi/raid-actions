using RaidActions.Autoplay;
using RaidExtractor.Autoplay;
using Xunit;

namespace RaidActions.Tests;

public sealed class FactionWarsKeyCostTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(6, 2)]
    [InlineData(9, 2)]
    [InlineData(10, 3)]
    [InlineData(21, 3)]
    public void A_crypt_without_prices_gets_the_known_ones(int stage, int cost)
    {
        // 13 Dec, 165181897: three Dwarves stage 6 Super Raids took 12 keys while the bot counted 6 (every exported price is empty, 1 assumed).
        var c = new CryptPlan("Dwarves", "Dwarves", 12, 6, 21, [1], ["a"], "yours", [], [], [.. Enumerable.Repeat(1, 21)]);
        Assert.Equal(cost, FactionWarsKeyCost.Known(c).Cost(stage));
        Assert.Equal(cost, FactionWarsKeyCost.Known(c with { Costs = null }).Cost(stage));
    }

    [Fact]
    public void Real_prices_from_the_game_are_kept()
    {
        var c = new CryptPlan("Dwarves", "Dwarves", 12, 6, 21, [1], ["a"], "yours", [], [], [.. Enumerable.Repeat(5, 21)]);
        Assert.Equal(5, FactionWarsKeyCost.Known(c).Cost(2));
    }
}
