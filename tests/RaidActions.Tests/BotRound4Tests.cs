using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 4: no trip without a key, the Keep rows last, and the stage's team that stays (docs/BOT-ROUNDS.md).</summary>
public class BotRound4Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);

    // ----- keys before leaving the village

    [Fact]
    public void Nothing_to_spend_and_nothing_due_means_no_trip()
    {
        Assert.NotNull(KeyGate.NothingToDo("Tag Team Arena", 0, 0, inboxDue: false, refreshDue: false));
        Assert.Null(KeyGate.NothingToDo("Tag Team Arena", 0, 0, inboxDue: true, refreshDue: false));
        Assert.Null(KeyGate.NothingToDo("Tag Team Arena", 0, 0, inboxDue: false, refreshDue: true));
        Assert.Null(KeyGate.NothingToDo("Tag Team Arena", 3, 3, inboxDue: false, refreshDue: false));
        Assert.Contains("not opened", KeyGate.NoKey("Iron Twins keys", 0, 1)!);
        Assert.Null(KeyGate.NoKey("Energy", 40, 20, keep: 20));
    }

    [Fact]
    public void An_empty_inbox_visit_waits_four_hours_one_that_took_something_an_hour()
    {
        Assert.Equal(Start + TimeSpan.FromHours(4), KeyGate.InboxNext(Start, 0));
        Assert.Equal(Start + TimeSpan.FromHours(1), KeyGate.InboxNext(Start, 2));
    }

    [Fact]
    public void The_free_refresh_is_due_when_offered_or_its_timer_ran_out()
    {
        ArenaBoard Board(bool free, TimeSpan? left) => new(Start, [], free, left);
        Assert.True(KeyGate.FreeRefreshMayBeDue(Board(true, null), Start));
        Assert.False(KeyGate.FreeRefreshMayBeDue(Board(false, TimeSpan.FromMinutes(15)), Start + TimeSpan.FromMinutes(5)));
        Assert.True(KeyGate.FreeRefreshMayBeDue(Board(false, TimeSpan.FromMinutes(15)), Start + TimeSpan.FromMinutes(16)));
        Assert.False(KeyGate.FreeRefreshMayBeDue(Board(false, null), Start + TimeSpan.FromHours(2)));
        Assert.True(KeyGate.FreeRefreshMayBeDue(Board(false, null), Start + TimeSpan.FromHours(7)));
    }

    private sealed class NoTokenTag(Func<DateTime> now) : ITagArenaGame
    {
        public int Opens, InboxVisits;
        public Task<double> ReadTagTokensAsync(CancellationToken ct) => Task.FromResult(0.0);
        public Task<ArenaBoard> OpenTagArenaAsync(CancellationToken ct) { Opens++; return Task.FromResult(new ArenaBoard(now(), [new(1, "big", 900_000, OpponentStatus.None, true)], false, TimeSpan.FromDays(1))); }
        public Task<BattleOutcome> FightTagOpponentAsync(long userId, bool dryRun, CancellationToken ct) => throw new InvalidOperationException("no token");
        public Task<ArenaBoard?> RefreshTagFreeAsync(bool dryRun, CancellationToken ct) => Task.FromResult<ArenaBoard?>(null);
        public Task<int> CollectInboxTagTokensAsync(bool dryRun, CancellationToken ct) { InboxVisits++; return Task.FromResult(0); }
    }

    [Fact]
    public async Task Tag_Team_with_no_token_opens_the_arena_once_and_visits_the_inbox_every_four_hours_not_every_hour()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, TagArena = new ClassicArenaSettings { Enabled = true, MaxOpponentPower = 300_000 } },
        };
        var game = new NoTokenTag(() => host.UtcNow);
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromHours(9)) h.Stop = true; };
        await new AutoplayEngine([new TagArenaActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        Assert.Equal(1, game.Opens);                        // the board was never seen: one look; afterwards no token, no refresh due: not opened
        Assert.InRange(game.InboxVisits, 1, 4);              // 9 hours: at 0, 4 and 8 hours (was every hour)
        Assert.Contains(host.Events, e => e.Area == TagArenaActivity.AreaId && e.Kind == "skip" && e.Text.Contains("not opened"));
    }

    private sealed class NoTokenLive : ILiveArenaGame
    {
        public int Reads;
        public Task<double?> ReadLiveTokensAsync(CancellationToken ct) => Task.FromResult<double?>(0);
        public Task<LiveArenaState> ReadLiveArenaAsync(CancellationToken ct) { Reads++; return Task.FromResult(new LiveArenaState(true, false)); }
        public Task<BattleOutcome> PlayLiveArenaAsync(LiveArenaSettings s, bool dryRun, CancellationToken ct) => throw new InvalidOperationException("no token");
        public Task<int> CollectLiveArenaRewardsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
    }

    [Fact]
    public async Task Live_Arena_with_no_token_is_opened_once_for_its_rewards_then_left_alone_for_four_hours()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, LiveArena = new LiveArenaSettings { Enabled = true } },
        };
        var game = new NoTokenLive();
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromHours(3)) h.Stop = true; };
        await new AutoplayEngine([new LiveArenaActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        Assert.Equal(1, game.Reads);
    }

    private sealed class TokenLive(int tokens) : ILiveArenaGame
    {
        public int Tokens = tokens;
        public List<DateTime> Matches { get; } = [];
        public Func<DateTime> Now = () => DateTime.MinValue;
        public Task<double?> ReadLiveTokensAsync(CancellationToken ct) => Task.FromResult<double?>(Tokens);
        public Task<LiveArenaState> ReadLiveArenaAsync(CancellationToken ct) => Task.FromResult(new LiveArenaState(true, Tokens > 0));
        public Task<BattleOutcome> PlayLiveArenaAsync(LiveArenaSettings s, bool dryRun, CancellationToken ct)
        {
            if (Tokens < 1) return Task.FromResult(new BattleOutcome(BattleResult.NotStarted, "out of Live Arena tokens"));
            Tokens--; Matches.Add(Now());
            return Task.FromResult(new BattleOutcome(BattleResult.Victory, "won"));
        }
        public Task<int> CollectLiveArenaRewardsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
    }

    [Fact]
    public async Task Live_Arena_plays_five_in_a_row_and_the_next_row_at_once()
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, LiveArena = new LiveArenaSettings { Enabled = true } },
        };
        var game = new TokenLive(7);
        game.Now = () => host.UtcNow;
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromHours(2)) h.Stop = true; };
        var live = new LiveArenaActivity(game);
        await new AutoplayEngine([live], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        Assert.Equal(7, game.Matches.Count);
        // All 7 within minutes of each other (no half-hour wait between matches or rows).
        Assert.True(game.Matches[^1] - game.Matches[0] < TimeSpan.FromMinutes(10), $"{game.Matches[0]:HH:mm} .. {game.Matches[^1]:HH:mm}");
    }

    // ----- the Keep rows come last

    private static EnergyTarget Row(string id, string region, int? stage = null, bool food = false, bool progress = false) =>
        new() { Id = id, Area = "Dungeon", Region = region, Difficulty = "Normal", Stage = stage, Food = food, Progress = progress };

    private static readonly List<EnergyTarget> Rows =
    [
        Row("keep-affinity", EnergyPlaces.AnyKeep), Row("keep-arcane", "ArcaneKeep"), Row("push-keep-arcane", "ArcaneKeep", 20, progress: true),
        Row("push-dragon", "DragonsLair", 25), Row("farm", "Region12", 3, food: true),
    ];

    [Fact]
    public void Keep_rows_go_after_the_other_rows_and_before_the_food_farm()
    {
        var ordered = EnergyOrder.KeepRowsLast(Rows, keepRowsLast: true, questNeedsKeep: false).Select(t => t.Id).ToList();
        Assert.Equal(["push-keep-arcane", "push-dragon", "keep-affinity", "keep-arcane", "farm"], ordered);
    }

    [Fact]
    public void Keep_rows_keep_their_place_when_the_setting_is_off_or_a_quest_needs_a_keep()
    {
        var original = Rows.Select(t => t.Id).ToList();
        Assert.Equal(original, EnergyOrder.KeepRowsLast(Rows, false, false).Select(t => t.Id));
        Assert.Equal(original, EnergyOrder.KeepRowsLast(Rows, true, true).Select(t => t.Id));
        Assert.True(EnergyOrder.QuestNeedsKeep([new QuestNeed(QuestNeedKind.DungeonBoss, 1, "Clear Stage 1 or higher of the Arcane Keep", "Daily", true, "ArcaneKeep", 1)]));
        Assert.False(EnergyOrder.QuestNeedsKeep([new QuestNeed(QuestNeedKind.DungeonBoss, 1, "Beat a Dungeon Boss", "Daily", true)]));
        Assert.True(new BotOptions().KeepRowsLast);
    }

    // ----- the stage's team

    private static readonly List<int> Won = [793, 1, 3, 201, 1315];
    private static readonly List<int> Bot = [793, 1, 3816, 3658, 1315];

    private static StageTeamDecision Decide(StageTeamEntry? e, IReadOnlyList<int> shown, Func<IReadOnlyList<List<int>>, List<int>?>? alt = null, params List<int>[] elsewhere) =>
        StageTeamMemory.Decide(e, shown, 5, elsewhere, alt ?? (_ => throw new InvalidOperationException("no alternative was asked for")), Start);

    [Fact]
    public void The_team_that_last_won_stays_even_when_the_bot_would_pick_another()
    {
        var e = StageTeamMemory.Record(null, Won, won: true, Start);
        var d = Decide(e, Won);
        Assert.Equal(Won, d.Team);
        Assert.Contains("last won", d.Why);
    }

    [Fact]
    public void A_team_found_on_a_first_visit_is_fielded_but_is_not_a_winner()
    {
        var d = Decide(null, Won);
        Assert.Equal(Won, d.Team);
        Assert.Null(d.Entry!.LastWon);
        var lost = StageTeamMemory.Record(d.Entry, Won, won: false, Start);  // it loses: nothing to go back to as a winner
        Assert.Null(lost.LastWon);
        Assert.Equal(1, lost.Losses);
    }

    [Fact]
    public void A_team_set_by_hand_stands_and_becomes_the_stages_team()
    {
        var e = StageTeamMemory.Record(null, Bot, won: false, Start);        // the bot lost with its pick once
        var d = Decide(e, Won);                                               // the player put another team on the screen
        Assert.Equal(Won, d.Team);
        Assert.True(d.Entry!.Hand);
        Assert.Equal(0, d.Entry.Losses);
        Assert.Equal(Won, d.Entry.LastWon);
        Assert.Equal(Won, Decide(d.Entry, Won).Team);                        // and it stays on the next visit
    }

    [Fact]
    public void A_team_the_bot_fielded_at_another_stage_of_the_dungeon_is_not_a_hand_set_team()
    {
        var e = StageTeamMemory.Record(null, Won, won: true, Start);
        var d = Decide(e, Bot, alt: null, elsewhere: Bot);                    // the game carried the stage-5 team over to stage 6
        Assert.Equal(Won, d.Team);
        Assert.False(d.Entry!.Hand);
    }

    [Fact]
    public void A_screen_with_missing_champions_is_not_a_player_choice()
    {
        var d = Decide(StageTeamMemory.Record(null, Won, true, Start), [793, 1]);
        Assert.Equal(Won, d.Team);
    }

    [Fact]
    public void After_two_losses_in_a_row_another_team_only_when_the_simulator_forecasts_a_win()
    {
        var e = StageTeamMemory.Record(StageTeamMemory.Record(StageTeamMemory.Record(null, Won, true, Start), Won, false, Start), Won, false, Start);
        Assert.Equal(2, e.Losses);
        List<List<int>>? asked = null;
        var better = new List<int> { 793, 1, 3, 70, 1315 };
        var d = Decide(e, Won, skip => { asked = [.. skip]; return better; });
        Assert.Equal(better, d.Team);
        Assert.True(d.Entry!.Trial);
        Assert.Contains(asked!, t => StageTeamMemory.Same(t, Won));
        // no forecast over 50%: the current team stays (never an untested variant)
        Assert.Equal(Won, Decide(e, Won, _ => null).Team);
    }

    [Fact]
    public void One_loss_changes_nothing()
    {
        var e = StageTeamMemory.Record(StageTeamMemory.Record(null, Won, true, Start), Won, false, Start);
        Assert.Equal(Won, Decide(e, Won).Team);   // the alternative callback throws if asked
    }

    [Fact]
    public void A_team_on_trial_that_loses_once_goes_back_to_the_last_winner_when_nothing_else_forecasts_a_win()
    {
        var e = StageTeamMemory.Record(StageTeamMemory.Record(StageTeamMemory.Record(null, Won, true, Start), Won, false, Start), Won, false, Start);
        var trial = Decide(e, Won, _ => Bot).Entry!;
        var afterLoss = StageTeamMemory.Record(trial, Bot, won: false, Start);
        Assert.Equal(1, afterLoss.Losses);
        Assert.True(afterLoss.Trial);
        var back = Decide(afterLoss, Bot, _ => null);
        Assert.Equal(Won, back.Team);
        Assert.False(back.Entry!.Trial);
        // a win on trial makes it the stage's team
        var wonOnTrial = StageTeamMemory.Record(trial, Bot, won: true, Start);
        Assert.Equal(Bot, Decide(wonOnTrial, Bot).Team);
        Assert.Empty(wonOnTrial.Lost);
    }

    [Fact]
    public void Without_a_memory_a_short_screen_gets_the_default_pick_and_a_full_one_stands()
    {
        Assert.Null(Decide(null, [793, 1]).Team);          // two of five champions: nobody's choice
        var d = Decide(null, Won);                         // a full team the bot never fielded: the player's
        Assert.Equal(Won, d.Team);
        Assert.True(d.Entry!.Hand);
    }

    [Fact]
    public void The_book_is_saved_and_read_back_and_finds_the_teams_of_the_same_dungeon()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot4-" + Guid.NewGuid().ToString("N"));
        try
        {
            var book = new Dictionary<string, StageTeamEntry>
            {
                [StageTeamMemory.KeyOf("DragonsLair", "Hard", 6)] = StageTeamMemory.Record(null, Won, true, Start),
                [StageTeamMemory.KeyOf("DragonsLair", "Hard", 5)] = StageTeamMemory.Record(null, Bot, true, Start),
                [StageTeamMemory.KeyOf("DragonsLair", "Normal", 6)] = StageTeamMemory.Record(null, [9, 8, 7, 6, 5], true, Start),
            };
            StageTeamMemory.Save(dir, book);
            var back = StageTeamMemory.Load(dir);
            Assert.Equal(3, back.Count);
            var elsewhere = StageTeamMemory.RegionFielded(back, StageTeamMemory.KeyOf("DragonsLair", "Hard", 6));
            Assert.Single(elsewhere);
            Assert.Equal(Bot, elsewhere[0]);
            Assert.True(BotOptions.Load(dir).StageTeamMemory);   // no options file: the defaults
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    // ----- the turn counts only the time the bot plays

    [Fact]
    public void Time_with_no_bot_running_is_not_part_of_the_turn()
    {
        var started = Start;
        var now = Start + TimeSpan.FromHours(5);
        var beat = new TurnClock.Beat(7, Start + TimeSpan.FromMinutes(20));            // the last sign of life, 20 minutes into the turn
        var gap = TurnClock.Gap(beat, 7, now);
        Assert.Equal(TimeSpan.FromMinutes(280), gap);
        var shifted = TurnClock.ShiftedStart(started, gap, now);
        Assert.Equal(started + gap, shifted);                                          // 20 minutes of the 45 are used, 25 are left
        Assert.True(now - shifted < TimeSpan.FromMinutes(45) || now - shifted == TimeSpan.FromMinutes(20));
        Assert.Equal(TimeSpan.FromMinutes(20), now - shifted);
    }

    [Fact]
    public void A_restart_or_deploy_of_seconds_is_not_a_gap_and_another_accounts_beat_is_ignored()
    {
        Assert.Equal(TimeSpan.Zero, TurnClock.Gap(new TurnClock.Beat(7, Start), 7, Start + TimeSpan.FromSeconds(90)));
        Assert.Equal(TimeSpan.Zero, TurnClock.Gap(new TurnClock.Beat(8, Start), 7, Start + TimeSpan.FromHours(3)));
        Assert.Equal(TimeSpan.Zero, TurnClock.Gap(null, 7, Start));
        Assert.Equal(Start + TimeSpan.FromHours(1), TurnClock.ShiftedStart(Start, TimeSpan.FromHours(9), Start + TimeSpan.FromHours(1)));   // never past now
    }

    [Fact]
    public void The_heartbeat_is_saved_and_read_back()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot4-" + Guid.NewGuid().ToString("N"));
        try
        {
            TurnClock.Save(dir, new TurnClock.Beat(7, Start));
            Assert.Equal(new TurnClock.Beat(7, Start), TurnClock.Load(dir));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    // ----- the status in more exact words

    [Fact]
    public void Status_names_the_area_the_search_and_the_end_of_a_wait()
    {
        var (now, _) = AutoplayEngine.StatusWords("playing", "STEP going to Dragon's Lair Hard 6", "", null, "Energy", "picking a team for Dragon's Lair Hard 6 (42 s, best so far 63% win)");
        Assert.StartsWith("Energy: going to", now);
        Assert.Contains("picking a team for Dragon's Lair Hard 6 (42 s, best so far 63% win)", now);
        var (_, detail) = AutoplayEngine.StatusWords("waiting", null, "no key to spend", Start, "Hydra", null);
        Assert.Contains("until", detail);
        Assert.Equal("already there", AutoplayEngine.StatusWords("waiting", null, "already there", null, null, null).Detail);
    }
}
