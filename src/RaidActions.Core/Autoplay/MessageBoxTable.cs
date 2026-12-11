using System.Text.RegularExpressions;

namespace RaidActions.Autoplay;

/// <summary>What the bot does with one of the game's message boxes.</summary>
public enum BoxClass
{
    /// <summary>Answered no / closed (the box's close button, else Esc). Never the yes that goes with it.</summary>
    Decline,
    /// <summary>Answering yes spends nothing and loses nothing; only the flow that opened the box presses it, never the generic handler.</summary>
    Yes,
    /// <summary>Nothing is pressed (session taken, connection lost, "re-log in", forced download): the existing waiting rules handle it.</summary>
    LeaveAlone,
}

/// <summary>
/// One known message box. <see cref="Key"/> is the game's localisation key (ClientLocalization.json, static data 11.90); the running game exposes only the
/// box's title and message, so a box is matched by its text (<see cref="Pattern"/>, taken from the key's English text). <see cref="Hold"/> is how long the area
/// that met it rests after the box is closed: null = the generic hour, short = an information box: closed, the area tried again in 2 minutes.
/// </summary>
public sealed record BoxRule(string Key, string Pattern, BoxClass Class, string Meaning, TimeSpan? Hold = null)
{
    private readonly Regex _re = new(Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    public bool Matches(string text) => _re.IsMatch(text);
}

/// <summary>The table: every confirmation the game can show on the paths the bot uses, what it means and what to do (docs/BOT-ROUNDS.md round 23).</summary>
public static class MessageBoxTable
{
    /// <summary>The rest of an area that met a box the table does not know (closed, logged with its full text).</summary>
    public static readonly TimeSpan UnknownHold = TimeSpan.FromHours(1);

    public const string HydraNotStartedKey = "alliance/alliance-hydra/attention-description";
    public const string MaxScrollsKey = "dungeons/all-heroes-have-max-masteries";

    private static readonly TimeSpan Info = TimeSpan.FromMinutes(2);

    public static readonly IReadOnlyList<BoxRule> Rules =
    [
        // Seen live (bot logs 2026-10-29 .. 2026-11-25).
        new(HydraNotStartedKey, @"Hydra Clash has not started", BoxClass.Decline, "Hydra before the clan's Clash: damage earns no Clash Points. No; keys kept; Hydra waits for the next reset (seen 25 Nov)."),
        new(MaxScrollsKey, @"maximum number of Scrolls", BoxClass.Decline, "Minotaur: every champion has today's scroll cap. No; the labyrinth rests for today (seen 97 times, Nov 15-25)."),
        new("finish-battle/error-manager/connect-error", @"connection error|server connection failed|connection (was |has been )?lost|check your internet|retry to resend", BoxClass.LeaveAlone, "Connection lost. The host presses Retry every 2 minutes; nothing else."),
        new("common/relogin", @"another device|AnotherUserSession|re-?log ?in|log ?in again", BoxClass.LeaveAlone, "The account is open elsewhere, or the game asks to log in again. Re-log in is never pressed (it logs the owner out)."),
        new("loading/bundles-warning", @"data download is required", BoxClass.LeaveAlone, "A data download before playing; left to the owner."),
        new("light-update/new-version", @"new version|update (is )?required|maintenance", BoxClass.LeaveAlone, "Game update or maintenance; nothing to press."),

        // Battle start, results and Clash/boss rules: closed, the turn ends.
        new("point-stop-confirm-overlay", @"will not affect your Ranking", BoxClass.Decline, "Points stopped until the reset: battles count for nothing. No; the area rests."),
        new("battle-start/storage-overflow", @"(Inbox|Storage|Collection)[^.]*already full", BoxClass.Decline, "Storage and inbox full: a win would replace the oldest inbox item. No; the owner frees space."),
        new("missing-resource-alert/wasted", @"will be wasted|do not carry over|Any extra unused", BoxClass.Decline, "A refill or collect that would waste tokens, materials or keys. No."),
        new("alliance/clanBoss-reward-received", @"already claimed your Reward today", BoxClass.Decline, "Demon Lord reward already taken today; the fight would earn no reward. No."),
        new("background-battle/in-progress", @"Background Battle (is running|will stop)", BoxClass.Decline, "A background battle is running; it is never stopped by the bot. No; the area rests 15 minutes.", TimeSpan.FromMinutes(15)),
        new("battle-hud/stop-multi", @"stop (Multi-Battle|Auto-Climb)|stop after this current battle|immediately end this battle|quit the Series", BoxClass.Decline, "Stopping or ending a running multi/auto/series battle. No (the battle flows press their own confirmation).", Info),
        new("battle/result-points-warning", @"will not be counted", BoxClass.Decline, "Result note after a battle that ended during a reset or event end. Closed; nothing lost.", Info),
        new("mini-game/leave-overlay", @"skip this mini game", BoxClass.Yes, "Skipping a mini game spends and loses nothing."),
        new("battle-hud/give-up-popup", @"finish the battle|skip this Battle|end the battle", BoxClass.Yes, "The stalled-round Skip Battle: used only by the bot's own stall flow (a defeat it accepts)."),
        new("error-report", @"send us an error report", BoxClass.Decline, "Error-report question (sends battle data). No.", Info),
        new("notifications", @"receive notifications|be notified", BoxClass.Decline, "Notification permission question. No.", Info),
        new("d2c/event-redirection", @"open your browser", BoxClass.Decline, "Opens a web page. No.", Info),

        // Teams: a champion busy elsewhere, saved teams, gear moves.
        new("hero/busy-popup", @"currently in (the Sparring Pit|your .*Defen[cs]e)|is locked\. Are you sure you want to unlock", BoxClass.Decline, "A picked champion is in the Pit, a defence or locked. No; the team pick must use free champions."),
        new("ai-preset", @"Saved Team|Skill Instructions|exit before saving", BoxClass.Decline, "Saved-team edits (removing champions, unsaved changes). No."),
        new("artifact/replace", @"will be moved to your .*Storage|moved to Storage|equipped on .* instead", BoxClass.Decline, "Equip swaps that move gear to storage; the gear flows use their own swap screen. No."),
        new("artifact/unequip-warning", @"remove this .*cost .*Silver", BoxClass.Decline, "Removing gear costs silver. No."),

        // Never confirmed: purchases, sales, destruction, sacrifice, deletion, account changes.
        new("purchase", @"Purchase .* for|Get (this )?.* for [\d{]|Get this .* for free|Unlock this Slot|unlock (this Slot|the Gem Mine)|Open the .* for 24 hours|Life Tokens|Path Key|upgrade the Gem Mine", BoxClass.Decline, "A purchase or an unlock that costs a resource. Never confirmed."),
        new("sell", @"want to sell|Accessories to be sold|sell it\?|sell a Soul|If you sell", BoxClass.Decline, "Selling gear or souls. Never confirmed here (the sell command has its own flow)."),
        new("destroy", @"destroy|permanently|forever|will be completely reset|cannot be undone", BoxClass.Decline, "Destroying, resetting or losing something for good. Never confirmed."),
        new("sacrifice", @"sacrifice|Empower another|Unbind|Fuse this Champion|used in this Fusion|Fusion Tokens", BoxClass.Decline, "Sacrificing, fusing, empowering or unbinding champions. Never confirmed."),
        new("rework", @"rework this piece|Ore of a higher Rarity|Glyphs will be lost", BoxClass.Decline, "Reforging gear. Never confirmed."),
        new("delete", @"delete this|Delete your Raid account|remove (this )?(Member|a player)|leave (this|your) Clan|close your Clan|Clan Leader|ban this player|take this Quest|disconnect this", BoxClass.Decline, "Deleting, leaving, banning, taking a clan quest, disconnecting an account. Never confirmed."),
        new("settings", @"change language|make these changes|exit the game|Your existing Avatar|log into another Raid account", BoxClass.Decline, "Settings and account changes. Never confirmed."),
        new("offer-close", @"close this (Pack|window)|close the offer|see this offer again", BoxClass.Decline, "Closing a paid offer: the box asks to go back to the offer or close it. Closed (declines the offer).", Info),
        new("blessing", @"Are you sure you want to (choose|change)", BoxClass.Decline, "Blessing choices cost shards. Never confirmed."),
        new("tavern-xp", @"(use|spend) this (XP Barrel|Feast)|choose another XP Brew|perform this action", BoxClass.Decline, "Tavern XP items or a changed brew choice. No."),
        new("alliance-join", @"removed from your current Clan|Join a Clan now", BoxClass.Decline, "Clan membership changes. Never confirmed."),
    ];

    /// <summary>The message as the table reads it: tags and runs of whitespace removed.</summary>
    public static string Normalize(string? title, string? message) =>
        Regex.Replace(Regex.Replace($"{title} {message}", "<[^>]*>", ""), @"\s+", " ").Trim();

    /// <summary>The rule that fits the text (session rules first, then table order); null when the table does not know the box.</summary>
    public static BoxRule? Classify(string? title, string? message)
    {
        var text = Normalize(title, message);
        if (text.Length == 0) return null;
        return Rules.Where(r => r.Class == BoxClass.LeaveAlone).FirstOrDefault(r => r.Matches(text))
            ?? Rules.FirstOrDefault(r => r.Matches(text));
    }

    /// <summary>May a flow answer this box yes? A box the table calls Yes, or one it does not know (the bot's own confirmation flows are written for those); never a declined or left-alone one.</summary>
    /// <summary>The game's own server-error box (11 Dec 14:28, BlackLord: "Error": "The game is currently experiencing some issues...", buttons Continue and
    /// Support, no close; the bot stood on it). Its Continue only dismisses it; Support opens a web page and is never pressed.</summary>
    public static bool ServerIssue(string? title, string? message) =>
        Regex.IsMatch($"{title} {message}", @"experiencing (some )?issues", RegexOptions.IgnoreCase);

    public static bool MayAnswerYes(string? title, string? message) => Classify(title, message) is null or { Class: BoxClass.Yes };

    /// <summary>The rest of an area after the box is closed: the rule's own, else the generic hour. A zero rest is allowed (none).</summary>
    public static TimeSpan HoldFor(BoxRule? rule) => rule is null ? UnknownHold : rule.Hold ?? UnknownHold;
}

/// <summary>
/// A game message the bot closed (answered no): not an error. The engine rests the area for <see cref="Hold"/> (zero: none) and
/// logs the full text. <see cref="RuleKey"/> is the table entry, null for a box the table does not know.
/// </summary>
public sealed class AreaHoldException(string message, TimeSpan hold, string? ruleKey) : Exception(message)
{
    public TimeSpan Hold { get; } = hold;
    public string? RuleKey { get; } = ruleKey;
}
