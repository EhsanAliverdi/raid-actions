namespace RaidActions.Game.Memory;

/// <summary>
/// What the upgrade loop does when its "Upgrade (to level)" tap seems to have done nothing (bot round 1, 2026-11-25).
/// ArtifactUpgrade.Start (the game's own code behind the button) returns at once, with no message, while its progress bar is busy
/// (ProgressBarContext.IsBusy: the result animation of the last attempt, longer on the levels that unlock or raise a bonus), so a tap sent too early
/// is dropped and neither the level nor the silver moves. Not an error: the tap is sent again, a few times.
/// </summary>
public static class UpgradeWatch
{
    /// <summary>Seconds without a change in level or silver after which the tap is judged dropped.</summary>
    public const int QuietSeconds = 6;

    /// <summary>Taps per level before the run stops.</summary>
    public const int MaxTaps = 4;

    /// <summary>The tap is sent again: quiet long enough, taps left, no popup took the screen.</summary>
    public static bool TapAgain(double quietSeconds, int tapsSoFar, bool popupOver) =>
        !popupOver && quietSeconds >= QuietSeconds && tapsSoFar < MaxTaps;

    /// <summary>The run stops: quiet for the same time after the last allowed tap (the old 20 s rule, now counted from the last tap).</summary>
    public static bool GiveUp(double quietSeconds, int tapsSoFar) => tapsSoFar >= MaxTaps && quietSeconds >= QuietSeconds * 2;
}
