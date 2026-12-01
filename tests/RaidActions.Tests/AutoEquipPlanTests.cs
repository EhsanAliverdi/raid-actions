using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Faction Wars with the game's Auto-Equip (2026-12-02): the mode choice, the before/after diff, the recorded entries and the restore plan.</summary>
public class AutoEquipPlanTests
{
    private static ChampionOut Champ(int id, string rarity = "Epic", bool vault = false, bool bath = false) =>
        new(id, id, id, $"C{id}", rarity, null, null, null, 50, 0, 5, 0, 0, 0, null, false, vault, bath, null, [], [], [], [], [], 0);

    private static ArtifactOut Piece(int id, string slot, int? owner) =>
        new(id, slot, "Speed", 0, null, "Epic", 5, 0, null, null!, [], 0, null, owner);

    private static SavedExport Data(IEnumerable<ChampionOut> champs, params ArtifactOut[] pieces) =>
        new(null!, null!, null, null, null, [.. champs], [.. pieces], [], null!);

    [Fact]
    public void The_bot_gears_unless_the_setting_asks_for_the_games_Auto_Equip()
    {
        Assert.False(AutoEquipPlan.Uses(new FactionWarsSettings()));
        Assert.True(AutoEquipPlan.Uses(new FactionWarsSettings { GearMode = FwGearMode.GameAutoEquip }));
    }

    [Fact]
    public void Members_are_the_unlocked_team_members_of_a_gearable_rarity_that_do_not_wear_every_slot()
    {
        var full = Enumerable.Range(100, 9).Select(i => Piece(i, "Weapon", 1)).ToArray();
        var data = Data([Champ(1), Champ(2), Champ(3, "Common"), Champ(4), Champ(5)], [.. full, Piece(200, "Ring", 2)]);
        var locks = new Locks(new LockSet("t", [4], [], [], []), data);
        Assert.Equal([2, 5], AutoEquipPlan.Members([1, 2, 3, 4, 5], data, locks, gearLowRarity: false));   // 1 full, 3 Common, 4 locked
        Assert.Equal([2, 3, 5], AutoEquipPlan.Members([1, 2, 3, 4, 5], data, locks, gearLowRarity: true));
    }

    [Fact]
    public void The_diff_names_every_champion_whose_pieces_changed_also_the_one_pieces_were_taken_from()
    {
        // Before: champion 2 wore helmet 10. Auto-Equip put it on champion 1 and gave champion 1 the new weapon 11; champion 3 is unchanged.
        var before = Data([Champ(1), Champ(2), Champ(3)], Piece(10, "Helmet", 2), Piece(11, "Weapon", null), Piece(12, "Ring", 3));
        var after = Data([Champ(1), Champ(2), Champ(3)], Piece(10, "Helmet", 1), Piece(11, "Weapon", 1), Piece(12, "Ring", 3));
        var changed = AutoEquipPlan.Changed(AutoEquipPlan.Wear(before), AutoEquipPlan.Wear(after));
        Assert.Equal([1, 2], changed);
        var entries = AutoEquipPlan.Entries(before, changed, AutoEquipPlan.FightTag("Barbarians"), new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal([1, 2], entries.Select(e => e.Id));
        Assert.Empty(entries[0].Before);              // the team member wore nothing: it is emptied again
        Assert.Equal([10], entries[1].Before);        // the donor wore the helmet: it gets it back
        Assert.All(entries, e => Assert.Equal("faction-wars", e.Area));
        Assert.Equal(entries.Count, AutoEquipPlan.ForFight(entries, "Barbarians").Count);
        Assert.Empty(AutoEquipPlan.ForFight(entries, "Knight Revenant"));
    }

    [Fact]
    public void No_change_is_no_entry()
    {
        var d = Data([Champ(1)], Piece(10, "Helmet", 1));
        Assert.Empty(AutoEquipPlan.Changed(AutoEquipPlan.Wear(d), AutoEquipPlan.Wear(d)));
    }

    [Fact]
    public void The_restore_puts_the_donors_piece_back_on_its_owner_and_empties_what_was_empty()
    {
        var before = Data([Champ(1), Champ(2)], Piece(10, "Helmet", 2));
        var after = Data([Champ(1), Champ(2)], Piece(10, "Helmet", 1), Piece(11, "Weapon", 1));
        var entries = AutoEquipPlan.Entries(before, AutoEquipPlan.Changed(AutoEquipPlan.Wear(before), AutoEquipPlan.Wear(after)), "f", DateTime.UtcNow);
        var batch = entries.Select(e => e.Id).ToHashSet();
        var steps = entries.ToDictionary(e => e.Id, e => TeamPrep.Restore(e, after, Locks.None, batch));
        Assert.All(steps.Values, s => { Assert.Null(s.Skip); Assert.True(s.GearChanged); });
        Assert.Empty(steps[1].Reequip);
        Assert.Equal([10], steps[2].Reequip);
        // Alone, the donor would be skipped (its piece is on the team member): the batch is what makes the restore possible.
        Assert.NotNull(TeamPrep.Restore(entries[1], after, Locks.None).Skip);
    }

    [Fact]
    public void A_locked_champion_or_locked_piece_that_Auto_Equip_changed_is_a_violation()
    {
        var before = Data([Champ(1), Champ(2), Champ(3)], Piece(10, "Helmet", 2), Piece(20, "Ring", 3));
        var after = Data([Champ(1), Champ(2), Champ(3)], Piece(10, "Helmet", 1), Piece(20, "Ring", 1));
        var wb = AutoEquipPlan.Wear(before);
        var wa = AutoEquipPlan.Wear(after);
        var changed = AutoEquipPlan.Changed(wb, wa);
        Assert.Empty(AutoEquipPlan.LockViolations(changed, Locks.None, wb, wa));
        var lockChampion = new Locks(new LockSet("t", [2], [], [], []), before);
        Assert.Equal([2], AutoEquipPlan.LockViolations(changed, lockChampion, wb, wa));
        var lockPiece = new Locks(new LockSet("t", null, null, null, [20]), before);
        Assert.Equal([3], AutoEquipPlan.LockViolations(changed, lockPiece, wb, wa));
    }

    [Theory]
    [InlineData("artifacts", new string[0], "artifacts")]
    [InlineData("accessories", new[] { "Weapon" }, "accessories")]       // the element's own path wins
    [InlineData(null, new[] { "Ring", "Cloak", "Banner" }, "accessories")]
    [InlineData(null, new[] { "Weapon", "Helmet" }, "artifacts")]
    [InlineData(null, new[] { "Weapon", "Ring" }, null)]                // mixed: cannot be told
    [InlineData(null, new string[0], null)]                             // nothing listed: cannot be told
    public void The_tab_is_told_by_the_element_or_by_the_pieces_listed_never_guessed(string? note, string[] listed, string? tab) =>
        Assert.Equal(tab, AutoEquipPlan.TabOf(note, listed));

    [Fact]
    public void Auto_Equip_targets_are_play_kinds_and_the_button_tab_comes_from_its_path()
    {
        Assert.Contains("auto-equip", PlayTargets.Kinds);
        Assert.Contains("auto-equip-continue", PlayTargets.Kinds);
        Assert.Equal("accessories", PlayTargets.AutoEquipTab("O/Inv/AccessoryTab/Top/QuickEquipButton"));
        Assert.Equal("artifacts", PlayTargets.AutoEquipTab("O/Inv/ArtifactTab/Top/QuickEquipButton"));
        Assert.Null(PlayTargets.AutoEquipTab("O/Inv/Top/QuickEquipButton"));
        Assert.True(PlayTargets.IsAutoEquipContinue("ContinueButton", null));
        Assert.True(PlayTargets.IsAutoEquipContinue("Button_h", "OnContinue"));
        Assert.False(PlayTargets.IsAutoEquipContinue("CancelButton", null));
        Assert.False(PlayTargets.IsAutoEquipContinue("BTN_Close1", null));
    }
}
