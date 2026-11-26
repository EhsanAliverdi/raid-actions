namespace RaidActions.Autoplay;

/// <summary>
/// The gem Mine as the game's village shows it (bot round 29, <c>GemMineBuildingContext</c>: <c>_locked</c>, <c>_isFull</c>, <c>_collectAvailable</c>, <c>_minedGems</c>,
/// <c>_maxMinedGems</c>). Null in a field: that property was not read.
/// </summary>
public sealed record GemMineState(bool? Locked, bool? Full, bool? CollectAvailable, int? Mined, int? Max)
{
    /// <summary>Gems wait: the game's own collect flag, or (flag not read) a mined count above zero. A locked mine has none.</summary>
    public bool Waiting => Locked != true && (CollectAvailable ?? (Mined ?? 0) > 0);

    /// <summary>
    /// Bot round 38: when to look again, from what the game says instead of a fixed timer: a nearly full mine (the cap stops it mining) soon, a collect flag that is up now, an
    /// empty one at the longest. <paramref name="longest"/> is the old fixed look; never under 20 minutes.
    /// </summary>
    public TimeSpan NextLook(TimeSpan longest)
    {
        var shortest = TimeSpan.FromMinutes(20);
        if (Locked == true) return longest;
        if (Full == true || CollectAvailable == true) return shortest;
        if (Mined is not { } m || Max is not { } x || x <= 0) return longest;
        var left = Math.Clamp((x - m) / (double)x, 0, 1);
        var wait = TimeSpan.FromTicks((long)(longest.Ticks * left));
        return wait < shortest ? shortest : wait > longest ? longest : wait;
    }

    public string Describe() =>
        Locked == true ? "locked"
        : $"{(Mined is { } m ? m.ToString("N0") : "?")} of {(Max is { } x ? x.ToString("N0") : "?")} gems mined{(Full == true ? ", full" : "")}, collect {(CollectAvailable is { } c ? (c ? "available" : "not available") : "not read")}";
}

/// <summary>What one visit to the Mine did. <see cref="Read"/>: the Mine's state was read from the game (else the old fixed spot was tapped or nothing was).</summary>
public sealed record GemMineOutcome(string Text, int Gems, bool Read, bool Tapped, GemMineState? Before = null)
{
    public static GemMineOutcome NotSupported => new("not supported", 0, false, false);

    /// <summary>The visit collected: the gem count rose.</summary>
    public bool Collected => Gems > 0;
}
