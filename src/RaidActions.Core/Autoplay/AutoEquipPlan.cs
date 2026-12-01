using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// Faction Wars with the game's own Auto-Equip (Ehsan 2026-12-02: "make the faction war gearing use the Autogear button, i know it is not perfect but it is fast"):
/// the pure parts. The bot records what every champion wears, presses Auto-Equip on the gear tab and on the accessories tab, reads the account again and keeps the
/// before-state of every champion whose gear changed (the team member and any champion Auto-Equip took pieces from) as team-prep entries; after the crypt's battles
/// <see cref="TeamPrep.Restore"/> puts all of them back together (a piece worn by another champion of the same batch does not block it).
/// </summary>
public static class AutoEquipPlan
{
    /// <summary>Six gear slots and three accessory slots.</summary>
    public const int SlotCount = 9;

    /// <summary>The gear mode asks for the game's Auto-Equip.</summary>
    public static bool Uses(FactionWarsSettings s) => s.GearMode == FwGearMode.GameAutoEquip;

    /// <summary>The fight tag of a crypt's Auto-Equip entries in team-prep.json (the restore after the crypt picks its entries by it).</summary>
    public static string FightTag(string crypt) => $"Auto Play: Faction Wars: {crypt} (Auto-Equip)";

    /// <summary>A member that wears every slot already is left as it is (Auto-Equip would only swap); any empty slot is worth the two presses.</summary>
    public static bool NeedsGear(int piecesWorn) => piecesWorn < SlotCount;

    /// <summary>Each champion's worn pieces (owner to piece ids), from the account's artifacts.</summary>
    public static Dictionary<int, HashSet<int>> Wear(SavedExport data)
    {
        var wear = new Dictionary<int, HashSet<int>>();
        foreach (var a in data.Artifacts)
        {
            if (a.OwnerHeroId is not { } owner || owner == 0) continue;
            if (!wear.TryGetValue(owner, out var set)) wear[owner] = set = [];
            set.Add(a.Id);
        }
        return wear;
    }

    /// <summary>The champions whose worn pieces differ between the two reads (in either read), in id order.</summary>
    public static List<int> Changed(IReadOnlyDictionary<int, HashSet<int>> before, IReadOnlyDictionary<int, HashSet<int>> after) =>
        [.. before.Keys.Union(after.Keys).Where(id =>
            !(before.TryGetValue(id, out var b) ? b : []).SetEquals(after.TryGetValue(id, out var a) ? a : [])).OrderBy(id => id)];

    /// <summary>
    /// The before-state of the changed champions as team-prep entries: where each was and the pieces it wore (read before the press), for the fight's restore. A champion
    /// the account does not list is left out.
    /// </summary>
    public static List<PrepEntry> Entries(SavedExport before, IEnumerable<int> changed, string fight, DateTime utc)
    {
        var wear = Wear(before);
        var byId = before.Champions.ToDictionary(c => c.Id);
        return [.. changed.Where(byId.ContainsKey).Select(id =>
            new PrepEntry(id, TeamPrep.PlaceOf(byId[id]), [.. wear.GetValueOrDefault(id)?.OrderBy(x => x) ?? Enumerable.Empty<int>()], utc, fight, "faction-wars"))];
    }

    /// <summary>
    /// Champions your locks protect (or the Clan Boss team: frozen) that Auto-Equip changed, and pieces you locked that left their owner. Non-empty: Auto-Equip took
    /// from where it must not; it is stopped for the rest of the crypt (the locks always win) and what it took is told.
    /// </summary>
    public static List<int> LockViolations(IEnumerable<int> changed, Locks locks, IReadOnlyDictionary<int, HashSet<int>> before, IReadOnlyDictionary<int, HashSet<int>> after) =>
        [.. changed.Where(id => locks.IsLocked(id)
            || (before.GetValueOrDefault(id) ?? []).Any(p => locks.ProtectedArtifacts.Contains(p) && !(after.GetValueOrDefault(id) ?? []).Contains(p)))];

    /// <summary>This crypt's Auto-Equip entries.</summary>
    public static List<PrepEntry> ForFight(IEnumerable<PrepEntry> all, string crypt) => [.. all.Where(e => e.Fight == FightTag(crypt))];

    /// <summary>
    /// Which tab an Auto-Equip button belongs to: its note when the element's path named it, else the pieces the picker lists (all accessories: accessories; all gear:
    /// artifacts); null when neither says (the press is skipped, never a guess).
    /// </summary>
    public static string? TabOf(string? note, IReadOnlyCollection<string> listedSlots)
    {
        if (note is "artifacts" or "accessories") return note;
        if (listedSlots.Count == 0) return null;
        var accessories = listedSlots.Count(s => IsAccessory(s));
        return accessories == listedSlots.Count ? "accessories" : accessories == 0 ? "artifacts" : null;
    }

    public static bool IsAccessory(string slot) => slot is "Ring" or "Cloak" or "Banner";

    /// <summary>The members to press Auto-Equip for: in the crypt team's order, not locked, of a rarity the setting gears, and not already wearing every slot.</summary>
    public static List<int> Members(IEnumerable<int> team, SavedExport data, Locks locks, bool gearLowRarity)
    {
        var wear = Wear(data);
        var byId = data.Champions.ToDictionary(c => c.Id);
        return [.. team.Where(id => byId.TryGetValue(id, out var c) && !locks.IsLocked(id)
            && (gearLowRarity || c.Rarity is not ("Common" or "Uncommon")) && NeedsGear(wear.GetValueOrDefault(id)?.Count ?? 0))];
    }
}
