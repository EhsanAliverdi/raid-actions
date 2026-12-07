using RaidExtractor.Autoplay;
namespace RaidActions.Autoplay;

/// <summary>
/// The real Faction Wars results per crypt and stage (Ehsan 2026-12-08: "faction war doing by winrate is fine"): the wins and defeats of the last
/// <see cref="Days"/> days, read from the "battle" events ("Victory vs Shadowkin stage 11 (x1), ..."). The farm stage is the highest beaten stage whose
/// real win rate holds (<see cref="Holds"/>); a stage lost again and again (Shadowkin 11: 7 defeats, Orcs 9: 6, Banner Lords 14: 6 by 8 Dec) is left
/// for the next one down. A stage with too few fights to judge counts as holding (the simulation gates the push to a new stage).
/// </summary>
public sealed class CryptRecord
{
    /// <summary>How far back the results count: teams and gear change, an old defeat says little.</summary>
    public const int Days = 14;

    /// <summary>Fights at a stage before its win rate is judged.</summary>
    public const int MinFights = 3;

    /// <summary>The real win rate a farm stage needs (a defeat costs the keys and gives nothing).</summary>
    public const double MinWinRate = 0.75;

    private readonly Dictionary<(string Crypt, int Stage), (int Wins, int Losses)> _record = [];

    private static readonly System.Text.RegularExpressions.Regex Battle = new(@"^(Victory|Defeat) vs (.+?) stage (\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Adds every Faction Wars battle event (any day: the caller passes the last <see cref="Days"/> days).</summary>
    public void Load(IEnumerable<AutoplayEvent> events)
    {
        foreach (var e in events)
            if (e.Area == FactionWarsActivity.AreaId && e.Kind == "battle") Add(e.Text);
    }

    /// <summary>One battle event's text; ignored when it is not a result.</summary>
    public void Add(string text)
    {
        if (Battle.Match(text) is not { Success: true } m) return;
        var key = (m.Groups[2].Value, int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture));
        var (w, l) = _record.GetValueOrDefault(key);
        _record[key] = m.Groups[1].Value == "Victory" ? (w + 1, l) : (w, l + 1);
    }

    public (int Wins, int Losses) Of(string crypt, int stage) => _record.GetValueOrDefault((crypt, stage));

    /// <summary>Whether a stage's real results hold: not two defeats without a win, and too few fights to judge or a win rate of at least <see cref="MinWinRate"/>.</summary>
    public bool Holds(string crypt, int stage)
    {
        var (w, l) = Of(crypt, stage);
        if (w == 0 && l >= 2) return false;   // never won after two tries
        return w + l < MinFights || (double)w / (w + l) >= MinWinRate;
    }

    /// <summary>A stage tried and never won: at least two defeats and no victory (no push there, whatever the simulation says).</summary>
    public bool NeverWon(string crypt, int stage) => Of(crypt, stage) is { Wins: 0, Losses: >= 2 };

    /// <summary>The farm stage: <paramref name="stage"/>, or the highest one below it whose real results hold (stage 1 at the lowest).</summary>
    public int FarmStage(string crypt, int stage)
    {
        var s = Math.Max(1, stage);
        while (s > 1 && !Holds(crypt, s)) s--;
        return s;
    }

    /// <summary>For the log: "7 won, 2 lost" at a stage.</summary>
    public string Text(string crypt, int stage) => Of(crypt, stage) is var (w, l) ? $"{w} won, {l} lost in {Days} days" : "";
}
