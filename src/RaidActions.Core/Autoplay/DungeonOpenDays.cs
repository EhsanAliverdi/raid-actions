namespace RaidActions.Autoplay;

/// <summary>
/// The days each weekday dungeon is open, straight from the game's static data (StageData.json, Areas / Dungeon / Regions[].Condition.OpenDays,
/// game 11.90.1): the four affinity Keeps are not in it (a new account has them open for its first 168 hours, NewUserOpenHoursByRegion, and the
/// visits already teach those), the four Iron Twins fortresses are (no such exception: they need level 42). Days are UTC weekdays: the game's
/// day starts at 00:00 UTC. Bot round 13 (2026-11-25): the energy area opened Iron Twins Void and Spirit on a Wednesday, 16 s each, to find them shut.
/// </summary>
public static class DungeonOpenDays
{
    private static readonly IReadOnlyDictionary<string, DayOfWeek[]> Days = new Dictionary<string, DayOfWeek[]>(StringComparer.Ordinal)
    {
        ["VoidDoubleAscendDungeon"] = [DayOfWeek.Sunday],
        ["SpiritDoubleAscendDungeon"] = [DayOfWeek.Monday, DayOfWeek.Thursday],
        ["MagicDoubleAscendDungeon"] = [DayOfWeek.Wednesday, DayOfWeek.Saturday],
        ["ForceDoubleAscendDungeon"] = [DayOfWeek.Tuesday, DayOfWeek.Friday],
    };

    /// <summary>False when the game's data says the region is shut on that UTC weekday, true when open, null when the table does not know the region.</summary>
    public static bool? IsOpen(string region, DayOfWeek day) => Days.TryGetValue(region, out var open) ? open.Contains(day) : null;

    /// <summary>The regions the game's data shuts on this UTC day.</summary>
    public static IReadOnlySet<string> ClosedOn(DateTime utc) =>
        Days.Where(d => !d.Value.Contains(utc.DayOfWeek)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
}
