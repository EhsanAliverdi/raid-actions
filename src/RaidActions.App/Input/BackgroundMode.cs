namespace RaidActions.App.Input;

/// <summary>The kinds of input Auto Play sends, for the background-mode routing.</summary>
public enum Gesture { Click, Drag, Wheel, Escape }

/// <summary>
/// "Use the PC" mode (plan/background-play.md; was "background clicks"): the switch and the routing decision. OFF (Normal) by default. On: clicks, drags
/// and wheel turns are a focus flick of about 0.3 s sent when the person's keyboard and mouse have been idle for a second, Esc is a posted key
/// (see <see cref="BackgroundInput"/>), the game is not kept in front, and Auto Play does not yield to the person. The switch is the CLI flag, the env
/// var, or the setting <c>UseThePc</c> in settings.json (read live, see <see cref="Live"/>; the banner has the switch).
/// </summary>
public static class BackgroundMode
{
    public const string Flag = "--background-clicks";
    public const string EnvOn = "RAID_BACKGROUND_CLICKS";
    /// <summary>Comma list of gestures (click, drag, wheel, escape) to keep on today's foreground input even in background mode (a gesture that does not work live).</summary>
    public const string EnvFallback = "RAID_BACKGROUND_FALLBACK";
    /// <summary>What a background gesture returns when it cannot be done safely there: the caller then uses today's input for it.</summary>
    public const string FallbackSignal = "background-fallback";

    private static bool? _forced;

    /// <summary>Where messages about the mode go (the bot's log); null: nowhere.</summary>
    public static Action<string>? Log { get; set; }

    /// <summary>The setting's value (settings.json UseThePc), refreshed every time the bot reads its settings: the mode follows the banner's switch without a restart.</summary>
    public static volatile bool Live;

    public static bool Enabled => (_forced ?? ParseEnabled(Environment.GetEnvironmentVariable(EnvOn))) || Live;

    /// <summary>Reads the CLI flag; when set it also sets the env var, so a relaunched bot (restart, account switch) keeps the mode.</summary>
    public static void Configure(IEnumerable<string> args)
    {
        if (!args.Contains(Flag, StringComparer.OrdinalIgnoreCase)) return;
        _forced = true;
        Environment.SetEnvironmentVariable(EnvOn, "1");
    }

    public static void ForTest(bool? enabled) => _forced = enabled;

    public static bool ParseEnabled(string? value)
    {
        var v = value?.Trim();
        return v is not null && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether this gesture goes the background way: the mode is on and the gesture is not in the fallback list.</summary>
    public static bool UseBackground(Gesture g, bool enabled, string? fallbackList)
    {
        if (!enabled) return false;
        if (string.IsNullOrWhiteSpace(fallbackList)) return true;
        var off = fallbackList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return !off.Contains(g.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    public static bool UseBackground(Gesture g) => UseBackground(g, Enabled, Environment.GetEnvironmentVariable(EnvFallback));

    /// <summary>The result of a background gesture means "do it the foreground way".</summary>
    public static bool IsFallback(string? result) => result == FallbackSignal;

    private static DateTime _wheelLoggedAt = DateTime.MinValue;
    private static int _wheelPending, _wheelNotchesPending;

    /// <summary>Bot round 36: the line for a wheel turn sent in "Use the PC" mode (one real wheel event per notch inside the focus flick, round 31), so a live check is a grep.</summary>
    public static string WheelLine(int turns, int notches) => $"autoplay: scrolled (use the PC): {turns} turn(s), {notches} notch(es) as real wheel events inside the focus flick";

    /// <summary>A wheel turn went the "Use the PC" way: logged at most every 5 seconds (the turns and notches since the last line are summed).</summary>
    public static void NoteWheel(int notches, DateTime? now = null)
    {
        string? line = null;
        lock (_said)
        {
            _wheelPending++;
            _wheelNotchesPending += Math.Abs(notches);
            var t = now ?? DateTime.UtcNow;
            if (t - _wheelLoggedAt < TimeSpan.FromSeconds(5)) return;
            _wheelLoggedAt = t;
            line = WheelLine(_wheelPending, _wheelNotchesPending);
            _wheelPending = _wheelNotchesPending = 0;
        }
        Log?.Invoke(line);
    }

    /// <summary>Test hook: forget the throttle.</summary>
    public static void ResetWheelLog() { lock (_said) { _wheelLoggedAt = DateTime.MinValue; _wheelPending = _wheelNotchesPending = 0; } }

    private static readonly HashSet<Gesture> _said = [];

    /// <summary>Logs, once per gesture kind, that it used the normal input.</summary>
    public static void SayFallback(Gesture g, string why)
    {
        lock (_said) { if (!_said.Add(g)) return; }
        Log?.Invoke($"background clicks: {g} uses the normal (foreground) input: {why}");
    }
}
