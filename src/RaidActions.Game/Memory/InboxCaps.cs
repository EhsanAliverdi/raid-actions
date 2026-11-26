using System.Text.RegularExpressions;

namespace RaidActions.Game.Memory;

/// <summary>What an inbox token entry is, read from the game's own item data.</summary>
public enum InboxTokenKind { None, ClassicRefill, TagRefill, LiveRefill, ClassicTokens, TagTokens, LiveTokens }

/// <summary>
/// Inbox token entries the game refuses at the cap (bot round 19, 2026-11-25). InboxRewardItemContext.Collect runs ValidateCollect first; a prize with arena
/// tokens (or a token refill) goes through ArenaTokenLimitValidator / Arena3x3TokenLimitValidator / LiveArenaTokenLimitValidation, whose Validate is
/// "not AccountWrapperReadOnly.TokensLimitReached" (resource value &gt;= StaticGameplayData.MaxTokens / MaxArena3X3Tokens / MaxLiveArenaTokens: 10, 10, 5).
/// At the cap Notify pushes the toast "inbox collect token refill" and the entry stays: no window, no answer, the bot's tap "did not take it" after 8 s
/// (16:32:53, 16:33:02, 16:33:11 and 11:49:50, 11:49:58 on 25 Nov; "Silver ... ResourceTokensMax" is the Classic Arena refill, mislabelled by its resource type).
/// Not pressed at the cap; the arena spends the tokens first and the entry is taken on a later visit (its last day is the owner's rule, kept by the callers).
/// Bot round 22: the kind comes from the item's own data (<see cref="Classify"/>), and an entry in its last day at the cap is reported (RefillGate).
/// </summary>
public static partial class InboxCaps
{
    // The reader writes the icon as "{url} {resource enum} item {itemType}/{kindId} {picture}" (PlayTargets, InboxItem).
    [GeneratedRegex(@"^(?<url>.*?)\s*(?<res>\S+)?\s+item\s+(?<type>\d+)/(?<kind>\d+)\s+(?<pic>\S*)\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ItemShape();

    /// <summary>
    /// The item kind from the game's data, not from the title or message: item type 3 is a refill whose resource field only holds a default ("Silver"),
    /// its arena is in the item's own picture (...TokensMax, ...Arena3X3TokensMax, ...LiveArenaTokensMax); item type 4 is plain resource tokens, named by
    /// the resource enum. An entry the item data does not describe falls back to the old text rules.
    /// </summary>
    public static InboxTokenKind Classify(InboxEntry e)
    {
        if (e.Icon is { } icon && ItemShape().Match(icon) is { Success: true } m)
        {
            var type = int.Parse(m.Groups["type"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var pic = m.Groups["pic"].Value;
            var res = m.Groups["res"].Value;
            if (type == 3 && pic.Contains("TokensMax", StringComparison.OrdinalIgnoreCase))
                return pic.Contains("Arena3X3", StringComparison.OrdinalIgnoreCase) ? InboxTokenKind.TagRefill
                    : pic.Contains("LiveArena", StringComparison.OrdinalIgnoreCase) ? InboxTokenKind.LiveRefill : InboxTokenKind.ClassicRefill;
            if (type == 4)
                return res switch
                {
                    "Token" => InboxTokenKind.ClassicTokens,
                    "Arena3x3Token" => InboxTokenKind.TagTokens,
                    "LiveArenaToken" => InboxTokenKind.LiveTokens,
                    _ => InboxTokenKind.None,
                };
            // An item the data describes and that is no token (a gift, a booster, a gem): never a token by its words.
            return InboxTokenKind.None;
        }
        if (PlayTargets.IsTagTokens(e)) return InboxTokenKind.TagTokens;
        if (PlayTargets.IsLiveTokens(e)) return InboxTokenKind.LiveTokens;
        return PlayTargets.IsAnyTokens(e) ? InboxTokenKind.ClassicTokens : InboxTokenKind.None;
    }

    /// <summary>A refill (item type 3) of any arena.</summary>
    public static bool IsRefill(InboxEntry e) => Classify(e) is InboxTokenKind.ClassicRefill or InboxTokenKind.TagRefill or InboxTokenKind.LiveRefill;

    /// <summary>The resource an inbox token entry fills and that resource's cap; null for an entry that is no arena token or refill.</summary>
    public static (string Resource, int Cap)? TokenResource(InboxEntry e) => Classify(e) switch
    {
        InboxTokenKind.TagRefill or InboxTokenKind.TagTokens => ("Arena3x3Token", 10),
        InboxTokenKind.LiveRefill or InboxTokenKind.LiveTokens => ("LiveArenaToken", 5),
        InboxTokenKind.ClassicRefill or InboxTokenKind.ClassicTokens => ("Token", 10),
        _ => null,
    };

    /// <summary>The entry in words for the log: "Classic Arena token refill", not the "Silver" its resource field holds.</summary>
    public static string Describe(InboxEntry e) => Classify(e) switch
    {
        InboxTokenKind.ClassicRefill => "Classic Arena token refill",
        InboxTokenKind.TagRefill => "Tag Team Arena token refill",
        InboxTokenKind.LiveRefill => "Live Arena token refill",
        InboxTokenKind.ClassicTokens => "Classic Arena tokens",
        InboxTokenKind.TagTokens => "Tag Team Arena tokens",
        InboxTokenKind.LiveTokens => "Live Arena tokens",
        _ => "inbox item",
    };

    /// <summary>Why the game would refuse this entry now (its resource is at the cap), or null when it may be pressed.</summary>
    public static string? AtCap(InboxEntry e, IReadOnlyDictionary<string, double> resources)
    {
        if (TokenResource(e) is not { } r || !resources.TryGetValue(r.Resource, out var have)) return null;
        // A refill fills to the cap: the game takes it only with no token left (2026-11-26 live, Ehsan: "the bot keeps going to the inbox trying to claim
        // the arena token that expires in 1 hr and it does not, as it would surpass": below the cap but not empty, the game answered MissingResourceOverlay).
        if (IsRefill(e))
            return have > 0 ? $"{r.Resource}: {have:0.#} of {r.Cap} left; a refill is taken only with none left (it would go over the cap)" : null;
        return have >= r.Cap ? $"{r.Resource} are at the cap ({have:0.#} of {r.Cap}): the game refuses a token Collect then" : null;
    }
}
