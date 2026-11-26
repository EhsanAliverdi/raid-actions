namespace RaidActions.Autoplay;

/// <summary>
/// What the game and the chores tell the arenas about inbox token refills (bot round 22). The game refuses an inbox token entry while that token is at its cap
/// (round 19), so a refill that reaches its last day while the tokens stay full is lost. The inbox visit (chores) writes one day item per token kind
/// (<c>refill:Token</c>, <c>refill:Arena3x3Token</c>, <c>refill:LiveArenaToken</c>): Todo while a last-day entry waits at the cap, Cannot when the arena cannot
/// spend a token now (the reason is logged once), Done when it was taken or is gone. The arena that owns the token reads it, fights within its power limit and
/// takes the refill once a token is below the cap. The day record survives a rotation.
/// </summary>
public static class RefillGate
{
    public const string Prefix = "refill:";

    /// <summary>The token kinds with an arena: resource name, cap (GameplayData MaxTokens / MaxArena3X3Tokens / MaxLiveArenaTokens) and label.</summary>
    public static readonly IReadOnlyList<(string Resource, int Cap, string Label, string Area)> Kinds =
    [
        ("Token", 10, "Classic Arena", ClassicArenaActivity.AreaId),
        ("Arena3x3Token", 10, "Tag Team Arena", TagArenaActivity.AreaId),
        ("LiveArenaToken", 5, "Live Arena", LiveArenaActivity.AreaId),
    ];

    public static int Cap(string resource) => Kinds.FirstOrDefault(k => k.Resource == resource).Cap is var c and > 0 ? c : int.MaxValue;

    public static string Id(string resource) => Prefix + resource;

    /// <summary>A refill waits in its last day (Todo), or was left because the arena had nobody to fight (Cannot, tried again when the board changes).</summary>
    public static bool Pending(DayRecord day, string resource) => day.Get(Id(resource)) is { State: DayState.Todo or DayState.Cannot };

    /// <summary>Pending and the tokens sit at the cap: the arena should spend one first.</summary>
    // A refill fills to the cap and the game takes it only with no token left (2026-11-26 live): the arena keeps its turns while any token is left.
    public static bool Wants(DayRecord day, string resource, double tokens) => Pending(day, resource) && tokens > 0;

    /// <summary>The last-day entry is waiting and the game refuses it at the cap. Reopens a Cannot or Done item.</summary>
    public static void Mark(PlayContext ctx, string resource, string why)
    {
        var k = Kinds.First(x => x.Resource == resource);
        ctx.Day.Upsert(new DayItem(Id(resource), "Inbox", $"{k.Label} token refill (last day, tokens at the cap)", DayState.Todo, 0, 1, why), ctx.Utc);
    }

    /// <summary>The refill was taken, or no entry waits any more.</summary>
    public static void Done(PlayContext ctx, string resource)
    {
        var k = Kinds.First(x => x.Resource == resource);
        ctx.Day.Upsert(new DayItem(Id(resource), "Inbox", $"{k.Label} token refill", DayState.Done, 1, 0), ctx.Utc);
    }

    /// <summary>
    /// The arena cannot spend a token now (nobody under the power limit, off, the day's limit): the refill is left, logged once per change of state.
    /// Returns true when it was logged.
    /// </summary>
    public static bool Cannot(PlayContext ctx, string resource, string reason)
    {
        if (ctx.DryRun || ctx.Day.Get(Id(resource)) is not { State: DayState.Todo } old) return false;
        var k = Kinds.First(x => x.Resource == resource);
        ctx.Day.Upsert(old with { State = DayState.Cannot, Reason = reason }, ctx.Utc);
        ctx.Event(k.Area, "refill", $"a {k.Label} token refill is in its last day with the tokens at the cap, and the arena cannot spend one: {reason}; the refill cannot be used and is left");
        return true;
    }
}

/// <summary>Takes a waiting refill once its token is below the cap (an arena's own, after it spent a token); not tried again within <see cref="Gap"/>.</summary>
public sealed class RefillTaker(string resource)
{
    public static readonly TimeSpan Gap = TimeSpan.FromHours(1);
    private DateTime _triedAt = DateTime.MinValue;

    /// <summary>The inbox visit was made (true) or not needed. <paramref name="tokens"/> reads the token count now.</summary>
    public async Task<bool> TryAsync(PlayContext ctx, IRefillGame game, Func<CancellationToken, Task<double>> tokens, CancellationToken ct)
    {
        if (ctx.DryRun || !RefillGate.Pending(ctx.Day, resource) || ctx.Utc - _triedAt < Gap) return false;
        if (await tokens(ct) > 0) return false;   // only with none left: a refill over the cap is refused (2026-11-26 live)
        _triedAt = ctx.Utc;
        var got = await game.CollectRefillAsync(resource, false, ct);
        var k = RefillGate.Kinds.First(x => x.Resource == resource);
        if (got > 0)
        {
            RefillGate.Done(ctx, resource);
            ctx.Event(k.Area, "refill", $"a {k.Label} token refill in its last day was taken after the arena spent a token ({got} entr{(got == 1 ? "y" : "ies")})");
        }
        else ctx.Event(k.Area, "refill", $"a {k.Label} token refill is in its last day; no token is left but the inbox gave nothing; tried again in {Gap.TotalMinutes:0} min at the earliest");
        return true;
    }
}
