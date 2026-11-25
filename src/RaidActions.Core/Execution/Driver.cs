using RaidExtractor;

namespace RaidActions.Execution;

/// <summary>The outcome of one action. A failed action stops the run; it is never retried.</summary>
public sealed record DriverResult(bool Ok, string? Message = null, bool Skipped = false)
{
    public static DriverResult Success(string? message = null) => new(true, message);

    /// <summary>The action was refused by the game and left undone (an equip warning): the run goes on, and the step does not count as done (the piece stays where it was).</summary>
    public static DriverResult SkippedStep(string message) => new(true, message, true);
    public static DriverResult Failure(string message) => new(false, message);
}

/// <summary>
/// Performs the UI actions of a run. The game driver (RaidActions.exe only) sends mouse/keyboard input; the fake driver sends none.
/// Each action is done once: on anything unexpected the driver returns a failure instead of trying again.
/// </summary>
public interface IGameDriver
{
    /// <summary>"fake" or "game".</summary>
    string Name { get; }

    /// <summary>Whether this driver sends input to the game.</summary>
    bool SendsInput { get; }

    Task<DriverResult> PerformAsync(UiAction action, CancellationToken ct);

    /// <summary>Saves what the game shows now (on a failure). Returns the file, or null when there is nothing to capture.</summary>
    string? SaveScreenshot(string folder, string name);
}

/// <summary>
/// A driver that can tell which of several interchangeable steps (same champion, each from the inventory) is cheapest to do next,
/// e.g. the one whose piece is already on screen. Reads only; a step not in <c>steps</c> means "the first".
/// </summary>
public interface IStepPicker
{
    Task<int> PickAsync(IReadOnlyList<int> steps, CancellationToken ct);
}

/// <summary>
/// Bot round 10: a driver that checks a step's result on the game's own screen (the champion screen's gear slots show the piece), so the runner's per-step
/// account read can wait for the champion's last step (one read per champion). A step it did not verify that way is verified by the account as before.
/// </summary>
public interface IScreenVerifiedDriver
{
    /// <summary>The step's Equip (and its confirmation) was checked on the screen and agreed.</summary>
    bool ScreenVerified(int step);
}

/// <summary>A fresh read of the account: RaidExtractor.Core against the game, or the fake game.</summary>
public interface IAccountSource
{
    Task<SavedExport> ReadAsync(CancellationToken ct);

    /// <summary>
    /// Bot round 21: the champions, gear and defence as they were a moment ago are enough (a team pick right after a navigation click): the last read when it is
    /// younger than <paramref name="maxAge"/> and nothing changed the account since (LiveGame.InvalidateStable), else a normal read. Default: a normal read.
    /// </summary>
    Task<SavedExport> ReadStableAsync(CancellationToken ct, TimeSpan maxAge) => ReadAsync(ct);
}

/// <summary>Human-like pacing between inputs.</summary>
public interface IPacer
{
    Task DelayAsync(UiAction next, CancellationToken ct);
}

public sealed class NoPacer : IPacer
{
    public static NoPacer Instance { get; } = new();
    public Task DelayAsync(UiAction next, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>A random pause in [min, max] before every input action (not before reads or the snapshot).</summary>
public sealed class RandomPacer(TimeSpan min, TimeSpan max, Random? random = null) : IPacer
{
    private readonly Random _random = random ?? Random.Shared;

    public Task DelayAsync(UiAction next, CancellationToken ct)
    {
        if (next.Kind is ActionKind.SaveSnapshot or ActionKind.VerifyStep or ActionKind.VerifyEnd) return Task.CompletedTask;
        var ms = min.TotalMilliseconds + _random.NextDouble() * (max - min).TotalMilliseconds;
        return Task.Delay(TimeSpan.FromMilliseconds(ms), ct);
    }
}

/// <summary>Pause between actions: <see cref="WaitAsync"/> holds while paused. Abort (the token) always wins.</summary>
public sealed class PauseGate
{
    private readonly object _lock = new();
    private TaskCompletionSource _open = Open();

    private static TaskCompletionSource Open()
    {
        var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        t.SetResult();
        return t;
    }

    public bool IsPaused { get { lock (_lock) return !_open.Task.IsCompleted; } }

    public void Pause()
    {
        lock (_lock) if (_open.Task.IsCompleted) _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Resume()
    {
        lock (_lock) _open.TrySetResult();
    }

    public Task WaitAsync(CancellationToken ct)
    {
        Task t;
        lock (_lock) t = _open.Task;
        return t.WaitAsync(ct);
    }
}

/// <summary>A driver for checks only: it refuses every action (used when nothing may run, e.g. validate against the live game).</summary>
public sealed class NoInputDriver : IGameDriver
{
    public string Name => "none";
    public bool SendsInput => false;
    public Task<DriverResult> PerformAsync(UiAction action, CancellationToken ct) => Task.FromResult(DriverResult.Failure("No executor: this session only checks."));
    public string? SaveScreenshot(string folder, string name) => null;
}
