namespace RaidActions.Autoplay;

/// <summary>
/// The account level at which each area opens (Ehsan 2026-12-02: "the bot should know what opens at each level ... if Live Arena is enabled but the
/// account is level 10 you won't try it, as it wastes time"). From the game's static data (raid-re-work static-data-decoded: LiveArenaData.Settings.RequiredLevel 50,
/// Arena3X3Data.Settings.RequiredLevel 35, StageData DoomTowerSettings.UnlockLevel 40 and CursedCitySettings.UserFeatureUnlockLevel 52, AllianceData Hydra 45 and
/// Chimera 33). Areas not listed open early or by Campaign progress (the game's own lock is still read).
/// </summary>
public static class FeatureLevels
{
    public static int? UnlockLevel(string areaId) => areaId switch
    {
        LiveArenaActivity.AreaId => 50,
        TagArenaActivity.AreaId => 35,
        DoomTowerActivity.AreaId => 40,
        CursedCityActivity.AreaId => 52,
        HydraActivity.AreaId => 45,
        ChimeraActivity.AreaId => 33,
        _ => null,
    };

    /// <summary>Why the area is not open yet at <paramref name="accountLevel"/>; null: open (or the level is not known).</summary>
    public static string? NotYet(string areaId, int? accountLevel) =>
        accountLevel is > 0 and var level && UnlockLevel(areaId) is { } need && level < need ? $"opens at account level {need} (the account is level {level})" : null;
}
