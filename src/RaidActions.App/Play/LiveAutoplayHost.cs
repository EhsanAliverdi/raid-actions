using System.Runtime.InteropServices;
using System.Text.Json;
using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.App.Play;

/// <summary>
/// Auto Play on this PC: real time, the files the app shares with the bot (raid-extractor's output/autoplay: settings.json read
/// before every decision, status.json written, events-&lt;day&gt;.jsonl appended, stop.request), and the person's own input
/// (GetLastInputInfo, minus the input this process sent).
/// </summary>
public sealed class LiveAutoplayHost(string dir, Action<string> print, bool watchPerson, Func<AutoplaySettings, AutoplaySettings>? overrideSettings = null, string? simCompareDir = null) : IAutoplayHost
{
    /// <summary>A check of the game itself (LivePlayGame.SessionTaken): why it cannot be played now, or null.</summary>
    public Func<string?>? GameBlocked { get; set; }

    private static readonly JsonSerializerOptions OneLine = new(AutoplayJson.Options) { WriteIndented = false };

    public DateTime UtcNow => DateTime.UtcNow;
    public Random Random { get; } = new();
    public int ProcessId => Environment.ProcessId;

    public Task DelayAsync(TimeSpan delay, CancellationToken ct) => delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, ct);

    public AutoplaySettings LoadSettings()
    {
        // The silver kept from everything (Ehsan 2026-11-17) raises each area's lower floor as the bot plays; the file keeps each area's own value.
        var s = AutoplaySettings.Load(dir).WithSilverFloor();
        s = overrideSettings is null ? s : overrideSettings(s);
        // "Use the PC" (bot round 31): the setting is read live; in that mode the bot never yields to the person (its clicks wait for idle input instead).
        RaidActions.App.Input.BackgroundMode.Live = s.UseThePc;
        if (s.UseThePc) return s.Pacing.YieldToPersonMinutes != 0 ? s with { Pacing = s.Pacing with { YieldToPersonMinutes = 0 } } : s;
        // A remote viewer connected (Chrome Remote Desktop; RemoteViewer): the bot yields to the person's input even with --no-yield.
        return s.Pacing.YieldToPersonMinutes == 0 && RaidActions.App.Input.RemoteViewer.Connected()
            ? s with { Pacing = s.Pacing with { YieldToPersonMinutes = RaidActions.App.Input.RemoteViewer.YieldMinutes } } : s;
    }

    public bool StopRequested() => File.Exists(AutoplayStatus.StopPathIn(dir));

    /// <summary>The app's pause request (the banner's Pause button): its time, UTC; null when there is none.</summary>
    public DateTime? PausedSince()
    {
        var path = RaidActions.Autoplay.PauseGate.PathIn(dir);
        try
        {
            if (!File.Exists(path)) return null;
            return DateTime.TryParse(File.ReadAllText(path).Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t)
                ? t.ToUniversalTime() : File.GetLastWriteTimeUtc(path);
        }
        catch (IOException) { return DateTime.UtcNow; }
    }

    /// <summary>The banner's "Resume now" (resume-now.request, not the pause file): consumed when read.</summary>
    public bool TakeResumeNow()
    {
        var path = RaidActions.Autoplay.PauseGate.ResumeNowPathIn(dir);
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (IOException) { return false; }
    }

    /// <summary>The banner's "Next account" (next-account.request in this account's folder): true while the request stands.</summary>
    public bool NextAccountAsked() => !NoRotation && File.Exists(HeldTurns.RequestPathIn(dir));

    /// <summary>The request is answered (or stale): removed.</summary>
    public void ClearNextAccount()
    {
        try { File.Delete(HeldTurns.RequestPathIn(dir)); } catch (IOException) { }
    }

    /// <summary>Minutes left in this account's turn (0 when no turn is known).</summary>
    public int RemainingMinutes()
    {
        if (RaidExtractor.OutputLayout.GameId(dir) is not { } current || RaidExtractor.AccountTurn.Load(dir) is not { } turn || turn.Id != current) return 0;
        return HeldTurns.Remaining(turn, RaidExtractor.AccountPool.Load(dir).SliceOf(current), DateTime.UtcNow);
    }

    public TimeSpan? TurnLeft() =>
        RaidExtractor.OutputLayout.GameId(dir) is not { } current || RaidExtractor.AccountTurn.Load(dir) is not { } turn || turn.Id != current || !CanRotate() ? null
        : TimeSpan.FromMinutes(HeldTurns.Remaining(turn, RaidExtractor.AccountPool.Load(dir).SliceOf(current), DateTime.UtcNow));

    private bool _heldApplied;

    /// <summary>Round 12: at the first look of a bot on an account whose held minutes are owed, the turn is exactly those minutes.</summary>
    private void ApplyHeld(long current, RaidExtractor.AccountPool pool, DateTime now)
    {
        if (_heldApplied) return;
        _heldApplied = true;
        var held = HeldTurns.Load(dir);
        if (held.TurnFor(current, pool, now) is not { } back) return;
        try
        {
            back.Turn.Save(dir);
            back.Left.Save(dir);
        }
        catch (IOException) { return; }
        _turn = null;
        print($"rotation: {NameOf(current)} comes back for its held {held.Find(current)!.Minutes} min");
    }

    public void PauseBegan() => MouseInput.ReleaseStuck();

    /// <summary>Set by the command: re-reads the game after a pause (the account it shows, whether it is still open); null: go on.</summary>
    public Func<string?>? AfterPause { get; set; }

    /// <summary>The slice clock stood still: the turn's start moves on by the pause; then the game is looked at again.</summary>
    public string? PauseEnded(TimeSpan pausedFor)
    {
        try
        {
            if (RaidExtractor.AccountTurn.Load(dir) is { } turn && pausedFor > TimeSpan.Zero)
            {
                _turn = turn with { StartedUtc = turn.StartedUtc + pausedFor };
                _turn.Save(dir);
            }
        }
        catch (IOException) { }
        return AfterPause?.Invoke();
    }

    public DateTime? PersonLastInputUtc()
    {
        if (!watchPerson && !RaidActions.App.Input.RemoteViewer.Connected()) return null;
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return null;
        var ago = TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
        var at = DateTime.UtcNow - ago;
        // Input within 2 s of the bot's own is the bot's (a click, the keystroke that brings the game to the front).
        return BotInputMark.IsBots(at, MouseInput.LastSentUtc, InheritedBotInput) ? null : at;
    }

    /// <summary>When the switch-account command before this bot last sent input (Plarium Play's profile click): that input is the bot's too (BotInputMark).</summary>
    public DateTime? InheritedBotInput { get; set; }

    /// <summary>
    /// Why no click can reach the game now: the session is disconnected or locked, or the game window does not fit the screen (the
    /// window is then moved onto the screen, same size, and checked again: a phone in portrait is wide enough for the minimum window).
    /// </summary>
    public string? InputBlocked()
    {
        // The session first, with or without --no-yield (2026-11-04: with it this whole check was skipped, so a closed Remote Desktop was never handed to
        // the console and every click failed): no click can reach a disconnected or locked session, whoever uses the PC.
        if (MouseInput.SessionProblem() is { } session)
        {
            // Ehsan (2026-10-29): "always hand the session to the console; a remote connection should not stop Auto Play". Only for a
            // session that is already disconnected (never while he is connected): the on-demand task moves it to the PC's monitor.
            // The session guard hands it over (it also watches every 3 s, Ehsan 2026-11-06: "remote connection should not break the bot").
            if (SessionGuard.TryHandoff())
            {
                Thread.Sleep(5000);
                if (MouseInput.SessionProblem() is null) return null;
            }
            return session;
        }
        // The game drawing and its window on the screen are checked too: --no-yield only stops the bot waiting for a person (PersonLastInputUtc).
        if (_drawCheckAt is { } check && DateTime.UtcNow >= check)
        {
            // Every 10 minutes: the game can stop drawing later too (2026-11-02: black an hour after the handoff, and the bot played on by memory).
            _drawCheckAt = DateTime.UtcNow + TimeSpan.FromMinutes(10);
            RestartIfBlank();
        }
        var (w, why) = Game.Window.GameWindow.Find();
        if (w is null) return why;
        if (GameBlocked?.Invoke() is { } game)
        {
            if (game == LivePlayGame.ConnectionLostText) RetryConnection();
            return game;
        }
        // After a Retry the game loads again and cannot be read for a while (2026-11-05 05:33: the box closed, the areas found nothing readable and the
        // bot restarted the game as frozen, a minute into the load): up to 5 minutes for it to load.
        if (_connectionTries > 0 && DateTime.UtcNow - _lastRetry < TimeSpan.FromMinutes(5) && GameReadable?.Invoke() == false)
            return "the game is loading again after Retry";
        // Counted again only after 5 minutes with no Retry (11 Dec 02:52, 165001576: the box closed a moment after each Retry, the game read fine, the count
        // went back to 1, and the restart after 6 tries never came while the box kept coming back).
        if (DateTime.UtcNow - _lastRetry >= TimeSpan.FromMinutes(5)) _connectionTries = 0;
        if (w.Minimized || MouseInput.OffScreen(w) is null) return null;
        var (after, problem) = Game.Window.WindowFit.Apply(w, Game.Window.WindowFit.Plan(w, w.Client.Width, w.Client.Height));
        if (after is null) return "the game window is off the screen and could not be moved: " + problem;
        return MouseInput.OffScreen(after) is { } still ? still + " (moved it as far as it goes)" : null;
    }

    /// <summary>Presses the game's Retry on its connection error box (LivePlayGame.RetryConnection): null when pressed.</summary>
    public Func<string?>? RetryGame { get; set; }

    /// <summary>The game's UI can be read (LivePlayGame.UiReadable).</summary>
    public Func<bool>? GameReadable { get; set; }

    private DateTime _lastRetry = DateTime.MinValue;
    private int _connectionTries;

    /// <summary>
    /// The game cannot reach its server: Retry every 2 minutes, and after 6 tries (12 minutes) a restart of the game (2026-11-05: the box came back after
    /// every Retry; nothing was counted as an area's error, so no area is held for it).
    /// </summary>
    private void RetryConnection()
    {
        if (DateTime.UtcNow - _lastRetry < TimeSpan.FromMinutes(2)) return;
        _lastRetry = DateTime.UtcNow;
        if (++_connectionTries > 6)
        {
            Event(new AutoplayEvent(DateTime.UtcNow, "engine", "restart", "the game could not reach its server for 12 minutes: restarting it"));
            Relaunch(dir, "autoplay --restart-first" + (watchPerson ? "" : " --no-yield"));
        }
        var why = RetryGame?.Invoke();
        Event(new AutoplayEvent(DateTime.UtcNow, "engine", "connection", why is null
            ? $"the game cannot reach its server: Retry pressed (try {_connectionTries} of 6 before a restart)"
            : "the game cannot reach its server; Retry was not pressed: " + why));
    }

    /// <summary>
    /// The session guard for this bot (B-1/B-2, Ehsan 2026-11-06): the console handoff as soon as the Remote Desktop is disconnected (checked every 3 s),
    /// and inputs that wait for the session instead of failing. Each handoff is an event, and the game's drawing is checked 20 s later (it can go black).
    /// </summary>
    public void GuardSession()
    {
        SessionGuard.Handoff = () =>
        {
            var ran = RunHandoff();
            Event(new AutoplayEvent(DateTime.UtcNow, "engine", "handoff", ran is null
                ? "Remote Desktop disconnected: handed the session to the console so Auto Play keeps playing"
                : "Remote Desktop disconnected; the console handoff did not run: " + ran));
            if (ran is null) _drawCheckAt = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            return ran;
        };
        SessionGuard.Log = text => print($"{DateTime.Now:HH:mm:ss} session: {text}");
        // An account read is reused until the next input (a full read takes seconds; Auto Play asked for many with nothing sent between).
        RaidActions.Game.Memory.LiveGame.LastInputUtc = () => MouseInput.LastSentUtc;
        RaidActions.Game.Memory.LiveGame.SlowReadLog = text => print($"{DateTime.Now:HH:mm:ss} autoplay: {text}");
        SessionGuard.Watch(TimeSpan.FromSeconds(3));
    }

    /// <summary>When to look at the game after a handoff.</summary>
    private DateTime? _drawCheckAt = DateTime.UtcNow + TimeSpan.FromMinutes(2);

    /// <summary>
    /// The game can stop drawing when the session moves (2026-11-02: a black window, the memory still fine, so everything looked healthy). The bot is tied to the
    /// game's process, so a new bot restarts the game and plays on, and this one ends.
    /// </summary>
    private void RestartIfBlank()
    {
        // Black means blank with the game in front: behind another window (the app, 2026-11-02) a capture is blank too, and that is nothing.
        bool Black()
        {
            var (w, _) = Game.Window.GameWindow.Find();
            if (w is null || MouseInput.EnsureForeground(w) is not null) return false;
            Thread.Sleep(1500);
            (w, _) = Game.Window.GameWindow.Find();
            if (w is null) return false;
            var (capture, problem) = Game.Window.WindowCapture.Take(w);
            capture?.Dispose();
            return capture is null && problem == "The capture is blank.";
        }
        if (!Black()) return;
        Thread.Sleep(15000);
        if (!Black()) return;
        Event(new AutoplayEvent(DateTime.UtcNow, "engine", "restart", "the game went black after the session moved: restarting it and playing on"));
        Relaunch(dir);
    }

    /// <summary>
    /// Restarts the game and plays on: the bot is tied to the game's process, so a new bot (autoplay --restart-first) does it and this one ends.
    /// </summary>
    public static void Relaunch(string dir, string args = "autoplay --restart-first")
    {
        var exe = Environment.ProcessPath!;
        // The log of the account that is active now (2026-11-25 live: AUTOPLAY_LOG, set by the app for the first account, was passed down every rotation, so each
        // new account's bot wrote into the previous account's bot.log). A log the app pointed outside the account folders is kept.
        var given = Environment.GetEnvironmentVariable("AUTOPLAY_LOG");
        var log = given is not null && !given.Contains(Path.DirectorySeparatorChar + RaidExtractor.OutputLayout.AccountsFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? given
            : Path.Combine(RaidExtractor.OutputLayout.ForAccount(dir), AutoplaySettings.Folder, "bot.log");
        // Through "start", in its own process tree: a plain child died with this process (2026-11-02: the old bot left and no new one came).
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c start \"\" /b cmd /c \"ping -n 4 127.0.0.1 >nul & \"{exe}\" {args} >> \"{log}\" 2>&1\"")
            { UseShellExecute = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
        Environment.Exit(0);
    }

    /// <summary>Runs the on-demand "Raid console handoff" task (raid-extractor scripts/disconnect-to-console.ps1); null when it ran.</summary>
    private static string? RunHandoff()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "/run", "/tn", "Raid console handoff" }) psi.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0 ? null : $"schtasks exit {p.ExitCode}: {err.Trim()}";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return e.Message; }
    }

    private DateTime _beatAt = DateTime.MinValue;

    /// <summary>The bot is running now: a heartbeat beside turn.json (throttled), so a later start can tell how long no bot ran (<see cref="TurnClock"/>).</summary>
    private void Beat()
    {
        var now = DateTime.UtcNow;
        if (now - _beatAt < TurnClock.BeatEvery || RaidExtractor.OutputLayout.GameId(dir) is not { } id) return;
        _beatAt = now;
        TurnClock.Save(Path.GetDirectoryName(RaidExtractor.AccountTurn.PathIn(dir))!, new TurnClock.Beat(id, now));
    }

    private bool _gapChecked;

    /// <summary>At the first look in a new process: the time no bot ran moves the turn's start on, like a pause does (08:10, 165001576: hours stopped, then "its 45 minutes are used").</summary>
    private RaidExtractor.AccountTurn? ExcludeStoppedTime(RaidExtractor.AccountTurn? kept, long current, DateTime now)
    {
        if (_gapChecked) return kept;
        _gapChecked = true;
        if (kept is null || kept.Id != current) return kept;
        var folder = Path.GetDirectoryName(RaidExtractor.AccountTurn.PathIn(dir))!;
        var beat = TurnClock.Load(folder);
        // No heartbeat yet (the first start after this change): the status file's last write is the last time the old bot was alive.
        if (beat is null && File.Exists(AutoplayStatus.PathIn(dir))) beat = new TurnClock.Beat(current, File.GetLastWriteTimeUtc(AutoplayStatus.PathIn(dir)));
        var gap = TurnClock.Gap(beat, current, now);
        if (gap <= TimeSpan.Zero) return kept;
        var moved = kept with { StartedUtc = TurnClock.ShiftedStart(kept.StartedUtc, gap, now) };
        try { moved.Save(dir); } catch (IOException) { }
        print($"rotation: no bot ran for {gap.TotalMinutes:0} min: not counted in this turn");
        return moved;
    }

    public void WriteStatus(AutoplayStatus status)
    {
        Beat();
        try { status.Save(dir); }
        catch (IOException) { } // the app is reading it: the next write (a few seconds later) gets through
        catch (UnauthorizedAccessException) { }
    }

    public void Event(AutoplayEvent e)
    {
        print($"{e.Utc.ToLocalTime():HH:mm:ss} [{e.Area}] {e.Kind}: {e.Text}");
        if (simCompareDir is not null && e.Kind == "battle") SimCompare.ResolveFromEvent(simCompareDir, e);   // the real outcome of a battle the second opinion simulated
        try
        {
            var path = AutoplayStatus.EventsPathIn(dir, e.Utc.ToLocalTime());
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, JsonSerializer.Serialize(e, OneLine) + Environment.NewLine);
        }
        catch (IOException) { }
    }

    /// <summary>Today's events (to carry today's counters over a restart).</summary>
    public IReadOnlyList<AutoplayEvent> RecentEvents() => Recent(dir);

    private RaidExtractor.AccountTurn? _turn;

    /// <summary>
    /// The turn on the account in the game ends now? It starts once per account (turn.json, which the app shows); the app's "+20 min" is read back each
    /// time.
    /// </summary>
    private string StatePath => Path.Combine(dir, AutoplaySettings.Folder, "state.json");

    public IReadOnlyDictionary<string, string> LoadActivityState()
    {
        try
        {
            return File.Exists(StatePath) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StatePath), AutoplayJson.Options) ?? [] : new Dictionary<string, string>();
        }
        catch (Exception e) when (e is IOException or JsonException) { return new Dictionary<string, string>(); }
    }

    public void SaveActivityState(IReadOnlyDictionary<string, string> states) => AutoplayJson.WriteAtomic(StatePath, states);

    public void SaveQuests(QuestSnapshot snapshot) => snapshot.Save(dir);

    public QuestSnapshot? LoadQuests() => QuestSnapshot.Load(dir);

    public void SaveQuestBoard(QuestBoard board) => board.Save(dir);

    public DayRecord? LoadDay(DateTime utc) => File.Exists(DayRecord.PathIn(dir, DayRecord.DateOf(utc))) ? DayRecord.LoadOrNew(dir, utc) : null;

    public void SaveDay(DayRecord day)
    {
        try { day.Save(dir, UtcNow); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public List<TurnReviewRecord> ReviewsOf(string day) => TurnReview.Load(dir, day);

    public TurnReviewRecord? LastReview() => TurnReview.Last(dir, DayRecord.DateOf(UtcNow));

    public void SaveReview(TurnReviewRecord review) => TurnReview.Append(dir, review with { Account = (RaidExtractor.OutputLayout.GameId(dir) ?? 0).ToString() });

    public void SaveEnergyToday(RaidExtractor.Autoplay.EnergyToday plan)
    {
        try { plan.Save(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private (DateOnly Day, IReadOnlySet<string> Closed)? _schedule;

    /// <summary>The schedule (this account's visits of the last four weeks and raid-extractor's config/dungeon-days.json), worked out once a day.</summary>
    public IReadOnlySet<string> ClosedBySchedule(DateTime utc)
    {
        var day = DateOnly.FromDateTime(utc);
        if (_schedule is { } s && s.Day == day) return s.Closed;
        var repo = Path.GetDirectoryName(RaidExtractor.OutputLayout.Shared(dir));
        var closed = TodoPlanner.Schedule(TodoPlanner.LoadEvents(dir, utc), DungeonDaysConfig.Load(repo))
            .Where(d => d.IsOpen(utc.DayOfWeek) == false)
            .Select(d => RaidExtractor.Autoplay.EnergyPlaces.All.FirstOrDefault(p => p.Area == "Dungeon" && p.Name == d.Dungeon)?.Region)
            .OfType<string>().ToHashSet();
        _schedule = (day, closed);
        return closed;
    }

    private TaskStore? _store;
    private ITaskBook? _tasks;
    private bool _tasksTried;

    /// <summary>The account's tasks in the shared output/tasks.db (the account is this folder's name); null when it cannot be opened.</summary>
    public ITaskBook? Tasks
    {
        get
        {
            if (_tasksTried) return _tasks;
            _tasksTried = true;
            if (!long.TryParse(Path.GetFileName(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), out var id)) return null;
            try { _store = new TaskStore(TaskStore.PathIn(dir)); _tasks = _store.For(id); }
            catch (Microsoft.Data.Sqlite.SqliteException e) { print($"autoplay: the task store could not be opened ({e.Message}); tasks are not kept this run"); }
            return _tasks;
        }
    }

    /// <summary>A test run on one area (autoplay --only): the account in the game plays on, no rotation.</summary>
    public bool NoRotation { get; set; }

    public string? RotateDue(DateTime? nextUsefulUtc)
    {
        if (NoRotation) return null;
        if (RaidExtractor.OutputLayout.GameId(dir) is not { } current) return null;
        var pool = RaidExtractor.AccountPool.Load(dir);
        if (!pool.Rotate) return null;
        var now = DateTime.UtcNow;
        ApplyHeld(current, pool, now);
        // A new bot on the account whose turn ran out in the last two hours goes on with that turn, so it rotates at once (2026-11-05: a restart after the
        // game went black gave BlackLord65 a fresh 30 minutes after it had played an hour; Ehsan: "you keep going to the same account"). An older turn
        // (the bot was off) starts a new one.
        var kept = ExcludeStoppedTime(RaidExtractor.AccountTurn.Load(dir), current, now);
        Beat();
        _turn = _turn?.Id == current
            ? (kept is { } saved && saved.Id == current ? saved : _turn)
            : kept is { } last && last.Id == current && now - last.EndsUtc(pool.SliceOf(current)) is var over && over >= TimeSpan.Zero && over < TimeSpan.FromHours(2)
                ? last
                : RaidExtractor.AccountTurn.Begin(dir, current, pool.SliceOf(current), now);
        var due = pool.RotateDue(current, _turn, now, nextUsefulUtc);
        // The plan: a task in progress or an open follow-up (champions out of a vault) keeps the account up to TurnExtraMinutes past its time,
        // so work is not left half done for an hour (raid-extractor plan/todo-list.md).
        if (due is not null && TurnHeldFor(now, _turn.EndsUtc(pool.SliceOf(current))) is { } why)
        {
            if (_heldNote != why) { print($"rotation: the turn goes on ({why})"); _heldNote = why; }
            return null;
        }
        return due;
    }

    // A turn held for a task in progress does not keep an account another device has taken (2026-11-11 21:02: BlackLord65 opened elsewhere, a Faction
    // Wars gear task held the turn, and the bot waited instead of moving on; Ehsan: "both should move to the next account").
    public bool CanRotate() => !NoRotation && RaidExtractor.OutputLayout.GameId(dir) is { } current && RaidExtractor.AccountPool.Load(dir) is { Rotate: true } pool
        && pool.Next(current, DateTime.UtcNow) is not null;

    private string? _heldNote;
    private IReadOnlySet<string> _acting = new HashSet<string>();
    public void Acting(IReadOnlySet<string> areaIds) => _acting = areaIds;

    public void RestartStuckGame(string why)
    {
        Event(new AutoplayEvent(DateTime.UtcNow, "engine", "restart", "the game is stuck on a screen: restarting it (" + why + ")"));
        Relaunch(dir, "autoplay --restart-first" + (watchPerson ? "" : " --no-yield"));
    }

    /// <summary>The banner's goal and switch: this account's name, the next account of the pool and the end of this turn.</summary>
    public TurnView? BannerTurn()
    {
        if (NoRotation || RaidExtractor.OutputLayout.GameId(dir) is not { } current) return null;
        var pool = RaidExtractor.AccountPool.Load(dir);
        var who = NameOf(current);
        if (!pool.Rotate || _turn is null || _turn.Id != current) return new TurnView(who, null, null);
        var next = pool.Next(current, DateTime.UtcNow);
        return new TurnView(who, next is { } n ? NameOf(n) : null, next is null ? null : _turn.EndsUtc(pool.SliceOf(current)));
    }

    public TimeSpan? AwayAfterTurn()
    {
        if (NoRotation || RaidExtractor.OutputLayout.GameId(dir) is not { } current) return null;
        var pool = RaidExtractor.AccountPool.Load(dir);
        if (!pool.Rotate || pool.Next(current, DateTime.UtcNow) is null) return null;
        var now = DateTime.UtcNow;
        return TimeSpan.FromMinutes(pool.Accounts.Where(a => a.Enabled && a.Id != current && !a.PausedAt(now)).Sum(a => pool.SliceOf(a.Id)));
    }

    private string NameOf(long id)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(RaidExtractor.OutputLayout.AccountDir(dir, id), "account.json")));
            return doc.RootElement.GetProperty("account").GetProperty("name").GetString() ?? $"Account {id}";
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { return $"Account {id}"; }
    }

    /// <summary>Why the turn goes on past its time (a task in progress, an open follow-up, within the planner's extra minutes); null: it ends.</summary>
    private string? TurnHeldFor(DateTime now, DateTime ends)
    {
        // Energy never extends a turn (owner 2026-12-07: a turn ends at its slice; the energy overflow burn's extra minutes are gone, energy gets the time that is left).
        var extra = LoadSettings().Planner.TurnExtraMinutes;
        if (extra <= 0 || now >= ends.AddMinutes(extra) || Tasks is not { } book) return null;
        IReadOnlyList<TaskRow> open;
        try { open = book.OpenTasks(); }
        catch (Microsoft.Data.Sqlite.SqliteException) { return null; }
        var task = TurnHold.Pick(open, now, _acting);
        return task is null ? null : $"{task.Title}: up to {extra} min more";
    }

    public static List<AutoplayEvent> Today(string dir) => Day(dir, DateTime.Now);

    /// <summary>Yesterday's and today's events: for a day that does not start at local midnight (the Clan Boss's).</summary>
    /// <summary>The events of the last <paramref name="days"/> days, oldest first (the Faction Wars record).</summary>
    public static List<AutoplayEvent> LastDays(string dir, int days) => [.. Enumerable.Range(0, Math.Max(1, days)).Reverse().SelectMany(d => Day(dir, DateTime.Now.AddDays(-d)))];

    public static List<AutoplayEvent> Recent(string dir) => [.. Day(dir, DateTime.Now.AddDays(-1)), .. Day(dir, DateTime.Now)];

    private static List<AutoplayEvent> Day(string dir, DateTime day)
    {
        var path = AutoplayStatus.EventsPathIn(dir, day);
        if (!File.Exists(path)) return [];
        var list = new List<AutoplayEvent>();
        foreach (var line in File.ReadLines(path))
        {
            try { if (JsonSerializer.Deserialize<AutoplayEvent>(line, AutoplayJson.Options) is { } e) list.Add(e); }
            catch (JsonException) { }
        }
        return list;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
}

/// <summary>One bot at a time: Auto Play holds this while it runs; a second Auto Play and the commands that click refuse while it is held.</summary>
public static class BotLock
{
    private const string AutoplayName = @"Local\RaidActions.Autoplay";

    /// <summary>Auto Play's lock, or null when another Auto Play holds it.</summary>
    public static Mutex? TakeAutoplay()
    {
        var m = new Mutex(true, AutoplayName, out var created);
        if (created) return m;
        m.Dispose();
        return null;
    }

    public static bool AutoplayRunning()
    {
        if (!Mutex.TryOpenExisting(AutoplayName, out var m)) return false;
        m.Dispose();
        return true;
    }
}
