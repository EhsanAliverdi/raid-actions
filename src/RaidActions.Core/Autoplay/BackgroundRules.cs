namespace RaidActions.Autoplay;

/// <summary>
/// What the game allows while a background battle runs (bot round 29; the owner proved it live on 26 Nov: Arena on BlackLord65 while the Doom Tower
/// auto-climb ran). From the 11.95 client: a battle's Start goes through <c>CurrentBackgroundBattle.TryShow</c>, which shows "a background battle is
/// running" and stops the start when a background battle's result is not yet seen, except that
/// (1) <c>TryShow(RegionTypeId)</c>, used by the generic team screen (Classic Arena, Tag Team Arena, Cursed City, Foggy Forest, Clan Boss) and by the Live Arena
/// start, lets a battle through when its region is not the background battle's own and is in the server's <c>AutoBattleSettings.ParallelBattlesEnabledRegionIds</c>;
/// (2) the Doom Tower, Faction Wars and PvE (campaign, dungeons, Champion Journey) team screens call <c>TryShow(false)</c>: always stopped;
/// (3) the Hydra and Chimera screens have no client check, but the server refuses a region outside the list (error Battle_ParallelInvalidRegion, 6045).
/// The list in the game's static data (GameplayData.json, AutoBattleSettings): Arena, Arena3x3, LiveArena, CooperationEventWorldBoss, the Cursed City districts
/// and boss, the Foggy Forest zones; <c>ParallelBattlesEnabledCount</c> is 2 (one parallel battle at a time here). Clan Boss (AllianceBoss) is not in it.
/// Champions in the background battle's team are locked for other battles (<c>HeroLocked</c>): the team screens already handle locked champions.
/// Everything that is not a battle (rewards, Shop, Market, inbox, quests, champions' gear of the free ones) is not checked by the game.
/// </summary>
public static class BackgroundRules
{
    /// <summary>The areas whose battles the game lets run beside a background battle (their regions are in the parallel list).</summary>
    public static readonly IReadOnlySet<string> ParallelAreas = new HashSet<string>
    {
        ClassicArenaActivity.AreaId, TagArenaActivity.AreaId, LiveArenaActivity.AreaId, CursedCityActivity.AreaId,
    };

    /// <summary>The regions of the game's parallel list (static data, GameplayData.AutoBattleSettings.ParallelBattlesEnabledRegionIds, build 11.90 and 11.95).</summary>
    public static readonly IReadOnlyList<string> ParallelRegions =
    [
        "Arena", "Arena3x3", "LiveArena", "CooperationEventWorldBoss", "CursedCityDistrict1", "CursedCityDistrict2", "CursedCityDistrict3", "CursedCityDistrict4",
        "CursedCityMainBoss", "FoggyForestEasyZone", "FoggyForestMiddleZone", "FoggyForestHardZone", "FoggyForestExtraHardZone",
    ];

    /// <summary>True when the game starts no battle of this area while a background battle runs (or waits for its results).</summary>
    public static bool Blocks(string areaId) => !ParallelAreas.Contains(areaId) && !AutoplayEngine.NonBattleAreas.Contains(areaId);

    /// <summary>The words for a held area (one event per background battle).</summary>
    public static string BlockedWhy(string note) => $"a background battle is running ({note}): the game starts no battle of this area meanwhile";

    /// <summary>
    /// One key for a background battle however far it has got (the run's done count changes, its first stage and kind do not): the engine writes one hold
    /// event per key. The state is part of it: a battle that ended and one that began later are different.
    /// </summary>
    public static string Key(BackgroundBattleInfo b) => $"{(b.AutoClimb ? "climb" : "run")}|{(b.FirstStageId != 0 ? b.FirstStageId : b.StageId)}|{b.State}";
}
