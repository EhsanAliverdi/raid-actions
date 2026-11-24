using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 3: team searches run beside the bot (the scheduler and Cursed City's use of it).</summary>
public class BotRound3Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);

    private static (FakeHost Host, FakeCursedCityGame Game, AutoplayEngine Engine) Make(TimeSpan stopAfter)
    {
        var host = new FakeHost(Start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, CursedCity = new CursedCityPlaySettings { Enabled = true } },
        };
        host.OnDelay = h => { if (h.UtcNow - Start >= stopAfter) h.Stop = true; };
        var game = new FakeCursedCityGame();
        var activity = new CursedCityActivity(game) { SearchGrace = TimeSpan.Zero };
        return (host, game, new AutoplayEngine([activity], new FakeArenaGame(() => host.UtcNow), host, false));
    }

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++) await Task.Delay(10);
    }

    [Fact]
    public async Task A_search_that_is_not_ready_never_blocks_the_turn()
    {
        var (_, game, engine) = Make(TimeSpan.FromMinutes(30));
        game.Keys = 1;
        game.ForecastByLevel[8] = 0.9;
        game.ForecastByLevel[7] = 0.5;
        game.Gates[8] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Levels.Add(new FakeCursedCityGame.Level { Number = 7, Team = [(1, false), (3, false)], Open = true });
        game.Levels.Add(new FakeCursedCityGame.Level { Number = 8, Team = [(1, false), (4, false)], Open = true });
        // The search for 8 is stuck; searches run one at a time, so 7's waits behind it: nothing is played, but the run does not hang.
        var run = engine.RunAsync(once: false, Limit());
        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(run, finished);
        Assert.DoesNotContain("fight 8", game.Calls);
        Assert.Equal([(8, true)], game.Simulations);
        game.Gates[8].SetResult();
    }

    [Fact]
    public async Task The_activity_waits_while_a_search_runs_and_plays_the_level_when_its_result_is_in()
    {
        var (host, game, engine) = Make(TimeSpan.FromHours(2));
        game.Keys = 1;
        game.Forecast = 0.6;
        var gate = game.Gates[6] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Levels.Add(new FakeCursedCityGame.Level { Number = 6, Team = [(1, false), (2, false)], Open = true });
        host.OnDelay = h =>
        {
            // The search finishes some time into the run, while the bot waits.
            if (h.UtcNow - Start >= TimeSpan.FromMinutes(5)) gate.TrySetResult();
            if (h.UtcNow - Start >= TimeSpan.FromHours(2)) h.Stop = true;
        };
        await engine.RunAsync(once: false, Limit());
        Assert.Single(game.Simulations);   // one search, however many turns looked at it
        Assert.Contains("fight 6", game.Calls);
        Assert.Contains(host.Events, e => e.Kind == "sim" && e.Text.Contains("simulated win 60%", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_search_leaves_the_level_for_the_day_and_the_next_level_is_judged()
    {
        var (host, game, engine) = Make(TimeSpan.FromHours(1));
        game.Keys = 1;
        game.ForecastByLevel[7] = 0.7;
        var bad = game.Gates[8] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bad.SetException(new InvalidOperationException("boom"));
        game.Levels.Add(new FakeCursedCityGame.Level { Number = 7, Team = [(1, false), (3, false)], Open = true });
        game.Levels.Add(new FakeCursedCityGame.Level { Number = 8, Team = [(1, false), (4, false)], Open = true });
        await engine.RunAsync(once: false, Limit());
        Assert.Contains("fight 7", game.Calls);
        Assert.Contains(host.Events, e => e.Kind == "sim" && e.Text.Contains("team search failed", StringComparison.Ordinal));
        Assert.Single(game.Simulations, s => s.Level == 8);
    }

    [Fact]
    public async Task The_scheduler_runs_one_search_at_a_time_in_order_and_a_key_once()
    {
        var search = new BackgroundSearch<int, string>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new List<int>();
        Func<CancellationToken, Task<string>> Work(int k) => async _ => { lock (started) started.Add(k); await gate.Task; return $"r{k}"; };

        Assert.Equal(SearchState.Pending, search.Poll(1, Work(1), out _, out _));
        Assert.Equal(SearchState.Pending, search.Poll(2, Work(2), out _, out _));
        Assert.Equal(SearchState.Pending, search.Poll(1, Work(1), out _, out _));   // asked again: the same search
        await Until(() => started.Count > 0);
        await Task.Delay(50);
        Assert.Equal([1], started);                // 2 waits for 1
        Assert.Equal(2, search.Unfinished);
        gate.SetResult();
        await search.WaitAsync(2, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(SearchState.Done, search.Poll(1, Work(1), out var r1, out _));
        Assert.Equal("r1", r1);
        Assert.Equal(SearchState.Done, search.Poll(2, Work(2), out var r2, out _));
        Assert.Equal("r2", r2);
        Assert.Equal([1, 2], started);
    }

    [Fact]
    public async Task The_scheduler_reports_a_failure_and_asks_again_after_remove_or_when_a_result_is_too_old()
    {
        var now = Start;
        var search = new BackgroundSearch<int, int>(() => now, TimeSpan.FromHours(1));
        var calls = 0;
        Task<int> Work(CancellationToken _) => Task.FromResult(++calls);
        Task<int> Boom(CancellationToken _) => throw new InvalidOperationException("boom");

        search.Poll(1, Boom, out _, out _);
        await search.WaitAsync(1, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(SearchState.Failed, search.Poll(1, Work, out _, out var error));
        Assert.IsType<InvalidOperationException>(error);
        search.Remove(1);

        search.Poll(1, Work, out _, out _);
        await search.WaitAsync(1, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(SearchState.Done, search.Poll(1, Work, out var first, out _));
        Assert.Equal(1, first);
        now += TimeSpan.FromHours(2);                       // too old: searched again
        search.Poll(1, Work, out _, out _);
        await search.WaitAsync(1, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal(SearchState.Done, search.Poll(1, Work, out var second, out _));
        Assert.Equal(2, second);
    }
}
