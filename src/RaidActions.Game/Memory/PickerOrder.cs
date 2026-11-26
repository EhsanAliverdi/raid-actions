namespace RaidActions.Game.Memory;

/// <summary>One set group of the gear picker's list in display order: the set, whether it is folded (a folded group shows its header only) and its pieces' ids.</summary>
public sealed record PickerGroup(int SetKind, bool Folded, IReadOnlyList<int> Ids);

/// <summary>Bot round 39: the picker's list as the game holds it (InventoryViewContext, the current ArtifactTabContext's groups), in display order.</summary>
public sealed record PickerOrder(IReadOnlyList<PickerGroup> Groups)
{
    public int Count => Groups.Sum(g => g.Ids.Count);
}

/// <summary>A piece seen on screen: its id and the centre of its rectangle.</summary>
public readonly record struct SeenPiece(int Id, float X, float Y);

/// <summary>
/// Bot round 39 (pure, tested): where a piece off screen lies in the picker, computed from the game's own list order and the pieces on screen,
/// so the wheel turns once towards it instead of blind turns and a read after each. The grid is read from the pieces seen (columns = the most
/// in one row, row pitch = the gap between rows); a set group's header height is learned from two seen pieces of different groups, else a guess
/// (the turn that follows reads again, so a wrong guess costs one more turn, never a wrong click).
/// </summary>
public static class PickerLayout
{
    /// <summary>Header height guess in pixels until two groups are on screen.</summary>
    public const float DefaultHeader = 50f;

    /// <summary>Signed pixels from the viewport's middle to the target (positive: below), or null when it cannot be said.</summary>
    public static float? GapToTarget(PickerOrder order, int targetId, IReadOnlyList<SeenPiece> seen, float viewportCenterY)
    {
        if (seen.Count < 2) return null;
        var rows = Rows(seen);
        if (rows.Count < 2) return null;
        var pitch = Enumerable.Range(1, rows.Count - 1).Select(i => rows[i] - rows[i - 1]).Where(d => d > 4f).DefaultIfEmpty(0f).Min();
        if (pitch <= 4f) return null;
        var cols = Math.Max(1, seen.GroupBy(p => RowIndex(rows, p.Y)).Max(g => g.Count()));
        var index = Index(order);
        if (!index.TryGetValue(targetId, out var target) || order.Groups[target.Group].Folded) return null;
        var refs = seen.Where(p => index.TryGetValue(p.Id, out var at) && !order.Groups[at.Group].Folded).ToList();
        if (refs.Count == 0) return null;
        var header = LearnHeader(order, index, refs, pitch, cols);
        // The reference nearest the target in the list order.
        var tPos = Position(order, target, pitch, cols, header);
        var reference = refs.OrderBy(p => Math.Abs(Position(order, index[p.Id], pitch, cols, header) - tPos)).First();
        var gap = reference.Y + (tPos - Position(order, index[reference.Id], pitch, cols, header)) - viewportCenterY;
        return gap;
    }

    /// <summary>The ids' places (group, row in the group) are listed once; the pieces' row is their index divided by the columns.</summary>
    private static Dictionary<int, (int Group, int Index)> Index(PickerOrder order)
    {
        var map = new Dictionary<int, (int, int)>();
        for (var g = 0; g < order.Groups.Count; g++)
            for (var i = 0; i < order.Groups[g].Ids.Count; i++)
                map.TryAdd(order.Groups[g].Ids[i], (g, i));
        return map;
    }

    /// <summary>Pixel position of a piece's row from the top of the list: the headers and rows of every group before it, its own header and its row.</summary>
    private static float Position(PickerOrder order, (int Group, int Index) at, float pitch, int cols, float header)
    {
        var y = 0f;
        for (var g = 0; g < at.Group; g++)
            y += header + (order.Groups[g].Folded ? 0 : (float)Math.Ceiling(order.Groups[g].Ids.Count / (double)cols) * pitch);
        return y + header + at.Index / cols * pitch;
    }

    private static float LearnHeader(PickerOrder order, Dictionary<int, (int Group, int Index)> index, List<SeenPiece> refs, float pitch, int cols)
    {
        var found = new List<float>();
        var sorted = refs.OrderBy(p => p.Y).ToList();
        for (var i = 1; i < sorted.Count; i++)
        {
            var a = index[sorted[i - 1].Id];
            var b = index[sorted[i].Id];
            if (a.Group == b.Group) continue;
            // Position with a zero header gives the rows between them; what the screen shows beyond that is the headers.
            var rows = Position(order, b, pitch, cols, 0) - Position(order, a, pitch, cols, 0);
            var headers = b.Group - a.Group;
            var measured = (sorted[i].Y - sorted[i - 1].Y - rows) / headers;
            if (measured is >= 8f and <= 250f) found.Add(measured);
        }
        if (found.Count == 0) return DefaultHeader;
        found.Sort();
        return found[found.Count / 2];
    }

    private static List<float> Rows(IReadOnlyList<SeenPiece> seen)
    {
        var rows = new List<float>();
        foreach (var y in seen.Select(p => p.Y).OrderBy(y => y))
            if (rows.Count == 0 || y - rows[^1] > 3f) rows.Add(y);
        return rows;
    }

    private static int RowIndex(List<float> rows, float y) => rows.FindLastIndex(r => y - r > -3.1f);
}

/// <summary>Bot round 39 (pure, tested): when the picker's filter is set for a whole champion instead of for each piece.</summary>
public static class PickerFilterRule
{
    /// <summary>The kinds are all ticked when the champion has several pieces to place and the list order is readable (so a long list is no longer a long search).</summary>
    public static bool AllKinds(int stepsOnChampion, bool orderReadable) => orderReadable && stepsOnChampion >= 3;

    /// <summary>
    /// Bot round 43 (27 Nov 09:48, 165181897, Shield step: "kind 2 ticked" never took, three clicks): the selected piece's popup (Upgrade / Manage) opens over the picker's left side
    /// again after the Equipped tick refreshes the list, and it covers the kind boxes' first row (a click there hits the popup). A popup's close button that can be clicked means
    /// the kind boxes must not be clicked yet.
    /// </summary>
    public static bool PopupCoversKinds(IEnumerable<(string Kind, bool Clickable)> targets) =>
        targets.Any(t => t.Clickable && t.Kind is "popup-close-selected" or "popup-close-worn");

    /// <summary>The filter needs no clicks: the piece is listed, Storage and Equipped read on, and (in all-kinds mode) every kind box reads on.</summary>
    public static bool AlreadySet(bool listed, bool storageOn, bool equippedOn, IReadOnlyList<bool?> kindTicks, bool allKinds) =>
        listed && storageOn && equippedOn && (!allKinds || (kindTicks.Count > 0 && kindTicks.All(k => k == true)));
}
