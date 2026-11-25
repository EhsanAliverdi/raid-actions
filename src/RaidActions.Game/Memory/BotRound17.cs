using System.Text.RegularExpressions;

namespace RaidActions.Game.Memory;

/// <summary>
/// Event rewards (bot round 17, 2026-11-25; docs/BOT-ROUNDS.md). Every reward the game lists on an event's own screen is claimed when the game's own flags say it is
/// ready, and every tab of that screen with a red dot is opened to look for more. Only claims are ever pressed (the reward items of the co-op and Conquest events,
/// never an offer, a pass or a purchase).
/// </summary>
public static partial class EventRewards
{
    /// <summary>
    /// The state in a target's note: "ready" only when the game says the reward is available and not yet collected; a collected one is "collected", one that is
    /// not available yet "not ready", and a flag that could not be read leaves "unknown" (never pressed).
    /// </summary>
    public static string Note(bool? available, bool? collected) =>
        collected == true ? "collected" : available == true && collected == false ? "ready" : available == false ? "not ready" : "unknown";

    [GeneratedRegex(@"Info|Close|Back|Buy|Offer|Shop|Store|Premium|Pass|Unlock|Gem|Skip|Help|Faq|Share|Claim|Collect|Go$", RegexOptions.IgnoreCase)]
    private static partial Regex NotATab();

    [GeneratedRegex(@"Tab|Toggle|Rewards?|Ratings?|Quests?|Progress|Leaderboard|Ranking", RegexOptions.IgnoreCase)]
    private static partial Regex TabWord();

    /// <summary>
    /// A tab button of an event's own screen worth opening: a clickable element named like a tab (or a switch that is off), with a red dot on it, that is not an
    /// info, close, offer, pass or Claim button. The tab's own reward items are then read and claimed.
    /// </summary>
    public static bool IsDottedTab(string name, bool? isOn, bool hasDot) =>
        hasDot && isOn != true && !NotATab().IsMatch(name) && (isOn == false || TabWord().IsMatch(name));

    /// <summary>The most reward presses on one event screen (a screen lists a few dozen at most; a flag that never clears must not loop).</summary>
    public const int MaxPresses = 40;

    /// <summary>The most tabs opened on one event screen.</summary>
    public const int MaxTabs = 6;
}

/// <summary>
/// A Classic Arena Battle tap the game answered with no screen (bot round 17). The game's CurrentOpponentContext.OnStartClick has four ways out: the team selection
/// (HeroesSelectionDialogToArena), the point-stop confirmation overlay (Platinum), and two toasts that leave ArenaDialog on top: the arena team has a champion in
/// quarantine ("lock-hero-arena-on-quarantine"), the account has no defence team, or the same opponent is on cooldown (Platinum league only, after 10 battles with
/// him, 900 s). It never looks at tokens: an empty token box opens the refill offer from the team screen. So "ArenaDialog still on top" is a refusal of this opponent,
/// not of the arena: the opponent is left for the board and the others tried.
/// </summary>
public static class ArenaBattleRefusal
{
    /// <summary>The click failed with "After clicking arena: Battle ..." and the arena dialog is still on top: the game took no notice.</summary>
    public static bool IsRefusal(string message, string? topAfter) =>
        topAfter == PlayTargets.ArenaDialogView && message.StartsWith("After clicking arena: Battle", StringComparison.Ordinal);

    /// <summary>The line for the log and the event: who, what the board said about him, and the tokens (negative: not read).</summary>
    public static string Describe(string who, int status, bool playable, bool quarantined, double tokens) =>
        $"the game did not open the team selection for {who} (the arena stays on top; board: status {status}, {(playable ? "playable" : "not playable")}"
        + $"{(quarantined ? ", quarantined" : "")}; tokens {(tokens < 0 ? "not read" : tokens.ToString("0", System.Globalization.CultureInfo.InvariantCulture))}): "
        + "a refusal of this opponent (cooldown, quarantine or no defence), not of the arena; he is left for this board";
}
