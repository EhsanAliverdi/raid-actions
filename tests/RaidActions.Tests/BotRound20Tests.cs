using RaidActions.Autoplay;
using RaidActions.Game.Memory;

namespace RaidActions.Tests;

/// <summary>Bot round 20 (2026-11-25, docs/BOT-ROUNDS.md): shorter holds on the way home and a per-turn click timing summary.</summary>
[Collection("ClickTiming")]
public class BotRound20Tests
{
    [Fact]
    public void The_way_home_holds_are_shorter_but_still_longer_than_a_few_polls()
    {
        Assert.True(HomeTiming.StableMs(true, true) >= 5 * HomeTiming.SettlePollMs);
        Assert.True(HomeTiming.StableMs(false, true) >= 3 * HomeTiming.SettlePollMs);
        Assert.True(HomeTiming.StableMs(false, true) < HomeTiming.StableMs(true, true));
        Assert.Equal(100, HomeTiming.SettlePollMs);
    }

    [Fact]
    public void Median_and_p90_by_nearest_rank()
    {
        Assert.Equal((0L, 0L), ClickTiming.Stats([]));
        Assert.Equal((7L, 7L), ClickTiming.Stats([7]));
        Assert.Equal((3L, 5L), ClickTiming.Stats([5, 1, 3, 2, 4]));
        var ten = Enumerable.Range(1, 10).Select(x => (long)x * 100).ToArray();
        Assert.Equal((500L, 900L), ClickTiming.Stats(ten));
    }

    [Fact]
    public void The_summary_names_every_part_and_leaves_out_the_first_click_without_a_before()
    {
        var text = ClickTiming.Summary([(-1, 100, 200, 300), (1000, 150, 250, 500), (3000, 200, 300, 700)], [900, 1100]);
        Assert.StartsWith("click timing: 3 clicks, median/p90 ms: before 1000/3000, read 150/200, send 250/300, answer 500/700, send+answer 750/1000", text);
        Assert.Contains("2 screens closed on the way home, ms per screen 900/1100", text);
    }

    [Fact]
    public void Drain_returns_the_summary_once_and_then_nothing()
    {
        ClickTiming.Drain();
        Assert.Null(ClickTiming.Drain());
        ClickTiming.Click(500, 120, 200, 400);
        ClickTiming.Screen(1500);
        var first = ClickTiming.Drain();
        Assert.NotNull(first);
        Assert.Contains("1 clicks", first);
        Assert.Contains("1 screens closed", first);
        Assert.Null(ClickTiming.Drain());
    }

    [Fact]
    public void A_game_that_does_not_record_gives_no_timing() => Assert.Null(((IPlayGame)new NoTiming()).TakeClickTiming());

    private sealed class NoTiming : IPlayGame
    {
        public Task<GameResources> ReadResourcesAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task GoHomeAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<ArenaBoard> OpenClassicArenaAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<BattleOutcome> FightArenaOpponentAsync(long userId, bool dryRun, CancellationToken ct) => throw new NotSupportedException();
        public Task<ArenaBoard?> RefreshArenaFreeAsync(bool dryRun, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> CollectInboxTokensAsync(bool dryRun, CancellationToken ct) => throw new NotSupportedException();
    }
}
