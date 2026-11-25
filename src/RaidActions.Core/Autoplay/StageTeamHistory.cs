using System.Text.RegularExpressions;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>One fought stage read back from an energy "battle" event: the stage key, the team fielded and the result.</summary>
public sealed record StageBattle(DateTime Utc, string Key, List<int> Team, bool Won);

/// <summary>
/// Seeds a missing <see cref="StageTeamMemory"/> entry from the account's event history (bot round 14: the game's own team swap was fielded on a first visit
/// to Dragon's Lair Hard 6 while another team had won 9 in 9 there). The battle text is built by <c>EnergyPlanner.Describe</c> plus the tag
/// " [team 1,2,3]" (<c>BattleOutcome.TeamTag</c>); it is inverted through <see cref="EnergyPlaces"/> (place name, difficulty, "stage N" or "chapter-N").
/// </summary>
public static partial class StageTeamHistory
{
    [GeneratedRegex(@"^(?<res>Victory|Defeat) (?<where>.+?) (?<diff>Normal|Hard|Brutal|Nightmare) (?:stage (?<n>\d+)|(?<ch>\d+)-(?<cn>\d+))(?: \(Super Raid\))?: .*?\[team (?<team>\d+(?:,\d+)*)\]")]
    private static partial Regex BattleText();

    /// <summary>The stage and team of a battle event text; null for any other text (Doom Tower, arenas, food rows are not stages with a memory).</summary>
    public static StageBattle? Parse(DateTime utc, string text)
    {
        var m = BattleText().Match(text);
        if (!m.Success) return null;
        var place = m.Groups["where"].Value;
        string? region;
        int number;
        if (m.Groups["ch"].Success)
        {
            region = "Region" + m.Groups["ch"].Value;
            number = int.Parse(m.Groups["cn"].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (EnergyPlaces.Find("Story", region) is not { } story || story.Name != place) return null;
        }
        else
        {
            region = EnergyPlaces.All.FirstOrDefault(p => p.Area == "Dungeon" && p.Name == place && EnergyPlaces.Group(p.Region) is null)?.Region;
            if (region is null) return null;
            number = int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        var team = m.Groups["team"].Value.Split(',').Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return new StageBattle(utc, StageTeamMemory.KeyOf(region, m.Groups["diff"].Value, number), team, m.Groups["res"].Value == "Victory");
    }

    /// <summary>The stage battles of every events-*.jsonl in the account's autoplay folder, in time order.</summary>
    public static List<StageBattle> Read(string accountOutputDir)
    {
        var folder = Path.Combine(accountOutputDir, AutoplaySettings.Folder);
        var all = new List<StageBattle>();
        if (!Directory.Exists(folder)) return all;
        foreach (var file in Directory.EnumerateFiles(folder, "events-*.jsonl"))
        {
            try
            {
                foreach (var line in File.ReadLines(file))
                {
                    if (!line.Contains("[team ", StringComparison.Ordinal)) continue;
                    try
                    {
                        var ev = System.Text.Json.JsonSerializer.Deserialize<AutoplayEvent>(line, AutoplayJson.Options);
                        if (ev is { Kind: "battle", Area: "energy" } && Parse(ev.Utc, ev.Text) is { } b) all.Add(b);
                    }
                    catch (System.Text.Json.JsonException) { }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return [.. all.OrderBy(b => b.Utc)];
    }

    /// <summary>
    /// The entry for <paramref name="key"/> from <paramref name="battles"/> (replayed in time order through <see cref="StageTeamMemory.Record"/>), or null when
    /// there is no usable history. The team with the best record (at least 2 wins, more wins than losses; most wins, then best rate, then latest win) becomes
    /// Current and LastWon when all its champions are <paramref name="available"/>; otherwise the replay's own entry stands if its Current is all available.
    /// </summary>
    public static StageTeamEntry? Seed(string key, IEnumerable<StageBattle> battles, Func<int, bool> available, DateTime utc)
    {
        var mine = battles.Where(b => b.Key == key).OrderBy(b => b.Utc).ToList();
        if (mine.Count == 0) return null;
        StageTeamEntry? replay = null;
        foreach (var b in mine) replay = StageTeamMemory.Record(replay, b.Team, b.Won, b.Utc);
        var records = new List<(List<int> Team, int Wins, int Losses, DateTime LastWin)>();
        foreach (var b in mine)
        {
            var i = records.FindIndex(r => StageTeamMemory.Same(r.Team, b.Team));
            if (i < 0) { records.Add((b.Team, 0, 0, DateTime.MinValue)); i = records.Count - 1; }
            var r = records[i];
            records[i] = b.Won ? r with { Wins = r.Wins + 1, LastWin = b.Utc } : r with { Losses = r.Losses + 1 };
        }
        var best = records.Where(r => r.Wins >= 2 && r.Wins > r.Losses && r.Team.All(available))
            .OrderByDescending(r => r.Wins).ThenByDescending(r => r.Wins / (double)(r.Wins + r.Losses)).ThenByDescending(r => r.LastWin).Cast<(List<int> Team, int Wins, int Losses, DateTime LastWin)?>().FirstOrDefault();
        if (best is { } b0) return new StageTeamEntry(b0.Team, b0.Team, b0.Team, 0, false, false, [], utc, Seeded: true);
        if (replay?.Current is { Count: > 0 } cur && cur.All(available)) return replay with { Seeded = true };
        return null;
    }
}
