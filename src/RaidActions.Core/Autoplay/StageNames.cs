using RaidExtractor;

namespace RaidActions.Autoplay;

/// <summary>Stage ids in the game's words (bot round 5): "Dragon's Lair Hard 6", "Campaign Chapter 12 Brutal 3", never "stage 4012".</summary>
public static class StageNames
{
    public static string Of(StageCostOut c)
    {
        var region = string.IsNullOrWhiteSpace(c.RegionName) ? c.Region : c.RegionName;
        var diff = c.Difficulty is "None" or "Normal" or "" ? "" : " " + c.Difficulty;
        return c.Area switch
        {
            "Story" => $"Campaign {region}{diff} stage {c.Number}",
            "DoomTower" => $"Doom Tower {region}{diff} floor {c.Number}",
            "Fractions" => $"Faction Wars {region}{diff} stage {c.Number}",
            _ => $"{region}{diff} {(c.Difficulty is "Normal" ? "Normal " : "")}{c.Number}".Replace("  ", " "),
        };
    }

    /// <summary>The stage's name from the account's stage list, or null when it is not in it.</summary>
    public static string? Of(IEnumerable<StageCostOut>? costs, int stageId)
        => costs?.FirstOrDefault(c => c.StageId == stageId) is { } c ? Of(c) : null;
}
