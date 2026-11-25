using RaidActions.App.Play;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 18 (live check 2026-11-25): what the logs of rounds 9 to 17 proved broken.</summary>
public class BotRound18Tests
{
    private static readonly DateTime T = new(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_hands_off_line_is_said_once_for_one_input_whose_time_jitters()
    {
        var host = new FakeHost(T) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { YieldToPersonMinutes = 2 } } };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        var n = 0;
        host.Person = T - TimeSpan.FromSeconds(40);
        // The real host computes the input's time as now minus the idle milliseconds: a few ms different on every call.
        host.OnDelay = h =>
        {
            h.Person = T - TimeSpan.FromSeconds(40) + TimeSpan.FromMilliseconds(++n % 7 * 5);
            if (h.UtcNow > T.AddMinutes(3)) h.Stop = true;
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var engine = new AutoplayEngine([new ClassicArenaActivity()], game, host, dryRun: true);
        await engine.RunAsync(once: false, cts.Token);
        Assert.Single(host.Events.Where(e => e.Kind == "yield"));
    }

    [Fact]
    public void Same_input_means_within_two_seconds()
    {
        Assert.True(AutoplayEngine.SameInput(T, T.AddMilliseconds(12)));
        Assert.True(AutoplayEngine.SameInput(T.AddMilliseconds(12), T));
        Assert.False(AutoplayEngine.SameInput(T, T.AddSeconds(5)));
        Assert.False(AutoplayEngine.SameInput(null, T));
    }

    [Fact]
    public void A_bug_in_our_code_names_its_place_other_errors_do_not()
    {
        string Site(Exception e) => AutoplayEngine.CodeSite(e);
        Exception thrown;
        try { _ = new List<int>()[3]; thrown = new Exception(); }
        catch (ArgumentOutOfRangeException e) { thrown = e; }
        Assert.Contains("Raid", Site(thrown));
        Assert.StartsWith(" [at ", Site(thrown));
        Assert.Equal("", Site(new TimeoutException("game")));
        Assert.Equal("", Site(new ArgumentException("no stack")));
    }

    [Fact]
    public void An_inbox_entry_keeps_its_key_while_its_time_left_ticks()
    {
        var a = new InboxEntry(null, "Challenge Reward", "Silver", true, null, "30m");
        var b = a with { Expires = "29m" };
        Assert.Equal(LivePlayGame.InboxEntryKey(a), LivePlayGame.InboxEntryKey(b));
        Assert.NotEqual(LivePlayGame.InboxEntryKey(a), LivePlayGame.InboxEntryKey(a with { Message = "Quest Reward" }));
    }

    [Fact]
    public void A_pressed_loyalty_program_is_left_for_the_game_day_an_empty_one_for_three_hours()
    {
        var v = new LoyaltyVisits();
        Assert.False(v.Skip("MonthlyGifts_h", T));
        v.Mark("MonthlyGifts_h", T, pressed: true);
        v.Mark("Loyalty14DayProgram_h", T, pressed: false);
        Assert.True(v.Skip("MonthlyGifts_h", T.AddHours(5)));
        Assert.True(v.Skip("Loyalty14DayProgram_h", T.AddHours(2)));
        Assert.False(v.Skip("Loyalty14DayProgram_h", T.AddHours(3)));
        // A new game day (UTC date) starts again; so does a clock that went back.
        Assert.False(v.Skip("MonthlyGifts_h", T.AddDays(1).Date.AddMinutes(1)));
        Assert.False(v.Skip("MonthlyGifts_h", T.AddHours(-1)));
        Assert.False(v.Skip("AdventCalendar_h", T));
    }

    [Fact]
    public void Loyalty_visits_round_trip_through_a_file_and_a_broken_file_is_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "bot18-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var v = new LoyaltyVisits();
            v.Mark("MonthlyGifts_h", T, pressed: true);
            v.Save(path);
            Assert.True(LoyaltyVisits.Load(path).Skip("MonthlyGifts_h", T.AddHours(1)));
            File.WriteAllText(path, "{ broken");
            Assert.False(LoyaltyVisits.Load(path).Skip("MonthlyGifts_h", T.AddHours(1)));
            Assert.False(LoyaltyVisits.Load(path + ".missing").Skip("MonthlyGifts_h", T));
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }
}
