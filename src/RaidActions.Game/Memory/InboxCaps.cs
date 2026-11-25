namespace RaidActions.Game.Memory;

/// <summary>
/// Inbox token entries the game refuses at the cap (bot round 19, 2026-11-25). InboxRewardItemContext.Collect runs ValidateCollect first; a prize with arena
/// tokens (or a token refill) goes through ArenaTokenLimitValidator / Arena3x3TokenLimitValidator / LiveArenaTokenLimitValidation, whose Validate is
/// "not AccountWrapperReadOnly.TokensLimitReached" (resource value &gt;= StaticGameplayData.MaxTokens / MaxArena3X3Tokens / MaxLiveArenaTokens: 10, 10, 5).
/// At the cap Notify pushes the toast "inbox collect token refill" and the entry stays: no window, no answer, the bot's tap "did not take it" after 8 s
/// (16:32:53, 16:33:02, 16:33:11 and 11:49:50, 11:49:58 on 25 Nov; "Silver ... ResourceTokensMax" is the Classic Arena refill, mislabelled by its resource type).
/// Not pressed at the cap; the arena spends the tokens first and the entry is taken on a later visit (its last day is the owner's rule, kept by the callers).
/// </summary>
public static class InboxCaps
{
    /// <summary>The resource an inbox token entry fills and that resource's cap; null for an entry that is no arena token or refill.</summary>
    public static (string Resource, int Cap)? TokenResource(InboxEntry e)
    {
        if (PlayTargets.IsTagTokens(e)) return ("Arena3x3Token", 10);
        if (PlayTargets.IsLiveTokens(e)) return ("LiveArenaToken", 5);
        return PlayTargets.IsAnyTokens(e) ? ("Token", 10) : null;
    }

    /// <summary>Why the game would refuse this entry now (its resource is at the cap), or null when it may be pressed.</summary>
    public static string? AtCap(InboxEntry e, IReadOnlyDictionary<string, double> resources) =>
        TokenResource(e) is { } r && resources.TryGetValue(r.Resource, out var have) && have >= r.Cap
            ? $"{r.Resource} are at the cap ({have:0.#} of {r.Cap}): the game refuses a token Collect then"
            : null;
}
