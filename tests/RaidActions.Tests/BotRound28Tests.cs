using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 28: the day items in the owner's four kinds (Endless, Limited, Missions, Quests) with a status, unable reasons and the quest board.</summary>
public class BotRound28Tests
{
    private static readonly DateTime Start = new(2026, 11, 26, 6, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static DayRecord Read(FakeHost host) => System.Text.Json.JsonSerializer.Deserialize<DayRecord>(host.DayJson!, AutoplayJson.Options)!;

    [Theory]
    [InlineData("classic-arena", DayKinds.Endless)]
    [InlineData("tag-arena", DayKinds.Endless)]
    [InlineData("clan-boss", DayKinds.Endless)]
    [InlineData("chores:pass", DayKinds.Chores)]
    [InlineData("account:read", DayKinds.Chores)]
    [InlineData("free-rewards:gifts", DayKinds.Chores)]
    [InlineData("energy:dragon", DayKinds.Endless)]
    [InlineData("faction-wars:BannerLords", DayKinds.Limited)]
    [InlineData("live-arena", DayKinds.Limited)]
    [InlineData("doom-tower", DayKinds.Limited)]
    [InlineData("cursed-city", DayKinds.Limited)]
    [InlineData("hydra", DayKinds.Limited)]
    [InlineData("hydra:held", DayKinds.Limited)]
    [InlineData("chimera", DayKinds.Limited)]
    [InlineData("energy:ironany", DayKinds.Limited)]   // Iron Twins spends Fortress keys: an allowance, not energy
    public void Each_item_is_in_one_of_the_owners_groups(string id, string kind) =>
        Assert.Equal(kind, DayKinds.KindOf(new DayItem(id, "Areas", "x", DayState.Todo)));

    [Fact]
    public void A_refill_of_the_inbox_is_a_daily_chore() =>
        Assert.Equal(DayKinds.Chores, DayKinds.KindOf(new DayItem("inbox-refill:Token", "Inbox", "x", DayState.Todo)));

    [Fact]
    public async Task Classic_Arena_is_endless_with_a_status_and_never_a_done_or_to_do_word()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true }, Pacing = new PacingSettings { SessionMinutes = 0 } },
        };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(25)) h.Stop = true; };
        await new AutoplayEngine([new ClassicArenaActivity()], game, host, false).RunAsync(once: false, Limit());
        var item = Read(host).Get(ClassicArenaActivity.AreaId)!;
        Assert.Equal(DayKinds.Endless, item.Kind);
        Assert.False(string.IsNullOrWhiteSpace(item.Status));
        Assert.DoesNotContain("done", item.Status!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_area_switched_off_is_unable_with_the_reason()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = false }, Pacing = new PacingSettings { SessionMinutes = 0 } },
        };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(5)) h.Stop = true; };
        await new AutoplayEngine([new ClassicArenaActivity()], game, host, false).RunAsync(once: false, Limit());
        var off = Read(host).Get("classic-arena:off");
        Assert.NotNull(off);
        Assert.Equal(DayState.Cannot, off!.State);
        Assert.Equal("switched off in settings", off.Reason);
        Assert.StartsWith(DayKinds.UnablePrefix, off.Status);   // an Endless area: its status says unable
    }

    [Fact]
    public void Live_Arena_counts_its_tokens_five_a_day_and_five_more_after_the_first_five()
    {
        var host = new FakeHost(Start);
        var game = new FakeArenaGame(() => host.UtcNow) { Resources = new() { ["LiveArenaToken"] = 4 } };
        var ctx = new PlayContext(host.Settings, game, host, false);
        ctx.ReadResourcesAsync(CancellationToken.None).GetAwaiter().GetResult();
        var a = new ClassicArenaActivity();
        var open = DayKinds.Stamp(new DayItem("live-arena", "Arenas", "Live Arena", DayState.Todo, 6, -1), a, ctx);
        Assert.Equal((DayKinds.Limited, DayState.Todo, 4), (open.Kind, open.State, open.Left));
        game.Resources = new() { ["LiveArenaToken"] = 0 };
        ctx.ReadResourcesAsync(CancellationToken.None).GetAwaiter().GetResult();
        var spent = DayKinds.Stamp(new DayItem("live-arena", "Arenas", "Live Arena", DayState.Todo, 10, -1), a, ctx);
        Assert.Equal((DayState.Done, 0), (spent.State, spent.Left));
        var none = DayKinds.Stamp(new DayItem("live-arena", "Arenas", "Live Arena", DayState.Todo, 0, -1), a, ctx);
        Assert.Equal(DayState.Cannot, none.State);
        Assert.Contains("5 a day", none.Reason);
        Assert.Equal(10, DayKinds.LiveArenaPerDay);
    }

    [Fact]
    public void A_lock_reason_names_the_account_level_when_it_is_known()
    {
        Assert.Equal("locked: not open yet (account level 31)", DayKinds.LockedWords("locked: not open yet", 31));
        Assert.Equal("locked: reach account level 50", DayKinds.LockedWords("locked: reach account level 50", 31));
        Assert.Equal("no team left", DayKinds.LockedWords("no team left", 31));
        Assert.Equal("locked", DayKinds.LockedWords(null, 31));
    }

    [Fact]
    public void The_quest_board_gives_each_quest_a_state_with_the_reason_for_one_the_bot_cannot_do()
    {
        var board = new QuestBoard(Start,
        [
            new QuestBoardItem("Daily", "Win 5 arena battles", "5/5", "ArenaWin", true),
            new QuestBoardItem("Weekly", "Beat a Dungeon Boss 15 times", "12/15", "DungeonBoss", false),
            new QuestBoardItem("Weekly", "Claim the reward for completing all Daily quests 5 times", "0/5", "Other", false),
            new QuestBoardItem("Mission", "Clear Stage 1 of the Arcane Keep", "0/1", "DungeonBoss", false),
        ]);
        var snap = new QuestSnapshot(Start,
        [
            new QuestSeen("Weekly", "Beat a Dungeon Boss 15 times", "12/15", "DungeonBoss", true, null),
            new QuestSeen("Weekly", "Claim the reward for completing all Daily quests 5 times", "0/5", "Other", false, "the bot does not know this quest yet"),
            new QuestSeen("Mission", "Clear Stage 1 of the Arcane Keep", "0/1", "DungeonBoss", true, null),
        ]);
        var items = DayQuests.Items(board, snap);
        Assert.Equal(["Daily", "Weekly", "Weekly", "Mission"], items.Select(i => i.Tab));
        Assert.Equal([DayState.Done, DayState.Todo, DayState.Cannot, DayState.Todo], items.Select(i => i.State));
        Assert.Contains("does not know", items[2].Reason);
        Assert.Contains("Advanced", DayQuests.Summarize(new QuestBoard(Start, [new QuestBoardItem("Advanced", "x", "0/1", "Other", false)]), null).Select(t => t.Tab));
    }

    [Fact]
    public void The_record_keeps_the_new_fields_through_json()
    {
        var day = DayRecord.New(Start);
        day.Level = 58;
        day.TabRewards["Daily"] = "claimed";
        day.Board.Add(new DayQuestItem("Daily", "x", "1/1", DayState.Done));
        day.Items.Add(new DayItem("classic-arena", "Arenas", "Classic Arena", DayState.Todo, 1, 3, null, default, "Endless", "3 tokens to spend", Start));
        var back = System.Text.Json.JsonSerializer.Deserialize<DayRecord>(System.Text.Json.JsonSerializer.Serialize(day, AutoplayJson.Options), AutoplayJson.Options)!;
        Assert.Equal(58, back.Level);
        Assert.Equal("claimed", back.TabRewards["Daily"]);
        Assert.Equal(DayState.Done, back.Board[0].State);
        Assert.Equal(("Endless", "3 tokens to spend", Start), (back.Items[0].Kind, back.Items[0].Status, back.Items[0].NextUtc!.Value));
    }

    [Fact]
    public void A_chore_says_what_it_did_or_that_it_is_not_done_yet_or_why_it_cannot()
    {
        var host = new FakeHost(Start);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false);
        var a = new ClassicArenaActivity();
        Assert.Equal("done (4)", DayKinds.Stamp(new DayItem("chores:pass", "Chores", "Pass", DayState.Done, 4), a, ctx).Status);
        Assert.Equal("not done yet", DayKinds.Stamp(new DayItem("chores:cleanup", "Chores", "Gear clean-up", DayState.Todo, 0, 1), a, ctx).Status);
        Assert.Equal("unable: the dot stays lit", DayKinds.Stamp(new DayItem("chores:pit", "Chores", "Pit", DayState.Cannot, 0, 0, "the dot stays lit"), a, ctx).Status);
        var kept = DayKinds.Stamp(new DayItem("chores:cleanup", "Chores", "Gear clean-up", DayState.Done, 0, 0, null, default, "", "sold 4 piece(s)"), a, ctx);
        Assert.Equal((DayKinds.Chores, "sold 4 piece(s)"), (kept.Kind, kept.Status));   // an area's own status is kept
    }

    [Fact]
    public void The_chores_report_a_job_result_into_the_record()
    {
        var day = DayRecord.New(Start);
        day.Jobs["cleanup"] = new DayJob("gear clean-up: sold 4 piece(s)", Start);
        var back = System.Text.Json.JsonSerializer.Deserialize<DayRecord>(System.Text.Json.JsonSerializer.Serialize(day, AutoplayJson.Options), AutoplayJson.Options)!;
        Assert.Equal("gear clean-up: sold 4 piece(s)", back.Jobs["cleanup"].Text);
        Assert.True(back.IsDay(back.Jobs["cleanup"].AtUtc));
    }
}
