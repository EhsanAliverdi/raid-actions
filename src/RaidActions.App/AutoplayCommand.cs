using RaidActions.App.Input;
using RaidActions.App.Play;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.App;

/// <summary>
/// autoplay [--dry-run] [--once] [--fake] [--enable]: the Auto Play bot (plan/autoplay.md), started and stopped by raid-extractor's
/// Auto Play page. It plays the areas switched on in output/autoplay/settings.json (re-read before every decision) until the master
/// switch goes off, the app asks it to stop (stop.request), too many errors, or Ctrl+Alt+Esc. --dry-run: navigates and shows the
/// clicks that would spend something, presses none; --once: stops when nothing is to be done now; --fake: the made-up arena (no
/// game: for trying the page); --enable: plays the Classic Arena even if the settings say off (testing from a terminal).
/// autoplay-explore: read only, prints what Auto Play sees on the open screen.
/// </summary>
public static class AutoplayCommand
{
    public static async Task<int> RunAsync(string[] args, string outDir, TextWriter output, Action<Action>? abortHook)
    {
        var dir = RaidExtractor.OutputLayout.ForAccount(Path.Combine(GameCommands.LivePaths(outDir).RaidExtractorRoot, "output"));
        var at = Array.IndexOf(args, "--dir");
        if (at >= 0 && at + 1 < args.Length) dir = Path.GetFullPath(args[at + 1]);
        void Print(string line) { lock (output) output.WriteLine(line); }

        if (args[0].Equals("autoplay-explore", StringComparison.OrdinalIgnoreCase)) return Explore(outDir, Print, args.Contains("--tree", StringComparer.OrdinalIgnoreCase));
        if (args[0].Equals("autoplay-gear-upgrade", StringComparison.OrdinalIgnoreCase)) return await GearUpgrade(args, outDir, Print);

        var dry = args.Contains("--dry-run");
        var once = args.Contains("--once");
        var fake = args.Contains("--fake");
        // --enable: play the Classic Arena whatever the settings say; --no-yield: keep playing while the person uses the PC (a watched test).
        var enable = args.Contains("--enable");
        var enableFw = args.Contains("--enable-fw");
        var enableCc = args.Contains("--enable-cc");
        var enableEnergy = args.Contains("--enable-energy");
        var enableCb = args.Contains("--enable-cb");
        var enableGifts = args.Contains("--enable-gifts");
        var enableHydra = args.Contains("--enable-hydra");
        var enableDt = args.Contains("--enable-dt");
        var enableChores = args.Contains("--enable-chores");
        var enableLive = args.Contains("--enable-live");
        var enableTag = args.Contains("--enable-tag");
        // --background-clicks (or RAID_BACKGROUND_CLICKS=1): clicks as posted messages, the game stays behind; the person is not yielded to.
        BackgroundMode.Configure(args);
        BackgroundMode.Log = Print;
        var noYield = args.Contains("--no-yield") || BackgroundMode.Enabled;
        if (args.Contains(ArenaForecastSwitch.Flag)) ArenaForecastSwitch.Enabled = true; // Classic Arena forecast (off unless asked)
        // --cc-difficulty Normal|Hard: the Cursed City difficulty to play; --cc-risky: also risky levels (whatever the settings say).
        var ccAt = Array.IndexOf(args, "--cc-difficulty");
        var ccDifficulty = ccAt >= 0 && ccAt + 1 < args.Length ? args[ccAt + 1] : null;
        var ccRisky = args.Contains("--cc-risky");
        AutoplaySettings Force(AutoplaySettings s)
        {
            if (enable) s = s with { Enabled = true, ClassicArena = s.ClassicArena with { Enabled = true } };
            if (enableFw) s = s with { Enabled = true, FactionWars = s.FactionWars with { Enabled = true } };
            if (enableCc) s = s with { Enabled = true, CursedCity = s.CursedCity with { Enabled = true } };
            if (enableEnergy) s = s with { Enabled = true, Energy = s.Energy with { Enabled = true } };
            if (enableCb) s = s with { Enabled = true, ClanBoss = s.ClanBoss with { Enabled = true } };
            if (enableGifts) s = s with { Enabled = true, FreeRewards = s.FreeRewards with { Enabled = true } };
            if (enableHydra) s = s with { Enabled = true, Hydra = s.Hydra with { Enabled = true } };
            if (enableDt) s = s with { Enabled = true, DoomTower = s.DoomTower with { Enabled = true } };
            if (enableChores) s = s with { Enabled = true, Chores = s.Chores with { Enabled = true } };
            if (enableLive) s = s with { Enabled = true, LiveArena = s.LiveArena with { Enabled = true } };
            if (enableTag) s = s with { Enabled = true, TagArena = s.TagArena with { Enabled = true } };
            if (ccDifficulty is not null) s = s with { CursedCity = s.CursedCity with { Difficulty = ccDifficulty } };
            if (ccRisky) s = s with { CursedCity = s.CursedCity with { TryRisky = true } };
            if (noYield) s = s with { Pacing = s.Pacing with { YieldToPersonMinutes = 0 } };
            return s;
        }
        Func<AutoplaySettings, AutoplaySettings>? force = enable || enableFw || enableCc || enableEnergy || enableCb || enableGifts || enableHydra || enableDt || enableChores || enableLive || enableTag || noYield || ccDifficulty is not null || ccRisky ? Force : null;

        using var hold = BotLock.TakeAutoplay();
        if (hold is null)
        {
            Print("Auto Play is already running (one bot at a time).");
            return Cli.Refused;
        }
        try { File.Delete(AutoplayStatus.StopPathIn(dir)); } catch (IOException) { }
        try { File.Delete(RaidActions.Autoplay.PauseGate.ResumeNowPathIn(dir)); } catch (IOException) { }   // a "Resume now" pressed for an earlier wait

        using var abort = new CancellationTokenSource();
        abortHook?.Invoke(() => { try { abort.Cancel(); } catch (ObjectDisposedException) { } });
        var host = new LiveAutoplayHost(dir, Print, watchPerson: !fake, force, outDir);
        if (!fake) host.GuardSession();
        // The switch before this bot (bot round 16): its input to Plarium Play is the bot's, and what it cost is written down for the next audit.
        if (!fake && BotInputMark.Load(outDir) is { } switchMark)
        {
            host.InheritedBotInput = switchMark.InputUtc;
            var ended = DateTime.UtcNow - switchMark.DoneUtc;
            if (ended < TimeSpan.FromMinutes(10))
                Print($"start-up: the switch ended {ended.TotalSeconds:0} s ago; its last input, {(DateTime.UtcNow - switchMark.InputUtc).TotalSeconds:0} s ago, is the bot's own, not the person's ({switchMark.Timing})");
        }
        var arena = new ClassicArenaActivity();
        arena.Restore(LiveAutoplayHost.Recent(dir), DateOnly.FromDateTime(DateTime.UtcNow));


        if (fake)
        {
            var game = new FakeArenaGame(() => DateTime.UtcNow) { Delay = (d, ct) => Task.Delay(d, ct), Tokens = 6, InboxTokens = 3 };
            var fw = new FakeFactionWarsGame(() => DateTime.UtcNow) { Delay = (d, ct) => Task.Delay(d, ct) };
            fw.Open.Add(new FakeFactionWarsGame.Crypt { Faction = "SacredOrder", Keys = 4, HighestPassed = 10, Team = [1, 2, 3, 4, 5], WinsUpTo = 12 });
            Print($"Auto Play on the FAKE arena and crypts (no game). Files: {dir}");
            var why = await new AutoplayEngine([new FactionWarsActivity(fw), arena], game, host, dry).RunAsync(once, abort.Token);
            Print("Stopped: " + why);
            return Cli.Ok;
        }

        var (live, problem) = LiveGame.Open(GameCommands.LivePaths(outDir));
        // The game not running (2026-11-23 22:41-23:09: the internet dropped, the game closed, and every bot the app started quit at once with "Raid.exe is
        // not running" until the app's 3 starts an hour were used): the bot starts it through Plarium Play and waits, retrying every 5 minutes while the
        // game cannot come up (Plarium Play offline, a login lost), until it plays or Auto Play is stopped.
        for (var attempt = 1; live is null && !dry && GameStart.ShouldStart(problem) && !host.StopRequested() && !abort.IsCancellationRequested; attempt++)
        {
            var started = GameStart.Message(attempt);
            Print(started);
            host.Event(new AutoplayEvent(DateTime.UtcNow, "engine", "restart", started));
            host.WriteStatus(new AutoplayStatus(DateTime.UtcNow, Environment.ProcessId, dry, "waiting", started, null, [], [], []));
            try { await RestartGameCommand.RunAsync(["restart-game"], AppPaths.Resolve(null, null).Output, output); }
            catch (Exception e) when (e is not OperationCanceledException) { Print("The game start failed: " + e.Message); }
            (live, problem) = LiveGame.Open(GameCommands.LivePaths(outDir));
            if (live is not null) break;
            try { await Task.Delay(GameStart.Wait, abort.Token); } catch (OperationCanceledException) { break; }
            (live, problem) = LiveGame.Open(GameCommands.LivePaths(outDir));
        }
        if (live is null)
        {
            Print(problem!);
            host.WriteStatus(new AutoplayStatus(DateTime.UtcNow, Environment.ProcessId, dry, "error", problem!, null, [], [], []));
            return Cli.Failed;
        }
        // Every battle recorded (Ehsan 2026-11-24: "from now on make sure you record everything"): the battle recorder started when it is not running.
        if (!dry) Print(BattleRecorder.Ensure(GameCommands.LivePaths(outDir).RaidExtractorRoot));
        using (live)
        {
            // The bot plays the account the app shows (raid-extractor plan/multi-account.md): another account in the game is not played.
            if (RaidExtractor.OutputLayout.ActiveId(dir) is { } want && live.UserId() is { } inGame && inGame != want)
            {
                // After a failed switch the game is started again on whichever profile Plarium Play is on (2026-11-10 11:40: KaelStormVex came up while the app
                // was on BlackLord65, and the rotation stopped there): an account of the pool is taken as it is, its turn begun, and a bot started for it.
                var pool = RaidExtractor.AccountPool.Load(dir);
                // 2026-11-29 21:25: the game was started by the bot's own "not running" retries (no --restarted), came up on the account the rotation was switching
                // to, and the bot refused it for an hour's worth of retries. With the rotation on, any account of the pool is taken as it is.
                if ((args.Contains("--restarted") || pool.Rotate) && pool.Find(inGame) is not null)
                {
                    Print($"rotation: the game came up on account {inGame}, not {want}: that account plays this turn");
                    RaidExtractor.AccountTurn.Begin(dir, inGame, pool.SliceOf(inGame), DateTime.UtcNow);
                    RaidExtractor.OutputLayout.SetActive(dir, inGame);
                    LiveAutoplayHost.Relaunch(dir, "autoplay" + (args.Contains("--no-yield") ? " --no-yield" : ""));
                    return Cli.Ok;
                }
                var other = $"The game shows account {inGame}, but the app is on account {want}: switch the app's account (or the game's) first.";
                Print(other);
                host.WriteStatus(new AutoplayStatus(DateTime.UtcNow, Environment.ProcessId, dry, "error", other, null, [], [], []));
                return Cli.Failed;
            }
            UnityUi ui;
            try { ui = live.Ui(UiCommands.NativeLayoutPath); }
            catch (UiReadException e)
            {
                Print(e.Message);
                return Cli.Failed;
            }
            // A new bot is not paused (a request left from an older run is dropped); from now on the banner's Pause stops every input (PauseGate).
            try { File.Delete(PauseGate.PathIn(dir)); } catch (IOException) { }
            host.ClearNextAccount();   // a "Next account" request left from an older run is dropped
            PauseGate.IsPaused = () => host.PausedSince() is not null;
            RaidActions.App.Input.GearGate.NextAllowed = () => !host.NoRotation;
            host.AfterPause = () => AfterPause(dir, live, args);
            var folder = Path.Combine(outDir, "autoplay", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(folder);
            var policy = Game.Window.WindowPolicy.Load(GameCommands.WindowConfig);
            // Each "STEP …" the game logs is also the status's "now" (Ehsan 2026-11-18: "the bot should always show exactly what it is doing").
            AutoplayEngine? stepsTo = null;
            void GameLog(string l)
            {
                Print($"{DateTime.Now:HH:mm:ss} {l}");
                if (l.StartsWith("autoplay: STEP ", StringComparison.Ordinal)) stepsTo?.Now(l["autoplay: STEP ".Length..]);
            }
            var game = new LivePlayGame(live, ui, folder, policy, GameLog, GameCommands.LivePaths(outDir).RaidExtractorRoot, outDir) { SetsDefence = !dry };
            var fwActivity = new FactionWarsActivity(game);
            fwActivity.Restore(LiveAutoplayHost.Recent(dir), DateOnly.FromDateTime(DateTime.UtcNow));   // the UTC day starts at 11:00 Sydney: yesterday's local file holds its first hours (13 Dec 03:06, MoneyMaker001: Sylvan Watchers, done at 20:09, played again)
            fwActivity.Record.Load(LiveAutoplayHost.LastDays(dir, CryptRecord.Days));
            var ccActivity = new CursedCityActivity(game);
            ccActivity.Restore(LiveAutoplayHost.Today(dir));
            var energyActivity = new EnergyActivity(game);
            energyActivity.Restore(LiveAutoplayHost.Recent(dir), DateOnly.FromDateTime(DateTime.UtcNow));
            // Priority (Ehsan, 2026-10-30): the arena first (its free refresh every 15 minutes, a token's opponent ready), then energy
            // (plan/energy.md); Faction Wars and Cursed City fill the time while the others wait for tokens and energy. A turn is one
            // battle, so a battle running is always finished first.
            var cbActivity = new ClanBossActivity(game);
            cbActivity.Restore(LiveAutoplayHost.Recent(dir), DateTime.UtcNow);
            // Clan Boss (plan/clan-boss.md) after the arena: its keys come slowly, so a key waiting is spent before the energy places.
            var giftsActivity = new FreeRewardsActivity(game);
            giftsActivity.Restore(LiveAutoplayHost.Recent(dir), DateOnly.FromDateTime(DateTime.UtcNow));
            // Free rewards first: a check is a few clicks every 20 minutes (plan/free-rewards.md).
            var hydraActivity = new HydraActivity(game);
            var chimeraActivity = new ChimeraActivity(game);
            var dtActivity = new DoomTowerActivity(game);
            var choresActivity = new ChoresActivity(game);
            var liveActivity = new LiveArenaActivity(game);
            var tagActivity = new TagArenaActivity(game);
            tagActivity.Restore(LiveAutoplayHost.Recent(dir));
            // Keys before energy (Ehsan 2026-10-31: "use keys smartly, the first priority is the quests, especially the daily ones like Faction
            // Wars"): energy can always play (the farm), so it comes last and takes every turn the key areas leave.
            IActivity[] activities = [giftsActivity, arena, tagActivity, cbActivity, hydraActivity, chimeraActivity, fwActivity, ccActivity, dtActivity, liveActivity, choresActivity, energyActivity];
            // autoplay --no-rotation: every area on the account in the game, no switch (2026-11-13: "play every area in BlackLord65").
            if (args.Contains("--no-rotation")) { host.NoRotation = true; Print("No rotation: this account only"); }
            // autoplay --only doom-tower[,chores]: a test run of those areas on the account in the game, no rotation (2026-11-13: the Dark Fae).
            var onlyAt = Array.IndexOf(args, "--only");
            if (onlyAt >= 0 && onlyAt + 1 < args.Length)
            {
                var only = args[onlyAt + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                activities = [.. activities.Where(a => only.Contains(a.Id, StringComparer.OrdinalIgnoreCase))];
                host.NoRotation = true;
                Print($"Only: {string.Join(", ", activities.Select(a => a.Id))} (no rotation)");
            }
            host.GameBlocked = game.SessionTaken;
            host.RetryGame = game.RetryConnection;
            host.GameReadable = game.UiReadable;
            try { Print($"start-up: {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds:0.0} s from the bot's launch to the game read and the areas ready"); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            Print($"Auto Play{(dry ? " (DRY RUN: nothing that spends is pressed)" : "")}. Settings and status: {dir}\\autoplay. Overlays: {folder}. Stop: the app, or Ctrl+Alt+Esc.");
            // autoplay --test-quest ArenaAffinities:1 --test-quest CursedCity:2: quests as if read, to try an area's quest when none is open.
            var testNeeds = args.Select((a, i) => (a, i)).Where(x => x.a == "--test-quest" && x.i + 1 < args.Length).Select(x => args[x.i + 1].Split(':'))
                .Select(p => new QuestNeed(Enum.Parse<QuestNeedKind>(p[0]), p.Length > 1 ? int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) : 1, "test: " + p[0], "Test", true,
                    MinStage: p.Length > 2 ? int.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : null)).ToList();
            var engine = new AutoplayEngine(activities, game, host, dry) { StartNeeds = testNeeds };
            stepsTo = engine;
            var why = await engine.RunAsync(once, abort.Token);
            Print($"Stopped after {engine.Turns} turn(s): {why}");
            // The account's turn is over: the game on the next one, and a new bot for it (this one is tied to the old game process).
            // Stopped on errors (2026-11-14 02:09, BlackLord65: an offer window that would not close, and the whole rotation ended): the next account, the
            // switch closes the game (and the stuck window with it); this account comes again in its turn.
            if (why.StartsWith("pause:", StringComparison.Ordinal))
            {
                live.Dispose();
                var yieldArg = args.Contains("--no-yield") ? " --no-yield" : "";
                if (why == PauseGate.SwitchBack && RaidExtractor.OutputLayout.ActiveId(dir) is { } own)
                {
                    Print($"pause: the game is on an account that is not played; back to {own}");
                    var back = await SwitchAccountCommand.RunAsync(["switch-account", own.ToString(System.Globalization.CultureInfo.InvariantCulture)], outDir, output);
                    LiveAutoplayHost.Relaunch(dir, "autoplay" + (back != Cli.Ok ? " --restart-first" : "") + yieldArg);
                }
                LiveAutoplayHost.Relaunch(dir, (why == PauseGate.GameClosed ? "autoplay --restart-first" : "autoplay") + yieldArg);
                return Cli.Ok;
            }
            var onErrors = why.Contains("errors in a row", StringComparison.Ordinal) && !once;
            // The game not taking clicks (Ehsan 2026-11-14: "you should not pause the bot; try even closing the game and start again"): first the game
            // closed and started again on this account; stuck again within the hour: the next account (its switch restarts the game too).
            if (onErrors && RaidExtractor.OutputLayout.ActiveId(dir) is { } stuckId)
            {
                var mark = Path.Combine(dir, "autoplay", "restarted-on-errors.txt");
                var last = File.Exists(mark) && DateTime.TryParse(File.ReadAllText(mark), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
                if (host.NoRotation || DateTime.UtcNow - last > TimeSpan.FromHours(1))
                {
                    File.WriteAllText(mark, DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                    live.Dispose();
                    Print($"rotation: account {stuckId} stopped on errors; the game is closed and started again on it");
                    LiveAutoplayHost.Relaunch(dir, "autoplay --restart-first" + (args.Contains("--no-yield") ? " --no-yield" : "") + (host.NoRotation ? " --no-rotation" : ""));
                    return Cli.Failed;
                }
                Print("rotation: this account stopped on errors again after a restart; going on with the next one");
            }
            if ((why.StartsWith("rotation", StringComparison.Ordinal) || onErrors) && RaidExtractor.OutputLayout.ActiveId(dir) is { } current
                && PickNext(dir, current, why, host.RemainingMinutes(), host.LoadSettings().Planner) is { } next)
            {
                host.ClearNextAccount();
                live.Dispose();
                Print($"rotation: from account {current} to {next}");
                var switched = await SwitchAccountCommand.RunAsync(["switch-account", next.ToString(System.Globalization.CultureInfo.InvariantCulture)], outDir, output);
                // A failed switch may have left the game closed: the new bot starts it (and goes on with whichever account it shows: it refuses another one).
                if (switched != Cli.Ok)
                {
                    // Tried again in 5 minutes, not after a whole new turn (Ehsan 2026-11-05: "you keep going to the same account while its 30 minutes finished":
                    // a failed switch on a small Remote Desktop screen gave this account another 30 minutes).
                    var slice = RaidExtractor.AccountPool.Load(dir).SliceOf(current);
                    new RaidExtractor.AccountTurn { Id = current, StartedUtc = DateTime.UtcNow.AddMinutes(5 - Math.Max(5, slice)) }.Save(dir);
                    Print($"rotation: the switch to {next} failed; this account plays on and the switch is tried again in 5 minutes");
                    next = current;
                }
                RaidExtractor.OutputLayout.SetActive(dir, next);
                LiveAutoplayHost.Relaunch(dir, "autoplay" + (switched != Cli.Ok ? " --restart-first" : "") + (args.Contains("--no-yield") ? " --no-yield" : ""));
            }
            return why.Contains("errors in a row", StringComparison.Ordinal) ? Cli.Failed : Cli.Ok;
        }
    }

    /// <summary>
    /// After a pause the game is looked at again (the person may have switched accounts or closed it): closed, the bot starts it again; on another account of
    /// the pool (enabled), that account plays on; on one the bot does not play, it goes back to its own; unsure (not readable), the game's account stays.
    /// </summary>
    private static string? AfterPause(string dir, LiveGame live, string[] args)
    {
        if (RaidExtractor.OutputLayout.ActiveId(dir) is not { } want) return null;
        var running = System.Diagnostics.Process.GetProcessesByName("Raid");
        var up = running.Length > 0;
        foreach (var p in running) p.Dispose();
        if (!up) return PauseGate.GameClosed;
        long? inGame;
        try { inGame = live.UserId(); }
        catch (Exception e) when (e is not OperationCanceledException) { inGame = null; }
        if (inGame is not { } now || now == want) return null;
        var pool = RaidExtractor.AccountPool.Load(dir);
        if (pool.Find(now) is { Enabled: true })
        {
            RaidExtractor.AccountTurn.Begin(dir, now, pool.SliceOf(now), DateTime.UtcNow);
            RaidExtractor.OutputLayout.SetActive(dir, now);
            return PauseGate.NowOn;
        }
        return PauseGate.SwitchBack;
    }

    private static int Explore(string outDir, Action<string> print, bool tree = false)
    {
        var (live, problem) = LiveGame.Open(GameCommands.LivePaths(outDir));
        if (live is null)
        {
            print(problem!);
            return Cli.Failed;
        }
        using (live)
        {
            UnityUi ui;
            try { ui = live.Ui(UiCommands.NativeLayoutPath); }
            catch (UiReadException e)
            {
                print(e.Message);
                return Cli.Failed;
            }
            var policy = Game.Window.WindowPolicy.Load(GameCommands.WindowConfig);
            var game = new LivePlayGame(live, ui, Path.Combine(outDir, "autoplay", "explore"), policy, print);
            foreach (var line in game.Explore()) print(line);
            if (tree) print($"element trees: {game.DumpScreenFile("explore --tree")}");
            return Cli.Ok;
        }
    }

    /// <summary>
    /// The gear upgrade on its own (Ehsan 2026-11-17, to test it): the pieces the given champions wear, by the account's Gear upgrade settings and the silver
    /// kept, exactly as after a gearing. <c>--dry-run</c> only lists them.
    /// </summary>
    private static async Task<int> GearUpgrade(string[] args, string outDir, Action<string> print)
    {
        var ids = args.Skip(1).Where(a => int.TryParse(a, out _)).Select(int.Parse).ToList();
        if (ids.Count == 0) { print("autoplay-gear-upgrade <champion id>... [--dry-run]"); return Cli.Failed; }
        var (live, problem) = LiveGame.Open(GameCommands.LivePaths(outDir));
        if (live is null) { print(problem!); return Cli.Failed; }
        using (live)
        {
            UnityUi ui;
            try { ui = live.Ui(UiCommands.NativeLayoutPath); }
            catch (UiReadException e) { print(e.Message); return Cli.Failed; }
            var folder = Path.Combine(outDir, "autoplay", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-gear-upgrade");
            Directory.CreateDirectory(folder);
            var policy = Game.Window.WindowPolicy.Load(GameCommands.WindowConfig);
            var game = new LivePlayGame(live, ui, folder, policy, l => print($"{DateTime.Now:HH:mm:ss} {l}"), GameCommands.LivePaths(outDir).RaidExtractorRoot, outDir);
            try
            {
                var done = await game.UpgradeWornAsync(ids, "gear-upgrade command", null, args.Contains("--dry-run"), CancellationToken.None);
                print(done.Length == 0 ? "gear upgrade: nothing to do (off, or no piece matches)" : done);
                return Cli.Ok;
            }
            catch (PlayStopException e) { print($"stopped: {e.Message}"); return Cli.Failed; }
        }
    }

    /// <summary>
    /// Who plays next, with the held turns of bot round 12: a turn cut short (the banner's "Next account", the account open on another device) keeps its remaining
    /// minutes and goes to the account the rotation picks; a turn that ended on its own sends the bot first to an account whose held minutes wait for this one,
    /// else (after a returning turn) on in the normal order from the account it came back after.
    /// </summary>
    public static long? PickNext(string dir, long current, string why, int remainingMinutes, PlannerSettings p)
    {
        var pool = RaidExtractor.AccountPool.Load(dir);
        var now = DateTime.UtcNow;
        var held = HeldTurns.Load(dir);
        long? Normal(long from) => NextAccount(dir, from, p);
        var cut = why == "rotation: " + HeldTurns.Reason || why.Contains(AutoplayEngine.AnotherDevice, StringComparison.Ordinal);
        long? next;
        if (cut)
        {
            next = Normal(current);
            held = held.Skip(current, remainingMinutes, next, now);
        }
        else (next, held) = held.After(pool, current, now, Normal);
        try { held.Save(dir); } catch (IOException) { }
        return next;
    }

    /// <summary>
    /// The account to play next: in the pool's order, or (Auto Play's planner "next account by urgency") the one whose plan is most urgent
    /// (raid-extractor AccountUrgency: energy near its cap, tokens full, follow-ups, daily quests near the reset, hours since last played).
    /// </summary>
    internal static long? NextAccount(string dir, long current, PlannerSettings p)
    {
        var pool = RaidExtractor.AccountPool.Load(dir);
        if (!p.NextAccountByUrgency) return pool.Next(current);
        var shared = RaidExtractor.OutputLayout.Shared(dir);
        var now = DateTime.UtcNow;
        return pool.NextByUrgency(current, id => RaidExtractor.AccountUrgency.For(shared, id, now, p.QuestDeadlineHours));
    }
}
