namespace RaidActions.Autoplay;

/// <summary>
/// What the upgrade dialog allows at an account level (Ehsan 2026-12-02: upgrade to the wanted level in one action). From the game's data
/// (raid-re-work static-data-decoded ArtifactData.json: InstantUpgradeRequiredLevel 5, UpToTwelveUpgradeConstraintLevel 10, UpToSixteenUpgradeConstraintLevel 20,
/// GradationUpgradeConstraintLevel 25; code: InstantUpgradeWrapperReadonly.Locked, LevelUpGradationExtensions.SatisfiedUserLevel). The dialog's "upgrade to" dropdown
/// (the game's LevelUpGradation) lists Up to +16, +12, +8, +4 and Next; the first two are locked below their level. Pure functions, no game access.
/// </summary>
public static class UpgradeGates
{
    public const int InstantFrom = 5, UpToTwelveFrom = 10, UpToSixteenFrom = 20;

    /// <summary>The dropdown's options in the game's order (LevelUpGradation: UpToSixteen 0, UpToTwelve 1, UpToEight 2, UpToFourth 3, UpToNext 4).</summary>
    public const int Next = 4;
    private static readonly (int Index, int Limit)[] Options = [(0, 16), (1, 12), (2, 8), (3, 4)];

    /// <summary>Whether the instant (one press to a level) upgrade is open at <paramref name="accountLevel"/>; unknown level: no.</summary>
    public static bool InstantOpen(int? accountLevel) => accountLevel is { } l && l >= InstantFrom;

    /// <summary>The highest "up to" level the account may set (4 below level 5 is not used: instant is closed there); null: instant closed or the level unknown.</summary>
    public static int? MaxTarget(int? accountLevel) => !InstantOpen(accountLevel) ? null : accountLevel >= UpToSixteenFrom ? 16 : accountLevel >= UpToTwelveFrom ? 12 : 8;

    /// <summary>The wanted level cut to what the account may set; null when instant is closed.</summary>
    public static int? ClampTarget(int? accountLevel, int wanted) => MaxTarget(accountLevel) is { } max ? Math.Min(wanted, max) : null;

    /// <summary>
    /// The dropdown option for a piece at <paramref name="pieceLevel"/> wanted at <paramref name="wanted"/>: the highest of +16 / +12 / +8 / +4 that the account may
    /// set, never above the wanted level, and above the piece's level. Null: none fits (the rest goes one level at a time with "Next", or instant is closed).
    /// </summary>
    public static (int Index, int Limit)? Pick(int? accountLevel, int pieceLevel, int wanted)
    {
        if (ClampTarget(accountLevel, wanted) is not { } cap) return null;
        foreach (var (index, limit) in Options)
            if (limit <= cap && limit > pieceLevel) return (index, limit);
        return null;
    }

    /// <summary>The level an option stands for; null for Next or an unknown index.</summary>
    public static int? LimitOf(int index) => Options.Where(o => o.Index == index).Select(o => (int?)o.Limit).FirstOrDefault();

    /// <summary>
    /// Whether the silver covers one attempt at each level from <paramref name="from"/> up to <paramref name="limit"/> and the kept floor
    /// (<paramref name="priceAt"/> gives one attempt's price at a level; null price: unknown, so no). Failed rolls cost more; the bot checks again between presses.
    /// </summary>
    public static bool CanAfford(long silver, long keep, int from, int limit, Func<int, long?> priceAt)
    {
        long sum = 0;
        for (var l = from; l < limit; l++)
        {
            if (priceAt(l) is not { } p) return false;
            sum += p;
        }
        return silver >= sum + keep;
    }
}
