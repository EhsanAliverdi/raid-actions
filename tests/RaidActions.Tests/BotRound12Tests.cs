using RaidActions.App;
using RaidActions.App.Play;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Core.GameBattle;

namespace RaidActions.Tests;

/// <summary>Bot round 12: the banner's Next account (held minutes, return after the next account) and the Forecast cache / early stop words.</summary>
public class BotRound12Tests
{
    private static readonly DateTime T0 = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
    private static AccountPool Pool(params long[] ids) => new() { Rotate = true, Accounts = [.. ids.Select(i => new PoolAccount { Id = i, SliceMinutes = 45 })] };
    private static long? Order(AccountPool p, long from) => p.Next(from, T0);

    /// <summary>Plays the rotation like the command does: the turn ends on its own (After) or is cut short (Skip), and returns who plays next.</summary>
    private static long Step(ref HeldTurns held, AccountPool pool, long current, bool cut, int remaining = 0)
    {
        long? next;
        if (cut) { next = Order(pool, current); held = held.Skip(current, remaining, next, T0); }
        else (next, held) = held.After(pool, current, T0, f => Order(pool, f));
        return next!.Value;
    }

    [Fact]
    public void A_skipped_account_returns_after_the_next_account_then_the_order_goes_on()
    {
        var pool = Pool(1, 2, 3);
        var held = new HeldTurns();
        Assert.Equal(2, Step(ref held, pool, 1, cut: true, remaining: 38));
        Assert.Equal(38, held.Find(1)!.Minutes);
        Assert.Equal(2, held.Find(1)!.After);
        Assert.Equal(1, Step(ref held, pool, 2, cut: false));                      // account 2 is done: 1 comes back first
        var turn = held.TurnFor(1, pool, T0)!.Value;
        Assert.Equal(T0.AddMinutes(38), turn.Turn.EndsUtc(pool.SliceOf(1)));       // exactly the held minutes
        held = turn.Left;
        Assert.True(held.Find(1)!.Returning);
        Assert.Equal(3, Step(ref held, pool, 1, cut: false));                      // the returning turn ends: the order goes on from 2, so 3
        Assert.Empty(held.Holds);
        Assert.Equal(1, Step(ref held, pool, 3, cut: false));
    }

    [Fact]
    public void Little_time_left_holds_nothing_and_a_second_skip_replaces_the_hold()
    {
        var pool = Pool(1, 2);
        var held = new HeldTurns().Skip(1, 2, 2, T0);
        Assert.Empty(held.Holds);
        held = held.Skip(1, 20, 2, T0).Skip(1, 10, 2, T0);
        Assert.Single(held.Holds);
        Assert.Equal(10, held.Find(1)!.Minutes);
        Assert.Equal(1, held.After(pool, 2, T0, f => Order(pool, f)).Next);
    }

    [Fact]
    public void A_held_account_that_got_paused_is_not_returned_to()
    {
        var held = new HeldTurns().Skip(1, 30, 2, T0);
        var paused = new AccountPool { Rotate = true, Accounts = [new() { Id = 1, PausedUntilUtc = T0.AddHours(1) }, new() { Id = 2 }, new() { Id = 3 }] };
        var (next, left) = held.After(paused, 2, T0, f => paused.Next(f, T0));
        Assert.Equal(3, next);
        Assert.Empty(left.Holds);
    }

    [Fact]
    public void The_next_account_skipped_too_keeps_the_first_hold_for_its_own_turn()
    {
        var pool = Pool(1, 2, 3);
        var held = new HeldTurns();
        Assert.Equal(2, Step(ref held, pool, 1, cut: true, remaining: 30));
        Assert.Equal(3, Step(ref held, pool, 2, cut: true, remaining: 20));
        Assert.Equal(2, held.Holds.Count);
        Assert.Equal(2, Step(ref held, pool, 3, cut: false));                      // 3 is done: 2 is owed by 3, so 2 returns before 1
        held = held.TurnFor(2, pool, T0)!.Value.Left;
        Assert.Equal(1, Step(ref held, pool, 2, cut: false));                      // 2 done: 1 (owed by 2) returns
    }

    [Fact]
    public void The_file_round_trips_and_is_removed_when_empty()
    {
        var root = Path.Combine(Path.GetTempPath(), "bot12-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(root, "accounts", "1");
        Directory.CreateDirectory(dir);
        try
        {
            new HeldTurns().Skip(1, 38, 2, T0).Save(dir);
            Assert.Equal(38, HeldTurns.Load(dir).Find(1)!.Minutes);
            new HeldTurns().Save(dir);
            Assert.Empty(HeldTurns.Load(dir).Holds);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void The_remaining_minutes_of_a_turn()
    {
        var turn = new AccountTurn { Id = 1, StartedUtc = T0 };
        Assert.Equal(38, HeldTurns.Remaining(turn, 45, T0.AddMinutes(7).AddSeconds(5)));
        Assert.Equal(0, HeldTurns.Remaining(turn, 45, T0.AddHours(2)));
    }

    [Fact]
    public void The_engine_ends_the_turn_on_the_next_account_request_only_when_another_account_can_play()
    {
        var host = new FakeHost(T0) { Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true } }, NextAccount = true, CanMove = true };
        var engine = new AutoplayEngine([new ClassicArenaActivity()], new FakeArenaGame(() => host.UtcNow), host, false);
        Assert.Contains(HeldTurns.Reason, engine.RunAsync(false, CancellationToken.None).Result);
        var alone = new FakeHost(T0) { Settings = host.Settings, NextAccount = true, CanMove = false, OnDelay = h => { if (h.UtcNow > T0.AddMinutes(30)) h.Stop = true; } };
        var e2 = new AutoplayEngine([new ClassicArenaActivity()], new FakeArenaGame(() => alone.UtcNow), alone, false);
        Assert.DoesNotContain(HeldTurns.Reason, e2.RunAsync(false, CancellationToken.None).Result);
    }

    [Fact]
    public void Another_device_is_a_cut_turn_like_the_button()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot12b-" + Guid.NewGuid().ToString("N"));
        try
        {
            var shared = Path.Combine(dir, "accounts");
            Directory.CreateDirectory(Path.Combine(shared, "1"));
            Directory.CreateDirectory(Path.Combine(shared, "2"));
            new AccountPool { Rotate = true, Accounts = [new() { Id = 1 }, new() { Id = 2 }] }.Save(dir);
            var planner = new PlannerSettings();
            Assert.Equal(2, AutoplayCommand.PickNext(dir, 1, "rotation: " + AutoplayEngine.AnotherDevice + "; waiting", 25, planner));
            Assert.Equal(25, HeldTurns.Load(dir).Find(1)!.Minutes);
            Assert.Equal(1, AutoplayCommand.PickNext(dir, 2, "rotation: its 45 minutes are used", 0, planner));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void Forecast_words_and_thresholds()
    {
        ForecastResult R(int runs, bool early, bool cached) => new(0.9, runs, 0, 0, 0, 0, 0, 0, "game-engine", "", 0.1, false, early, cached);
        Assert.Equal("cached (50 runs)", LivePlayGame.RunsWords(R(50, false, true)));
        Assert.Equal("early stop after 23 runs", LivePlayGame.RunsWords(R(23, true, false)));
        Assert.Equal("50 runs", LivePlayGame.RunsWords(R(50, false, false)));
        Assert.Equal(CursedCityActivity.PushThreshold, LivePlayGame.PlayThreshold(CursedCityActivity.AreaId));
        Assert.Equal(FactionWarsActivity.PushThreshold, LivePlayGame.PlayThreshold(FactionWarsActivity.AreaId));
        Assert.Equal(PushGate.Threshold, LivePlayGame.PlayThreshold("dungeon"));
    }
}
