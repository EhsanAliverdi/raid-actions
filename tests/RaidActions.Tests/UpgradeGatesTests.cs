using RaidActions.Autoplay;

namespace RaidActions.Tests;

public class UpgradeGatesTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(60, true)]
    public void Instant_opens_at_level_5(int? level, bool open) => Assert.Equal(open, UpgradeGates.InstantOpen(level));

    [Theory]
    [InlineData(4, null)]
    [InlineData(5, 8)]
    [InlineData(9, 8)]
    [InlineData(10, 12)]
    [InlineData(19, 12)]
    [InlineData(20, 16)]
    [InlineData(25, 16)]
    public void Max_target_follows_the_account_level(int level, int? max) => Assert.Equal(max, UpgradeGates.MaxTarget(level));

    [Fact]
    public void Clamp_never_goes_above_the_gate_or_the_wish()
    {
        Assert.Equal(12, UpgradeGates.ClampTarget(15, 16));
        Assert.Equal(8, UpgradeGates.ClampTarget(15, 8));
        Assert.Null(UpgradeGates.ClampTarget(3, 8));
    }

    [Theory]
    [InlineData(30, 0, 16, 0, 16)]
    [InlineData(30, 0, 12, 1, 12)]
    [InlineData(30, 0, 10, 2, 8)]      // 10 wanted: +8 by the dropdown, the last two levels one at a time
    [InlineData(30, 8, 12, 1, 12)]
    [InlineData(15, 0, 16, 1, 12)]     // level 15: +16 is locked
    [InlineData(7, 0, 12, 2, 8)]
    public void Pick_is_the_highest_option_that_fits(int account, int piece, int wanted, int index, int limit) =>
        Assert.Equal((index, limit), UpgradeGates.Pick(account, piece, wanted));

    [Theory]
    [InlineData(30, 8, 8)]    // already at the highest option below the wish
    [InlineData(30, 3, 3)]    // wish not above the piece
    [InlineData(4, 0, 8)]     // account below 5
    [InlineData(30, 12, 13)]  // nothing between 12 and 13
    public void Pick_is_null_when_no_option_fits(int account, int piece, int wanted) => Assert.Null(UpgradeGates.Pick(account, piece, wanted));

    [Fact]
    public void Options_map_to_their_limits()
    {
        Assert.Equal(16, UpgradeGates.LimitOf(0));
        Assert.Equal(4, UpgradeGates.LimitOf(3));
        Assert.Null(UpgradeGates.LimitOf(UpgradeGates.Next));
    }

    [Fact]
    public void Afford_needs_every_level_and_the_floor()
    {
        long? Price(int l) => 1000 * (l + 1);
        Assert.True(UpgradeGates.CanAfford(10_000, 0, 0, 3, Price));    // 1000+2000+3000
        Assert.False(UpgradeGates.CanAfford(10_000, 5_000, 0, 3, Price));
        Assert.False(UpgradeGates.CanAfford(10_000, 0, 0, 3, l => l == 1 ? null : 10));
    }
}
