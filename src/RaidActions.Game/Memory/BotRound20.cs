using System.Globalization;

namespace RaidActions.Game.Memory;

/// <summary>
/// Bot round 20 (2026-11-25): where the time of a click goes. Every click of Auto Play records its parts (the wait before it, the window fit and the UI
/// read, the send, the wait after it until the screen answered); the engine asks for a one-line summary at the end of each turn (count, median, p90)
/// so the next time audit can see the effect of a change without parsing every "clicked" line.
/// </summary>
public static class ClickTiming
{
    private static readonly object Gate = new();
    private static readonly List<(long Before, long Read, long Send, long Answer)> Clicks = [];
    private static readonly List<long> Travel = [];

    /// <summary>One click: ms since the last click's answer (-1: none before), fit plus read, send, ms until the expected screen showed.</summary>
    public static void Click(long beforeMs, long readMs, long sendMs, long answerMs)
    {
        lock (Gate) { Clicks.Add((beforeMs, readMs, sendMs, answerMs)); }
    }

    /// <summary>The way home: ms per screen closed.</summary>
    public static void Screen(long ms)
    {
        lock (Gate) { Travel.Add(ms); }
    }

    /// <summary>The summary of the clicks since the last call (they are dropped); null when there were none.</summary>
    public static string? Drain()
    {
        List<(long Before, long Read, long Send, long Answer)> c;
        List<long> t;
        lock (Gate)
        {
            if (Clicks.Count == 0 && Travel.Count == 0) return null;
            (c, t) = ([.. Clicks], [.. Travel]);
            Clicks.Clear();
            Travel.Clear();
        }
        return Summary(c, t);
    }

    /// <summary>Median and 90th percentile (nearest rank) of the values; 0 and 0 for none.</summary>
    public static (long Median, long P90) Stats(IReadOnlyCollection<long> values)
    {
        if (values.Count == 0) return (0, 0);
        var v = values.OrderBy(x => x).ToArray();
        return (v[(v.Length - 1) / 2], v[Math.Min(v.Length - 1, (int)Math.Ceiling(v.Length * 0.9) - 1)]);
    }

    public static string Summary(IReadOnlyList<(long Before, long Read, long Send, long Answer)> clicks, IReadOnlyList<long> travel)
    {
        string P(IReadOnlyCollection<long> values)
        {
            var (m, p) = Stats(values);
            return string.Create(CultureInfo.InvariantCulture, $"{m}/{p}");
        }
        var parts = new List<string>();
        if (clicks.Count > 0)
        {
            var before = clicks.Where(x => x.Before >= 0).Select(x => x.Before).ToList();
            parts.Add($"{clicks.Count} clicks, median/p90 ms: before {P(before)}, read {P(clicks.Select(x => x.Read).ToList())}, send {P(clicks.Select(x => x.Send).ToList())}, "
                + $"answer {P(clicks.Select(x => x.Answer).ToList())}, send+answer {P(clicks.Select(x => x.Send + x.Answer).ToList())}");
        }
        if (travel.Count > 0) parts.Add($"{travel.Count} screens closed on the way home, ms per screen {P(travel)}");
        return "click timing: " + string.Join("; ", parts);
    }
}
