namespace RaidActions.Autoplay;

/// <summary>
/// Live Arena's open hours (plan/live-arena.md, 2026-12-03). The game's static data (LiveArenaData.Settings.Schedule, Revision 0) lists four daily periods
/// 00:00-04:00, 06:00-10:00, 12:00-16:00, 18:00-22:00; the client turns them into local time by adding the PC's UTC offset to the period's hour
/// (LiveArenaScheduleExtensions.TodayOpenByLocalTime), so the hours themselves are UTC. Pure: no clock, no game.
/// </summary>
public sealed class LiveArenaSchedule(IReadOnlyList<(TimeSpan Open, TimeSpan Close)> periods)
{
    /// <summary>The static data's schedule of game 11.95 (Revision 0), UTC.</summary>
    public static readonly LiveArenaSchedule Default = new([
        (TimeSpan.FromHours(0), TimeSpan.FromHours(4)),
        (TimeSpan.FromHours(6), TimeSpan.FromHours(10)),
        (TimeSpan.FromHours(12), TimeSpan.FromHours(16)),
        (TimeSpan.FromHours(18), TimeSpan.FromHours(22)),
    ]);

    /// <summary>Every period of the days around <paramref name="utc"/> as (start, end); a period that ends before it starts runs over midnight.</summary>
    private IEnumerable<(DateTime Start, DateTime End)> Windows(DateTime utc)
    {
        var day = DateTime.SpecifyKind(utc.Date, DateTimeKind.Utc);
        for (var d = -1; d <= 2; d++)
            foreach (var (open, close) in periods)
            {
                var length = close - open;
                if (length <= TimeSpan.Zero) length += TimeSpan.FromDays(1);
                if (length >= TimeSpan.FromDays(1) || close == open) continue;
                var start = day.AddDays(d) + open;
                yield return (start, start + length);
            }
    }

    public bool IsOpen(DateTime utc) => Windows(utc).Any(w => w.Start <= utc && utc < w.End);

    /// <summary>When the window open at <paramref name="utc"/> closes; null when none is open.</summary>
    public DateTime? CloseAt(DateTime utc) => Windows(utc).Where(w => w.Start <= utc && utc < w.End).Select(w => (DateTime?)w.End).Min();

    /// <summary>The next opening strictly after <paramref name="utc"/>; null for an empty schedule.</summary>
    public DateTime? NextOpen(DateTime utc) => Windows(utc).Where(w => w.Start > utc).Select(w => (DateTime?)w.Start).Min();

    /// <summary>"open until 10:00 UTC" or "closed until 12:00 UTC".</summary>
    public string Say(DateTime utc) =>
        CloseAt(utc) is { } close ? $"open until {close:HH:mm} UTC"
        : NextOpen(utc) is { } open ? $"closed until {open:HH:mm} UTC" : "no hours known";
}
