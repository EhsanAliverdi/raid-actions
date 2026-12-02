using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Live Arena's open hours (plan/live-arena.md, 2026-12-03): the static data's four daily windows, UTC.</summary>
public class LiveArenaScheduleTests
{
    private static DateTime At(int day, int h, int m = 0) => new(2026, 12, day, h, m, 0, DateTimeKind.Utc);
    private static readonly LiveArenaSchedule S = LiveArenaSchedule.Default;

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(3, 59, true)]
    [InlineData(4, 0, false)]
    [InlineData(5, 30, false)]
    [InlineData(6, 0, true)]
    [InlineData(10, 0, false)]
    [InlineData(15, 59, true)]
    [InlineData(17, 0, false)]
    [InlineData(21, 59, true)]
    [InlineData(22, 0, false)]
    [InlineData(23, 30, false)]
    public void Open_by_the_four_daily_windows(int h, int m, bool open) => Assert.Equal(open, S.IsOpen(At(3, h, m)));

    [Fact]
    public void Next_opening_and_closing()
    {
        Assert.Equal(At(3, 6), S.NextOpen(At(3, 4, 30)));
        Assert.Equal(At(3, 12), S.NextOpen(At(3, 6)));
        Assert.Equal(At(4, 0), S.NextOpen(At(3, 22, 0)));   // over midnight
        Assert.Equal(At(4, 0), S.NextOpen(At(3, 23, 59)));
        Assert.Equal(At(3, 10), S.CloseAt(At(3, 7)));
        Assert.Null(S.CloseAt(At(3, 11)));
        Assert.Equal("open until 16:00 UTC", S.Say(At(3, 13)));
        Assert.Equal("closed until 18:00 UTC", S.Say(At(3, 17)));
    }

    [Fact]
    public void A_window_over_midnight_is_one_window()
    {
        var night = new LiveArenaSchedule([(TimeSpan.FromHours(22), TimeSpan.FromHours(2))]);
        Assert.True(night.IsOpen(At(3, 23)));
        Assert.True(night.IsOpen(At(4, 1)));
        Assert.False(night.IsOpen(At(4, 3)));
        Assert.Equal(At(4, 2), night.CloseAt(At(3, 23)));
    }

    private sealed class ClosedLive : ILiveArenaGame
    {
        public int Reads;
        public bool Open;
        public Task<double?> ReadLiveTokensAsync(CancellationToken ct) => Task.FromResult<double?>(3);
        public Task<LiveArenaState> ReadLiveArenaAsync(CancellationToken ct) { Reads++; return Task.FromResult(new LiveArenaState(Open, Open)); }
        public Task<BattleOutcome> PlayLiveArenaAsync(LiveArenaSettings s, bool dryRun, CancellationToken ct) => Task.FromResult(new BattleOutcome(BattleResult.NotStarted, "closed now"));
        public Task<int> CollectLiveArenaRewardsAsync(bool dryRun, CancellationToken ct) => Task.FromResult(0);
    }

    [Fact]
    public async Task A_closed_arena_is_looked_at_once_then_not_until_it_opens()
    {
        var start = At(3, 4, 30);   // closed until 06:00
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, LiveArena = new LiveArenaSettings { Enabled = true } },
        };
        var game = new ClosedLive();
        host.OnDelay = h => { if (h.UtcNow >= At(3, 5, 55)) h.Stop = true; };
        await new AutoplayEngine([new LiveArenaActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        Assert.Equal(1, game.Reads);   // the game and the schedule agree: no polling every 30 minutes
    }

    [Fact]
    public async Task A_schedule_the_game_disagrees_with_is_not_used()
    {
        var start = At(3, 4, 30);
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, LiveArena = new LiveArenaSettings { Enabled = true } },
        };
        var game = new ClosedLive { Open = true };   // open at 04:30 although the schedule says closed
        host.OnDelay = h => { if (h.UtcNow >= At(3, 5, 55)) h.Stop = true; };
        await new AutoplayEngine([new LiveArenaActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false).RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        Assert.True(game.Reads >= 2);
    }
}
