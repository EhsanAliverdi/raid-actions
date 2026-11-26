namespace RaidActions.Autoplay;

/// <summary>
/// A battle that cannot end (bot round 32, owner 26 Nov: "you also need to kill some of these battles if they are stuck"). The logs: seven "The battle did not end in
/// 20 minutes" errors on 19 to 23 Nov (energy 6, Faction Wars 1, Cursed City 1; each cost 20 minutes and an error), none since the 15-minute rule of 24 Nov, whose
/// skips were all real stalemates; normal dungeon runs take 9 to 10 minutes at speed x1 and under 5 at x2. The game's HUD gives no enemy HP, so "no progress" is the
/// run's battle count unchanged: a battle count that has not moved for <see cref="Minutes"/> at x2 (<see cref="SlowMinutes"/> when x2 is not set) ends the battle.
/// The stage is then held for the day by the area (a defeat today, <see cref="IPlayGame.TakeStall"/>). Pure.
/// </summary>
public static class BattleStall
{
    /// <summary>At speed x2: twice the longest normal run at x1 would be 20; the longest real run at x2 is about 5, so 8 leaves room for slow sides without waiting for a stalemate.</summary>
    public const double Minutes = 8;

    /// <summary>When the speed button is not at x2 (not found, not set): a normal dungeon run takes 9 to 10 minutes.</summary>
    public const double SlowMinutes = 12;

    public static TimeSpan Limit(bool atX2) => TimeSpan.FromMinutes(atX2 ? Minutes : SlowMinutes);

    /// <summary>True when the battle has run unchanged (same count, not a long boss fight, count read) for the limit.</summary>
    public static bool Stalled(string? info, DateTime battleStart, DateTime now, bool atX2) =>
        info is { } i && !i.StartsWith("count ?", StringComparison.Ordinal) && !i.EndsWith("boss 1", StringComparison.Ordinal) && now - battleStart >= Limit(atX2);
}
