using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 7: the per-account day record (updates, carry-on across a restart, a new game day) and what a new bot no longer redoes.</summary>
public class BotRound7DayTests
{
    private static readonly DateTime Start = new(2026, 11, 25, 11, 0, 0, DateTimeKind.Utc);   // after the 10:00 UTC reset (bot round 41: the game day rolls there)

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static DayRecord Read(FakeHost host) => System.Text.Json.JsonSerializer.Deserialize<DayRecord>(host.DayJson!, AutoplayJson.Options)!;

    private static (FakeHost Host, FakeArenaGame Game, AutoplayEngine Engine) MakeArena(TimeSpan stopAfter)
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true }, Pacing = new PacingSettings { SessionMinutes = 0 } },
        };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h => { if (h.UtcNow - Start >= stopAfter) h.Stop = true; };
        return (host, game, new AutoplayEngine([new ClassicArenaActivity()], game, host, false));
    }

    private static int Fights(FakeArenaGame g) => g.Calls.Count(c => c.StartsWith("fight ", StringComparison.Ordinal));

    [Fact]
    public async Task The_day_record_follows_the_arena_and_a_new_bot_carries_on_from_it()
    {
        var (host, game, engine) = MakeArena(TimeSpan.FromMinutes(25));
        await engine.RunAsync(once: false, Limit());
        var first = Read(host);
        var fights = Fights(game);
        Assert.True(fights > 0);
        Assert.Equal(fights, first.Get(ClassicArenaActivity.AreaId)!.Done);
        Assert.Equal("2026-11-25", first.Date);

        // The next bot on the account (a rotation) reads the record and goes on counting.
        host.Stop = false;
        var start = host.UtcNow;
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromMinutes(40)) h.Stop = true; };
        game.Tokens = 5;
        await new AutoplayEngine([new ClassicArenaActivity()], game, host, false).RunAsync(once: false, Limit());
        var more = Fights(game) - fights;
        Assert.True(more > 0);
        Assert.Equal(fights + more, Read(host).Get(ClassicArenaActivity.AreaId)!.Done);
    }

    [Fact]
    public async Task A_new_game_day_starts_a_new_record_with_nothing_carried_over()
    {
        var (host, game, engine) = MakeArena(TimeSpan.FromMinutes(15));
        await engine.RunAsync(once: false, Limit());
        var day1 = Read(host);
        Assert.True(day1.Get(ClassicArenaActivity.AreaId)!.Done > 0);

        host.Stop = false;
        host.UtcNow = new DateTime(2026, 11, 26, 10, 5, 0, DateTimeKind.Utc);   // the game day turned (the 10:00 UTC reset)
        var start = host.UtcNow;
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromMinutes(1)) h.Stop = true; };
        game.Tokens = 0;
        await new AutoplayEngine([new ClassicArenaActivity()], game, host, false).RunAsync(once: false, Limit());
        var day2 = Read(host);
        Assert.Equal("2026-11-26", day2.Date);
        Assert.True(day2.Get(ClassicArenaActivity.AreaId)!.Done < day1.Get(ClassicArenaActivity.AreaId)!.Done);
    }

    [Fact]
    public void An_item_updates_in_place_and_a_done_count_never_goes_down()
    {
        var day = DayRecord.New(Start);
        day.Upsert(new DayItem("energy:a", "Energy", "Arcane Keep Super Raid", DayState.Todo, 1, 2, "next"), Start);
        day.Upsert(new DayItem("energy:a", "Energy", "Arcane Keep Super Raid", DayState.Todo, 2, 1, "next"), Start.AddMinutes(3));
        day.Upsert(new DayItem("energy:a", "Energy", "Arcane Keep Super Raid", DayState.Done, 0, 0), Start.AddMinutes(6));   // a new bot that counted 0 runs
        Assert.Single(day.Items);
        var item = day.Get("energy:a")!;
        Assert.Equal(DayState.Done, item.State);
        Assert.Equal(2, item.Done);
        Assert.Equal(Start.AddMinutes(6), item.UpdatedUtc);
        Assert.True(day.IsDone("energy:a"));
        day.Bump("classic-arena:battles", 3);
        day.Bump("classic-arena:battles", 0);
        day.Bump("classic-arena:battles", 2);
        Assert.Equal(5, day.Count("classic-arena:battles"));
        Assert.Equal((1, 0, 0), day.Totals());
    }

    [Fact]
    public void The_record_is_one_file_per_account_and_day_and_another_days_file_is_not_taken()
    {
        var dir = Path.Combine(Path.GetTempPath(), "day-record-" + Guid.NewGuid().ToString("N"));
        try
        {
            var day = DayRecord.New(Start);
            day.Upsert(new DayItem("chores:checkin", "Chores", "Clan check-in", DayState.Done, 1, 0), Start);
            day.Save(dir);
            Assert.True(File.Exists(Path.Combine(dir, "autoplay", "today-2026-11-25.json")));
            Assert.True(DayRecord.LoadOrNew(dir, Start.AddHours(5)).IsDone("chores:checkin"));
            Assert.Empty(DayRecord.LoadOrNew(dir, Start.AddDays(1)).Items);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void The_quest_counts_say_done_of_all_and_how_many_the_bot_cannot_do()
    {
        var board = new QuestBoard(Start, [
            new("Daily", "Fight in Classic Arena 5 times", "5/5", "ArenaBattle", true), new("Daily", "Summon 3 Champions", "1/3", "Summon", false),
            new("Daily", "Buy an item", "0/1", "Other", false), new("Weekly", "Use 500 Energy", "120/500", "UseEnergy", false), new("Monthly", "Win 20 battles", "20/20", "ArenaWin", true)]);
        var open = new QuestSnapshot(Start, [new("Daily", "Summon 3 Champions", "1/3", "Summon", true, null), new("Daily", "Buy an item", "0/1", "Other", false, "not built"),
            new("Weekly", "Use 500 Energy", "120/500", "UseEnergy", true, null)]);
        var tabs = DayQuests.Summarize(board, open);
        Assert.Equal(new DayQuestTab("Daily", 1, 3, 1), tabs[0]);
        Assert.Equal(new DayQuestTab("Weekly", 0, 1, 0), tabs[1]);
        Assert.Equal(new DayQuestTab("Monthly", 1, 1, 0), tabs[2]);
    }

    private sealed class Quests : IFreeRewardsGame
    {
        public int Reads { get; private set; }
        public bool Dot { get; set; }
        public Task<int> CollectPlaytimeGiftsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public Task<bool> QuestDotAsync(CancellationToken ct) => Task.FromResult(Dot);
        public Task<QuestPass> QuestPassAsync(bool claim, bool dryRun, CancellationToken ct, bool claimMissions = true)
        {
            Reads++;
            return Task.FromResult(new QuestPass(0, [new QuestRead(1, "Daily", "Fight in Classic Arena 5 times", "FightInArenaBattles", "2/5", false, false),
                new QuestRead(2, "Daily", "Buy an item", null, "0/1", false, false)]));
        }
    }

    private static FakeHost QuestHost() => new(Start)
    {
        Settings = new AutoplaySettings { Enabled = true, FreeRewards = new FreeRewardsSettings { Enabled = true }, Quests = new QuestSettings { Enabled = true } },
    };

    private static PlayContext QuestCtx(FakeHost host, DayRecord day)
    {
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add) { Day = day };
        return ctx;
    }

    [Fact]
    public async Task A_new_bot_does_not_open_the_quests_when_today_s_record_knows_the_board_and_no_dot_is_lit()
    {
        var host = QuestHost();
        var game = new Quests();
        var activity = new FreeRewardsActivity(game);
        var first = QuestCtx(host, DayRecord.New(Start));
        first.QuestsStale = true;
        await activity.RunTurnAsync(first, CancellationToken.None);
        Assert.Equal(1, game.Reads);
        Assert.True(first.Day.QuestsKnown);
        Assert.Contains(first.Day.Needs, n => n.Kind == QuestNeedKind.ArenaBattle && n.Remaining == 3);

        // The next bot (same day, an hour later): the record comes from its file, the quests are not opened, the playable one is still planned.
        var json = System.Text.Json.JsonSerializer.Serialize(first.Day, AutoplayJson.Options);
        host.UtcNow = Start.AddHours(1);
        var second = QuestCtx(host, System.Text.Json.JsonSerializer.Deserialize<DayRecord>(json, AutoplayJson.Options)!);
        second.QuestsStale = true;
        second.Day.QuestsDirty = false;   // a fresh bot's own start is not a quest change
        await activity.RunTurnAsync(second, CancellationToken.None);
        Assert.Equal(1, game.Reads);
        Assert.False(second.QuestsStale);
        Assert.Contains(second.QuestNeeds, n => n.Kind == QuestNeedKind.ArenaBattle && n.Remaining == 3);
    }

    [Fact]
    public async Task A_lit_quest_dot_or_a_quest_fight_since_the_read_makes_the_new_bot_read_again()
    {
        var host = QuestHost();
        var game = new Quests();
        var activity = new FreeRewardsActivity(game);
        var first = QuestCtx(host, DayRecord.New(Start));
        first.QuestsStale = true;
        await activity.RunTurnAsync(first, CancellationToken.None);
        host.UtcNow = Start.AddHours(1);

        game.Dot = true;                                          // something to claim, or finished on another device
        var lit = QuestCtx(host, first.Day);
        lit.QuestsStale = true;
        lit.Day.QuestsDirty = false;
        await activity.RunTurnAsync(lit, CancellationToken.None);
        Assert.Equal(2, game.Reads);

        game.Dot = false;
        var fought = QuestCtx(host, first.Day);
        fought.QuestsStale = true;                               // a quest fight sets this: the record is dirty
        Assert.True(fought.Day.QuestsDirty);
        await activity.RunTurnAsync(fought, CancellationToken.None);
        Assert.Equal(3, game.Reads);
        Assert.False(fought.Day.QuestsDirty);
    }

    private sealed class Jobs : IChoresGame
    {
        public int Passes { get; private set; }
        public Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct) => Task.FromResult(false);
        public Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public bool MasteryRequested() => false;
        public Task<string> ApplyMasteriesAsync(CancellationToken ct) => Task.FromResult("");
        public Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct) { Passes++; return Task.FromResult(0); }
        public Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
        public Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct, int attemptsLeft = 1) => Task.FromResult<ArtifactOutcome?>(null);
    }

    [Fact]
    public async Task A_new_bot_does_not_visit_a_pass_whose_dot_stays_lit_with_nothing_to_claim()
    {
        // 9 of 29 starts in the logs: the Pass visit claimed nothing, the dot was still lit, and the next bot went again.
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, Chores = new ChoresSettings { Enabled = true, ClanCheckIn = false, MarketShards = false, ArtifactUpgrades = false, TavernLevelUps = false, Cleanup = new() { Enabled = false } } },
        };
        var jobs = new Jobs();
        IReadOnlyList<(string Button, string Dot)> dots = [("EventsButton", "Indicator_h")];
        var chores = new ChoresActivity(jobs);
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        chores.LookAtDots(ctx, dots, fromArrival: true);
        Assert.True(chores.RewardsBrought(ctx));
        await chores.RunTurnAsync(ctx, CancellationToken.None);
        chores.LookAtDots(ctx, dots, fromArrival: true);                 // judged at the next look: nothing claimed, dot lit
        Assert.False(chores.RewardsBrought(ctx));
        var saved = chores.SaveState()!;

        host.UtcNow = Start.AddMinutes(30);
        var next = new ChoresActivity(jobs);
        next.LoadState(saved, host.UtcNow);
        var ctx2 = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        next.LookAtDots(ctx2, dots, fromArrival: true);
        Assert.False(next.RewardsBrought(ctx2));
        Assert.Equal(1, jobs.Passes);
        Assert.Contains(next.DayItems(ctx2)!, i => i.Id == "chores:pass" && i.State == DayState.Cannot);
    }
}
