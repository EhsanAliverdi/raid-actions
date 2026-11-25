namespace RaidActions.Game.Memory;

/// <summary>
/// "Ready" instead of a fixed pause (bot round 9, 2026-11-25; Ehsan: "as soon as the screen is ready, the transparent loading layer is gone, start
/// clicking"). The screen is ready when the game's UI block counter is 0 (the BlockingView is down: BlockUi) and what the bot looks at has held still
/// for two reads a short gap apart. A floor stays where the game moves its targets (a panel that slides in): the wait never ends before it.
/// </summary>
public static class Readiness
{
    /// <summary>The gap between two looks, in milliseconds.</summary>
    public const int GapMs = 120;

    /// <summary>Looks that must agree (the first counts): two reads, one gap apart.</summary>
    public const int StableReads = 2;

    /// <summary>
    /// What the screen shows, cheaply: its visible views in order and whether a champion is selected on the champion screen. Two reads with the same
    /// signature and no block between them are a screen at rest.
    /// </summary>
    public static string Signature(UiState s) =>
        string.Join("|", s.Active.Where(v => v.Visible).Select(v => v.Name)) + "#" + (s.ChampionScreen?.Champion?.ToString() ?? "-") + "/" + (s.ChampionScreen?.InventoryArtifactId?.ToString() ?? "-");

    /// <summary>
    /// Waits until <paramref name="look"/> shows the UI unblocked and the same signature <paramref name="reads"/> times running, and at least
    /// <paramref name="floorMs"/> have passed; gives up after <paramref name="maxMs"/> and returns the last state with Ready false (the caller goes on
    /// as before: a loading screen can hold the counter for long). <paramref name="now"/> is milliseconds on a clock, <paramref name="pause"/> a delay.
    /// </summary>
    public static async Task<(UiState State, bool Ready, int Looks)> WaitAsync(Func<Task<UiState>> look, Func<int, Task> pause, Func<long> now,
        int floorMs = 0, int maxMs = 6000, int reads = StableReads, int gapMs = GapMs)
    {
        var start = now();
        var s = await look();
        var looks = 1;
        var same = 1;
        var sig = Signature(s);
        if (s.UiBlocked) same = 0;
        while (true)
        {
            var elapsed = now() - start;
            if (same >= reads && elapsed >= floorMs) return (s, true, looks);
            if (elapsed >= maxMs) return (s, false, looks);
            // The floor's remainder is waited in one go when nothing else is to be seen (no point in looks that cannot end the wait).
            var wait = same >= reads ? (int)Math.Min(floorMs - elapsed, maxMs - elapsed) : gapMs;
            await pause(Math.Max(1, wait));
            s = await look();
            looks++;
            var next = Signature(s);
            if (s.UiBlocked) same = 0;
            else if (next == sig && same > 0) same++;
            else same = 1;
            sig = next;
        }
    }

    /// <summary>
    /// A rectangle that has moved less than <paramref name="tolerance"/> pixels on every side since the last look: the target is at rest. Null on
    /// either side is not at rest.
    /// </summary>
    public static bool AtRest(ClientRect? before, ClientRect? now, float tolerance = 1.5f) =>
        before is { } a && now is { } b
        && Math.Abs(a.X - b.X) <= tolerance && Math.Abs(a.Y - b.Y) <= tolerance
        && Math.Abs(a.Width - b.Width) <= tolerance && Math.Abs(a.Height - b.Height) <= tolerance;
}
