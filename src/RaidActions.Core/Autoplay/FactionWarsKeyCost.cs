using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// A crypt stage's key price when the game's stage data has none (every Faction Wars stage exports an empty price, so 1 was assumed): stages 1-3 one key,
/// 4-9 two, 10 and up three, fitted from the turn reviews' key counts (13 Dec: 165181897, three Dwarves stage 6 Super Raids took 12 keys while the bot
/// counted 6, then "not enough keys"; 165078741, two Skinwalkers stage 10 Super Raids took 12).
/// </summary>
public static class FactionWarsKeyCost
{
    public static int Of(int stage) => stage <= 3 ? 1 : stage <= 9 ? 2 : 3;

    /// <summary>The crypt with the known prices when its own are missing or all 1.</summary>
    public static CryptPlan Known(CryptPlan c) =>
        c.Costs is { Count: > 0 } k && k.Any(x => x > 1) ? c : c with { Costs = [.. Enumerable.Range(1, Math.Max(21, c.StageCount)).Select(Of)] };
}
