namespace RaidActions.Game.Memory;

public enum SlotCheck
{
    /// <summary>Every slot shows what is expected.</summary>
    Match,
    /// <summary>The only slots that differ still show what they showed before the action: the game has not updated them yet.</summary>
    Pending,
    /// <summary>Something else changed, or another champion is shown: stop.</summary>
    Mismatch,
    /// <summary>The screen's slots could not be read: fall back to the account.</summary>
    Unknown,
}

/// <summary>
/// Bot round 10: judges a gear change on the champion screen's own slots (<see cref="ChampionScreenState.Slots"/>) instead of an account read: the slots a step
/// changes show the new state, every other slot is as before. A piece sold instead of taken off cannot be told apart here; the one account read per champion at
/// the end of the run catches that.
/// </summary>
public static class GearScreenCheck
{
    /// <param name="screen">The champion screen now.</param>
    /// <param name="championId">The champion the step is for.</param>
    /// <param name="before">The slots (plan names, 0 = empty) as read before the action.</param>
    /// <param name="changes">The slots the action changes, with the artifact id each must show now (0 = empty).</param>
    public static SlotCheck Compare(ChampionScreenState? screen, int championId, IReadOnlyDictionary<string, int> before, IReadOnlyDictionary<string, int> changes)
    {
        if (screen is null) return SlotCheck.Unknown;
        if (screen.Champion != championId) return SlotCheck.Mismatch;
        if (screen.Slots is not { } now) return SlotCheck.Unknown;
        var pending = false;
        foreach (var (slot, was) in before)
        {
            var want = changes.TryGetValue(slot, out var c) ? c : was;
            if (!now.TryGetValue(slot, out var shown)) return SlotCheck.Unknown;
            if (shown == want) continue;
            if (shown == was && changes.ContainsKey(slot)) { pending = true; continue; }
            return SlotCheck.Mismatch;
        }
        foreach (var slot in changes.Keys)
            if (!before.ContainsKey(slot)) return SlotCheck.Unknown;
        return pending ? SlotCheck.Pending : SlotCheck.Match;
    }

    /// <summary>The screen's slots as a plain copy, or null when it shows none or not all of <paramref name="needed"/>.</summary>
    public static Dictionary<string, int>? Snapshot(ChampionScreenState? screen, IEnumerable<string> needed) =>
        screen?.Slots is { } s && needed.All(s.ContainsKey) ? new Dictionary<string, int>(s) : null;
}
