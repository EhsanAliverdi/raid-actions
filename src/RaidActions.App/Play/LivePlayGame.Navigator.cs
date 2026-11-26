using System.Diagnostics;
using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidActions.Game.Navigation;

namespace RaidActions.App.Play;

/// <summary>
/// Bot round 34: the navigator over <see cref="ScreenGraph"/>. An area's go-to loop calls <see cref="Towards"/> when the screens open are not its own: the stack is closed
/// only down to the deepest screen of the target's chain that is open (the arena map for the next arena, the Battle menu for a mode card), not to the village, and the trip
/// is logged. The village stays the way when nothing of the chain is open, a result screen is up, the screen is unknown (no back element) or a step of the path fails.
/// </summary>
public sealed partial class LivePlayGame
{
    /// <summary>Seconds a close and an open cost in the logs of 25 to 26 Nov (the audit's 3.2 s a screen closed; a card or button tap with its check about 2.2 s).</summary>
    public const double CloseSeconds = 3.2, OpenSeconds = 2.2;

    private readonly List<NavTrip> _trips = [];

    /// <summary>Set when the last trip stopped at the arena map (a sibling arena's dialog closed); the next arena's own item must then be readable, else the old way.</summary>
    private bool _viaMapShortcut;

    private async Task MapShortcutFailed(string arena, CancellationToken ct)
    {
        _viaMapShortcut = false;
        log($"autoplay: travel: the arena map does not show {arena}'s item after the shortcut: the long way (village, Battle, Arena)");
        await HomeAsync(Action("to the village"), ct, quiet: true);
    }

    public sealed record NavTrip(string From, string To, string By, int Taps, double Seconds, int OldTaps);

    private async Task<List<string>> Towards(UiState s, NavScreen target, CancellationToken ct)
    {
        var stack = s.Active.Where(v => v.Visible).Select(v => v.Name).ToList();
        var plan = ScreenGraph.Plan(stack, target);
        var from = ScreenGraph.Describe(s.Top?.Name);
        var to = ScreenGraph.Node(target).Label;
        var sw = Stopwatch.StartNew();
        List<string> left;
        string by;
        var taps = plan.Taps;
        if (plan.ViaVillage)
        {
            left = await HomeAsync(Action("to the village"), ct, quiet: true);
            by = plan.ResultOpen ? "the village (a result screen is open)" : "the village";
            taps = left.Count + plan.Opens.Count;
        }
        else
        {
            string? failed = null;
            left = [];
            try
            {
                left = await HomeAsync(Action("back to " + ScreenGraph.Node(plan.Base).Label), ct, stopViews: plan.StopViews, quiet: true);
                if (left.Count == 0) failed = "no screen was closed and the target's screen is not what the area expected";
            }
            catch (Exception e) when (e is NavigatingDriver.StopException or PlayStopException && !ct.IsCancellationRequested) { failed = e.Message; }
            if (failed is null)
            {
                by = $"back to {ScreenGraph.Node(plan.Base).Label}";
                taps = left.Count + plan.Opens.Count;
            }
            else
            {
                // The fallback: the old way, every screen closed to the village.
                log($"autoplay: travel: the path to {to} from {from} did not work ({Short(failed)}): going to the village");
                var more = await HomeAsync(Action("to the village"), ct, quiet: true);
                left = [.. left, .. more];
                by = "the village (the path failed)";
                taps = left.Count + ScreenGraph.Chain(target).Count - 1;
            }
        }
        _viaMapShortcut = target == NavScreen.ArenaMap && !plan.ViaVillage && by.StartsWith("back", StringComparison.Ordinal) && plan.Base == NavScreen.ArenaMap && left.Count > 0;
        var seconds = sw.Elapsed.TotalSeconds;
        if (left.Count > 0) ClickTiming.Screen(sw.ElapsedMilliseconds / left.Count);
        log($"autoplay: travel: from {from} to {to} by {by} ({taps} taps, {seconds:0.0} s)");
        _trips.Add(new NavTrip(from, to, by, taps, seconds, Math.Max(taps, plan.ViaVillageTaps)));
        return left;
    }

    private static string Short(string text) => text.Length <= 90 ? text : text[..90] + "...";

    /// <summary>The summary line of the trips since the last turn: what they took and what the old way (every trip through the village) would have, at the audit's per-tap seconds.</summary>
    public static string? Summarize(IReadOnlyList<NavTrip> trips)
    {
        if (trips.Count == 0) return null;
        var taps = trips.Sum(t => t.Taps);
        var old = trips.Sum(t => t.OldTaps);
        var seconds = trips.Sum(t => t.Seconds);
        var oldSeconds = trips.Sum(t => t.Seconds + Math.Max(0, t.OldTaps - t.Taps) * CloseSeconds);
        return $"autoplay: travel summary: {trips.Count} trip(s), {taps} taps, {seconds:0.0} s; the old way (through the village) {old} taps, about {oldSeconds:0} s; saved about {Math.Max(0, oldSeconds - seconds):0} s";
    }

    private void LogTravelSummary()
    {
        List<NavTrip> trips;
        lock (_trips) { trips = [.. _trips]; _trips.Clear(); }
        if (Summarize(trips) is { } line) log(line);
    }

    /// <summary>
    /// After an area was held or found locked (not an error): the next step is another area, and every area finds its own way from where the game is, so the screens are closed only
    /// down to the Battle menu when it is open (a battle area next starts there; a village area closes one more), else to the village as <see cref="GoHomeAsync"/>.
    /// </summary>
    public Task LeaveAfterHoldAsync(CancellationToken ct) => GoHomeCore(ct, keepBattleMenu: true);
}
