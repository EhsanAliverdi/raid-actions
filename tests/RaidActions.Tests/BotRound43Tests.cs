using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 43: the turn review's resource table, the gear-move budget, the filter's popup cover, taps that must change the screen, crypt keys at 00:00 UTC.</summary>
public class BotRound43Tests
{
    private static readonly DateTime T0 = new(2026, 11, 27, 4, 0, 0, DateTimeKind.Utc);
    private static readonly Dictionary<string, Regen> Regens = new() { ["Energy"] = new(130, 180), ["Token"] = new(10, 3600) };

    private static ResourceReading R(double minutes, params (string, double)[] v) => new(T0.AddMinutes(minutes), v.ToDictionary(x => x.Item1, x => x.Item2));

    [Fact]
    public void Energy_spent_gained_and_lost_over_the_cap()
    {
        // 120 at the start, 90 spent in battles, 60 min = 20 regenerated, room for 10 + 90: nothing lost; ends at 50.
        var rows = ResourceLedger.Build(R(0, ("Energy", 120)), R(60, ("Energy", 50)),
            [new AutoplayEvent(T0.AddMinutes(10), "energy", "battle", "Victory x: 90 Energy. 60 s")], null, Regens);
        var e = rows.Single();
        Assert.Equal(90, e.Spent);
        Assert.Equal(0, e.LostInTurn);
        Assert.Equal(0, e.Gained);
        // At the cap and nothing spent for 60 min: 20 regenerated units all lost.
        var capped = ResourceLedger.Build(R(0, ("Energy", 130)), R(60, ("Energy", 130)), [], null, Regens).Single();
        Assert.Equal(20, capped.LostInTurn);
        Assert.Equal(0, capped.Spent);
    }

    [Fact]
    public void Lost_while_the_account_waited_comes_from_the_previous_turns_end()
    {
        var prev = R(-180, ("Energy", 125));   // 3 h away: 60 units could regenerate, room for 5
        var row = ResourceLedger.Build(R(0, ("Energy", 130)), R(10, ("Energy", 130)), [], prev, Regens).Single();
        Assert.Equal(55, row.LostAway);
    }

    [Fact]
    public void Keys_that_do_not_regenerate_are_spent_by_their_decrease_and_crypts_by_their_battles()
    {
        var start = R(0, ("DoomTowerGoldKey", 10), ("FractionWarKey_BannerLords", 18), ("Silver", 1000), ("Gem", 5));
        var end = R(30, ("DoomTowerGoldKey", 4), ("FractionWarKey_BannerLords", 14), ("Silver", 3000), ("Gem", 5));
        var rows = ResourceLedger.Build(start, end, [new AutoplayEvent(T0.AddMinutes(5), "faction-wars", "battle", "Victory vs Banner Lords stage 6 (Super Raid x2), keys 18 -> 14. 100 s")], null, Regens);
        Assert.Equal(6, rows.Single(r => r.Name == "DoomTowerGoldKey").Spent);
        Assert.Equal(4, rows.Single(r => r.Name == "FractionWarKey_BannerLords").Spent);
        Assert.Equal(2000, rows.Single(r => r.Name == "Silver").Gained);
        Assert.Equal("Faction Wars keys, Banner Lords", rows.Single(r => r.Name.StartsWith("Fraction", StringComparison.Ordinal)).Label);
    }

    [Fact]
    public void The_review_lists_the_resources_and_the_day_totals()
    {
        var facts = new ReviewFacts(Start: R(0, ("Energy", 100), ("DoomTowerSilverKey", 15)), End: R(40, ("Energy", 60), ("DoomTowerSilverKey", 5)), Regen: Regens);
        var r1 = TurnReview.Build("1", [], T0, T0.AddMinutes(40), "rotation: its 45 minutes are used", [], facts);
        Assert.Contains(r1.Lines, l => l.StartsWith("  Energy 100 -> 60", StringComparison.Ordinal));
        Assert.Contains(r1.Lines, l => l.Contains("Doom Tower silver keys 15 -> 5", StringComparison.Ordinal));
        var facts2 = new ReviewFacts(Start: R(100, ("Energy", 90), ("DoomTowerSilverKey", 5)), End: R(140, ("Energy", 50), ("DoomTowerSilverKey", 0)), Regen: Regens, EarlierToday: [r1]);
        var r2 = TurnReview.Build("1", [], T0.AddMinutes(100), T0.AddMinutes(140), "stopped", [], facts2);
        var key = r2.DayResources!.Single(x => x.Name == "DoomTowerSilverKey");
        Assert.Equal(15, key.Start);
        Assert.Equal(0, key.End);
        Assert.Equal(15, key.Spent);
        Assert.Contains(r2.Lines, l => l.StartsWith("Game day ", StringComparison.Ordinal));
    }

    [Fact]
    public void Review_record_round_trips_with_resources()
    {
        var dir = Path.Combine(Path.GetTempPath(), "r43-" + Guid.NewGuid().ToString("N"));
        try
        {
            var facts = new ReviewFacts(Start: R(0, ("Energy", 100)), End: R(40, ("Energy", 60)), Regen: Regens);
            var r = TurnReview.Build("1", [], T0, T0.AddMinutes(40), "stopped", [], facts);
            TurnReview.Append(dir, r);
            var back = TurnReview.Load(dir, r.Day).Single();
            Assert.Equal(60, back.EndValues!["Energy"]);
            Assert.Equal("Energy", back.Resources!.Single().Name);
            Assert.NotNull(TurnReview.Last(dir, r.Day));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void A_faction_wars_gear_up_needs_room_for_four_battles()
    {
        // Owner 2026-12-10: a 15-min gear-up for 1 battle used half a 30-min turn. 6 min of gear in 12 min left: 3 battles fit, not enough for Faction Wars.
        var (go, why) = GearBudget.Decide(18, 10, TimeSpan.FromMinutes(12), 20, 120, minFit: GearBudget.FactionWarsMinBattles);
        Assert.False(go);
        Assert.Contains("room for 3 battle(s)", why, StringComparison.Ordinal);
        Assert.True(GearBudget.Decide(18, 10, TimeSpan.FromMinutes(14), 20, 120, minFit: GearBudget.FactionWarsMinBattles).Start);   // 4 fit
        Assert.True(GearBudget.Decide(18, 10, TimeSpan.FromMinutes(12), 20, 120).Start);   // other areas keep one battle
    }

    [Fact]
    public void Gear_move_needs_time_for_itself_and_its_battles()
    {
        Assert.True(GearBudget.Decide(18, 10, TimeSpan.FromMinutes(12), 20, 120).Start);        // 6 min of gear, 3 battles fit
        Assert.False(GearBudget.Decide(70, 10, TimeSpan.FromMinutes(25), 20, 120).Start);      // 23 min of gear, no battle fits after it
        Assert.False(GearBudget.Decide(6, 0, null, 20, 120).Start);                             // no battle would follow
        Assert.True(GearBudget.Decide(6, 1, null, 20, 120).Start);                              // one battle, a small move: fine
        Assert.False(GearBudget.Decide(90, 4, null, 20, 120).Start);                            // 30 min of gear for 8 min of battles
        var (go, why) = GearBudget.Decide(6, 10, null, 20, 120, forecastWinsNow: true);
        Assert.False(go);
        Assert.Contains("forecast", why, StringComparison.Ordinal);
        Assert.True(GearBudget.Decide(6, 10, null, 20, 120).Start);
    }

    [Fact]
    public void Piece_seconds_come_from_the_logged_timing()
    {
        var lines = Enumerable.Range(0, 5).Select(i => $"step {i} timing: #10{i} Boots 30.0 s: champion 0.1, slot 2.3").ToList();
        Assert.Equal(30, GearBudget.PieceSeconds(lines));
        Assert.Equal(GearBudget.DefaultPieceSeconds, GearBudget.PieceSeconds([]));
    }

    [Fact]
    public void A_piece_popup_over_the_filter_blocks_the_kind_boxes()
    {
        Assert.True(PickerFilterRule.PopupCoversKinds([("picker-filter-kind", true), ("popup-close-selected", true)]));
        Assert.False(PickerFilterRule.PopupCoversKinds([("picker-filter-kind", true), ("popup-close-selected", false)]));
        Assert.False(PickerFilterRule.PopupCoversKinds([("picker-filter-kind", true)]));
    }

    [Theory]
    [InlineData("team-start")]
    [InlineData("arena-opponent")]
    public void Taps_that_must_change_the_screen_are_sent_once_more_on_the_same_screen(string kind)
    {
        Assert.True(ClickGate.MayRepeat(kind, "HeroesSelectionDialogToArena", "HeroesSelectionDialogToArena", false));
        Assert.False(ClickGate.MayRepeat(kind, "HeroesSelectionDialogToArena", "BattleHud", false));
        Assert.False(ClickGate.MayRepeat(kind, "HeroesSelectionDialogToArena", "HeroesSelectionDialogToArena", true));
    }

    [Fact]
    public void Crypt_keys_are_counted_per_utc_date_not_per_the_ten_hour_day()
    {
        var before = new DateTime(2026, 11, 27, 5, 0, 0, DateTimeKind.Utc);   // game day 26 by the 10:00 reset, key day 27
        var after = new DateTime(2026, 11, 27, 15, 0, 0, DateTimeKind.Utc);
        var yesterday = new DateTime(2026, 11, 26, 23, 0, 0, DateTimeKind.Utc);
        Assert.Equal(FactionWarsActivity.KeyCount(before, "BannerLords", "keys"), FactionWarsActivity.KeyCount(after, "BannerLords", "keys"));
        Assert.NotEqual(FactionWarsActivity.KeyCount(yesterday, "BannerLords", "keys"), FactionWarsActivity.KeyCount(before, "BannerLords", "keys"));
        Assert.Equal(new DateTime(2026, 11, 28, 0, 3, 0, DateTimeKind.Utc), FactionWarsActivity.NextKeyReset(after));
    }

    [Fact]
    public void A_dot_left_with_nothing_to_claim_stays_left_for_days() =>
        Assert.True(ChoresActivity.NotClaimableMax <= TimeSpan.FromHours(12));   // 2026-11-29: hours, capped at the reset, not 3 days

    // Live 11 Dec 09:18-09:43, killer8465: a Sacred Order gear-up for 4 champions estimated at 8 min took 25.6.
    [Fact]
    public void A_gear_up_is_timed_from_the_logged_gear_ups_a_champion()
    {
        var t0 = new DateTime(2026, 12, 11, 9, 18, 0, DateTimeKind.Utc);
        AutoplayEvent[] events =
        [
            new(t0, "engine", "order", "next: Faction Wars because it was due for 11 min: reading today's crypts"),
            new(t0.AddMinutes(24), FactionWarsActivity.AreaId, "gear", "Sacred Order: Judicator, Warpriest, Purgator, Templar. 24 piece(s) for 4 champion(s), 4 out of a vault"),
            new(t0.AddMinutes(30), "engine", "order", "next: Classic Arena because its tokens are at the cap"),
            new(t0.AddMinutes(31), FactionWarsActivity.AreaId, "gear", "Orcs: Shaman. 6 piece(s) for 1 champion(s)"),   // no Faction Wars order before it: not counted
        ];
        Assert.Equal(360, GearBudget.PrepSecondsPerChampion(events, FactionWarsActivity.AreaId, "Faction Wars"), 3);
        Assert.Equal(GearBudget.DefaultPrepSecondsPerChampion, GearBudget.PrepSecondsPerChampion([], FactionWarsActivity.AreaId, "Faction Wars"));
        // 4 champions at 6 min each leave 1 battle in 26 min: not started (needs 4).
        var (go, _) = GearBudget.Decide(24, 12, TimeSpan.FromMinutes(26), 20.4, 110, minFit: GearBudget.FactionWarsMinBattles, prepSeconds: 360.0 * 4);
        Assert.False(go);
        // Pieces alone (8 min) would have let it start.
        Assert.True(GearBudget.Decide(24, 12, TimeSpan.FromMinutes(26), 20.4, 110, minFit: GearBudget.FactionWarsMinBattles).Start);
    }
}
