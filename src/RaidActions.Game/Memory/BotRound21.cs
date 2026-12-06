namespace RaidActions.Game.Memory;

/// <summary>
/// Bot round 21 (2026-11-25): static data that did not change is not read again. The game data (about 24 MB of JSON: champions.json 13.7 MB, skills.json 10.5 MB)
/// and the champion ratings were parsed from disk on EVERY <c>Account()</c> call of the play code (0.4 to 0.6 s each, measured; 6 to 13 calls a turn, one per
/// opponent in the Classic Arena forecast). They are kept until a file of the folder changes (name, length and write time make the key).
/// </summary>
public sealed class StampCache<T> where T : class
{
    private readonly object _gate = new();
    private (string Key, T Value)? _kept;

    /// <summary>The value for <paramref name="key"/>: the one kept when the key is the same, else <paramref name="load"/> (then kept). <paramref name="hit"/>: it was kept.</summary>
    public T Get(string key, Func<T> load, out bool hit)
    {
        lock (_gate)
        {
            if (_kept is { } k && k.Key == key) { hit = true; return k.Value; }
            var value = load();
            _kept = (key, value);
            hit = false;
            return value;
        }
    }

    /// <summary>Forgets the kept value.</summary>
    public void Clear() { lock (_gate) { _kept = null; } }

    /// <summary>A key from the files' names, lengths and write times (a missing file or folder gives its own key).</summary>
    public static string StampOf(IEnumerable<string> files)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var i = new FileInfo(f);
                sb.Append(f).Append('|').Append(i.Exists ? i.Length : -1).Append('|').Append(i.Exists ? i.LastWriteTimeUtc.Ticks : 0).Append(';');
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { sb.Append(f).Append("|?;"); }
        }
        return sb.ToString();
    }

    /// <summary>The stamp of every top-level file of a folder (none when the folder is missing).</summary>
    public static string StampOfFolder(string dir)
    {
        try { return Directory.Exists(dir) ? StampOf(Directory.EnumerateFiles(dir)) : "missing:" + dir; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "?:" + dir; }
    }
}

/// <summary>The kept game data and ratings of the play code (one copy for the process).</summary>
public static class StaticData
{
    private static readonly StampCache<RaidExtractor.GameDataLookup> GameDataKept = new();
    private static readonly StampCache<RaidExtractor.Battle.ChampionRatings> RatingsKept = new();

    public static RaidExtractor.GameDataLookup GameData(string extractorOutput)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var dir = Path.Combine(RaidExtractor.OutputLayout.Shared(extractorOutput), "gamedata");
        var gd = GameDataKept.Get(StampCache<RaidExtractor.GameDataLookup>.StampOfFolder(dir), () => RaidExtractor.GameDataLookup.Load(extractorOutput), out var hit);
        ClickTiming.Work(hit ? "game data (kept)" : "game data (parsed)", sw.ElapsedMilliseconds);
        return gd;
    }

    public static RaidExtractor.Battle.ChampionRatings Ratings(string extractorRoot)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = RatingsKept.Get(StampCache<RaidExtractor.Battle.ChampionRatings>.StampOf([RaidExtractor.Battle.ChampionRatings.PathFor(extractorRoot)]),
            () => RaidExtractor.Battle.ChampionRatings.Load(extractorRoot), out var hit);
        ClickTiming.Work(hit ? "ratings (kept)" : "ratings (parsed)", sw.ElapsedMilliseconds);
        return r;
    }
}

/// <summary>When a "stable" account read (champions and gear, no resources) may be handed out again although input was sent since it was made (bot round 21).</summary>
public static class StableRead
{
    /// <summary>How old such a read may be.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(20);

    /// <param name="now">The time of the request.</param>
    /// <param name="doneUtc">When the kept read was done.</param>
    /// <param name="maxAge">The caller's limit.</param>
    /// <param name="invalidatedUtc">When a gear flow last changed the account (a read done before it is stale).</param>
    public static bool Usable(DateTime now, DateTime doneUtc, TimeSpan maxAge, DateTime invalidatedUtc) =>
        now >= doneUtc && now - doneUtc < maxAge && doneUtc > invalidatedUtc;
}

public static class StableReadKinds
{
    /// <summary>Clicks that change the champions (rank, level, masteries, summons, the Pit): a "stable" read made before them is stale.</summary>
    public static readonly IReadOnlySet<string> ChangeChampions = new HashSet<string>
    {
        "fastrankup-go", "portal-summon1", "tavern-levelup", "tavern-rankup-go", "pit-levelup", "pit-confirm", "pit-hero", "mastery-learn", "mastery-buy", "mastery-unlock", "mastery-getmax",
        "ascend-go", "brew-upgrade", "brew-hero", "market-get",
    };

    public static bool Changes(string kind) => ChangeChampions.Contains(kind);
}
