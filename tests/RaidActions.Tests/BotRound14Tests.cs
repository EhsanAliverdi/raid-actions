using System.Text.Json;
using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 14 (2026-11-25): a missing stage-team entry is seeded from the account's battle history.</summary>
public class BotRound14Tests
{
    private static readonly DateTime T0 = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
    private const string Lair6 = "DragonsLair|Hard|6";

    [Theory]
    [InlineData("Victory Dragon's Lair Hard stage 6 (Super Raid): 40 Energy [row x]. 618 s [team 793,1,3,3658,1315]", "DragonsLair|Hard|6", true, 5)]
    [InlineData("Defeat Dragon's Lair Hard stage 6 (Super Raid): 40 Energy [row x]. 61 s [team 1,2,3,4,5]", "DragonsLair|Hard|6", false, 5)]
    [InlineData("Victory Arcane Keep Normal stage 19 (Super Raid): 28 Energy [row keep-arcane]. 324 s [team 793,1,201,1315,3816]", "ArcaneKeep|Normal|19", true, 5)]
    [InlineData("Victory Force Keep Normal stage 11: 10 Energy. 80 s [team 1,2,3,4,5]", "ForceKeep|Normal|11", true, 5)]
    [InlineData("Victory Iron Twins (Void) Normal stage 4: 20 Energy. 80 s [team 1,2,3,4,5]", "VoidDoubleAscendDungeon|Normal|4", true, 5)]
    [InlineData("Victory Campaign 12: Brimstone Path Brutal 12-3 (Super Raid): 16 Energy. 90 s [team 1,2,3,4]", "Region12|Brutal|3", true, 4)]
    public void The_battle_text_is_inverted_to_the_stage_key(string text, string key, bool won, int size)
    {
        var b = StageTeamHistory.Parse(T0, text);
        Assert.NotNull(b);
        Assert.Equal(key, b!.Key);
        Assert.Equal(won, b.Won);
        Assert.Equal(size, b.Team.Count);
    }

    [Theory]
    [InlineData("Victory Normal boss floor 50 (Super Raid x2). 190 s [team 793,3,201,1,1315]")]
    [InlineData("Victory vs High Elves stage 5 (x1), keys 14 -> 13. 76 s [team 1,2]")]
    [InlineData("Victory Dragon's Lair Hard stage 6: 40 Energy. 10 s")]
    [InlineData("Victory Nowhere Hard stage 6: 40 Energy. 10 s [team 1,2,3,4,5]")]
    public void Other_texts_are_not_stage_battles(string text) => Assert.Null(StageTeamHistory.Parse(T0, text));

    private static StageBattle B(int minute, string key, bool won, params int[] team) => new(T0.AddMinutes(minute), key, [.. team], won);

    [Fact]
    public void The_team_with_nine_wins_beats_the_game_swapped_team_that_won_one_in_three()
    {
        var battles = new List<StageBattle>();
        for (int i = 0; i < 9; i++) battles.Add(B(i, Lair6, true, 793, 1, 3, 3658, 1315));
        battles.Add(B(20, Lair6, true, 9, 8, 7, 6, 5));
        battles.Add(B(21, Lair6, false, 9, 8, 7, 6, 5));
        battles.Add(B(22, Lair6, false, 9, 8, 7, 6, 5));
        battles.Add(B(23, "DragonsLair|Hard|5", true, 1, 1, 1, 1, 1));
        var e = StageTeamHistory.Seed(Lair6, battles, _ => true, T0)!;
        Assert.True(StageTeamMemory.Same(e.Current, [793, 1, 3, 3658, 1315]));
        Assert.True(StageTeamMemory.Same(e.LastWon, e.Current));
        Assert.True(e.Seeded);
        Assert.Equal(0, e.Losses);
    }

    [Fact]
    public void A_best_team_with_a_champion_in_the_vault_is_skipped_for_the_next_one()
    {
        var battles = new List<StageBattle>();
        for (int i = 0; i < 5; i++) battles.Add(B(i, Lair6, true, 1, 2, 3, 4, 5));
        for (int i = 5; i < 8; i++) battles.Add(B(i, Lair6, true, 6, 7, 8, 9, 10));
        var e = StageTeamHistory.Seed(Lair6, battles, id => id != 5, T0)!;
        Assert.True(StageTeamMemory.Same(e.Current, [6, 7, 8, 9, 10]));
    }

    [Fact]
    public void One_win_or_more_losses_than_wins_is_no_proof_and_the_replay_stands_or_nothing()
    {
        var one = new List<StageBattle> { B(0, Lair6, true, 1, 2, 3, 4, 5) };
        var e = StageTeamHistory.Seed(Lair6, one, _ => true, T0)!;
        Assert.True(StageTeamMemory.Same(e.Current, [1, 2, 3, 4, 5]));
        var bad = new List<StageBattle> { B(0, Lair6, true, 1, 2, 3, 4, 5), B(1, Lair6, true, 1, 2, 3, 4, 5), B(2, Lair6, false, 1, 2, 3, 4, 5), B(3, Lair6, false, 1, 2, 3, 4, 5), B(4, Lair6, false, 1, 2, 3, 4, 5) };
        var e2 = StageTeamHistory.Seed(Lair6, bad, _ => true, T0)!;
        Assert.Equal(3, e2.Losses);
        Assert.Null(StageTeamHistory.Seed(Lair6, one, id => id != 1, T0));
        Assert.Null(StageTeamHistory.Seed("DragonsLair|Normal|1", one, _ => true, T0));
    }

    [Fact]
    public void A_seeded_entry_fields_its_team_over_the_games_swap_and_is_then_an_ordinary_entry()
    {
        var seeded = StageTeamHistory.Seed(Lair6, Enumerable.Range(0, 9).Select(i => B(i, Lair6, true, 793, 1, 3, 3658, 1315)), _ => true, T0)!;
        var swapped = new List<int> { 11, 12, 13, 14, 15 };
        var d = StageTeamMemory.Decide(seeded, swapped, 5, [], _ => throw new InvalidOperationException(), T0);
        Assert.True(StageTeamMemory.Same(d.Team, [793, 1, 3, 3658, 1315]));
        Assert.False(d.Entry!.Seeded);
        Assert.False(d.Entry.Hand);
        // The next visit with the game swapping again: the usual rule (a team the bot did not put there) is the player's.
        var again = StageTeamMemory.Decide(d.Entry, swapped, 5, [], _ => null, T0);
        Assert.True(StageTeamMemory.Same(again.Team, swapped));
        Assert.True(again.Entry!.Hand);
        // The seeded team on the screen: it simply stays.
        var same = StageTeamMemory.Decide(seeded, [793, 1, 3, 3658, 1315], 5, [], _ => null, T0);
        Assert.True(StageTeamMemory.Same(same.Team, [793, 1, 3, 3658, 1315]));
        Assert.False(same.Entry!.Seeded);
    }

    [Fact]
    public void An_unseeded_first_visit_and_a_hand_set_team_behave_as_before()
    {
        var shown = new List<int> { 11, 12, 13, 14, 15 };
        var first = StageTeamMemory.Decide(null, shown, 5, [], _ => null, T0);
        Assert.True(StageTeamMemory.Same(first.Team, shown));
        Assert.Null(first.Entry!.LastWon);
        var entry = StageTeamMemory.Record(null, [1, 2, 3, 4, 5], true, T0);
        var hand = StageTeamMemory.Decide(entry, shown, 5, [], _ => null, T0);
        Assert.True(hand.Entry!.Hand);
        Assert.True(StageTeamMemory.Same(hand.Team, shown));
    }

    [Fact]
    public void The_events_files_are_read_in_time_order_and_only_stage_battles_count()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot14-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, AutoplaySettings.Folder));
        try
        {
            string Line(DateTime t, string area, string text) => JsonSerializer.Serialize(new AutoplayEvent(t, area, "battle", text), new JsonSerializerOptions(AutoplayJson.Options) { WriteIndented = false });
            File.WriteAllLines(Path.Combine(dir, AutoplaySettings.Folder, "events-20261125.jsonl"),
                [Line(T0.AddHours(30), "energy", "Defeat Dragon's Lair Hard stage 6 (Super Raid): 40 Energy. 5 s [team 1,2,3,4,5]"), "not json [team 1,2]"]);
            File.WriteAllLines(Path.Combine(dir, AutoplaySettings.Folder, "events-20261124.jsonl"),
                [Line(T0, "energy", "Victory Dragon's Lair Hard stage 6 (Super Raid): 40 Energy. 5 s [team 1,2,3,4,5]"),
                 Line(T0, "doom-tower", "Victory Normal boss floor 50. 190 s [team 1,2,3,4,5]")]);
            var read = StageTeamHistory.Read(dir);
            Assert.Equal(2, read.Count);
            Assert.True(read[0].Won);
            Assert.False(read[1].Won);
            Assert.Empty(StageTeamHistory.Read(Path.Combine(dir, "nope")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
