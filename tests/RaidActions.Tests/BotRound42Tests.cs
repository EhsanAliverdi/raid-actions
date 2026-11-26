using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 42: the turn review (minutes by activity, done, left with causes, better), the live quest progress and the Faction Wars key words.</summary>
public class BotRound42Tests
{
    private static readonly DateTime T0 = new(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);

    private static AutoplayEvent E(double min, string area, string kind, string text = "x") => new(T0.AddMinutes(min), area, kind, text);

    [Fact]
    public void Minutes_split_by_what_ends_each_gap()
    {
        var ev = new[]
        {
            E(2, "chores", "turn", "gear clean-up"),                       // 2 min chores
            E(5, "faction-wars", "gear", "team geared"),                   // 3 min gear moves
            E(9, "energy", "battle", "Victory Magic Keep: 10 Energy. 120 s"), // 2 min battle + 2 travel
            E(10, "energy", "error", "stuck"),                             // 1 min errors
            E(12, "engine", "yield", "hands off"),                         // 2 min travel up to the wait
            E(17, "energy", "turn", "x"),                                  // 5 min waits
        };
        var m = TurnReview.SplitMinutes(ev, T0, T0.AddMinutes(17));
        Assert.Equal(2, m[TurnReview.Chores]);
        Assert.Equal(3, m[TurnReview.Gear]);
        Assert.Equal(2, m[TurnReview.Battles]);
        Assert.Equal(1, m[TurnReview.Errors]);
        Assert.Equal(5, m[TurnReview.Waits]);
        Assert.Equal(4, m[TurnReview.Travel]);
        Assert.Equal(17, m.Values.Sum());
    }

    [Fact]
    public void Done_counts_battles_wins_and_what_was_spent()
    {
        var ev = new[]
        {
            E(1, "energy", "battle", "Victory Campaign 12: Brimstone Path Brutal 12-3: 8 Energy [row farm]. 60 s"),
            E(2, "energy", "battle", "Victory Campaign 12: Brimstone Path Brutal 12-3 (Super Raid): 16 Energy [row farm]. 60 s"),
            E(3, "faction-wars", "battle", "Victory vs Banner Lords stage 6 (Super Raid x2), keys 18 -> 16. 100 s"),
            E(4, "classic-arena", "battle", "Defeat vs X (1). 30 s"),
        };
        var done = TurnReview.DoneBy(ev);
        Assert.Equal("24 Energy", done.Single(d => d.Area == "energy").Spent);
        Assert.Equal("2 keys", done.Single(d => d.Area == "faction-wars").Spent);
        Assert.Equal(0, done.Single(d => d.Area == "classic-arena").Wins);
    }

    [Theory]
    [InlineData("no team that wins", "forecast 20%, not over 50%: not pushed", 0, DayState.Todo)]
    [InlineData("locked", "Hydra is not unlocked on this account yet", 0, DayState.Cannot)]
    [InlineData("waiting for a resource", "no token now", 0, DayState.Todo)]
    [InlineData("held", "the keys left are kept back", 0, DayState.Done)]
    [InlineData("switched off in settings", "switched off in settings", 0, DayState.Cannot)]
    [InlineData("nothing to claim (the dot stays lit)", "the dot stays lit but nothing can be claimed", 0, DayState.Cannot)]
    [InlineData("cannot today (other reason)", "something else", 0, DayState.Cannot)]
    public void Cause_follows_the_reason(string cause, string reason, int left, DayState state) =>
        Assert.Equal(cause, TurnReview.CauseOf(new DayItem("x", "Keys", "X", state, 0, left, reason), true, false));

    [Fact]
    public void An_item_with_time_left_to_do_is_no_time_when_the_turn_ended_on_its_minutes_else_not_reached()
    {
        var it = new DayItem("faction-wars:Skinwalkers", "Keys", "Faction Wars: Skinwalkers", DayState.Todo, 0, 18);
        Assert.Equal("no time", TurnReview.CauseOf(it, true, false));
        Assert.Equal("not reached", TurnReview.CauseOf(it, false, false));
        Assert.Equal("an error", TurnReview.CauseOf(it, true, true));
    }

    [Fact]
    public void Hindsight_names_a_limited_item_left_while_endless_areas_played_and_a_gear_move_for_a_cheap_area()
    {
        var items = new[] { new DayItem("faction-wars:Skinwalkers", "Keys", "Faction Wars: Skinwalkers", DayState.Todo, 0, 18, null, Kind: DayKinds.Limited) };
        var ev = new[]
        {
            E(7, "faction-wars", "gear", "Sylvan Watchers team geared"),
            E(8, "faction-wars", "battle", "Defeat vs Sylvan stage 1. 30 s"),
            E(20, "energy", "battle", "Victory Arcane Keep: 24 Energy. 600 s"),
        };
        var r = TurnReview.Build("1", ev, T0, T0.AddMinutes(21), "rotation: its 45 minutes are used", items, new ReviewFacts(Energy: 125));
        Assert.Contains(r.Better, b => b.Contains("gear moves for Faction Wars"));
        Assert.Contains(r.Better, b => b.Contains("step plan puts a resource that expires"));
        Assert.Contains(r.Better, b => b.Contains("Energy ends the turn at 125 of 130"));
        Assert.Contains(r.Left, l => l.Cause == "no time");
        Assert.Contains(r.Lines, l => l.StartsWith("Time:", StringComparison.Ordinal));
    }

    [Fact]
    public void Left_skips_endless_energy_rows_and_refills_but_keeps_tokens()
    {
        var items = new[]
        {
            new DayItem("energy:farm", "Energy", "Campaign 12", DayState.Todo, 0, -1, "after the rows above", Status: "keeping up"),
            new DayItem("refill:classic", "Inbox", "Classic Arena token refill", DayState.Todo, 0, -1, "the game refuses it"),
            new DayItem("classic-arena", "Arenas", "Classic Arena", DayState.Todo, 3, 6, null, Status: "6 tokens to spend"),
        };
        var left = TurnReview.LeftOf(items, [], true);
        Assert.Equal("Classic Arena", Assert.Single(left).Item);
    }

    [Fact]
    public void Turns_are_cut_at_start_and_stop_and_review_events_are_left_out()
    {
        var ev = new[]
        {
            E(0, "engine", "start", "Auto Play started"), E(3, "energy", "turn", "x"), E(4, "engine", "stop", "Auto Play stopped: rotation: its 45 minutes are used"),
            E(5, "review", "summary", "Turn"),
            E(60, "engine", "start", "Auto Play started"), E(70, "chores", "turn", "x"),
        };
        var turns = TurnReview.Turns(ev);
        Assert.Equal(2, turns.Count);
        Assert.Equal("rotation: its 45 minutes are used", turns[0].EndedBy);
        Assert.Contains("no stop recorded", turns[1].EndedBy);
        Assert.DoesNotContain(turns[0].Events, e => e.Area == "review");
    }

    [Fact]
    public void The_review_line_round_trips_through_a_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot42-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = TurnReview.Build("5", [E(1, "energy", "battle", "Victory: 8 Energy. 60 s")], T0, T0.AddMinutes(2), "stopped from the app", [], new ReviewFacts());
            TurnReview.Append(dir, r);
            TurnReview.Append(dir, r);
            var lines = File.ReadAllLines(TurnReview.PathIn(dir, r.Day));
            Assert.Equal(2, lines.Length);
            Assert.Equal(r.Lines, System.Text.Json.JsonSerializer.Deserialize<TurnReviewRecord>(lines[0], AutoplayJson.Options)!.Lines);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static DayQuestItem Q(string progress, DayState state = DayState.Todo) => new("Advanced", "Use 12 Crypt Keys in Faction Wars", progress, state);

    private static QuestNeed Need(int remaining) => new(QuestNeedKind.FactionWars, remaining, "Use 12 Crypt Keys in Faction Wars", "Advanced", true);

    [Fact]
    public void The_board_follows_the_needs_the_areas_spend_down_between_reads()
    {
        // 165078741: read 5/12 (7 left); the bot then spent 9 keys.
        var board = new List<DayQuestItem> { Q("5/12") };
        Assert.True(QuestProgress.Sync(board, [Need(7)], [Need(4)]));
        Assert.Equal("8/12", board[0].Progress);
        Assert.Equal(DayState.Todo, board[0].State);
        Assert.True(QuestProgress.Sync(board, [Need(4)], []));   // spent to nothing: done
        Assert.Equal("12/12", board[0].Progress);
        Assert.Equal(DayState.Done, board[0].State);
        Assert.False(QuestProgress.Sync(board, [Need(4)], [Need(4)]));
    }

    [Fact]
    public void A_need_that_did_not_change_leaves_the_board_alone()
    {
        var board = new List<DayQuestItem> { Q("5/12") };
        Assert.False(QuestProgress.Sync(board, [Need(7)], [Need(7)]));
        Assert.Equal("5/12", board[0].Progress);
        Assert.Null(QuestProgress.Parse("Ascend"));
        Assert.Equal((5, 12), QuestProgress.Parse("5/12"));
    }

    [Theory]
    [InlineData(0, 18, "0 of 18 keys used")]
    [InlineData(6, 12, "6 of 18 keys used")]
    [InlineData(12, 0, "12 of 12 keys used")]
    [InlineData(20, 0, "20 of 20 keys used")]
    public void Crypt_keys_are_said_as_used_of_the_day_allowance(int used, int now, string words) => Assert.Equal(words, CryptKeyPlan.KeyWords(used, now));
}
