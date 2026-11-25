using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// What the bot knows of the team at one dungeon or campaign stage (bot round 4, Ehsan 2026-11-25: "the game changed our Dragon team for BlackLord Hard to
/// something that was losing every time; I returned it to what it was and it is winning Hard 6 again").
/// </summary>
/// <param name="Current">The team to field at this stage now.</param>
/// <param name="LastWon">The team that last won here.</param>
/// <param name="Fielded">The team the bot last fielded here (what the team screen showed at Start).</param>
/// <param name="Losses">Losses in a row with <paramref name="Current"/>.</param>
/// <param name="Trial">Current is a team the simulator forecast to win after losses, not yet won with.</param>
/// <param name="Hand">Current was set by hand in the game.</param>
/// <param name="Lost">Teams lost with since the last win here.</param>
/// <param name="Seeded">Built from the account's battle history (<see cref="StageTeamHistory"/>) before the bot played here; the team on the screen at the first visit is not taken for the player's.</param>
public sealed record StageTeamEntry(List<int>? Current, List<int>? LastWon, List<int>? Fielded, int Losses, bool Trial, bool Hand, List<List<int>> Lost, DateTime Utc, bool Seeded = false);

/// <summary>What to field: <paramref name="Team"/> null means "no memory here: the default pick"; <paramref name="Entry"/> is to be saved.</summary>
public sealed record StageTeamDecision(List<int>? Team, string Why, StageTeamEntry? Entry);

/// <summary>
/// The rules, pure. The team that last won a stage stays for it. A team on the screen that the bot did not put there (not what it fielded here, nor at
/// another stage of the same dungeon and difficulty, where the game may carry it over) was set by the player: it stands and becomes the stage's team. Another
/// team is tried only after <see cref="LossesBeforeChange"/> losses in a row with the current one (one loss for a team on trial), and only a team the
/// simulator forecasts to win; with none, the current team stays.
/// </summary>
public static class StageTeamMemory
{
    public const int LossesBeforeChange = 2;

    public static bool Same(IEnumerable<int>? a, IEnumerable<int>? b) => a is not null && b is not null && a.ToHashSet().SetEquals(b);

    public static string KeyOf(string region, string difficulty, int number) => $"{region}|{difficulty}|{number}";

    /// <summary>The stages of the same dungeon and difficulty (the keys sharing this key's prefix, not this one): the game may show their team here.</summary>
    public static List<List<int>> RegionFielded(IReadOnlyDictionary<string, StageTeamEntry> book, string key) =>
        [.. book.Where(kv => kv.Key != key && kv.Value.Fielded is { Count: > 0 } && kv.Key[..(kv.Key.LastIndexOf('|') + 1)] == key[..(key.LastIndexOf('|') + 1)]).Select(kv => kv.Value.Fielded!)];

    /// <param name="shown">The team the screen shows now.</param>
    /// <param name="slots">The team's slots; a screen with fewer champions is no player's choice.</param>
    /// <param name="elsewhere">Teams the bot fielded at other stages of this dungeon and difficulty.</param>
    /// <param name="alternative">Asked with the teams to leave out; the simulator's team forecast to win, or null. Called only after enough losses.</param>
    public static StageTeamDecision Decide(StageTeamEntry? e, IReadOnlyList<int> shown, int slots, IReadOnlyCollection<List<int>> elsewhere,
        Func<IReadOnlyList<List<int>>, List<int>?> alternative, DateTime utc)
    {
        var full = shown.Count > 0 && shown.Count >= Math.Max(1, slots);
        // An entry seeded from the battle history: the bot never put a team on this screen, so the game's own swap is not "set by hand"; the history's best team is fielded.
        if (e is { Seeded: true, Current: { Count: > 0 } seededTeam })
        {
            var used = e with { Seeded = false };
            if (full && !Same(shown, seededTeam))
                return new StageTeamDecision(seededTeam, "the team with the best record in the account's battle history here (the screen's team is not known to be the player's)", used);
            e = used;
        }
        var botMade = (e?.Fielded is { } f && Same(shown, f)) || Same(shown, e?.Current) || elsewhere.Any(t => Same(shown, t));
        // A team the bot did not put there: the player's.
        if (full && !botMade)
        {
            var mine = shown.ToList();
            return new StageTeamDecision(mine, e is null ? "the team on the screen stands (the bot has not played here)" : "the team on the screen was set by hand: it stands and is this stage's team",
                // On a first visit not a winner: nothing is known of it (2026-11-25 live: the game's own swap at Dragon Hard 6, 1 win in 3, was stored as the stage's
                // winner on the bot's first visit and fielded again after it lost).
                new StageTeamEntry(mine, e is null ? null : mine, e?.Fielded, 0, false, true, [], utc));
        }
        var current = e?.Current ?? e?.Fielded;
        if (e is null || current is null) return new StageTeamDecision(null, "no team remembered for this stage: the default pick", e);
        var limit = e.Trial ? 1 : LossesBeforeChange;
        if (e.Losses < limit)
            return new StageTeamDecision(current, e.Trial ? "a team on trial stays until it loses" : e.LastWon is not null && Same(current, e.LastWon) ? "the team that last won here" : $"the stage's team ({e.Losses} loss(es) so far)", e);
        var skip = new List<List<int>>(e.Lost) { current };
        if (alternative(skip) is { Count: > 0 } alt && !Same(alt, current))
            return new StageTeamDecision(alt, $"{e.Losses} loss(es) in a row with the current team: another, forecast to win, on trial",
                e with { Current = alt, Trial = true, Hand = false, Losses = 0, Utc = utc });
        if (e.Trial && e.LastWon is { } won)
            return new StageTeamDecision(won, "the team on trial lost and no other forecasts a win: back to the team that last won here", e with { Current = won, Trial = false, Losses = 0, Utc = utc });
        return new StageTeamDecision(current, $"{e.Losses} loss(es) in a row but no other team forecasts a win: the current team stays", e);
    }

    /// <summary>A battle's result at the stage with the team fielded.</summary>
    public static StageTeamEntry Record(StageTeamEntry? e, IReadOnlyList<int> team, bool won, DateTime utc)
    {
        var t = team.ToList();
        if (won) return new StageTeamEntry(t, t, t, 0, false, e?.Hand == true && Same(e.Current, t), [], utc);
        var lost = e?.Lost.ToList() ?? [];
        if (!lost.Any(x => Same(x, t))) lost.Add(t);
        var sameAsCurrent = Same(e?.Current, t);
        return new StageTeamEntry(sameAsCurrent ? e!.Current : t, e?.LastWon, t, sameAsCurrent ? e!.Losses + 1 : 1, sameAsCurrent && e!.Trial, e?.Hand == true && sameAsCurrent, lost, utc);
    }

    public static string PathIn(string accountOutputDir) => Path.Combine(accountOutputDir, AutoplaySettings.Folder, "stage-teams.json");

    public static Dictionary<string, StageTeamEntry> Load(string accountOutputDir)
    {
        try { return File.Exists(PathIn(accountOutputDir)) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, StageTeamEntry>>(File.ReadAllText(PathIn(accountOutputDir)), AutoplayJson.Options) ?? [] : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return []; }
    }

    public static void Save(string accountOutputDir, IReadOnlyDictionary<string, StageTeamEntry> book) => AutoplayJson.WriteAtomic(PathIn(accountOutputDir), book);
}
