using System.Text.Json;
using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>One account's turn that was cut short and is owed: its remaining minutes, and the account whose turn it comes back after.</summary>
public sealed record Held
{
    public long Id { get; init; }
    public int Minutes { get; init; }

    /// <summary>The account switched to instead; this one returns when that account's turn ends. Null: the switch is not decided yet.</summary>
    public long? After { get; init; }

    /// <summary>The returning turn has begun (the remaining minutes are being played).</summary>
    public bool Returning { get; init; }
    public DateTime HeldUtc { get; init; }
}

/// <summary>
/// "Next account" (bot round 12, Ehsan 2026-11-25: "I need a button that says move to the next account; it holds the remaining time of the current account and does
/// it after the next account"). The banner writes <c>autoplay/next-account.request</c> in the account's folder; the bot ends the turn after the current action,
/// keeps the remaining minutes here (<c>output/accounts/held-turns.json</c>, also read by the banner for its header), plays the next account, then comes back for
/// the held minutes and goes on in the normal order from where the next account was. The same happens when the account is open on another device.
/// Pure: the file is read and written by <see cref="Load"/> / <see cref="Save"/>.
/// </summary>
public sealed record HeldTurns
{
    /// <summary>A turn with less left than this is not worth a return trip (a switch costs about two minutes).</summary>
    public const int MinHeldMinutes = 3;

    public const string Reason = "moved to the next account from the banner";

    public List<Held> Holds { get; init; } = [];

    public static string PathIn(string dir) => Path.Combine(OutputLayout.Shared(dir), OutputLayout.AccountsFolder, "held-turns.json");

    public static string RequestPathIn(string accountDir) => Path.Combine(accountDir, AutoplaySettings.Folder, "next-account.request");

    public static HeldTurns Load(string dir)
    {
        try { return File.Exists(PathIn(dir)) ? JsonSerializer.Deserialize<HeldTurns>(File.ReadAllText(PathIn(dir)), AutoplayJson.Options) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string dir)
    {
        if (Holds.Count == 0) { try { File.Delete(PathIn(dir)); } catch (IOException) { } return; }
        AutoplayJson.WriteAtomic(PathIn(dir), this);
    }

    /// <summary>The minutes left of a turn (rounded up, never below zero).</summary>
    public static int Remaining(AccountTurn turn, int sliceMinutes, DateTime nowUtc) =>
        Math.Max(0, (int)Math.Ceiling((turn.EndsUtc(sliceMinutes) - nowUtc).TotalMinutes));

    private static bool Usable(AccountPool pool, long id, DateTime now) => pool.Find(id) is { Enabled: true } a && !a.PausedAt(now);

    public Held? Find(long id) => Holds.FirstOrDefault(h => h.Id == id);

    /// <summary>
    /// The account's turn is cut short (the banner's button or another device): its remaining minutes are held until <paramref name="target"/>, the account
    /// switched to, has had its turn. Less than <see cref="MinHeldMinutes"/> left: nothing is held (an older hold of the account is dropped).
    /// </summary>
    public HeldTurns Skip(long current, int remainingMinutes, long? target, DateTime nowUtc)
    {
        var rest = Holds.Where(h => h.Id != current).ToList();
        if (remainingMinutes >= MinHeldMinutes && target is { } t && t != current)
            rest.Add(new Held { Id = current, Minutes = remainingMinutes, After = t, HeldUtc = nowUtc });
        return new HeldTurns { Holds = rest };
    }

    /// <summary>
    /// The turn that ended on its own (time used, nothing due, errors): who plays next. An account held until this one's turn is over comes back first; after a
    /// returning turn the normal order goes on from the account it came back after (<paramref name="normal"/> is the pool's own choice from the account given).
    /// </summary>
    public (long? Next, HeldTurns Left) After(AccountPool pool, long current, DateTime nowUtc, Func<long, long?> normal)
    {
        var holds = Holds.Where(h => Usable(pool, h.Id, nowUtc) && h.Minutes >= MinHeldMinutes).ToList();
        if (holds.FirstOrDefault(h => h.After == current && !h.Returning && h.Id != current) is { } back)
            return (back.Id, new HeldTurns { Holds = holds });
        var own = holds.FirstOrDefault(h => h.Id == current && h.Returning);
        var rest = new HeldTurns { Holds = holds.Where(h => h.Id != current || !h.Returning).ToList() };
        if (own is null) return (normal(current), rest);
        var from = own.After ?? current;
        var next = normal(from);
        if (next == current || next is null) next = normal(current);
        return (next, rest);
    }

    /// <summary>
    /// The turn to begin on <paramref name="id"/>: when its held minutes are owed (the account it waited for has played) a turn of exactly those minutes, else null.
    /// </summary>
    public (AccountTurn Turn, HeldTurns Left)? TurnFor(long id, AccountPool pool, DateTime nowUtc)
    {
        if (Find(id) is not { Returning: false, After: not null } h || h.Minutes < MinHeldMinutes) return null;
        var turn = new AccountTurn { Id = id, StartedUtc = nowUtc, ExtraMinutes = h.Minutes - Math.Max(5, pool.SliceOf(id)) };
        return (turn, new HeldTurns { Holds = [.. Holds.Where(x => x.Id != id), h with { Returning = true }] });
    }
}
