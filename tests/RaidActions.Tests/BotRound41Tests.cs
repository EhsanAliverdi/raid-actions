using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>
/// Bot round 41: playtime gifts. The button's countdown shows the NEXT threshold while a reached gift waits (the log of 165181897: "none ready (timer 4m 9s)" at
/// 23:32, then "timer 45m 1s" at 23:53 with no collect), so "ready" is the button's red dot (the indicator), and the next look is at the countdown's end.
/// The day record rolls at the 10:00 UTC reset.
/// </summary>
public class BotRound41Tests
{
    [Theory]
    [InlineData("timer 4m 9s", 249)]
    [InlineData("45m 1s", 2701)]
    [InlineData("timer 1h 2m 3s", 3723)]
    [InlineData("timer 12s (ready not read)", 12)]
    [InlineData("2d 1h", 176400)]
    public void The_countdown_text_is_read_as_a_time(string text, double seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), GiftTimer.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ready")]
    [InlineData("timer ")]
    [InlineData("timer 0m 0s")]
    public void No_countdown_gives_no_time(string? text) => Assert.Null(GiftTimer.Parse(text));

    [Fact]
    public void The_next_look_is_the_countdowns_end_plus_a_margin_within_a_minute_and_a_day()
    {
        var now = new DateTime(2026, 11, 26, 12, 32, 44, DateTimeKind.Utc);
        Assert.Equal(now + TimeSpan.FromSeconds(249 + 20), GiftTimer.NextCheck(now, TimeSpan.FromSeconds(249)));
        Assert.Equal(now + TimeSpan.FromMinutes(1), GiftTimer.NextCheck(now, TimeSpan.FromSeconds(3)));
        Assert.Equal(now + TimeSpan.FromDays(1), GiftTimer.NextCheck(now, TimeSpan.FromDays(3)));
    }

    private static readonly DateTime Start = new(2026, 11, 26, 12, 32, 44, DateTimeKind.Utc);   // 23:32:44 local (AEDT) on 165181897

    private sealed class CountdownGame : IFreeRewardsGame
    {
        public List<DateTime> Looks { get; } = [];
        public Func<TimeSpan?> Timer { get; set; } = () => TimeSpan.FromSeconds(249);
        public int Ready { get; set; }
        public TimeSpan? NextGiftIn { get; private set; }
        public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

        public Task<int> CollectPlaytimeGiftsAsync(bool dryRun, CancellationToken ct)
        {
            Looks.Add(Now());
            var n = Ready;
            Ready = 0;
            NextGiftIn = Timer();
            return Task.FromResult(n);
        }

        public Task<QuestPass> QuestPassAsync(bool claim, bool dryRun, CancellationToken ct, bool claimMissions = true) => Task.FromResult(new QuestPass(0, []));
    }

    private static FakeHost HostAt() => new(Start)
    {
        Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, FreeRewards = new FreeRewardsSettings { Enabled = true } },
    };

    [Fact]
    public async Task The_next_look_is_at_the_countdowns_end_not_after_a_fixed_interval()
    {
        // Live 26 Nov, 165181897: looks at 23:32 (timer 4m 9s) and 23:53 (45m 1s): the gift that came due at 23:36 waited 17 minutes. Now the look after
        // the first is at 23:36:53 (4m 9s + 20 s).
        var host = HostAt();
        var game = new CountdownGame { Now = () => host.UtcNow };
        var calls = 0;
        game.Timer = () => ++calls == 1 ? TimeSpan.FromSeconds(249) : TimeSpan.FromMinutes(45);
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(10)) h.Stop = true; };
        var engine = new AutoplayEngine([new FreeRewardsActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Equal(2, game.Looks.Count);
        Assert.InRange((game.Looks[1] - Start).TotalSeconds, 269, 290);
        Assert.Contains(host.Events, e => e.Text.StartsWith("next playtime gift in 4m 9s", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_look_that_read_no_countdown_keeps_the_fixed_interval()
    {
        var host = HostAt();
        var game = new CountdownGame { Now = () => host.UtcNow, Timer = () => null };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromMinutes(10)) h.Stop = true; };
        await new AutoplayEngine([new FreeRewardsActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Single(game.Looks);
    }

    [Fact]
    public void The_saved_state_keeps_the_next_look_for_the_next_bot()
    {
        var a = new FreeRewardsActivity(new CountdownGame());
        var at = Start.AddMinutes(4);
        var json = System.Text.Json.JsonSerializer.Serialize(new { CheckedAt = Start, QuestAt = Start, LastQuestText = (string?)null, GiftsAt = (DateTime?)at }, AutoplayJson.Options);
        a.LoadState(json, Start);
        Assert.Contains("GiftsAt", a.SaveState()!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(at.ToString("yyyy-MM-ddTHH:mm"), a.SaveState()!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026-11-26T09:59:59Z", "2026-11-25")]
    [InlineData("2026-11-26T10:00:00Z", "2026-11-26")]
    [InlineData("2026-11-26T21:51:32Z", "2026-11-26")]
    [InlineData("2026-11-25T21:51:32Z", "2026-11-25")]
    [InlineData("2026-11-27T05:00:00Z", "2026-11-26")]
    public void The_day_record_rolls_at_the_reset_not_at_UTC_midnight(string utc, string day) =>
        Assert.Equal(day, DayRecord.DateOf(DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind)));

    [Fact]
    public void Gifts_collected_before_the_reset_are_in_the_old_days_record_and_after_it_in_the_new_ones()
    {
        // 165181897: 10 gifts at 21:51Z on 25 Nov (game day 25); the first gifts of game day 26 were taken at 18:12Z on 26 Nov.
        var before = DayRecord.New(new DateTime(2026, 11, 25, 21, 51, 32, DateTimeKind.Utc));
        before.Bump("free-rewards:gifts", 10);
        var after = DayRecord.New(new DateTime(2026, 11, 26, 18, 12, 7, DateTimeKind.Utc));
        Assert.NotEqual(before.Date, after.Date);
        Assert.Equal(0, after.Count("free-rewards:gifts"));
        Assert.True(after.IsDay(new DateTime(2026, 11, 27, 9, 0, 0, DateTimeKind.Utc)));
        Assert.False(after.IsDay(new DateTime(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Between_midnight_and_the_reset_a_copy_under_the_UTC_date_keeps_the_banner_on_the_current_game_day()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot41-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTime(2026, 11, 27, 5, 0, 0, DateTimeKind.Utc);   // game day 26
            var day = DayRecord.New(now);
            day.Bump("free-rewards:gifts", 3);
            Directory.CreateDirectory(Path.Combine(dir, AutoplaySettings.Folder));
            day.Save(dir, now);
            Assert.True(File.Exists(DayRecord.PathIn(dir, "2026-11-26")));
            Assert.True(File.Exists(DayRecord.PathIn(dir, "2026-11-27")));          // the banner's file
            // The bot at the reset starts a new day and never takes the copy for it.
            var reset = new DateTime(2026, 11, 27, 10, 0, 1, DateTimeKind.Utc);
            var next = DayRecord.LoadOrNew(dir, reset);
            Assert.Equal("2026-11-27", next.Date);
            Assert.Equal(0, next.Count("free-rewards:gifts"));
            // After the reset the two names are the same: no copy.
            File.Delete(DayRecord.PathIn(dir, "2026-11-27"));
            next.Save(dir, reset);
            Assert.True(File.Exists(DayRecord.PathIn(dir, "2026-11-27")));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
