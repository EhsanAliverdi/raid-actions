namespace RaidActions.Autoplay;

/// <summary>
/// Bot round 4 (Ehsan 2026-11-25: "what is the point of navigating to Tag Team Arena or anywhere if there is no key, neither in the inbox nor in the
/// game? It is a waste of time"): the rules that keep an area from leaving the village with nothing to spend. The account read (memory, no
/// navigation) gives the keys, tokens and energy; the inbox is only known by opening it, so a visit to claim from it is paid for only when it may
/// hold something: not again for <see cref="InboxEmptyRecheck"/> after a visit that found nothing.
/// </summary>
public static class KeyGate
{
    /// <summary>After an inbox visit that found no tokens or keys: the next one waits this long (was 1 hour; quest and event rewards come a few times a day).</summary>
    public static readonly TimeSpan InboxEmptyRecheck = TimeSpan.FromHours(4);

    /// <summary>After an inbox visit that took something: the inbox may hold more (the next day's reward), looked at again in an hour.</summary>
    public static readonly TimeSpan InboxTookRecheck = TimeSpan.FromHours(1);

    /// <summary>The time of the next inbox visit after one that took <paramref name="took"/> items.</summary>
    public static DateTime InboxNext(DateTime utc, double took) => utc + (took > 0 ? InboxTookRecheck : InboxEmptyRecheck);

    /// <summary>When the board's free refresh may be pressed (it is offered, or its timer ran out); with no timer shown, a look every 6 hours.</summary>
    public static bool FreeRefreshMayBeDue(ArenaBoard board, DateTime utc) =>
        board.FreeRefreshAvailable
        || (board.FreeRefreshIn is { } left ? board.Utc + left <= utc : utc - board.Utc >= TimeSpan.FromHours(6));

    /// <summary>
    /// Whether an arena turn has any reason to leave the village: something to spend (<paramref name="spendable"/> above 0), an inbox visit that may
    /// claim some (<paramref name="inboxDue"/>), or a free refresh that may be pressed (<paramref name="refreshDue"/>). Null: go; else the log line.
    /// </summary>
    public static string? NothingToDo(string what, double have, double spendable, bool inboxDue, bool refreshDue) =>
        spendable > 0 || inboxDue || refreshDue ? null
            : $"{what}: {have:0.##} in the account, nothing to spend, no inbox visit due, no free refresh due: not opened";

    /// <summary>A resource the account read shows at or below <paramref name="keep"/> plus the cost: no trip (the row, area or run stays in the village).</summary>
    public static string? NoKey(string what, double have, double cost, double keep = 0) =>
        have - keep >= cost ? null : $"{what}: {have:0.##} (needs {cost:0.##}{(keep > 0 ? $", keeping {keep:0.##}" : "")}): not opened";
}
