namespace RaidActions.App.Input;

/// <summary>
/// Bot round 26: the numbers the picker's wheel turns are made of (pure, so they are tested). The picker's list is virtualized: a piece has
/// a target only while it is on screen, so a piece off screen is found by turns of the wheel and a read after each. These rules make
/// each turn count: the notch is a known distance from the start (23.3 px, the same in every log), a blind turn is nearly a viewport, and
/// at the end of the list the way back is one jump over the part already seen.
/// </summary>
public static class PickerScroll
{
    /// <summary>Pixels one wheel notch moves the picker (measured in every gear log; 23.3 each time).</summary>
    public const float DefaultPerNotch = 23.3f;

    /// <summary>Notches that fit a viewport's height, kept to a sane range (a measured value outside it is a bad measurement).</summary>
    public static bool PlausiblePerNotch(float v) => v is >= 10f and <= 60f;

    /// <summary>A turn made with no sight of the target: about four fifths of the viewport, so the next read shows rows not seen before.</summary>
    public static int BlindNotches(float viewportHeight, float perNotch) =>
        Math.Clamp((int)MathF.Floor(0.8f * viewportHeight / Math.Max(1f, perNotch)), 4, 24);

    /// <summary>A turn that brings a target seen <paramref name="gap"/> pixels from the viewport's middle to the middle.</summary>
    public static int KnownNotches(float gap, float perNotch) => Math.Clamp((int)Math.Round(gap / Math.Max(1f, perNotch)), 1, 60);

    /// <summary>
    /// At an end of the list the other part is unseen: one jump back over everything seen on the way (<paramref name="net"/> notches
    /// moved so far, down positive) and one blind turn beyond, instead of retracing it a viewport at a time. 0 when there is nothing to
    /// jump over (no net movement, or the turn would not go back towards the start).
    /// </summary>
    public static int JumpBackNotches(int net, bool goingDown, int blind)
    {
        if (net == 0 || Math.Sign(net) != (goingDown ? -1 : 1)) return 0;
        var over = Math.Abs(net);
        return over <= blind ? 0 : Math.Min(over + blind, 200);
    }
}

/// <summary>Bot round 26: where one gear piece's time goes (the champion, the slot, the filter, finding it in the list, selecting, Equip), one log line per piece.</summary>
public sealed class PieceTimer(int step)
{
    private readonly Dictionary<string, long> _ms = [];
    private readonly List<string> _order = [];

    public int Step { get; } = step;
    public int? ArtifactId { get; set; }
    public string? Slot { get; set; }
    public int Turns { get; private set; }
    public int Notches { get; private set; }
    public int Reads { get; private set; }
    public bool FilterSet { get; set; }

    public void Add(string phase, long ms)
    {
        if (!_ms.TryAdd(phase, ms)) _ms[phase] += ms; else _order.Add(phase);
    }

    public long Ms(string phase) => _ms.GetValueOrDefault(phase);
    public long TotalMs => _ms.Values.Sum();
    public void Turn(int notches) { Turns++; Notches += notches; }
    public void Read() => Reads++;

    /// <summary>"step 11 timing: #1489 Chest 20.1 s: champion 0.1, slot 2.3, filter 9.0, find 5.2 (3 turns, 21 notches, 4 reads), select 1.1, equip 2.2".</summary>
    public string Summary()
    {
        string Sec(long ms) => (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        var parts = _order.Select(p => p switch
        {
            "find" => $"find {Sec(_ms[p])} ({Turns} turn{(Turns == 1 ? "" : "s")}, {Notches} notch{(Notches == 1 ? "" : "es")}, {Reads} read{(Reads == 1 ? "" : "s")})",
            "filter" => $"filter {Sec(_ms[p])}{(FilterSet ? "" : " (none set)")}",
            _ => $"{p} {Sec(_ms[p])}",
        });
        return $"step {Step} timing: #{ArtifactId?.ToString() ?? "?"} {Slot ?? "?"} {Sec(TotalMs)} s: {string.Join(", ", parts)}";
    }
}
