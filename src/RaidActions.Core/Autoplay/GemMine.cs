namespace RaidActions.Autoplay;

/// <summary>
/// The gem Mine as the game's village shows it (bot round 29, <c>GemMineBuildingContext</c>: <c>_locked</c>, <c>_isFull</c>, <c>_collectAvailable</c>, <c>_minedGems</c>,
/// <c>_maxMinedGems</c>). Null in a field: that property was not read.
/// </summary>
public sealed record GemMineState(bool? Locked, bool? Full, bool? CollectAvailable, int? Mined, int? Max)
{
    /// <summary>Gems wait: the game's own collect flag, or (flag not read) a mined count above zero. A locked mine has none.</summary>
    public bool Waiting => Locked != true && (CollectAvailable ?? (Mined ?? 0) > 0);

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
