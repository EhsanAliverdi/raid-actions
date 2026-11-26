using RaidExtractor;
using RaidExtractor.Battle;

namespace RaidActions.Autoplay;

/// <summary>What a champion brings to a Doom Tower plain floor, in the owner's order (26 Nov: "build a team around control, survivability, and at the end damage"; "control is a very important part").</summary>
public sealed record TowerProfile(int Id, string Name, double Power, double Control, int Sustain, int Damage, IReadOnlyList<string> ControlLines, int AoeControl = 0)
{
    /// <summary>The roles in words for the log.</summary>
    public string Words => $"control {Control:0.#} ({AoeControl} AoE stun/fear family skill(s)), sustain {Sustain}, damage {Damage}";
}

/// <summary>A team of the plain-floor search with its forecast.</summary>
public sealed record TowerCandidate(IReadOnlyList<int> Ids, double Rate, string Source);

/// <summary>
/// Doom Tower plain floors (bot round 36): teams built around control first, then survivability, damage last. Roles come from the skill data
/// (<see cref="RoleCatalogue"/>: effects, targets, cooldowns). Pure: candidate pools, seed teams, the tie order and the start gate.
/// </summary>
public static class DoomTowerRoles
{
    /// <summary>Role keys that count as control (stun, freeze, sleep, fear, provoke, turn meter down, block active skills).</summary>
    public static readonly IReadOnlySet<string> ControlRoles = new HashSet<string> { "crowdControl", "reduceTurnMeter", "blockSkills" };

    /// <summary>Role keys that keep the team alive (heal, revive, shield, protect, block damage, cleanse, DEF).</summary>
    public static readonly IReadOnlySet<string> SustainRoles = new HashSet<string> { "healer", "reviver", "unkillable", "blockDamage", "allyProtect", "shield", "increaseDef", "cleanser", "blockDebuffs", "strengthen" };

    /// <summary>Role keys that are damage.</summary>
    public static readonly IReadOnlySet<string> DamageRoles = new HashSet<string> { "aoeDamage", "poison", "hpBurn", "maxHpDamage", "increaseAtk", "decreaseDef", "weaken" };

    /// <summary>Forecasts closer than this count as equal: the owner's order (control, sustain, damage) decides.</summary>
    public const double TieMargin = 0.03;

    /// <summary>The control champions wanted in a team where the account has them (the owner: at least two, one at the least).</summary>
    public const int WantedControl = 2;

    /// <summary>The effect lands on all enemies (the owner's AoE control).</summary>
    public static bool IsAoe(RoleEvidence e) => e.Target == "AllEnemies" || e.Text.Contains("all enemies", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// One control skill's weight (owner, 26 Nov: "AOE, stun, AOE fear"; single-target control counts less): AoE stun / fear family (freeze, sleep, provoke) 3, single-target
    /// crowd control 1, turn meter down or Block Active Skills 1 (AoE 1.5); times how often it comes up: cooldown 3 or less (or none) x1.5, up to 5 x1, longer x0.6;
    /// a chance or conditional effect counts half.
    /// </summary>
    public static double ControlWeight(string role, RoleEvidence e)
    {
        var aoe = IsAoe(e);
        var baseWeight = role == "crowdControl" ? (aoe ? 3.0 : 1.0) : (aoe ? 1.5 : 1.0);
        var often = e.Cooldown is null or <= 3 ? 1.5 : e.Cooldown <= 5 ? 1.0 : 0.6;
        return baseWeight * often * (e.Reliable ? 1.0 : 0.5);
    }

    public static TowerProfile Profile(ChampionOut c, RoleCatalogue roles)
    {
        var entry = roles.For(c.BaseTypeId);
        if (entry is null) return new TowerProfile(c.Id, c.Name ?? $"#{c.Id}", c.Power ?? 0, 0, 0, 0, []);
        var ev = entry.Derived.Where(m => ControlRoles.Contains(m.Role) && entry.Has(m.Role)).SelectMany(m => m.Evidence.Select(e => (m.Role, E: e))).ToList();
        var score = ev.Sum(x => ControlWeight(x.Role, x.E));
        var aoe = ev.Count(x => x.Role == "crowdControl" && IsAoe(x.E) && !x.E.Conditional);
        return new TowerProfile(c.Id, c.Name ?? entry.Name, c.Power ?? 0, score, entry.Roles.Count(SustainRoles.Contains), entry.Roles.Count(DamageRoles.Contains),
            [.. ev.Select(x => x.E.Line).Distinct()], aoe);
    }

    public static List<TowerProfile> Profiles(IEnumerable<ChampionOut> champions, RoleCatalogue roles, int minLevel = 40)
        => [.. champions.Where(c => c.Level >= minLevel && !c.InVault).Select(c => Profile(c, roles))];

    /// <summary>The search's pool: the best controllers first, then sustain, then the strongest of the rest (so a team can always hold control and sustain).</summary>
    public static List<int> Pool(IReadOnlyList<TowerProfile> all, int control = 8, int sustain = 6, int rest = 4)
    {
        var ids = new List<int>();
        ids.AddRange(all.Where(p => p.Control > 0).OrderByDescending(p => p.Control).ThenByDescending(p => p.Power).Take(control).Select(p => p.Id));
        ids.AddRange(all.Where(p => p.Sustain > 0 && !ids.Contains(p.Id)).OrderByDescending(p => p.Sustain).ThenByDescending(p => p.Power).Take(sustain).Select(p => p.Id));
        ids.AddRange(all.Where(p => !ids.Contains(p.Id)).OrderByDescending(p => p.Power).Take(rest).Select(p => p.Id));
        return ids;
    }

    /// <summary>
    /// Seed teams built from the roles: two controllers (one when the account has one), a sustain champion, then the strongest left; the best controller
    /// pairs and two sustain choices, at most <paramref name="max"/> distinct teams.
    /// </summary>
    public static List<List<int>> Seeds(IReadOnlyList<TowerProfile> all, int size = 5, int max = 6)
    {
        var control = all.Where(p => p.Control > 0).OrderByDescending(p => p.Control).ThenByDescending(p => p.Power).Take(5).ToList();
        var sustain = all.Where(p => p.Sustain > 0).OrderByDescending(p => p.Sustain).ThenByDescending(p => p.Power).ToList();
        var byPower = all.OrderByDescending(p => p.Power).ToList();
        var pairs = new List<List<TowerProfile>>();
        if (control.Count >= WantedControl)
            for (var i = 0; i < control.Count; i++)
                for (var j = i + 1; j < control.Count; j++) pairs.Add([control[i], control[j]]);
        else if (control.Count == 1) pairs.Add([control[0]]);
        else pairs.Add([]);
        var seeds = new List<List<int>>();
        foreach (var pair in pairs.OrderByDescending(p => p.Sum(x => x.Control * 1_000_000 + x.Power)).Take(3))
            foreach (var heal in sustain.Where(s => !pair.Contains(s)).Take(2).DefaultIfEmpty())
            {
                var team = pair.Select(p => p.Id).ToList();
                if (heal is not null) team.Add(heal.Id);
                foreach (var p in byPower) if (team.Count < size && !team.Contains(p.Id)) team.Add(p.Id);
                if (team.Count > 0 && !seeds.Any(s => s.Order().SequenceEqual(team.Order()))) seeds.Add(team);
                if (seeds.Count >= max) return seeds;
            }
        return seeds;
    }

    /// <summary>Control champions, sustain champions and damage champions in a team.</summary>
    public static (int Control, int Sustain, int Damage, double Score) Count(IEnumerable<int> team, IReadOnlyDictionary<int, TowerProfile> byId)
    {
        var ps = team.Select(i => byId.GetValueOrDefault(i)).OfType<TowerProfile>().ToList();
        return (ps.Count(p => p.Control > 0), ps.Count(p => p.Sustain > 0), ps.Count(p => p.Damage > 0 && p.Control == 0 && p.Sustain == 0), ps.Sum(p => p.Control));
    }

    /// <summary>
    /// The best candidate: the highest forecast; forecasts within <see cref="TieMargin"/> of it are a tie and at least two control champions, then the higher control score (AoE stun / fear weighed most, how often they come up), then more sustain, then less
    /// pure damage, then the higher forecast.
    /// </summary>
    public static TowerCandidate? Choose(IReadOnlyList<TowerCandidate> candidates, IReadOnlyDictionary<int, TowerProfile> byId)
    {
        if (candidates.Count == 0) return null;
        var top = candidates.Max(c => c.Rate);
        return candidates.Where(c => c.Rate >= top - TieMargin).Select(c => (C: c, N: Count(c.Ids, byId)))
            .OrderByDescending(x => Math.Min(x.N.Control, WantedControl)).ThenByDescending(x => x.N.Score).ThenByDescending(x => x.N.Sustain)
            .ThenBy(x => x.N.Damage).ThenByDescending(x => x.C.Rate).First().C;
    }

    /// <summary>The log's words for a chosen team: each champion's roles, then each controller's control skills (what they do, cooldowns).</summary>
    public static IReadOnlyList<string> Describe(IEnumerable<int> team, IReadOnlyDictionary<int, TowerProfile> byId)
    {
        var lines = new List<string>();
        foreach (var id in team)
            if (byId.GetValueOrDefault(id) is { } p)
            {
                lines.Add($"{p.Name}: {p.Words}");
                foreach (var l in p.ControlLines) lines.Add($"  control: {l}");
            }
        var n = Count(team, byId);
        lines.Add($"team roles: {n.Control} control champion(s) (score {n.Score:0.#}), {n.Sustain} sustain, {n.Damage} damage only");
        return lines;
    }

    /// <summary>The floors after the open plain floor to forecast too: the floors up to the next boss (a multiple of 10), at most <paramref name="max"/>, within the tower's 120.</summary>
    public static List<int> FloorsAfter(int floor, int max = 3)
    {
        var after = new List<int>();
        for (var f = floor + 1; f <= 120 && after.Count < max && f % 10 != 0; f++) after.Add(f);
        return after;
    }

    /// <summary>Text of an outcome that says the forecast was too low: the engine rests the climb until the reset (a day), with the reason.</summary>
    public const string NotWinText = "needs over 50%: auto-climb not started";

    /// <summary>The start gate for the open plain floor: a win over 50% (<see cref="PushGate.Threshold"/>), else the reason to hold the day.</summary>
    public static (bool Start, string Why) Gate(int floor, double rate, IReadOnlyList<(int Floor, double Rate)> after, string team)
    {
        var later = after.Count == 0 ? "" : "; next floors " + string.Join(", ", after.Select(a => $"{a.Floor} {a.Rate:P0}"));
        return rate > PushGate.Threshold
            ? (true, $"floor {floor}: team {team} wins {rate:P0} in simulation{later}")
            : (false, $"floor {floor}: best team {team} wins {rate:P0} in simulation ({NotWinText}){later}");
    }
}
