using System.Text.Json;

namespace RaidActions.App.Play;

/// <summary>
/// Bot round 15 (time audit 2026-11-25): the champions a Cursed City level's team screen showed locked with every slot empty (the level's criterion,
/// or used elsewhere in the city this rotation) were learnt again by every bot (a rotation restarts the bot each turn): the first team search of each
/// level ran over all champions, the team it found was refused on the team screen, and the level was searched a second time without them (BlackLord65:
/// 150 to 560 s for the first search, about 20 s for the second, on 6 of 7 levels each turn). Kept in a file per account, valid for the rotation and
/// one day, so the next bot's first search already leaves them out and the level's list is not scanned again.
/// </summary>
public static class CcDisabledStore
{
    /// <summary>How long a saved list stands (the game's locks follow the rotation; a day bounds a stale one).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private sealed record Data(DateTime? Rotation, DateTime SinceUtc, Dictionary<int, List<int>> Levels);

    /// <summary>
    /// The saved lists when they belong to this rotation and were first learnt less than <see cref="MaxAge"/> ago, with the time they were first learnt
    /// (kept by <see cref="Save"/> so a list is not renewed for ever); else empty and null.
    /// </summary>
    public static (Dictionary<int, HashSet<int>> Levels, DateTime? Since) Load(string path, DateTime? rotation, DateTime nowUtc)
    {
        var result = new Dictionary<int, HashSet<int>>();
        try
        {
            if (!File.Exists(path)) return (result, null);
            if (JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is not { } d) return (result, null);
            if (d.Rotation != rotation || nowUtc - d.SinceUtc > MaxAge || d.SinceUtc > nowUtc + TimeSpan.FromMinutes(5)) return (result, null);
            foreach (var (level, ids) in d.Levels ?? []) if (ids.Count > 0) result[level] = [.. ids];
            return (result, d.SinceUtc);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return (new Dictionary<int, HashSet<int>>(), null);
    }

    /// <summary>Writes the lists, first learnt at <paramref name="sinceUtc"/> (levels with nobody disabled are left out).</summary>
    public static void Save(string path, DateTime? rotation, DateTime sinceUtc, IReadOnlyDictionary<int, HashSet<int>> levels)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var data = new Data(rotation, sinceUtc, levels.Where(l => l.Value.Count > 0).ToDictionary(l => l.Key, l => l.Value.Order().ToList()));
            File.WriteAllText(path, JsonSerializer.Serialize(data));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
