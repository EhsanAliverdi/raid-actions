namespace RaidActions.Autoplay;

/// <summary>Where a background search stands (<see cref="BackgroundSearch{TKey,TResult}.Poll"/>).</summary>
public enum SearchState { Pending, Done, Failed }

/// <summary>
/// Team searches that run beside the bot (bot round 3, 2026-11-25: a Cursed City search stood the bot on the village for 9.5 minutes): one search at a
/// time on a worker thread, in the order asked; the caller polls and does something else while a result is not ready. A result is kept for
/// <see cref="MaxAge"/>, then asked again. A failed search is kept as failed (the caller skips that key) until <see cref="Clear"/>.
/// </summary>
public sealed class BackgroundSearch<TKey, TResult> where TKey : notnull
{
    private sealed record Entry(Task<TResult> Task, DateTime At);

    private readonly Dictionary<TKey, Entry> _entries = [];
    private Task _tail = Task.CompletedTask;
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();

    public BackgroundSearch(Func<DateTime>? now = null, TimeSpan? maxAge = null)
    {
        _now = now ?? (() => DateTime.UtcNow);
        MaxAge = maxAge ?? TimeSpan.FromHours(12);
    }

    public TimeSpan MaxAge { get; }

    /// <summary>Searches asked for and not finished (running or waiting for their turn).</summary>
    public int Unfinished { get { lock (_lock) return _entries.Values.Count(e => !e.Task.IsCompleted); } }

    /// <summary>Searches finished (done or failed) and not yet taken away with <see cref="Remove"/>.</summary>
    public int Completed { get { lock (_lock) return _entries.Values.Count(e => e.Task.IsCompleted); } }

    /// <summary>Starts the search for the key when there is none (or its result is too old) and says where it stands; the result when done.</summary>
    public SearchState Poll(TKey key, Func<CancellationToken, Task<TResult>> work, out TResult? result, out Exception? error)
    {
        Task<TResult> task;
        lock (_lock)
        {
            if (!_entries.TryGetValue(key, out var e) || e.Task.IsCompleted && _now() - e.At > MaxAge && !e.Task.IsFaulted)
                _entries[key] = e = new Entry(Start(work), _now());
            task = e.Task;
        }
        result = default; error = null;
        if (!task.IsCompleted) return SearchState.Pending;
        if (task.IsFaulted || task.IsCanceled) { error = task.Exception?.GetBaseException() ?? new OperationCanceledException(); return SearchState.Failed; }
        result = task.Result;
        return SearchState.Done;
    }

    /// <summary>True when a search for the key was asked for (running, done or failed).</summary>
    public bool Has(TKey key) { lock (_lock) return _entries.ContainsKey(key); }

    /// <summary>Waits up to the grace for the key's search, so a quick one is used in the same turn.</summary>
    public async Task WaitAsync(TKey key, TimeSpan grace, CancellationToken ct)
    {
        Task<TResult>? t;
        lock (_lock) t = _entries.TryGetValue(key, out var e) ? e.Task : null;
        if (t is null || t.IsCompleted) return;
        await Task.WhenAny(t, Task.Delay(grace, ct));
    }

    /// <summary>Forgets a key (its result was used, or must be searched again).</summary>
    public void Remove(TKey key) { lock (_lock) _entries.Remove(key); }

    /// <summary>Forgets every finished search (a new day); running ones go on.</summary>
    public void Clear() { lock (_lock) foreach (var k in _entries.Where(kv => kv.Value.Task.IsCompleted).Select(kv => kv.Key).ToList()) _entries.Remove(k); }

    /// <summary>Asks the searches that have not started to stand down (the work gets the token).</summary>
    public void Stop() => _stop.Cancel();

    /// <summary>Called under the lock: each search waits for the one asked before it (first come, first served).</summary>
    private Task<TResult> Start(Func<CancellationToken, Task<TResult>> work)
    {
        var before = _tail;
        var task = Task.Run(async () =>
        {
            try { await before; } catch { /* the one before failed: its caller sees that */ }
            _stop.Token.ThrowIfCancellationRequested();
            return await work(_stop.Token);
        });
        _tail = task;
        return task;
    }
}
