using RaidActions.Autoplay;

namespace RaidActions.App.Input;

/// <summary>What the banner asked while a gear command runs.</summary>
public enum GearSignal { None, Pause, Stop, Next }

/// <summary>
/// Bot round 40 (owner 26 Nov 22:41: Next account and Pause did nothing while the bot geared up). The gear commands run in-process
/// (LivePlayGame.RunCommand) and never looked at the banner's requests, so Pause, Stop and Next account only acted after the whole gear move.
/// A command now asks <see cref="CheckpointAsync"/> before every piece (and every battle wait): Pause holds there (and, through
/// <see cref="PauseGate.Hold"/>, before every single click), Stop and Next account end the command cleanly after the current piece
/// (<see cref="NavigatingDriver.StopException"/>, with <see cref="TakeInterrupted"/> telling the caller it was no failure).
/// </summary>
public static class GearGate
{
    /// <summary>The marker the interrupting stop carries in its message.</summary>
    public const string Marker = "Gear move interrupted";

    private static Func<GearSignal>? _poll;
    private static CancellationToken _ct;
    private static string? _interrupted;
    private static Func<TimeSpan, CancellationToken, Task> _delay = (t, c) => Task.Delay(t, c);
    private static Action<string> _log = _ => { };
    private static bool _saidPause;

    /// <summary>How often a held pause looks at the request again.</summary>
    public static TimeSpan PauseLook { get; set; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Pieces that finished since <see cref="Begin"/> (for the log line of an interrupted move).</summary>
    public static int Pieces { get; private set; }

    /// <summary>Whether a Next account request counts (a bot run with --no-rotation ignores it); set by the live command.</summary>
    public static Func<bool> NextAllowed { get; set; } = () => true;

    public static bool Active => _poll is not null;

    public static void Begin(Func<GearSignal> poll, CancellationToken ct, Action<string>? log = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _poll = poll; _ct = ct; _interrupted = null; _saidPause = false; Pieces = 0;
        _log = log ?? (_ => { });
        _delay = delay ?? ((t, c) => Task.Delay(t, c));
        PauseGate.Hold = InputHold;
    }

    public static void End()
    {
        _poll = null;
        PauseGate.Hold = null;
        _log = _ => { };
    }

    /// <summary>The reason a checkpoint ended the command (null: none); reading it clears it.</summary>
    public static string? TakeInterrupted()
    {
        var r = _interrupted;
        _interrupted = null;
        return r;
    }

    public static string? Interrupted => _interrupted;

    /// <summary>A piece is done (counted for the log of an interrupted move).</summary>
    public static void PieceDone() { if (_poll is not null) Pieces++; }

    /// <summary>
    /// Between pieces: holds while paused (resumes when the request goes), throws a StopException (marker) on Stop or Next account.
    /// <paramref name="done"/>: a piece just finished (counted for the log).
    /// </summary>
    public static async Task CheckpointAsync(string what, CancellationToken ct, bool done = false)
    {
        if (_poll is null) return;
        if (done) Pieces++;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            switch (_poll())
            {
                case GearSignal.Pause:
                    if (!_saidPause) { _saidPause = true; _log($"gear: paused before {what} (resumes when the pause goes)"); }
                    await _delay(PauseLook, ct);
                    continue;
                case GearSignal.Stop:
                    throw Interrupt($"stop asked", what);
                case GearSignal.Next:
                    throw Interrupt($"next account asked", what);
                default:
                    if (_saidPause) { _saidPause = false; _log("gear: resumed"); }
                    return;
            }
        }
    }

    private static NavigatingDriver.StopException Interrupt(string why, string what)
    {
        _interrupted = why;
        _log($"gear: {why}: stopped before {what} after {Pieces} piece(s); the gear stays as it is");
        return new NavigatingDriver.StopException($"{Marker} ({why}) before {what}");
    }

    /// <summary>The input gate while a gear command runs: a pause holds the click (the current one is done), nothing else refuses.</summary>
    private static string? InputHold()
    {
        if (_poll is null) return PauseGate.IsPaused?.Invoke() == true ? PauseGate.Refusal : null;
        var announced = false;
        while (_poll() == GearSignal.Pause)
        {
            if (_ct.IsCancellationRequested) return PauseGate.Refusal;
            if (!announced) { announced = true; if (!_saidPause) { _saidPause = true; _log("gear: paused (the current click is done; resumes when the pause goes)"); } }
            Thread.Sleep(PauseLook);
        }
        return null;
    }
}
