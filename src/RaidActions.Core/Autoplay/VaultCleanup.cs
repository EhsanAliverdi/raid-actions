using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>One champion the clean-up moves, and why.</summary>
public sealed record VaultMove(int Id, string Name, VaultPlace To, string Why);

/// <summary>
/// Who the champion list's clean-up moves (Ehsan 2026-12-07, <see cref="VaultCleanupSettings"/>), pure: food stock to <see cref="VaultCleanupSettings.FoodTo"/>,
/// unused champions to <see cref="VaultCleanupSettings.UnusedTo"/>.
/// <para>Food stock = food (Common/Uncommon or picked by hand, not locked, not ascended, no gear) of 3★ or more (the sets the food farm made: "all the
/// champions we created should be moved to master vault"), level 1 or at its rank's maximum (food being levelled stays), and any food in the Reserve Vault (the farm cannot level it there). 1★ and 2★ food in the list
/// stays: it is the farm's raw material. Never a champion on a team the bot plays (<c>busy</c>: the farm team, the farmers).</para>
/// <para>Unused = in the list, not food, not locked, not active (a Legendary or Mythical while <see cref="VaultCleanupSettings.LegendaryActive"/>, or marked
/// in <see cref="VaultCleanupSettings.ActiveIds"/>) and in no active team: the game's saved Dungeon, Arena and Clan Boss teams (areas 2, 3 and 4 of its
/// presets, which also keep the last team the bot played there), the bot's own teams of every area but Faction Wars and Doom Tower, and the energy rows'
/// teams. Faction Wars teams are not active ("the champions that are only used in faction war are not marked as active").</para>
/// </summary>
public static class VaultCleanup
{
    /// <summary>The game's preset areas that are active teams: 2 Dungeons, 3 Arena, 4 Clan Boss (key = area × 1000 + region × 10 + difficulty).</summary>
    public static readonly IReadOnlySet<int> ActivePresetAreas = new HashSet<int> { 2, 3, 4 };

    public static bool IsFood(ChampionOut c, FoodSettings food) =>
        !c.Locked && c.Ascension == 0 && c.Artifacts.Count == 0
        && (food.ExtraIds.Contains(c.Id) || food.Rarities.Contains(c.Rarity ?? "", StringComparer.OrdinalIgnoreCase));

    public static bool IsActive(ChampionOut c, VaultCleanupSettings s) =>
        s.ActiveIds.Contains(c.Id)
        || (s.LegendaryActive && (string.Equals(c.Rarity, "Legendary", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Rarity, "Mythical", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Every champion of an active team (see the class).</summary>
    public static HashSet<int> ActiveTeams(AutoplaySettings settings, TeamsOut? gameTeams)
    {
        var ids = new HashSet<int>();
        foreach (var (key, list) in gameTeams?.Presets ?? [])
            if (int.TryParse(key, out var k) && ActivePresetAreas.Contains(k >= 1_000_000 ? k / 1_000_000 : k / 1000)) ids.UnionWith(list.Where(i => i > 0));
        foreach (var (area, teams) in settings.Teams)
        {
            if (area.StartsWith("faction-wars", StringComparison.Ordinal) || area.StartsWith("doom-tower", StringComparison.Ordinal)) continue;
            ids.UnionWith(teams.Default.Ids);
            ids.UnionWith(teams.Affinities.Ids);
        }
        foreach (var t in settings.Energy.Targets) ids.UnionWith(t.Team);
        return ids;
    }

    public static List<VaultMove> Pick(IReadOnlyList<ChampionOut> champions, AutoplaySettings settings, TeamsOut? gameTeams, IReadOnlyCollection<int> busy)
    {
        var s = settings.Vaults;
        var moves = new List<VaultMove>();
        if (!s.Enabled) return moves;
        var teams = ActiveTeams(settings, gameTeams);
        foreach (var c in champions.OrderBy(c => c.Id))
        {
            if (busy.Contains(c.Id) || c.Locked) continue;
            var place = c.InBathhouse ? VaultPlace.Reserve : c.InVault ? VaultPlace.Master : VaultPlace.Leave;
            if (IsFood(c, settings.Energy.Food))
            {
                if (s.FoodTo == VaultPlace.Leave || place == s.FoodTo || teams.Contains(c.Id)) continue;
                // Food being levelled (past level 1, not at its rank's maximum) is the farm's work in progress: it stays.
                if ((c.Rank >= 3 || place == VaultPlace.Reserve) && (c.Level <= 1 || FoodPlanner.Maxed(c)))
                    moves.Add(new VaultMove(c.Id, c.Name, s.FoodTo, $"food {c.Rank}* L{c.Level}"));
                continue;
            }
            if (s.UnusedTo == VaultPlace.Leave || place != VaultPlace.Leave || IsActive(c, s) || teams.Contains(c.Id)) continue;
            moves.Add(new VaultMove(c.Id, c.Name, s.UnusedTo, $"unused {c.Rarity} {c.Rank}* L{c.Level}"));
        }
        // Food first (it frees the list for the farm), then the unused; at most MaxPerRun.
        return [.. moves.OrderBy(m => m.Why.StartsWith("food", StringComparison.Ordinal) ? 0 : 1).Take(Math.Max(0, s.MaxPerRun))];
    }
}
