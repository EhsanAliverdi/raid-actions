using System.Diagnostics;
using RaidActions.Game.Memory;

namespace RaidActions.App;

/// <summary>
/// restart-game [--wait 300]: for a stuck game. Closes Raid (its window's close first, then the process after 30 s), starts it again
/// through Plarium Play as its desktop shortcut does, and waits until memory shows the village (or the wait runs out). No click in the
/// game; offers shown after the start are left for the next run's go-home to close. Never used during a battle.
/// </summary>
public static class RestartGameCommand
{
    public static async Task<int> RunAsync(string[] args, string outDir, TextWriter output)
    {
        var waitAt = Array.IndexOf(args, "--wait");
        var wait = TimeSpan.FromSeconds(waitAt >= 0 && waitAt + 1 < args.Length && int.TryParse(args[waitAt + 1], out var s) && s > 0 ? s : 300);
        var plarium = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlariumPlay", "PlariumPlay.exe");
        if (!File.Exists(plarium)) { output.WriteLine($"Plarium Play not found at {plarium}."); return Cli.Failed; }

        // Not in the middle of a battle (a stuck game in battle is left for you).
        var (game, _) = LiveGame.Open(GameCommands.LivePaths(outDir));
        if (game is not null)
            using (game)
                try
                {
                    var (state, _) = game.ReadUi();
                    // 2026-11-28: a connection error box over the battle (Retry not taking) is a stuck game, not a battle in play: restarted.
                    var connectionBox = state?.Top?.Name is UiState.MessageBoxView or "AlwaysVisibleMessageBox"
                        && RaidActions.Autoplay.MessageBoxTable.Classify(state.MessageBox?.Title, state.MessageBox?.Message)?.Key == "finish-battle/error-manager/connect-error";
                    if (state?.BattleRunning == true && !connectionBox) { output.WriteLine("A battle is running: not restarting the game."); return Cli.Refused; }
                }
                catch (UiReadException) { }   // unreadable UI is one of the ways a game is stuck

        foreach (var p in Process.GetProcessesByName("Raid"))
        {
            output.WriteLine($"Closing Raid (PID {p.Id})...");
            p.CloseMainWindow();
            if (!p.WaitForExit(30_000)) { output.WriteLine("Raid did not close in 30 s: ending the process."); p.Kill(); p.WaitForExit(10_000); }
        }
        return await StartAndWaitAsync(outDir, output, wait) ? Cli.Ok : Cli.Failed;
    }

    /// <summary>
    /// Starts Raid through Plarium Play (as its desktop shortcut does) and waits until memory shows the village or an offer over it.
    /// No click in the game. False when Plarium Play is missing or the wait runs out.
    /// </summary>
    public static readonly TimeSpan PollFirst = TimeSpan.FromSeconds(15), PollEvery = TimeSpan.FromSeconds(3);
    /// <summary>A start that brings up no Raid.exe in this time is Plarium Play's fault (a normal start shows the game's process within seconds).</summary>
    public static readonly TimeSpan LauncherGrace = TimeSpan.FromSeconds(90);

    public static async Task<bool> StartAndWaitAsync(string outDir, TextWriter output, TimeSpan wait)
    {
        var plarium = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlariumPlay", "PlariumPlay.exe");
        if (!File.Exists(plarium)) { output.WriteLine($"Plarium Play not found at {plarium}."); return false; }
        output.WriteLine("Starting Raid through Plarium Play...");
        Process.Start(new ProcessStartInfo(plarium, "-gameid=101 -tray-start") { UseShellExecute = true });

        var until = DateTime.Now + wait;
        string last = "Raid not running yet";
        var watch = Stopwatch.StartNew();
        var first = true;
        var launcherRestarted = false;
        while (DateTime.Now < until)
        {
            // Raid.exe never started: Plarium Play itself is stuck (13 Dec 07:03-07:24: a launcher running since 11 Dec, updated on disk under it, showed
            // Install for the installed game and started nothing; closing and starting it again fixed it). Once per start.
            if (!launcherRestarted && watch.Elapsed > LauncherGrace && Process.GetProcessesByName("Raid").Length == 0)
            {
                launcherRestarted = true;
                output.WriteLine($"Raid.exe did not start in {LauncherGrace.TotalSeconds:0} s: Plarium Play is closed and started again.");
                foreach (var pp in Process.GetProcessesByName("PlariumPlay")) try { pp.Kill(); pp.WaitForExit(10_000); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                await Task.Delay(TimeSpan.FromSeconds(3));
                Process.Start(new ProcessStartInfo(plarium, "-gameid=101 -tray-start") { UseShellExecute = true });
                until = DateTime.Now + wait;
            }
            // The game never loads in under 15 s; then a look every 3 s (it was every 10 s: on average 5 s of the switch went on the wait after the village showed).
            await Task.Delay(first ? PollFirst : PollEvery);
            first = false;
            var (g, problem) = LiveGame.Open(GameCommands.LivePaths(outDir));
            if (g is null) { last = problem ?? last; continue; }
            using (g)
                try
                {
                    var (state, _) = g.ReadUi();
                    last = $"top view {state?.Top?.Name ?? "none"}";
                    // The village loaded, whatever the game put over it (Ehsan 2026-11-06: "on game start the game might give many new popups"; a new account's
                    // Daily14DaysRewardProgramOverlay held the switch 5 minutes): Auto Play's way home closes them.
                    if (state is not null && (Input.NavigatingDriver.AtVillage(state) || state.Active.Any(v => v.Name is "Village" or "VillageHUD")
                        || state.Top?.Name is { } top && (top.Contains("Offer", StringComparison.Ordinal) || top.StartsWith("News", StringComparison.Ordinal))))
                    {
                        output.WriteLine($"Raid is up ({last}) {watch.Elapsed.TotalSeconds:0} s after its start.");
                        return true;
                    }
                }
                catch (UiReadException e) { last = e.Message; }
        }
        output.WriteLine($"Raid did not reach the village within {wait.TotalSeconds:0} s ({last}).");
        return false;
    }
}
