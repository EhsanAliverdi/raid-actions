using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// Options owned by raid-actions (bot round 4), kept apart from the account's settings.json because that file's schema lives in raid-extractor, which
/// this repo never edits: <c>output\accounts\&lt;id&gt;\autoplay\bot-options.json</c>, missing or unreadable = the defaults below.
/// </summary>
public sealed record BotOptions
{
    /// <summary>
    /// Ehsan 2026-11-25: "starting Arcane Keep (potions) every time the account starts is a waste of time". The Keep rows that play "the highest stage open"
    /// (keep-affinity, keep-arcane) run after the other rows and before the food farm, instead of first. They keep their place when an open quest
    /// needs a Keep or potions. (A second reason, potions short for planned ascensions, has no plan in the code to read: not implemented.)
    /// </summary>
    public bool KeepRowsLast { get; init; } = true;

    /// <summary>The team that last won a stage stays for it; one the player set by hand stands; another is tried only after losses, and only if the simulator forecasts a win.</summary>
    public bool StageTeamMemory { get; init; } = true;

    /// <summary>
    /// Bot round 11: the engine that judges a stage per area, "new" (the ported engine through the Forecast API, the old simulator behind it when the engine cannot answer) or "old"
    /// (StageSim; the new engine then only reports as the second opinion). Doom Tower "auto": the new engine except on the floors in <see cref="DoomTowerOldFloors"/>.
    /// Hydra and the arenas are not forecast by the new engine and stay on the old simulator whatever is set here.
    /// </summary>
    public string EngineDungeon { get; init; } = "new";
    public string EngineCampaign { get; init; } = "new";
    public string EngineCursedCity { get; init; } = "new";
    public string EngineFactionWars { get; init; } = "new";
    public string EngineClanBoss { get; init; } = "new";
    public string EngineDoomTower { get; init; } = "auto";

    /// <summary>Doom Tower floors judged by the old simulator under "auto": the boss floors whose wave-3 opening the new engine does not play yet (floor 40, three captures, raid-extractor round 42).</summary>
    public List<int> DoomTowerOldFloors { get; init; } = [40];

    /// <summary>
    /// Owner 2026-12-07: Cursed City only plays to progress (new levels with a winning forecast) or for an open quest, and for at most this many minutes in a turn
    /// (BlackLord65 spent a quarter of its time on 125 fights of the cleared level 25). 0: Cursed City does not play outside a quest.
    /// </summary>
    public int CursedCityMinutesPerTurn { get; init; } = 10;

    public static string PathIn(string accountOutputDir) => Path.Combine(accountOutputDir, AutoplaySettings.Folder, "bot-options.json");

    public static BotOptions Load(string accountOutputDir)
    {
        try { return File.Exists(PathIn(accountOutputDir)) ? System.Text.Json.JsonSerializer.Deserialize<BotOptions>(File.ReadAllText(PathIn(accountOutputDir)), AutoplayJson.Options) ?? new() : new(); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return new(); }
    }
}

/// <summary>The order of the energy rows (bot round 4).</summary>
public static class EnergyOrder
{
    /// <summary>A potion Keep row: a Keep (or "whichever affinity Keep is open") played at the highest stage open, not a climbing row and not a quest's row.</summary>
    public static bool IsKeepRow(EnergyTarget t) =>
        t.Area == "Dungeon" && !t.Progress && !t.Food && t.Stage is null && !t.Id.StartsWith("quest-", StringComparison.Ordinal)
        && (t.Region == EnergyPlaces.AnyKeep || t.Region is "VoidKeep" or "SpiritKeep" or "MagicKeep" or "ForceKeep" or "ArcaneKeep");

    /// <summary>An open quest that needs a Keep or its potions: the Keep rows stay where they are.</summary>
    public static bool QuestNeedsKeep(IEnumerable<QuestNeed> needs) =>
        needs.Any(n => n.Remaining > 0 && n.Playable && (n.Region?.EndsWith("Keep", StringComparison.Ordinal) == true
            || n.Text.Contains("Keep", StringComparison.OrdinalIgnoreCase) || n.Text.Contains("Potion", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Other rows first (their order kept), then the Keep rows, then the food farm; unchanged when <paramref name="keepRowsLast"/> is off or a quest needs a Keep.</summary>
    public static List<EnergyTarget> KeepRowsLast(IReadOnlyList<EnergyTarget> rows, bool keepRowsLast, bool questNeedsKeep)
    {
        if (!keepRowsLast || questNeedsKeep || !rows.Any(IsKeepRow)) return [.. rows];
        return [.. rows.Where(t => !IsKeepRow(t) && !t.Food), .. rows.Where(IsKeepRow), .. rows.Where(t => t.Food && !IsKeepRow(t))];
    }
}
