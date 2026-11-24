using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// Who a Cursed City team search may draw from (bot round 5): the team screen refuses champions that do not meet the level's criterion (shown disabled),
/// champions used in the city this rotation (locked) and anyone it showed disabled on that level before. The search used to ignore all three and
/// the level was travelled to, refused and left ("193 in all").
/// </summary>
public static class CursedCitySearchPool
{
    public const int Size = 18;

    /// <summary>The strongest eligible champions (level 40+, else level 2+ when fewer than 5), by power; null when nobody is excluded and no criterion applies (the search's own pool).</summary>
    public static List<int>? From(IEnumerable<ChampionOut> champions, CcCondition? criterion, IReadOnlySet<int> locked, IReadOnlySet<int> disabledHere)
    {
        var all = champions.ToList();
        var eligible = all.Where(c => !locked.Contains(c.Id) && !disabledHere.Contains(c.Id) && (criterion is null || CursedCityPlanner.Matches(c, criterion))).ToList();
        if (criterion is null && locked.Count == 0 && disabledHere.Count == 0) return null;
        var strong = eligible.Where(c => c.Level >= 40).OrderByDescending(c => c.Power ?? 0).Take(Size).ToList();
        if (strong.Count < 5) strong = [.. eligible.Where(c => c.Level > 1 || c.Rank > 1).OrderByDescending(c => c.Power ?? 0).Take(Size)];
        return [.. strong.Select(c => c.Id)];
    }
}
