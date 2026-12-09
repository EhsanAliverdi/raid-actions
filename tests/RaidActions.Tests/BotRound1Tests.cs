using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 1 (2026-11-25, docs/BOT-ROUNDS.md): taps sent only when the game takes them, repeated when it did not, the upgrade's dropped taps, fewer account reads.</summary>
public class BotRound1Tests
{
    private static UiState State(int blocking, params string[] views) =>
        new([.. views.Select((v, i) => new OpenView(i, v, "Active", true))], blocking, null);

    [Fact]
    public void The_battles_connection_box_is_on_top_even_under_the_validation_overlay()
    {
        // 2026-12-09 22:31 BlackLord, Doom Tower: the view order put BattleValidationDialog after AlwaysVisibleMessageBox.
        var s = State(0, "BlockingView", "Battle", "BattleHUD", "AlwaysVisibleMessageBox", "BattleValidationDialog");
        Assert.Equal("AlwaysVisibleMessageBox", s.Top?.Name);
        Assert.Equal("BattleValidationDialog", State(0, "Battle", "BattleHUD", "BattleValidationDialog").Top?.Name);
    }

    [Fact]
    public async Task A_tap_waits_until_the_games_ui_is_not_blocked()
    {
        var reads = new Queue<UiState>([State(2, "VillageHUD"), State(1, "VillageHUD"), State(0, "VillageHUD")]);
        var paused = 0;
        var (s, waited) = await ClickGate.WaitUnblockedAsync(State(3, "VillageHUD"), () => Task.FromResult(reads.Dequeue()), ms => { paused += ms; return Task.CompletedTask; });
        Assert.Equal(3, waited);
        Assert.False(s.UiBlocked);
        Assert.Equal(3 * ClickGate.PollMs, paused);
    }

    [Fact]
    public async Task A_free_ui_costs_no_wait_and_a_stuck_one_ends_the_wait_at_the_limit()
    {
        var (s, waited) = await ClickGate.WaitUnblockedAsync(State(0, "VillageHUD"), () => throw new InvalidOperationException("no read needed"), _ => Task.CompletedTask);
        Assert.Equal(0, waited);
        Assert.False(s.UiBlocked);

        var reads = 0;
        var (stuck, w2) = await ClickGate.WaitUnblockedAsync(State(1, "VillageHUD"), () => { reads++; return Task.FromResult(State(1, "VillageHUD")); }, _ => Task.CompletedTask, maxPolls: 5);
        Assert.Equal(5, w2);
        Assert.Equal(5, reads);
        Assert.True(stuck.UiBlocked);
    }

    [Theory]
    [InlineData("village-battle", "VillageHUD", "VillageHUD", false, true)]       // the village's Battle tap that changed nothing
    [InlineData("clan-demonlord", "AllianceActivityHUD", "AllianceActivityHUD", false, true)]
    [InlineData("dt-difficulty", "DoomTowerHUD", "DoomTowerHUD", false, true)]
    [InlineData("brew-open", "HeroesDevelopmentDialog", "HeroesDevelopmentDialog", false, true)]       // the Tavern's Brew tap (log 2026-11-25 10:34)
    [InlineData("pass-card", "BattlePassAggregatorDialog", "BattlePassAggregatorDialog", false, true)] // a pass card on the hub ("pass 4 opens", 4 times)
    [InlineData("brew-open", "HeroesDevelopmentDialog", "InstantBrewLevelUpOverlay", false, false)]    // it opened (late): no second tap
    [InlineData("brew-open", "HeroesDevelopmentDialog", "HeroesDevelopmentDialog", true, false)]
    [InlineData("village-battle", "VillageHUD", "VillageHUD", true, false)]        // only once
    [InlineData("village-battle", "VillageHUD", "MessageBox", false, false)]       // something else came up: never tap over it
    [InlineData("village-battle", "VillageHUD", "ArenaDialog", false, false)]      // it opened (late): no second tap
    [InlineData("team-start", "HeroesSelectionDialogToDungeons", "HeroesSelectionDialogToDungeons", false, true)]   // bot round 43: a Start that changed nothing is sent once more (the screen is the same, so no battle began)
    [InlineData("powerup-level", "ArtifactPowerUpOverlay", "ArtifactPowerUpOverlay", false, false)]                    // spends silver: its own rule
    [InlineData("village-battle", null, "VillageHUD", false, false)]
    public void An_opening_tap_is_repeated_only_when_nothing_changed(string kind, string? before, string? now, bool repeated, bool expected) =>
        Assert.Equal(expected, ClickGate.MayRepeat(kind, before, now, repeated));

    [Theory]
    [InlineData(3.0, 1, false, false)]    // too soon: the attempt's animation may still be running
    [InlineData(6.0, 1, false, true)]     // quiet 6 s: the game dropped the tap
    [InlineData(9.0, 3, false, true)]
    [InlineData(9.0, 4, false, false)]    // four taps sent: no more
    [InlineData(9.0, 1, true, false)]     // a popup came up: not tapped over
    public void An_upgrade_tap_the_game_dropped_is_sent_again_a_few_times(double quiet, int taps, bool popup, bool expected) =>
        Assert.Equal(expected, UpgradeWatch.TapAgain(quiet, taps, popup));

    [Fact]
    public void The_upgrade_run_stops_only_after_the_last_tap_stays_quiet_too()
    {
        Assert.False(UpgradeWatch.GiveUp(30, 3));
        Assert.False(UpgradeWatch.GiveUp(UpgradeWatch.QuietSeconds * 2 - 1, UpgradeWatch.MaxTaps));
        Assert.True(UpgradeWatch.GiveUp(UpgradeWatch.QuietSeconds * 2, UpgradeWatch.MaxTaps));
    }

    [Fact]
    public async Task A_turns_closing_read_of_the_account_is_the_next_turns_opening_one_while_it_is_fresh()
    {
        var start = new DateTime(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start) { Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true }, Pacing = new PacingSettings { SessionMinutes = 0 } } };
        var game = new FakeArenaGame(() => host.UtcNow) { Delay = host.DelayAsync, ReportHoldings = true };
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromHours(2)) h.Stop = true; };
        var engine = new AutoplayEngine([new ClassicArenaActivity()], game, host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);

        Assert.True(engine.Turns >= 10, $"only {engine.Turns} turns");
        // Two reads a turn before; now one for each turn that follows another within the reuse window (the arena fights back to back), two after a wait.
        Assert.True(game.HoldingsReads < 2 * engine.Turns, $"{game.HoldingsReads} reads for {engine.Turns} turns");
        Assert.True(game.HoldingsReads >= engine.Turns, $"{game.HoldingsReads} reads for {engine.Turns} turns");
    }

    [Theory]
    [InlineData(50, 59, false)]   // a beaten boss below the open floor: down the tower first
    [InlineData(40, 59, false)]
    [InlineData(60, 59, true)]    // a floor above it: up
    [InlineData(59, 59, true)]
    [InlineData(50, 0, true)]     // the open floor unknown: as before
    public void The_tower_search_starts_towards_the_floor(int floor, int openFloor, bool up) =>
        Assert.Equal(up, TowerSearch.StartsUp(floor, openFloor));
}
