using System.Globalization;

namespace RaidActions.Game.Memory;

/// <summary>
/// Bot round 20 (2026-11-25): where the time of a click goes. Every click of Auto Play records its parts (the wait before it, the window fit and the UI
/// read, the send, the wait after it until the screen answered); the engine asks for a one-line summary at the end of each turn (count, median, p90)
/// so the next time audit can see the effect of a change without parsing every "clicked" line.
/// Bot round 21 adds the bot's own work between the clicks (<see cref="Work"/>): account reads, game-data loads, forecasts, UI walks, pauses, screenshots, battle waits,
/// each as count x milliseconds, so the "before" figure can be read as its parts.
/// </summary>
public static class ClickTiming
{
    private static readonly object Gate = new();
    private static readonly List<(long Before, long Read, long Send, long Answer)> Clicks = [];
    private static readonly List<long> Travel = [];
    private static readonly Dictionary<string, (int N, long Ms)> Parts = [];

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

    /// <summary>Bot round 21: time the bot spent on its own work (an account read, a forecast, a UI walk, a pause), added to the part <paramref name="name"/>.</summary>
    public static void Work(string name, long ms)
    {
        lock (Gate) { Parts[name] = Parts.TryGetValue(name, out var p) ? (p.N + 1, p.Ms + ms) : (1, ms); }
    }

    /// <summary>Times a block of work: <c>using (ClickTiming.Time("forecast")) { ... }</c>.</summary>
    public static WorkTimer Time(string name) => new(name);

    /// <summary>The summary of the clicks since the last call (they are dropped); null when there were none.</summary>
    public static string? Drain()
    {
        List<(long Before, long Read, long Send, long Answer)> c;
        List<long> t;
        Dictionary<string, (int N, long Ms)> w;
        lock (Gate)
        {
            if (Clicks.Count == 0 && Travel.Count == 0 && Parts.Count == 0) return null;
            (c, t, w) = ([.. Clicks], [.. Travel], new Dictionary<string, (int, long)>(Parts));
            Clicks.Clear();
            Travel.Clear();
            Parts.Clear();
        }
        return Summary(c, t, w);
    }

    /// <summary>Median and 90th percentile (nearest rank) of the values; 0 and 0 for none.</summary>
    public static (long Median, long P90) Stats(IReadOnlyCollection<long> values)
    {
        if (values.Count == 0) return (0, 0);
        var v = values.OrderBy(x => x).ToArray();
        return (v[(v.Length - 1) / 2], v[Math.Min(v.Length - 1, (int)Math.Ceiling(v.Length * 0.9) - 1)]);
    }

    public static string Summary(IReadOnlyList<(long Before, long Read, long Send, long Answer)> clicks, IReadOnlyList<long> travel, IReadOnlyDictionary<string, (int N, long Ms)>? work = null)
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
        if (work is { Count: > 0 })
            parts.Add("own work, count x total ms: " + string.Join(", ", work.OrderByDescending(x => x.Value.Ms).ThenBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Key} {x.Value.N}x{x.Value.Ms}"))));
        return "click timing: " + string.Join("; ", parts);
    }
}

/// <summary>A running stopwatch that adds its time to <see cref="ClickTiming.Work"/> when disposed.</summary>
public readonly struct WorkTimer : IDisposable
{
    private readonly string _name;
    private readonly System.Diagnostics.Stopwatch _clock;

    public WorkTimer(string name)
    {
        _name = name;
        _clock = System.Diagnostics.Stopwatch.StartNew();
    }

    public void Dispose() => ClickTiming.Work(_name, _clock.ElapsedMilliseconds);
}
