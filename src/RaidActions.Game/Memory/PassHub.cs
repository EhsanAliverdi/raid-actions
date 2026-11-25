namespace RaidActions.Game.Memory;

/// <summary>
/// The pass hub's cards (bot round 19, 2026-11-25). A card whose pass needs a higher account level (BattlePassAggregatorItemContext._locked, set in Set() as
/// account level &lt; BattlePassExtensions.MinRequiredLevelToUnlock) opens nothing: its click (OpenBattlePass) only pushes the toast "reach level N" and returns.
/// The bot tapped such a card twice on every pass run (a lost tap is repeated for an opening tap) and waited 6 s each time ("pass 4 left" on 165078741, 7 runs,
/// about 15 s a run); it is now left without a tap.
/// </summary>
public static class PassHub
{
    /// <summary>The card's note: "locked: reach account level N" (never tapped), "open" or "open, prize waiting"; null when the flags could not be read (tapped as before).</summary>
    public static string? Note(bool? locked, int? unlockLevel, bool? anyPrize) =>
        locked switch
        {
            true => unlockLevel is > 0 ? $"locked: reach account level {unlockLevel}" : "locked",
            false => anyPrize == true ? "open, prize waiting" : "open",
            _ => null,
        };

    /// <summary>True for a card the game will not open (its note starts with "locked").</summary>
    public static bool IsLocked(string? note) => note is not null && note.StartsWith("locked", StringComparison.Ordinal);
}
