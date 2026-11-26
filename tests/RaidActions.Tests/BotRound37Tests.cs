using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 37 (live check 2026-11-26): what the logs of rounds 29 to 36 proved broken.</summary>
public class BotRound37Tests
{
    private static readonly DateTime T = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Use_the_PC_mode_never_yields_even_when_the_last_input_reads_a_few_ms_in_the_future()
    {
        // Live 26 Nov 13:50, 14:01, 14:03: "hands off: the last input on the PC was -0 s ago" with YieldToPersonMinutes 0 (the idle clock is a few ms ahead of ours).
        var host = new FakeHost(T) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { YieldToPersonMinutes = 0 } } };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync };
        host.OnDelay = h =>
        {
            h.Person = h.UtcNow + TimeSpan.FromMilliseconds(30);
            if (h.UtcNow > T.AddMinutes(2)) h.Stop = true;
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var engine = new AutoplayEngine([new ClassicArenaActivity()], game, host, dryRun: true);
        await engine.RunAsync(once: false, cts.Token);
        Assert.DoesNotContain(host.Events, e => e.Kind == "yield");
    }

    [Fact]
    public void A_screen_below_the_target_is_closed_down_to_it_when_the_targets_own_view_is_hidden()
    {
        // Live 26 Nov 14:58, 15:09 and 8 more: Classic Arena / Live Arena to the Battle menu "by the village" every time, saved 0 s.
        var plan = RaidActions.Game.Navigation.ScreenGraph.Plan(["ArenaHUD", "ArenaDialog"], RaidActions.Game.Navigation.NavScreen.BattleMenu);
        Assert.False(plan.ViaVillage);
        Assert.Equal(RaidActions.Game.Navigation.NavScreen.BattleMenu, plan.Base);
        Assert.Contains("BattleModeSelectionDialog", plan.StopViews);
        Assert.Equal(2, plan.Closes);
        // Nothing of the tree open: still the village.
        Assert.True(RaidActions.Game.Navigation.ScreenGraph.Plan(["SomethingNewDialog"], RaidActions.Game.Navigation.NavScreen.BattleMenu).ViaVillage);
        // A result screen up: still the village.
        Assert.True(RaidActions.Game.Navigation.ScreenGraph.Plan(["ArenaHUD", "BattleFinishArenaDialog"], RaidActions.Game.Navigation.NavScreen.BattleMenu).ViaVillage);
    }
}
