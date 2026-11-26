using RaidActions.App.Input;
using RaidActions.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 40 (owner 26 Nov 22:41: Next account and Pause did nothing during a gear move): the gear gate between pieces.</summary>
[Collection("GearGate")]
public class BotRound40Tests
{
    /// <summary>A fake gear run: one checkpoint before each piece, as the unequip / plan executor / upgrade loops do.</summary>
    private static async Task<List<int>> FakeGearRunAsync(int pieces, CancellationToken ct = default)
    {
        var done = new List<int>();
        for (var i = 1; i <= pieces; i++)
        {
            await GearGate.CheckpointAsync($"piece {i}", ct);
            done.Add(i);
            GearGate.PieceDone();
        }
        return done;
    }

    [Fact]
    public async Task A_pause_between_pieces_holds_and_the_move_goes_on_when_it_ends()
    {
        var polls = 0;
        var waits = 0;
        var log = new List<string>();
        // Pause is asked from the 3rd look for 4 looks, then it goes.
        GearGate.Begin(() => ++polls is >= 3 and <= 6 ? GearSignal.Pause : GearSignal.None, CancellationToken.None, log.Add, (_, _) => { waits++; return Task.CompletedTask; });
        try
        {
            var done = await FakeGearRunAsync(5);
            Assert.Equal([1, 2, 3, 4, 5], done);
            Assert.Equal(4, waits);
            Assert.Null(GearGate.Interrupted);
            Assert.Contains(log, l => l.Contains("paused", StringComparison.Ordinal));
            Assert.Contains(log, l => l.Contains("resumed", StringComparison.Ordinal));
        }
        finally { GearGate.End(); }
    }

    [Theory]
    [InlineData(GearSignal.Next, "next account")]
    [InlineData(GearSignal.Stop, "stop")]
    public async Task Next_account_or_stop_ends_the_move_after_the_current_piece(GearSignal signal, string word)
    {
        var started = 0;
        var log = new List<string>();
        // The request comes while piece 2 runs: the poll before piece 3 sees it.
        GearGate.Begin(() => started >= 2 ? signal : GearSignal.None, CancellationToken.None, log.Add);
        try
        {
            var done = new List<int>();
            var e = await Assert.ThrowsAsync<NavigatingDriver.StopException>(async () =>
            {
                for (var i = 1; i <= 6; i++)
                {
                    await GearGate.CheckpointAsync($"piece {i}", CancellationToken.None);
                    started++;
                    done.Add(i);
                    GearGate.PieceDone();
                }
            });
            Assert.Equal([1, 2], done);
            Assert.StartsWith(GearGate.Marker, e.Message, StringComparison.Ordinal);
            Assert.Contains(word, e.Message, StringComparison.Ordinal);
            Assert.Equal(2, GearGate.Pieces);
            Assert.Contains(log, l => l.Contains("after 2 piece(s)", StringComparison.Ordinal) && l.Contains("stays as it is", StringComparison.Ordinal));
            Assert.NotNull(GearGate.TakeInterrupted());
            Assert.Null(GearGate.TakeInterrupted());   // read once
        }
        finally { GearGate.End(); }
    }

    [Fact]
    public async Task A_kill_while_paused_ends_the_wait()
    {
        using var cts = new CancellationTokenSource();
        GearGate.Begin(() => GearSignal.Pause, cts.Token, null, (_, c) => { cts.Cancel(); c.ThrowIfCancellationRequested(); return Task.CompletedTask; });
        try { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GearGate.CheckpointAsync("piece 1", cts.Token)); }
        finally { GearGate.End(); }
    }

    [Fact]
    public void A_click_during_a_pause_waits_instead_of_failing_the_piece()
    {
        var looks = 0;
        GearGate.PauseLook = TimeSpan.FromMilliseconds(1);
        GearGate.Begin(() => ++looks <= 3 ? GearSignal.Pause : GearSignal.None, CancellationToken.None);
        try
        {
            // Every input call asks PauseGate.Check first: held while paused, then sent (null), never the refusal.
            Assert.Null(PauseGate.Check());
            Assert.True(looks >= 4);
        }
        finally { GearGate.End(); GearGate.PauseLook = TimeSpan.FromMilliseconds(400); }
        Assert.Null(PauseGate.Hold);
    }

    [Fact]
    public void Without_a_gear_move_the_pause_still_refuses_clicks()
    {
        PauseGate.IsPaused = () => true;
        try { Assert.Equal(PauseGate.Refusal, PauseGate.Check()); }
        finally { PauseGate.IsPaused = null; }
    }

    [Fact]
    public async Task No_gate_no_checkpoint_effect()
    {
        Assert.False(GearGate.Active);
        await GearGate.CheckpointAsync("anything", CancellationToken.None);
    }
}
