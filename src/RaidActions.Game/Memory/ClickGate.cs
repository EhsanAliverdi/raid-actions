namespace RaidActions.Game.Memory;

/// <summary>
/// When a tap is worth sending and when a missed one may be sent again (bot round 1, 2026-11-25; docs/BOT-ROUNDS.md).
/// The game has one always-open full-screen view, BlockingView (BlockingViewContext._isVisible, driven by BlockUi.OnChanged): while
/// BlockUi's counter (AppViewModel._blockUi._blockingEventsCounter) is above zero it is visible and takes every tap, so a tap sent then is lost
/// without a sound (village Battle, Clan "Demon Lord", Doom Tower difficulty, the gear picker's filter boxes: "After clicking X, expected Y; the
/// screen shows VillageHUD"). The bot waits for the counter to drop before it taps, and repeats a screen-opening tap that changed nothing.
/// </summary>
public static class ClickGate
{
    /// <summary>The longest a tap waits for the counter to drop (a loading screen can hold it much longer: then the tap goes anyway, as before).</summary>
    public const int MaxBlockedPolls = 60;

    /// <summary>The pause between two looks at the counter, in milliseconds.</summary>
    public const int PollMs = 100;

    /// <summary>Opening taps: a second one on the same, unchanged screen opens the same thing, never a second action.</summary>
    public static readonly IReadOnlySet<string> OpeningKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "village-battle", "village-inbox", "village-tavern", "village-heroes", "village-portal", "village-market", "village-gems", "village-shop",
        "village-pass", "village-challenges", "village-clan", "village-quests", "village-missions", "village-gifts", "village-academy",
        "village-referral", "village-cvc", "menu-open", "event-card", "champion-tavern", "brew-open", "pass-card",
        "popup-remove",   // the gear popup's Manage: only opens the manage-gear dialog (2026-11-25 live: tapped while the popup still slid in)
        "mode-arena", "mode-fw", "mode-cc", "mode-dungeon", "mode-campaign", "mode-clan", "mode-dt",
        "clan-demonlord", "clan-hydra", "clan-chimera", "dt-difficulty", "arena-classic", "arena-tag",
        // Bot round 43 (27 Nov 09:57, Use the PC: "After clicking team selection: Start, expected the battle starts; the screen shows HeroesSelectionDialogToArena"; the flick's timing is the
        // same as for the taps that worked, so a press the game did not take): a tap that must change the screen is sent once more (a second flick) when the screen is still the same.
        "team-start", "arena-opponent",
        "fw-crypt",   // bot round 39: the Faction Wars map tile after the 21:00 reset opened nothing once (26 Nov 21:05): the map is still settling
    };

    /// <summary>
    /// A tap that did not open what it should is sent once more only when it is an opening tap, the screen on top is still the one it was made
    /// on (nothing opened, nothing closed) and no message or popup came up in its place.
    /// </summary>
    public static bool MayRepeat(string kind, string? topBefore, string? topNow, bool alreadyRepeated) =>
        !alreadyRepeated && OpeningKinds.Contains(kind) && topBefore is not null && string.Equals(topBefore, topNow, StringComparison.Ordinal);

    /// <summary>
    /// Reads until the UI is not blocked, at most <paramref name="maxPolls"/> times. Returns the last state read and how many looks it took
    /// (0 looks beyond the first: it was free at once).
    /// </summary>
    public static async Task<(UiState State, int Waited)> WaitUnblockedAsync(UiState first, Func<Task<UiState>> read, Func<int, Task> pause, int maxPolls = MaxBlockedPolls)
    {
        var s = first;
        var waited = 0;
        while (s.UiBlocked && waited < maxPolls)
        {
            await pause(PollMs);
            s = await read();
            waited++;
        }
        return (s, waited);
    }
}

/// <summary>
/// Where the Doom Tower map search starts (bot round 1, 2026-11-25). The map opens on the floor that is open now (DoomTowerMapContext._openedStageId,
/// the item whose DoomTowerMapItemContext._status is 1); a boss floor already beaten, which silver keys replay, lies below it, so the search goes
/// down the tower first. It used to go up first and turned round only after three views (2 minutes a search, eight searches in three days, four of
/// them without a result).
/// </summary>
public static class TowerSearch
{
    /// <summary>True: the search starts up the tower. <paramref name="openFloor"/> 0: the open floor is not known (as before: up).</summary>
    public static bool StartsUp(int floor, int openFloor) => openFloor <= 0 || floor >= openFloor;
}
