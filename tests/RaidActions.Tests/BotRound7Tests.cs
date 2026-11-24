using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 7 (2026-11-25, Ehsan): the banner's "Resume now", the per-account day record and what a new bot no longer redoes.</summary>
public class BotRound7Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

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

    [Fact]
    public async Task Resume_now_ends_the_wait_for_the_person_at_once_and_is_not_a_pause()
    {
        var (host, game, engine) = MakeArena(TimeSpan.FromMinutes(10));
        host.OnDelay += h => h.Person = h.UtcNow;      // the person keeps moving the mouse
        host.Person = Start;
        var pressed = false;
        host.OnDelay += h => { if (!pressed && h.UtcNow - Start >= TimeSpan.FromMinutes(1)) { pressed = true; h.ResumeNow = true; } };
        await engine.RunAsync(once: false, Limit());
        Assert.NotEmpty(game.Calls);                    // it played though the person kept moving the mouse
        Assert.Equal(0, host.PauseStarts);              // never the app's pause
        Assert.Null(host.PausedSince());
        Assert.Contains(host.Events, e => e.Kind == "resume" && e.Text.StartsWith("Resume now", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_resume_now_the_person_keeps_the_bot_waiting()
    {
        var (host, game, engine) = MakeArena(TimeSpan.FromMinutes(10));
        host.OnDelay += h => h.Person = h.UtcNow;
        host.Person = Start;
        await engine.RunAsync(once: false, Limit());
        Assert.Empty(game.Calls);
    }

    [Fact]
    public void The_resume_now_request_is_its_own_file_not_the_pause_file()
    {
        Assert.NotEqual(PauseGate.PathIn("a"), PauseGate.ResumeNowPathIn("a"));
        Assert.EndsWith("resume-now.request", PauseGate.ResumeNowPathIn("a"));
    }
}
