using RaidActions.App;
using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 16 (time audit item 5): the switch's own clicks are not the person's, so the bot's first read no longer waits 2 minutes after a rotation.</summary>
public class BotRound16Tests
{
    private static readonly DateTime T = new(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Input_up_to_the_marked_switch_click_is_the_bots()
    {
        var mark = T;
        Assert.True(BotInputMark.IsBots(T - TimeSpan.FromSeconds(30), DateTime.MinValue, mark));   // before the mark
        Assert.True(BotInputMark.IsBots(T + TimeSpan.FromSeconds(1.5), DateTime.MinValue, mark));  // within the slack
        Assert.False(BotInputMark.IsBots(T + TimeSpan.FromSeconds(3), DateTime.MinValue, mark));   // after it: a person
        Assert.False(BotInputMark.IsBots(T, DateTime.MinValue, null));                              // no mark, nothing sent: a person
    }

    [Fact]
    public void The_bots_own_clicks_still_count_as_before()
    {
        Assert.True(BotInputMark.IsBots(T + TimeSpan.FromSeconds(1), T, null));
        Assert.False(BotInputMark.IsBots(T + TimeSpan.FromSeconds(5), T, null));
        // both known: the later of the two decides
        Assert.True(BotInputMark.IsBots(T + TimeSpan.FromSeconds(11), T + TimeSpan.FromSeconds(10), T - TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void The_mark_file_round_trips_and_a_missing_or_broken_one_is_none()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot16-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(BotInputMark.Load(dir));
            BotInputMark.Save(dir, new BotInputMark.Mark(T, T.AddSeconds(50), "switch timing: total 80.0 s"));
            var back = BotInputMark.Load(dir)!;
            Assert.Equal(T, back.InputUtc);
            Assert.Equal(T.AddSeconds(50), back.DoneUtc);
            Assert.Contains("total 80.0 s", back.Timing);
            File.WriteAllText(BotInputMark.PathIn(dir), "{ not json");
            Assert.Null(BotInputMark.Load(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_game_start_wait_looks_every_3_seconds_after_the_first_15()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), RestartGameCommand.PollFirst);
        Assert.Equal(TimeSpan.FromSeconds(3), RestartGameCommand.PollEvery);
    }

    [Fact]
    public async Task The_engine_says_once_why_it_is_hands_off()
    {
        var host = new FakeHost(T) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { YieldToPersonMinutes = 2 } } };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.Person = T - TimeSpan.FromSeconds(40);   // one input 40 s before the start, then nothing
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        host.OnDelay = h => { if (h.UtcNow > T.AddMinutes(3)) h.Stop = true; };
        var engine = new AutoplayEngine([new ClassicArenaActivity()], game, host, dryRun: true);
        await engine.RunAsync(once: false, cts.Token);
        var said = host.Events.Where(e => e.Kind == "yield").ToList();
        Assert.Single(said);
        Assert.Contains("40 s ago", said[0].Text);
    }
}
