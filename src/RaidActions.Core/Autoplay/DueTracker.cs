namespace RaidActions.Autoplay;

/// <summary>
/// Content that is due but keeps losing the pick (2026-12-05, Ehsan: "you are missing so many content while you spend more than 3 hours on each account"):
/// on 4 Dec every account ended the day with 18 unused keys per faction, 3-10 Tag Team and Classic Arena tokens, and Hydra, Chimera and Cursed City were never
/// visited, because an urgent area (the quest read, an arena's free refresh, a full tower, an energy pile) took every pick and every chain break. An area of this
/// kind that wants to act and has been waiting for <see cref="Wait"/> is promoted over the urgent ones and breaks a chain; it waits again only after it has played.
/// Pure state, no clock of its own.
/// </summary>
public sealed class DueTracker
{
    /// <summary>How long a due area may be passed over before it goes first (the urgent areas' looks take seconds to a few minutes).</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(5);

    /// <summary>The areas this applies to: the key and token content (Tag Team before Faction Wars: its quest pays the crypt keys).</summary>
    public static bool IsContent(string id) => id is TagArenaActivity.AreaId or FactionWarsActivity.AreaId or HydraActivity.AreaId or ChimeraActivity.AreaId or CursedCityActivity.AreaId;

    private readonly Dictionary<string, DateTime> _since = [];

    /// <summary>Called before each pick with the areas that want to act now: starts the clock of a new one, forgets one that no longer wants to.</summary>
    public void Update(IEnumerable<string> wanting, DateTime now)
    {
        var ids = wanting.Where(IsContent).ToHashSet();
        foreach (var gone in _since.Keys.Where(k => !ids.Contains(k)).ToList()) _since.Remove(gone);
        foreach (var id in ids) _since.TryAdd(id, now);
    }

    /// <summary>The area played its turn (or was picked): its wait starts again.</summary>
    public void Played(string id) => _since.Remove(id);

    /// <summary>The area that has waited longest over <see cref="Wait"/> (Tag Team first), other than <paramref name="except"/>; null: none.</summary>
    public string? Overdue(DateTime now, string? except = null) => _since
        .Where(kv => kv.Key != except && now - kv.Value >= Wait)
        .OrderBy(kv => kv.Key == TagArenaActivity.AreaId ? 0 : 1).ThenBy(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();

    /// <summary>Minutes an area has waited (0: not waiting).</summary>
    public double WaitedMinutes(string id, DateTime now) => _since.TryGetValue(id, out var s) ? (now - s).TotalMinutes : 0;
}
