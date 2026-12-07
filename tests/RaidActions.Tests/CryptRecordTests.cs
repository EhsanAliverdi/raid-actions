using RaidActions.Autoplay;
using Xunit;

namespace RaidActions.Tests;

public class CryptRecordTests
{
    private static CryptRecord With(params string[] texts)
    {
        var r = new CryptRecord();
        foreach (var t in texts) r.Add(t);
        return r;
    }

    [Fact]
    public void A_stage_lost_too_often_gives_way_to_the_highest_one_below_that_holds()
    {
        // Shadowkin 11 (2026-12-08): 7 defeats; stage 10 won every time.
        var r = With(
            "Victory vs Shadowkin stage 10 (x1), keys 18 -> 17. 200 s",
            "Victory vs Shadowkin stage 10 (Super Raid x2), keys 17 -> 15. 200 s",
            "Victory vs Shadowkin stage 11 (x1), keys 15 -> 14. 200 s",
            "Defeat vs Shadowkin stage 11 (x1), keys 14 -> 13. 90 s",
            "Defeat vs Shadowkin stage 11 (x1), keys 13 -> 12. 90 s",
            "Defeat vs Shadowkin stage 11 (x1), keys 12 -> 11. 90 s");
        Assert.False(r.Holds("Shadowkin", 11));
        Assert.Equal(10, r.FarmStage("Shadowkin", 11));
        Assert.Equal("1 won, 3 lost in 14 days", r.Text("Shadowkin", 11));
    }

    [Fact]
    public void Too_few_fights_hold_and_other_crypts_are_apart()
    {
        var r = With("Defeat vs Orcs stage 9 (x1), keys 5 -> 4. 90 s", "Victory vs Orcs stage 9 (x1), keys 4 -> 3. 90 s", "Defeat vs Dwarves stage 9 (x1), keys 5 -> 4.");
        Assert.True(r.Holds("Orcs", 9));
        Assert.Equal(9, r.FarmStage("Orcs", 9));
        Assert.Equal(9, r.FarmStage("Banner Lords", 9));
        Assert.False(r.NeverWon("Dwarves", 9));
    }

    [Fact]
    public void A_new_stage_never_won_after_two_tries_is_flagged()
    {
        var r = With("Defeat vs Dwarves stage 13 (x1), keys 5 -> 4.", "Defeat vs Dwarves stage 13 (x1), keys 4 -> 3.", "not a battle line");
        Assert.True(r.NeverWon("Dwarves", 13));
        Assert.Equal(12, r.FarmStage("Dwarves", 13));
        Assert.Equal(1, r.FarmStage("Dwarves", 0));
    }
}
