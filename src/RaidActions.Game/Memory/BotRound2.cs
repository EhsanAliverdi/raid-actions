using System.Text.RegularExpressions;

namespace RaidActions.Game.Memory;

/// <summary>
/// Going home (bot round 2, 2026-11-25; docs/BOT-ROUNDS.md). The game has no "close all" the bot can press: RaidViewMaster.CloseAll and
/// ProcessKeyboardBackEvent are internal calls (the bot only reads memory) and the Esc key closes the top view one at a time as a click does, so a way
/// home stays one close per screen. What can go is the waiting between them: the top view must hold still for a second before the next close
/// (popups that queue up have appeared), which the village needs, but a screen in the middle of the way does not.
/// </summary>
public static class HomeTiming
{
    /// <summary>The time the top view must hold still, in milliseconds, before the next step of the way home.</summary>
    /// <remarks>Bot round 20: was 1000 / 500 and a 200 ms poll (a hold ended 1.0 to 1.3 s in); the hold is now 750 / 350 with a 100 ms poll (<see cref="SettlePollMs"/>).</remarks>
    public static int StableMs(bool atVillage, bool afterOwnClose) => atVillage || !afterOwnClose ? 750 : 350;

    /// <summary>The pause between two looks while a screen is held, in milliseconds.</summary>
    public const int SettlePollMs = 100;
}

/// <summary>
/// What the village's Events button opens (bot round 2, 2026-11-25). SoloEventsButtonContext.OnEventsClick calls SoloEvents.OpenListOrSingle: a list
/// (SoloEventsDialog) for several events, or the one event's own screen straight away (ThreelineEventDialogIndependent, UniversalEventDialogIndependent,
/// BingoEventDialogIndependent, CooperationEventDialogIndependent, CooperationEventWorldBossDialogIndependent, ConquestEventDialog, or a web page for an
/// older event type), the Seasonal Collection's reward hub, and nothing at all (ViewToken.Undefined) when no event is started: the red dot then comes
/// from rewards or new events the click cannot open. The bot used to wait only for the list or the web page: 12 of 12 opens "never showed" them.
/// </summary>
public static partial class EventViews
{
    private static readonly HashSet<string> Native = new(StringComparer.Ordinal)
    {
        "ThreelineEventDialog", "ThreelineEventDialogIndependent", "UniversalEventDialog", "UniversalEventDialogIndependent",
        "BingoEventDialog", "BingoEventDialogIndependent", "ConquestEventDialog", "SeasonalCollectionRewardHubDialogIndependent", "SeasonalCollectionRewardHubDialog",
    };

    /// <summary>The co-op events' screens (the Demon Coalition and its World Boss): not built yet, left at once.</summary>
    public static bool IsCooperation(string? view) =>
        view is not null && view.StartsWith("CooperationEvent", StringComparison.Ordinal) && !view.EndsWith("Overlay", StringComparison.Ordinal);

    /// <summary>One event's own screen, built from the game's views (its rewards are buttons of the screen).</summary>
    public static bool IsNative(string? view) => view is not null && Native.Contains(view);

    /// <summary>The list of events.</summary>
    public static bool IsList(string? view) => view == "SoloEventsDialog";

    /// <summary>An event's web page (SoloEventInfoWebView): its Claim All is at a fixed spot.</summary>
    public static bool IsWeb(string? view) => view == "SoloEventInfoWebView";

    /// <summary>Anything the Events button or an event's card may open.</summary>
    public static bool Opened(string? view) => IsList(view) || IsWeb(view) || IsNative(view) || IsCooperation(view);

    /// <summary>The screens an event's card opens (a card of the list): one event's screen or its page.</summary>
    public static bool CardOpened(string? view) => IsWeb(view) || IsNative(view) || IsCooperation(view);

    [GeneratedRegex(@"(Claim|Collect|Take|Receive)[\s_]*All|All[\s_]*(Claim|Collect)", RegexOptions.IgnoreCase)]
    private static partial Regex ClaimAllWord();

    [GeneratedRegex(@"Buy|Purchase|Unlock|Gem|Price|Share|Premium|Skip|Restore|Paid|Pay|Offer|Bundle", RegexOptions.IgnoreCase)]
    private static partial Regex PaidWord();

    /// <summary>
    /// A button of an event's own screen that takes every ready reward (UniversalEventRewardModule.OnClaimAllClick, the reward module's Claim All):
    /// named Claim All / Collect All, and never one that buys, unlocks or costs. Its element name has not been seen live; the dry run says what it finds.
    /// </summary>
    public static bool IsClaimAll(string name, string path) =>
        ClaimAllWord().IsMatch(name) && !PaidWord().IsMatch(name) && !PaidWord().IsMatch(path);

    /// <summary>The button opened nothing: no event is started (a started one would have opened a screen) and the tap was not lost (it was sent twice).</summary>
    public static bool NothingToOpen(string? topBefore, string? topNow) =>
        topBefore is not null && string.Equals(topBefore, topNow, StringComparison.Ordinal) && !Opened(topNow);
}

/// <summary>
/// The dungeon map's tiles (bot round 2, 2026-11-25): DungeonRegionItemContext._regionState carries the tile's DungeonRegionState (Locked 0, Opened 1,
/// OpenedByDay 2, InDevelopment 3, OpenedForNewUser 4, OneDayRegionPass 5, Closed 6). A Keep closed today is a LockedByOpenDayDungeonRegionItem (state
/// Locked): the map says it without opening the list, where the bot learnt it by tapping the tile and closing the game's offer to open it for gems.
/// </summary>
public static partial class DungeonMapStates
{
    [GeneratedRegex(@"\((?<point>[A-Za-z0-9_]+)\), state (?<state>-?\d*)")]
    private static partial Regex Note();

    /// <summary>A "dungeon-region" target's note ("region 206 (DragonsLair), state 1"): the map point and the state; null state when unread.</summary>
    public static (string? Point, int? State) Parse(string? note)
    {
        if (note is null || Note().Match(note) is not { Success: true } m) return (null, null);
        return (m.Groups["point"].Value, int.TryParse(m.Groups["state"].Value, System.Globalization.CultureInfo.InvariantCulture, out var st) ? st : null);
    }

    public static bool IsOpen(int state) => state is 1 or 2 or 4 or 5;

    public static bool IsClosed(int state) => state is 0 or 6;

    /// <summary>
    /// The points shut today. Only when the read is believable: at least one tile reads open, and every tile has a state (a map whose states did not
    /// read, or all of them closed, says nothing).
    /// </summary>
    public static IReadOnlySet<string> ClosedPoints(IEnumerable<string?> notes)
    {
        var tiles = notes.Select(Parse).Where(t => t.Point is not null).ToList();
        if (tiles.Count == 0 || tiles.Any(t => t.State is null) || !tiles.Any(t => IsOpen(t.State!.Value))) return new HashSet<string>();
        return tiles.Where(t => IsClosed(t.State!.Value)).Select(t => t.Point!).ToHashSet(StringComparer.Ordinal);
    }
}
