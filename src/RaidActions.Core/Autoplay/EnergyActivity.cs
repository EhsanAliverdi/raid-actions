using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.Autoplay;

/// <summary>What the energy places need from the account: resources now, each stage's cost, the beaten stages, the Super Raid multiplier.</summary>
/// <param name="Champions">The roster (food rows: who is food, who is maxed); null: not read.</param>
/// <param name="MysteryShards">Mystery shards owned (food rows open them when food runs out).</param>
public sealed record EnergyAccount(IReadOnlyDictionary<string, double> Resources, IReadOnlyList<StageCostOut> Costs, IReadOnlyList<AreaProgressOut> Progress,
    int SuperRaidMultiplier = 2, IReadOnlyList<ChampionOut>? Champions = null, int? MysteryShards = null);

/// <summary>A gem refill: bought or not (why), its price, what it gave.</summary>
public sealed record RefillResult(bool Bought, int Gems, double Got, string Why);

/// <summary>What Energy asks of the game (the live game: a fresh account read, the dungeon screens, the inbox, the refill window).</summary>
/// <summary>
/// The gear the battles drop (plan/gear-sell.md): after a battle in <paramref name="area"/> (null before one: the mark only moves on) the new pieces are
/// noted when that area is switched on, and sold through the sell command's checks once <see cref="GearSellSettings.Every"/> wait; how many were sold.
/// </summary>
public interface IGearDropGame
{
    Task<int> GearAfterBattleAsync(string? area, GearSellSettings settings, bool dryRun, CancellationToken ct) => Task.FromResult(0);

    /// <summary>The battle just fought was ended as stuck (<see cref="BattleStall"/>, bot round 32): its note, once; null: it ended by itself. The area holds that stage for the day.</summary>
    string? TakeStall() => null;
}

/// <summary>The drops' note and sale from an area's turn (the option off: nothing read).</summary>
public static class GearDropsHook
{
    public static async Task GearAfterAsync(this IGearDropGame game, PlayContext ctx, string areaId, string? area, CancellationToken ct)
    {
        var s = ctx.Settings.Energy.SellGear;
        if (!s.Enabled) return;
        try
        {
            if (await game.GearAfterBattleAsync(area, s, ctx.DryRun, ct) is > 0 and var n) ctx.Event(areaId, "sell", $"sold {n} drop(s)");
        }
        catch (PlayStopException e)
        {
            ctx.Event(areaId, "sell", $"the gear sale stopped: {e.Message}");
        }
    }
}

public interface IEnergyGame : IGearDropGame
{
    Task<EnergyAccount> ReadAccountAsync(CancellationToken ct);

    /// <summary>One run of the stage with the team the game shows there; Super Raid set as the row says. A dry run shows Start only.</summary>
    Task<BattleOutcome> RunStageAsync(EnergyRun run, bool dryRun, CancellationToken ct);

    /// <summary>
    /// Dungeons the dungeon map showed shut today (DungeonRegionItemContext._regionState; bot round 2): Keeps not open on this day, dungeons locked
    /// by level. Read whenever the map is on screen, so one visit learns them all; empty when not known.
    /// </summary>
    IReadOnlySet<string> ClosedOnMap => new HashSet<string>();

    /// <summary>The raid-actions options of this account (bot round 4: <see cref="BotOptions"/>).</summary>
    BotOptions LoadBotOptions() => new();

    /// <summary>
    /// The simulator's forecast for an unbeaten stage with the team the bot will field (the row's, or its pick topped up, geared as the row gears); null: none
    /// possible (the push is not made). Both engines are asked where both can run; the activity decides on the trusted one (<see cref="PushGate"/>).
    /// </summary>
    Task<PushForecast?> ForecastPushAsync(EnergyRun run, CancellationToken ct) => Task.FromResult<PushForecast?>(null);

    /// <summary>Collects this resource from the inbox; what was collected (0: none there).</summary>
    Task<double> CollectInboxAsync(string resource, bool dryRun, CancellationToken ct);

    /// <summary>One refill bought with gems, only at <paramref name="maxGems"/> or less (the price is read first; above it: closed).</summary>
    Task<RefillResult> BuyRefillAsync(string resource, int maxGems, bool dryRun, CancellationToken ct);

    /// <summary>
    /// Food rank-ups (plan/campaign.md) in the game's Fast Rank Up: only champions and food in <paramref name="pool"/> (anything else the
    /// game lists is switched off, or nothing is pressed). How many champions were ranked up (a dry run: 0, the button shown).
    /// </summary>
    Task<int> RankUpFoodAsync(IReadOnlyList<RankUpPlan> rankUps, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct);

    /// <summary>Opens up to <paramref name="count"/> Mystery shards, one at a time (never another shard kind); how many were opened.</summary>
    Task<int> SummonMysteryAsync(int count, bool dryRun, CancellationToken ct);

    /// <summary>
    /// Better gear for a row's own team from the inventory (unequipped pieces only: nobody else loses one); what was done ("nothing better ..." when
    /// nothing changes).
    /// </summary>
    Task<string> GearRowTeamAsync(IReadOnlyList<int> team, string fight, bool dryRun, CancellationToken ct);

    /// <summary>The last run's result screen is still open where this run plays: it can start from there (Replay, Next, the team button), not from the village.</summary>
    bool CanChain(EnergyRun run);

    /// <summary>The 3-star rows' sweeps as saved (stages left behind, misses in a row, a stop), by row id; empty when none is saved.</summary>
    IReadOnlyDictionary<string, ThreeStarState> LoadThreeStars() => new Dictionary<string, ThreeStarState>();

    /// <summary>Champions never eaten (the game warned they fuse another champion; see <see cref="FoodKeptException"/>).</summary>
    IReadOnlySet<int> FoodKept() => new HashSet<int>();

    /// <summary>Saves the 3-star rows' sweeps (kept across a restart and for days: a sweep through a difficulty takes many).</summary>
    void SaveThreeStars(IReadOnlyDictionary<string, ThreeStarState> states) { }

    /// <summary>The lost push stages (<see cref="PushLosses"/>); none by default.</summary>
    Dictionary<string, PushLoss> LoadPushLosses() => [];

    void SavePushLosses(IReadOnlyDictionary<string, PushLoss> losses) { }

    /// <summary>The bot's timed energy fights (read from its event logs; Core BotFight): the stage economics use them for durations. Empty by default.</summary>
    IReadOnlyList<BotFight> TimedFights() => [];

    /// <summary>The content policy a dungeon row is gear-judged by (config/content-policies.json over the defaults); Core's defaults in a test game.</summary>
    ContentPolicy PolicyFor(string region, string difficulty) => OptimizerWiring.Policy(null, "energy", region, difficulty);

    /// <summary>The farm judge's book (<see cref="FarmBook"/>: each farm stage's measured XP and time, the XP per level learnt); empty when none is saved.</summary>
    FarmBook LoadFarm() => new();

    void SaveFarm(FarmBook book) { }
}

/// <summary>
/// Energy (Auto Play, plan/energy.md, Ehsan 2026-10-30): the priority list of places that spend energy. Each turn: a fresh account read,
/// <see cref="EnergyPlanner"/>, then one step (a run, the inbox, a gem refill within the limits); otherwise it waits until the energy
/// clock covers the first waiting row (the other areas play meanwhile). Runs per row are counted per local day and restored from
/// today's events; the cost a run really took is learnt (and used when the export has none).
/// </summary>
public sealed class EnergyActivity(IEnergyGame game) : IActivity
{
    public const string AreaId = "energy";
    public string Id => AreaId;
    public string Name => "Energy";

    private static readonly TimeSpan InboxRecheck = TimeSpan.FromHours(1);
    private static readonly TimeSpan OtherResourceRecheck = TimeSpan.FromMinutes(30);
    /// <summary>Energy's regeneration when the clock has not learnt it yet (1 per 3 minutes).</summary>
    private static readonly TimeSpan EnergyPeriod = TimeSpan.FromMinutes(3);

    private readonly Dictionary<string, int> _runsToday = [];
    private readonly Dictionary<string, double> _learnt = [];
    private readonly HashSet<string> _dryShown = [];
    /// <summary>Dungeons seen closed today (a Keep or Iron Twins fortress not open on this day): "whichever is open" rows skip them.</summary>
    private readonly HashSet<string> _closedToday = [];

    /// <summary>When each row's team last had a gear review (restored from today's "gear" events).</summary>
    private readonly Dictionary<string, DateTime> _gearedAt = [];

    /// <summary>The row has its own team and a gear review every few hours, and the last one is that long ago (or none since the bot started).</summary>
    private bool GearDue(EnergyTarget row, DateTime utc) =>
        row.GearEveryHours is > 0 and var h && row.Team.Count > 0
        && (!_gearedAt.TryGetValue(row.Id, out var at) || utc - at >= TimeSpan.FromHours(h));
    private int _refillsToday, _wins, _losses;
    private const int MaxQuestRowLosses = 2;
    private readonly Dictionary<string, int> _questRowLosses = [];

    /// <summary>
    /// A mission row's wins that did not move its mission (2026-11-03: "Clear Stage 1 or higher of the Arcane Keep" stayed 0/1 after nine wins): what the
    /// mission's text said when each win began, and how many wins left it the same. Two such wins and the row leaves the list for the day.
    /// </summary>
    private readonly Dictionary<string, (string Progress, int Stale)> _missionWins = [];
    private DateOnly? _day;
    private DateTime _inboxAt = DateTime.MinValue;
    private EnergyAccount? _account;
    private DateTime _accountAt;
    private EnergyPlan? _plan;
    /// <summary>A food step that did nothing (or a dry run that showed it): not tried again until then.</summary>
    private DateTime _rankUpBlockedUntil = DateTime.MinValue, _summonBlockedUntil = DateTime.MinValue;

    // The pauses kept for the next bot on the account (2026-11-18: killer8465's full roster stopped the summon "until tomorrow", and the restarted bot
    // tried again 20 minutes later).
    // The quest rows' losses too, for the day (2026-11-19, Smasher8465: Dragon's Lair 13 lost 4 times across rotations, each new turn starting from 0).
    private sealed record Saved(DateTime SummonBlockedUntil, DateTime RankUpBlockedUntil, Dictionary<string, int>? QuestRowLosses = null, DateOnly? LossDay = null, int? SummonFails = null);

    public string? SaveState() => System.Text.Json.JsonSerializer.Serialize(
        new Saved(_summonBlockedUntil, _rankUpBlockedUntil, new(_questRowLosses), _lossDay, _summonFailsToday), AutoplayJson.Options);

    public void LoadState(string json, DateTime utc)
    {
        if (System.Text.Json.JsonSerializer.Deserialize<Saved>(json, AutoplayJson.Options) is not { } s) return;
        (_summonBlockedUntil, _rankUpBlockedUntil) = (s.SummonBlockedUntil, s.RankUpBlockedUntil);
        // A day's pause saved before failures were counted (one failure paused the summon all day): lifted; a new failure pauses it 15 minutes.
        if (s.SummonFails is null && _summonBlockedUntil > utc + TimeSpan.FromMinutes(15)) _summonBlockedUntil = utc;
        if (s.SummonFails is { } f && s.SummonBlockedUntil > utc) { _day = DateOnly.FromDateTime(utc); _summonFailsToday = f; }
        if (s.LossDay == DateOnly.FromDateTime(utc) && s.QuestRowLosses is { } l)
        {
            _lossDay = s.LossDay;
            foreach (var (k, v) in l) _questRowLosses[k] = v;
        }
    }

    private DateOnly? _lossDay;
    private int _rankedUp, _summoned, _sold;
    /// <summary>The 3-star rows' sweeps (<see cref="ThreeStarState"/>), read from the game's store each step.</summary>
    private Dictionary<string, ThreeStarState> _threeStars = [];
    /// <summary>The best-farm rows' book (<see cref="FarmChooser"/>), read once and saved after each measured run; the last choice told per row.</summary>
    private FarmBook? _farm;
    private readonly Dictionary<string, string> _farmTold = [];

    public bool IsEnabled(AutoplaySettings settings) => settings.Energy.Enabled;

    /// <summary>Today's runs, refills and learnt costs from the events (a restarted bot keeps counting).</summary>
    public void Restore(IEnumerable<AutoplayEvent> events, DateOnly localDay)
    {
        _day = localDay;
        foreach (var e in events.Where(e => e.Area == AreaId && DateOnly.FromDateTime(e.Utc) == localDay))
        {
            if (e.Kind == "battle" && System.Text.RegularExpressions.Regex.Match(e.Text, @"\[row (\w+)\]") is { Success: true } m)
            {
                _runsToday[m.Groups[1].Value] = _runsToday.GetValueOrDefault(m.Groups[1].Value) + 1;
                if (e.Text.StartsWith("Victory", StringComparison.Ordinal)) _wins++; else _losses++;
                RestoreSpent(e.Text);
            }
            if (e.Kind == "refill" && e.Text.StartsWith("bought", StringComparison.Ordinal)) _refillsToday++;
            // Dungeons seen closed today ("Iron Twins (Void) Normal stage 5: ...: not open today"): kept across a restart.
            if (e.Kind is "skip" or "dry-run" && (e.Text.Contains("closed today", StringComparison.Ordinal) || e.Text.Contains("not open today", StringComparison.Ordinal))
                && EnergyPlaces.All.FirstOrDefault(p => e.Text.StartsWith(p.Name + " ", StringComparison.Ordinal)) is { } closedPlace)
                _closedToday.Add(closedPlace.Region);
            // Today's food rank-ups and summons ("ranked up 3 food champion(s)", "opened 2 Mystery shard(s)").
            if (e.Kind is "gear" or "gear-error" && System.Text.RegularExpressions.Regex.Match(e.Text, @"^row (\w+):") is { Success: true } g) _gearedAt[g.Groups[1].Value] = e.Utc;
            if (e.Kind == "rankup" && System.Text.RegularExpressions.Regex.Match(e.Text, @"^ranked up (\d+)") is { Success: true } r) _rankedUp += int.Parse(r.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (e.Kind == "summon" && System.Text.RegularExpressions.Regex.Match(e.Text, @"^opened (\d+)") is { Success: true } o) _summoned += int.Parse(o.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (e.Kind == "cost" && System.Text.RegularExpressions.Regex.Match(e.Text, @"^(\S+) costs ([\d.]+)") is { Success: true } c
                && double.TryParse(c.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, out var v))
                _learnt[c.Groups[1].Value] = v;
        }
    }

    /// <summary>A battle event's cost and label ("Victory Dragon's Lair Hard stage 6 (Super Raid): 40 Energy [row abc]. 618 s"): today's energy per row after a restart.</summary>
    internal void RestoreSpent(string text)
    {
        if (System.Text.RegularExpressions.Regex.Match(text, @"^\w+ (.+): ([\d.,]+) (\w+) \[row (\w+)\]") is not { Success: true } m) return;
        if (!double.TryParse(m.Groups[2].Value.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cost)) return;
        AddSpent(m.Groups[4].Value, cost, m.Groups[3].Value);
        _labels[m.Groups[4].Value] = m.Groups[1].Value;
    }

    private void NewDay(PlayContext ctx)
    {
        var today = DateOnly.FromDateTime(ctx.Utc);
        if (_day == today) return;
        _day = today;
        _runsToday.Clear();
        _dryShown.Clear();
        _closedToday.Clear();
        _spentToday.Clear();
        _labels.Clear();
        _todaySaved = "";
        _refillsToday = 0;
        _summonFailsToday = 0;
    }

    private int _summonFailsToday;

    /// <summary>A failed summon pauses it: the first failure of the day for 15 minutes, a second one until tomorrow (13 Dec 12:20, BlackLord: one screen still
    /// loading after the Clan Boss closed paused the day's summon quest at 1/3 until tomorrow).</summary>
    private string PauseSummon(PlayContext ctx)
    {
        _summonFailsToday++;
        if (_summonFailsToday >= 2) { _summonBlockedUntil = ctx.Utc.Date.AddDays(1); return "until tomorrow"; }
        _summonBlockedUntil = ctx.Utc + TimeSpan.FromMinutes(15);
        return "for 15 minutes";
    }

    private EnergyWorld World(PlayContext ctx, EnergyAccount a, bool expected)
    {
        var resources = new Dictionary<string, double>(a.Resources);
        // Between reads the energy clock says how much there is now (regenerated since the read).
        if (expected && ctx.Expected("Energy") is { } e && e > resources.GetValueOrDefault("Energy")) resources["Energy"] = e;
        else if (expected && resources.TryGetValue("Energy", out var read))
            resources["Energy"] = read + Math.Floor((ctx.Utc - _accountAt) / EnergyPeriod);
        // The plan: a dungeon already seen closed on this weekday is closed today too, without a visit (raid-extractor plan/todo-list.md).
        IReadOnlySet<string> closed = _closedToday;
        if (ctx.Settings.Planner.SkipClosedDungeons && ctx.Host.ClosedBySchedule(ctx.Utc) is { Count: > 0 } known)
            closed = _closedToday.Union(known).ToHashSet();
        // The game's own open days (the Iron Twins' fortress of the weekday): the shut ones are never opened, learnt or not (bot round 13).
        closed = closed.Union(DungeonOpenDays.ClosedOn(ctx.Utc)).ToHashSet();
        return new EnergyWorld(resources, a.Costs, a.Progress, _runsToday, _learnt, a.SuperRaidMultiplier, _refillsToday,
            ctx.Utc - _inboxAt < InboxRecheck, a.Champions, a.MysteryShards, closed, _threeStars);
    }

    /// <summary>Mystery shards a quest's summon needs now (0: none asked, no shard to spare, or summons paused).</summary>
    private int QuestSummon(PlayContext ctx)
    {
        var left = ctx.QuestLeft(QuestNeedKind.Summon);
        if (left <= 0 || _account is null || ctx.Utc < _summonBlockedUntil) return 0;
        return Math.Min(left, Math.Max(0, (_account.MysteryShards ?? 0) - ctx.Settings.Energy.Food.KeepMysteryShards));
    }

    /// <summary>
    /// Rows the open quests add before the list (plan/quests.md): a dungeon boss (Dragon's Lair, the highest Normal stage beaten), a
    /// Campaign boss (12-7 Normal); as many runs as the quest has left. Energy quests and Campaign stages are met by the list itself.
    /// </summary>
    private List<EnergyTarget> QuestRows(PlayContext ctx)
    {
        var rows = new List<EnergyTarget>();
        // A quest naming its dungeon and a lowest stage ("Clear Stage 15 or higher of the Phantom Shogun's Grove"): that dungeon, at the
        // highest stage beaten when it counts, else the stage it names; any other dungeon quest: Dragon's Lair's highest Normal stage.
        // Daily and Advanced first, then the progress missions, and all of it before the list (Ehsan 2026-11-02).
        var missions = new HashSet<string>();
        foreach (var n in ctx.QuestNeeds.Where(n => ctx.Settings.Quests.Enabled && n.Kind == QuestNeedKind.DungeonBoss && n.Playable && n.Remaining > 0).OrderBy(n => n.Tab == "Mission"))
        {
            var id = $"quest-dungeon-{n.Region ?? "any"}";
            if (rows.Any(r => r.Id == id)) continue;
            // "On Normal or Hard": Hard when a stage that counts is beaten there.
            var hard = n.Region is { } r1 && n.MinStage is { } least && n.Text.Contains("Hard", StringComparison.OrdinalIgnoreCase)
                ? EnergyPlanner.HighestReliable(new EnergyTarget { Area = "Dungeon", Region = r1, Difficulty = "Hard" }, _account?.Progress ?? []) is { } h && h >= least ? h : (int?)null : null;
            var highest = n.Region is { } r0 ? EnergyPlanner.HighestReliable(new EnergyTarget { Area = "Dungeon", Region = r0, Difficulty = "Normal" }, _account?.Progress ?? []) : null;
            // "Beat a Dungeon Boss" counts on any stage: the cheapest (8 Energy, not 20, and a much shorter run; Ehsan's energy goes to the farm).
            // A quest for artifacts or accessories needs the drops: the highest stage.
            var anyBoss = n.Region is null && n.MinStage is null && n.Text.Contains("Boss", StringComparison.OrdinalIgnoreCase);
            // The player's own dungeon row for it (Ehsan 2026-11-13: "you played Dragon's Lair 25, why? we farm Hard 4"): a Hard stage of that dungeon (or of any
            // dungeon, for an "any dungeon" quest) counts, and it is what the energy is for: that row's place, difficulty and stage.
            // Never a climbing row (2026-11-18, killer8465: the dungeon quest took the Dragon's Lair push row and lost its next stage, 11): a quest replays.
            // A quest for artifacts/accessories counts only where gear drops (2026-11-19, BlackLord65: "Win 3 Artifacts/Accessories from clearing the Dungeons"
            // played Arcane Keep 19 three times, 0/3: the Keeps drop potions, the Minotaur scrolls): only the gear dungeons then.
            var needsGear = SuperRaidRules.OfQuest(n.Text) == SuperRaidRules.Need.Drops;
            static bool GearDungeon(string region) => region is "DragonsLair" or "IceGolemCave" or "FireGolemCave" or "SpiderCave";
            // Gear quests play where the account says (Ehsan 2026-11-20, "Gear quests play in", Dragon's Lair by default): its own enabled row first,
            // else a row built there at the highest stage beaten; only a place with nothing beaten leaves it to the other gear dungeons.
            var gearRegion = needsGear && n.Region is null ? GearRegion(ctx.Settings.Quests.GearDungeon) : null;
            bool Beaten(string reg) => EnergyPlanner.HighestBeaten(new EnergyTarget { Area = "Dungeon", Region = reg, Difficulty = "Normal" }, _account?.Progress ?? []) is not null
                || EnergyPlanner.HighestBeaten(new EnergyTarget { Area = "Dungeon", Region = reg, Difficulty = "Hard" }, _account?.Progress ?? []) is not null;
            EnergyTarget? OwnRow(string? only) => ctx.Settings.Energy.Targets.FirstOrDefault(t => t.Enabled && !t.Progress && t.Area == "Dungeon" && EnergyPlaces.Group(t.Region) is null && t.Stage is not null
                    && (only is null || t.Region == only)
                    && (!needsGear || GearDungeon(t.Region))
                    && (n.Region is null ? t.Difficulty == "Hard" || n.MinStage is null : t.Region == n.Region && (t.Difficulty == "Hard" || n.MinStage is not { } m0 || t.Stage >= m0)));
            var own = gearRegion is not null ? OwnRow(gearRegion) : null;
            string? buildRegion = n.Region;
            if (gearRegion is not null)
            {
                if (own is not null) GearTold(ctx, id, $"gear quest \"{n.Text}\": plays {gearRegion} (the setting), its row {own.Difficulty} {own.Stage}");
                else if (Beaten(gearRegion)) { buildRegion = gearRegion; GearTold(ctx, id, $"gear quest \"{n.Text}\": plays {gearRegion} (the setting), no row there, built at the highest stage beaten"); }
                else
                {
                    var other = new[] { "DragonsLair", "IceGolemCave", "FireGolemCave", "SpiderCave" }.FirstOrDefault(r => r != gearRegion && Beaten(r));
                    own = OwnRow(null);
                    buildRegion = own is null ? other ?? gearRegion : null;
                    GearTold(ctx, id, $"gear quest \"{n.Text}\": nothing beaten in {gearRegion}, plays {own?.Region ?? buildRegion} instead");
                }
            }
            else own = OwnRow(null);
            if (own is not null)
            {
                rows.Add(own with { Id = id, RunsPerDay = null });
                _rowNeed[id] = SuperRaidRules.OfQuest(n.Text);
                if (n.Tab == "Mission") missions.Add(id);
                continue;
            }
            // A quest for a stage the account has not reached is not played (10 Dec 15:24, Eli1990: "Clear Stage 15 or higher of the Phantom Shogun's Grove" with no
            // stage beaten there: the row went to stage 15, its button not there, energy held after 2 errors): a quest row replays, it never climbs.
            var reached = n.Region is { } rr ? Math.Max(EnergyPlanner.HighestBeaten(new EnergyTarget { Area = "Dungeon", Region = rr, Difficulty = "Normal" }, _account?.Progress ?? []) ?? 0,
                EnergyPlanner.HighestBeaten(new EnergyTarget { Area = "Dungeon", Region = rr, Difficulty = "Hard" }, _account?.Progress ?? []) ?? 0) : 0;
            if (n.Region is not null && n.MinStage is { } need && _account is not null && reached < need)
            {
                GearTold(ctx, id, $"quest \"{n.Text}\": not reachable yet (highest beaten {(reached > 0 ? reached.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}, needs {need}): left for a later day");
                continue;
            }
            var best = ctx.Settings.Quests.HighestStage;
            // "Beat a Dungeon Boss" counts on any stage; it used to play stage 1 (cheapest). Bot round 9 (Ehsan 2026-11-25: "why did the bot do Dragon Normal 1 while
            // it can do 12?"): the highest stage the account reliably wins, as every other quest row does; a cheaper stage only when the energy cannot pay for it.
            var stage = n.MinStage is { } min ? best ? hard ?? Math.Max(min, highest ?? min) : min : anyBoss ? AnyBossStage(ctx, buildRegion ?? "DragonsLair") : (int?)null;
            // A lost quest row goes 3 stages down per loss, never below the quest's own minimum (2026-11-18, Smasher8465: Dragon's Lair 13, its highest
            // beaten, lost in a Super Raid and replayed at once: 56 Energy on two losses).
            // A row without a stage of its own ("Win 3 Artifacts from clearing the Dungeons") plays the highest beaten one: its losses step down from there.
            if (_questRowLosses.GetValueOrDefault(id) is > 0 and var lostTimes
                && (stage ?? EnergyPlanner.HighestReliable(new EnergyTarget { Area = "Dungeon", Region = buildRegion ?? "DragonsLair", Difficulty = "Normal" }, _account?.Progress ?? [])) is { } s0)
                stage = Math.Max(n.MinStage ?? 1, s0 - 3 * lostTimes);
            rows.Add(new EnergyTarget { Id = id, Area = "Dungeon", Region = buildRegion ?? "DragonsLair", Difficulty = best && hard is not null ? "Hard" : "Normal", Stage = stage });
            _rowNeed[id] = SuperRaidRules.OfQuest(n.Text);
            if (n.Tab == "Mission") missions.Add(id);
        }
        if (ctx.QuestLeft(QuestNeedKind.CampaignBoss) > 0)
            rows.Insert(rows.Count(r => !missions.Contains(r.Id)), new EnergyTarget { Id = "quest-campaign-boss", Area = "Story", Region = "Region12", Difficulty = "Normal", Stage = 7 });
        foreach (var n in ctx.Settings.Quests.Enabled ? ctx.QuestNeeds.Where(n => n.Kind == QuestNeedKind.CampaignStage && n.Region is not null && n.Remaining > 0) : [])
        {
            var id = $"quest-story-{n.Region}-{n.MinStage}";
            if (rows.All(r => r.Id != id)) rows.Add(new EnergyTarget { Id = id, Area = "Story", Region = n.Region!, Difficulty = QuestPlanner.DifficultyNamed(n.Text), Stage = n.MinStage });
        }
        // A quest row that keeps losing stops taking the energy: the list goes on.
        // Nor one whose dungeon was seen closed today (2026-11-16: Minotaur's Labyrinth with every champion at the day's scrolls, visited each turn).
        var scheduleClosed = ScheduleClosed(ctx);
        _questSkipped.Clear();
        var kept = new List<EnergyTarget>();
        foreach (var r in rows)
        {
            string? why = null;
            var place = EnergyPlaces.Find(r.Area, r.Region)?.Name ?? r.Region;
            if (r.Area == "Dungeon" && (_closedToday.Contains(r.Region) || DungeonOpenDays.IsOpen(r.Region, ctx.Utc.DayOfWeek) == false || scheduleClosed.Contains(r.Region))) why = $"{place} is closed today";
            else if (_questRowLosses.GetValueOrDefault(r.Id) >= MaxQuestRowLosses) why = $"lost {_questRowLosses[r.Id]} times today: left for today";
            else if (_missionWins.GetValueOrDefault(r.Id).Stale >= MaxQuestRowLosses) why = "its mission did not move after the wins: left for today";
            else if (ctx.Held($"{AreaId}:mission:{r.Id}") is { } hm) why = hm.Why;
            // The row's own hold (a start that did nothing, a loss) stands for quest rows too (2026-11-21: retried 7 s after a 20-minute hold).
            else if (ctx.Held(PushKey(r)) is { } hp) why = hp.Why;
            if (why is null) kept.Add(r); else _questSkipped.Add((r.Id, EnergyPlanner.Where(r), why));
        }
        return kept;
    }

    /// <summary>Dungeons the learnt schedule says are shut today (the Keeps: their days are not in the static table); empty when the setting is off.</summary>
    private static IReadOnlySet<string> ScheduleClosed(PlayContext ctx) =>
        ctx.Settings.Planner.SkipClosedDungeons ? ctx.Host.ClosedBySchedule(ctx.Utc) : new HashSet<string>();

    private readonly List<(string Id, string Label, string Why)> _questSkipped = [];
    private readonly Dictionary<string, (double Energy, string Resource)> _spentToday = [];
    private readonly Dictionary<string, string> _labels = [];
    private string? _current;
    private string _todaySaved = "";

    private void AddSpent(string id, double amount, string resource)
    {
        var (e, _) = _spentToday.GetValueOrDefault(id);
        _spentToday[id] = (e + amount, resource);
    }

    /// <summary>
    /// The energy plan of the day, written for the app's "Energy today" page each time it changes (bot round 30). Only a whole plan counts: a food step's partial list is skipped.
    /// </summary>
    private void Publish(PlayContext ctx, EnergyPlan plan, EnergyWorld world)
    {
        if (ctx.DryRun || plan.Step is EnergyStep.RankUp or EnergyStep.Summon) return;
        foreach (var r in plan.Rows) _labels[r.Target.Id] = EnergyPlanner.Where(r.Target);
        var today = EnergyTodayBuilder.Build(new EnergyTodayInput(ctx.Utc, plan.Rows, _current, _runsToday, _spentToday, _labels, _questSkipped, ctx.QuestNeeds, world.ClosedToday ?? new HashSet<string>()));
        var key = System.Text.Json.JsonSerializer.Serialize(today with { UpdatedUtc = default });
        if (key == _todaySaved) return;
        _todaySaved = key;
        try { ctx.Host.SaveEnergyToday(today); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The stage of a "beat any dungeon boss" quest row: the highest reliably beaten Normal stage, or the highest cheaper one the energy now pays for
    /// (<see cref="QuestBossStage"/>); null (the row's own highest) when the account or the costs are not known.
    /// </summary>
    private int? AnyBossStage(PlayContext ctx, string region)
    {
        if (_account is null) return null;
        var row = new EnergyTarget { Area = "Dungeon", Region = region, Difficulty = "Normal" };
        var highest = EnergyPlanner.HighestReliable(row, _account.Progress);
        if (highest is not { } top) return 1;
        var w = World(ctx, _account, expected: true);
        var energy = w.Resources.GetValueOrDefault("Energy");
        return QuestBossStage(top, n =>
        {
            var (resource, cost, known, _) = EnergyPlanner.Cost(row with { SuperRaid = false }, n, w);
            return resource == "Energy" && known ? cost : null;
        }, energy);
    }

    /// <summary>
    /// The highest stage up to <paramref name="highest"/> whose normal run the energy pays for (<paramref name="cost"/> null: not known, taken as payable
    /// so the planner decides); stage 1 when none does.
    /// </summary>
    public static int QuestBossStage(int highest, Func<int, double?> cost, double energy)
    {
        for (var n = highest; n >= 1; n--)
            if (cost(n) is not { } c || c <= energy) return n;
        return 1;
    }

    private readonly Dictionary<string, string> _gearToldBook = [];

    /// <summary>The region a gear quest plays in: the setting when it names a gear dungeon, else Dragon's Lair.</summary>
    internal static string GearRegion(string? setting) => setting is "DragonsLair" or "IceGolemCave" or "FireGolemCave" or "SpiderCave" ? setting : "DragonsLair";

    private void GearTold(PlayContext ctx, string id, string text)
    {
        if (_gearToldBook.GetValueOrDefault(id) == text) return;
        _gearToldBook[id] = text;
        ctx.Event(AreaId, "quest", text);
    }

    /// <summary>The settings the planner sees: quest rows first, rows shown in a dry run left out, a food step that did nothing switched off for a while.</summary>
    private EnergyPlaySettings Effective(PlayContext ctx, EnergyWorld w)
    {
        var s = ctx.Settings.Energy;
        // The overflow burn: its row only, as an unlimited farm (Super Raid by Smart: at the cap it pays), and the same place without food behind it
        // (a food farm out of food would stop the burn).
        if (OverflowWhy(ctx) is not null && OverflowRow(s) is { } burn)
        {
            var farm = burn with { Enabled = true, Progress = false, RunsPerDay = null, ThreeStars = false, StopOnDefeat = false, StopAfterMisses = 0, LossWaitHours = null };
            return s with
            {
                // The copy without food is a surplus row (its id's "-surplus" puts it after the food farm in the planner's order): it plays only when the food
                // farm has no food to level (2026-11-29 12:05: named "-overflow" it ranked as a list row, before the food farm, and Kael farmed alone).
                // Quest rows and own-key rows (Iron Twins) first (Ehsan 2026-12-10: "energy consumption should be smart": a burn of the food farm down to 40%
                // of the cap left too little for 6 Iron Twins keys, 18 energy a run, or for an energy quest); the burn takes what they leave.
                // Not with "all energy to food" (10 Dec 15:24, Eli1990: the burn took a quest row to Phantom Shogun's Grove stage 15, a stage it cannot play): that
                // account's energy stays on its food farm (and its own-key rows), as in the normal order.
                Targets = [.. (ctx.Settings.Rules.AllEnergyToFood ? [] : QuestRows(ctx)).Where(t => !_dryShown.Contains(t.Id)).Select(t => Smart(ctx, t, w)),
                    .. EnergyGroups.Playable(s).Where(t => t.Enabled && EnergyPlanOrder.OwnKeys(t) && !_dryShown.Contains(t.Id) && ctx.Held(PushKey(t)) is null).Select(t => Smart(ctx, t, w)),
                    Smart(ctx, farm, w), Smart(ctx, farm with { Id = farm.Id + "-overflow-surplus", Food = false }, w)],
                Food = s.Food with { RankUp = s.Food.RankUp && ctx.Utc >= _rankUpBlockedUntil, SummonMystery = s.Food.SummonMystery && ctx.Utc >= _summonBlockedUntil },
            };
        }
        return s with
        {
            Targets = ctx.Settings.Rules.AllEnergyToFood
                ? [.. EnergyGroups.Playable(s).Where(t => !_dryShown.Contains(t.Id) && (t.Region.StartsWith("Region", StringComparison.Ordinal) || t.Region.Contains("IronTwins", StringComparison.Ordinal)))]
                : [.. QuestRows(ctx).Where(t => !_dryShown.Contains(t.Id)).Select(t => Smart(ctx, t, w)),
                    .. EnergyOrder.KeepRowsLast([.. EnergyGroups.Playable(s).Where(t => !_dryShown.Contains(t.Id) && ctx.Held(PushKey(t)) is null)],
                            game.LoadBotOptions().KeepRowsLast, EnergyOrder.QuestNeedsKeep(ctx.Settings.Quests.Enabled ? ctx.QuestNeeds : []))
                        .Select(t => Smart(ctx, EconomyStage(ctx, BestFarm(ctx, StepDown(ctx, t), w), w), w)),
                    .. SurplusRows(ctx, s.Targets, w)],
            Food = s.Food with
            {
                RankUp = s.Food.RankUp && ctx.Utc >= _rankUpBlockedUntil,
                SummonMystery = s.Food.SummonMystery && ctx.Utc >= _summonBlockedUntil,
            },
        };
    }

    /// <summary>
    /// The row that takes energy nothing else wants (bot round 24): <see cref="SurplusFarmRow"/> for the account's settings and what it has now, as a list of 0 or 1,
    /// and told once. Last in the list, so every row of the player comes first.
    /// </summary>
    private List<EnergyTarget> SurplusRows(PlayContext ctx, IReadOnlyList<EnergyTarget> targets, EnergyWorld w)
    {
        var cap = ctx.LastResources?.EnergyCap ?? 124;
        var wins = ctx.QuestLeft(QuestNeedKind.Campaign) > 0;
        if (SurplusFarmRow(targets, w.Resources.GetValueOrDefault("Energy"), cap, wins) is not { } row || ctx.Held(PushKey(row)) is not null) return [];
        if (_surplusTold != row.Id)
        {
            _surplusTold = row.Id;
            ctx.Event(AreaId, "farm", $"surplus: {row.Id} farms {row.Difficulty} {row.Region} stage {row.Stage} for the energy no row wants ({(wins ? "Campaign wins are asked by a quest; " : "")}energy {w.Resources.GetValueOrDefault("Energy"):0} of {cap:0})");
        }
        return [row];
    }

    private string? _surplusTold;

    /// <summary>
    /// A farm for an account that has none (2026-11-25, killer8465: every row done, Energy 216 to 422 and over its cap of 130 all day, about 400 Energy a day lost,
    /// and the daily quest "Win Campaign Battles 7 times" 0/7: the only Campaign row was a climb of stages all beaten). With no Campaign row that farms (not a climb)
    /// without a runs limit, the account's first Campaign row is played again as a farm: when the Energy is at its cap (it would be lost) or a quest asks for
    /// Campaign wins. A copy of the row's place, stage, team and food setting; no climb, no limit, no 3 stars, no loss wait. Null: nothing to add.
    /// </summary>
    public static EnergyTarget? SurplusFarmRow(IReadOnlyList<EnergyTarget> targets, double energy, double cap, bool campaignWinsAsked)
    {
        if (!campaignWinsAsked && energy < cap) return null;
        var story = targets.Where(t => t.Enabled && t.Area == "Story" && t.Region.StartsWith("Region", StringComparison.Ordinal) && t.Stage is not null).ToList();
        // A food farm does not count as the farm (Ehsan 2026-11-28, 165001576: the only unlimited row was the food farm; out of food it stopped, the turn
        // said "every row is done for today" with 547 of 130 Energy): only a farm without food keeps the surplus row away.
        if (story.Count == 0 || story.Any(t => !t.Progress && t.RunsPerDay is null && !t.ThreeStars && !t.Food)) return null;
        // Never a 3-star sweep as the basis (its stop on a defeat must hold: CampaignActivityTests caught the surplus farm replaying a stopped Hard sweep).
        var basis = story.FirstOrDefault(t => t.Progress && !t.ThreeStars) ?? story.FirstOrDefault(t => !t.ThreeStars);
        if (basis is null) return null;
        return basis with
        {
            Id = basis.Id + "-surplus", Food = false, Progress = false, RunsPerDay = null, ThreeStars = false, ThreeStarsSince = null, StopAfterMisses = 0, StopOnDefeat = false,
            LossWaitHours = null, RetryPowerPercent = null, BestFarm = false, StepDown = null, GearUp = false, PutBack = false, GearEveryHours = null,
        };
    }

    /// <summary>A food farm row stepped down after losses (<see cref="DownKey"/>): the stage it farms instead until the reset.</summary>
    private static EnergyTarget StepDown(PlayContext ctx, EnergyTarget t) =>
        ctx.Held(DownKey(t))?.Why is { } why && System.Text.RegularExpressions.Regex.Match(why, @"^(Region\d+)-(\d+)") is { Success: true } m
            ? t with { Region = m.Groups[1].Value, Stage = int.Parse(m.Groups[2].Value) } : t;

    private static string DownKey(EnergyTarget t) => $"{AreaId}:down:{t.Id}";

    private readonly Dictionary<string, int> _economyTold = [];

    /// <summary>
    /// A dungeon row with no stage of its own farms the stage the stage economics pick (<see cref="OptimizerWiring.ChooseFarmStage"/>: the highest beaten stage at or above the
    /// content policy's farming minimum, with the real record and the bot's timed fights in the table); a stage chosen by the player stays. A new pick is told once per row.
    /// </summary>
    private EnergyTarget EconomyStage(PlayContext ctx, EnergyTarget t, EnergyWorld w)
    {
        if (!OptimizerWiring.ChoosesItsStage(t)) return t;
        OptimizerWiring.FarmStage? pick;
        try { pick = OptimizerWiring.ChooseFarmStage(t, w, game.PolicyFor(t.Region, t.Difficulty), game.TimedFights()); }
        catch (Exception e) when (e is not OperationCanceledException) { return t; }
        if (pick is null) return t;
        if (_economyTold.GetValueOrDefault(t.Id, -1) != pick.Number)
        {
            _economyTold[t.Id] = pick.Number;
            ctx.Event(AreaId, "farm", $"row {t.Id}: stage economics pick {t.Region} {t.Difficulty} stage {pick.Number}: {pick.Why}. Table: {string.Join(" | ", pick.Table)}");
        }
        return t with { Stage = pick.Number };
    }

    /// <summary>A best-farm row (<see cref="EnergyTarget.BestFarm"/>) with the stage the judge picks now; a new pick is told once.</summary>
    private EnergyTarget BestFarm(PlayContext ctx, EnergyTarget t, EnergyWorld w)
    {
        if (!t.BestFarm) return t;
        _farm ??= game.LoadFarm();
        // Energy plentiful (at least the share Super Raid uses, of the cap): time limits the farm; else the energy does.
        var timeBound = w.Resources.GetValueOrDefault("Energy") >= (ctx.LastResources?.EnergyCap ?? 124) * ctx.Settings.Rules.SuperRaidEnergyShare;
        var (row, why) = FarmChooser.Resolve(t, w.Progress, _farm, timeBound);
        if (why is not null)
        {
            var at = FarmChooser.Name((row.Region, row.Difficulty, row.Stage ?? 0));
            if (_farmTold.GetValueOrDefault(t.Id) != at) { _farmTold[t.Id] = at; ctx.Event(AreaId, "farm", $"row {t.Id}: farms {at}: {why}"); }
        }
        return row;
    }

    /// <summary>A best-farm row's run measured: its time, energy and the food's XP (a Super Raid as a normal run's), into the book, saved.</summary>
    private void MeasureFarm(PlayContext ctx, EnergyRun run, BattleResult result, double seconds, double spent, IReadOnlyList<ChampionOut>? before)
    {
        if (!run.Target.BestFarm || result is not (BattleResult.Victory or BattleResult.Defeat) || seconds <= 0) return;
        _farm ??= game.LoadFarm();
        var multiplier = run.Target.SuperRaid ? Math.Max(1, _account?.SuperRaidMultiplier ?? 2) : 1;
        var food = (run.Team ?? []).Where(id => !run.Target.Team.Contains(id)).ToList();
        double? xp = null;
        if (result == BattleResult.Victory && before is not null && _account?.Champions is { } after && food.Count > 0)
        {
            var (got, book) = _farm.Read(food, before, after);
            _farm = book;
            xp = got / multiplier;
        }
        var key = ThreeStarState.Key(run.Region, run.Difficulty, run.Number);
        var stat = (_farm.Stages.GetValueOrDefault(key) ?? new FarmStat()).Add(result == BattleResult.Victory, seconds, (spent > 0 ? spent : run.Cost) / multiplier, xp);
        _farm = _farm with { Stages = new Dictionary<string, FarmStat>(_farm.Stages) { [key] = stat } };
        game.SaveFarm(_farm);
        ctx.Event(AreaId, "farm-stat", $"{FarmChooser.Name((run.Region, run.Difficulty, run.Number))}: {result} in {seconds:0} s, {(xp is { } x ? $"{x:0} XP a food champion" : "food XP not read")}; "
            + $"{stat.Wins}/{stat.Runs} won, {stat.EnergyPerMinute:0.#} energy/min{(stat.XpPerMinute is { } r ? $", {r:0} XP/min" : "")}");
    }

    /// <summary>A climbing row's rest after a defeat (2026-11-03: 12-1 lost with a 35 Kael; the energy goes to the farm row meanwhile).</summary>
    /// <summary>Forecasts per stage and team, for the day (a forecast that failed is kept too: not asked again today).</summary>
    private readonly Dictionary<string, PushForecast?> _pushForecasts = [];
    private DateOnly _pushForecastDay;

    /// <summary>
    /// The simulator gate of a push (Ehsan 2026-11-21: a new stage only when the simulator gives over 50%). True: the stage is not played (a hold is set, the
    /// row's farm stage plays below). No trusted engine for the area, no forecast or a failed one: no push.
    /// </summary>
    private async Task<bool> PushBlockedAsync(PlayContext ctx, IEnergyGame game, EnergyRun run, CancellationToken ct)
    {
        var where = EnergyPlanner.Describe(run);
        var engine = PushGate.EngineFor(run.Target.Area, run.Region, game.LoadBotOptions());
        string why;
        if (engine == PushEngine.None) why = $"no trusted forecast for {run.Target.Area switch { "Story" => "Campaign", _ => EnergyPlaces.All.FirstOrDefault(p => p.Region == run.Region)?.Name ?? run.Region }}: {where} not pushed";
        else
        {
            var today = DateOnly.FromDateTime(ctx.Utc);
            if (_pushForecastDay != today) { _pushForecasts.Clear(); _pushForecastDay = today; }
            var key = $"{run.Target.Id}|{run.Region}|{run.Difficulty}|{run.Number}|{string.Join(",", run.Team ?? run.Target.Team)}";
            if (!_pushForecasts.TryGetValue(key, out var f))
            {
                try { f = await game.ForecastPushAsync(run, ct); }
                catch (Exception e) when (e is not OperationCanceledException) { f = null; ctx.Event(AreaId, "error", $"{where}: forecast failed ({e.Message})"); }
                _pushForecasts[key] = f;
            }
            if (f is null || PushGate.Decisive(engine, f) is not { } rate) why = $"{where}: no forecast ({(engine == PushEngine.Old ? "old" : "new")} engine): not pushed";
            else
            {
                var which = engine == PushEngine.New && f.NewRate is not null ? "new engine" : "old engine";
                var both = $"{which}; old {(f.OldRate is { } o ? $"{o:P0}" : "n/a")}, new {(f.NewRate is { } n ? $"{n:P0}" : "n/a")}";
                if (rate > PushGate.Threshold) { ctx.Event(AreaId, "forecast", $"{where}: forecast {rate:P0} ({both}) over {PushGate.Threshold:P0}: pushed"); return false; }
                why = $"{where}: forecast {rate:P0} ({both}), not over {PushGate.Threshold:P0}: not pushed";
            }
        }
        var wait = run.Target.LossWaitHours is > 0 and var h ? TimeSpan.FromHours(h) : TimeSpan.FromHours(24);
        ctx.Hold(PushKey(run.Target), ctx.Utc + wait, why);
        ctx.Event(AreaId, "hold", why);
        return true;
    }

    private static string PushKey(EnergyTarget t) => $"{AreaId}:push:{t.Id}";

    /// <summary>Wins and losses per stage today (place/region/difficulty/number): a stage won every time is farmed with Super Raid.</summary>
    private readonly Dictionary<string, (int Won, int Lost)> _stageResults = [];
    private readonly Dictionary<string, int> _defeatsInRow = [];

    private static string StageKey(string area, string region, string difficulty, int number) => $"{area}/{region}/{difficulty}/{number}";

    /// <summary>What each quest row counts, for Super Raid (drops or clears); a row not here is the list's own.</summary>
    private readonly Dictionary<string, SuperRaidRules.Need> _rowNeed = [];

    /// <summary>
    /// A dungeon row's Super Raid by <see cref="SuperRaidRules"/> (Ehsan 2026-11-03): quest rows by what they count, the list's dungeon rows as gear farming. Food rows,
    /// the Campaign, keys and the rule switched off keep the row's own box.
    /// </summary>
    private EnergyTarget Smart(PlayContext ctx, EnergyTarget t, EnergyWorld w)
    {
        var r = ctx.Settings.Rules;
        // The row's own choice (Smart / Always / Never on the page); an older row follows the account's rule.
        if (!(t.SmartSuperRaid ?? r.SmartSuperRaid)) return t;
        // Ehsan 2026-11-23: "Super Raid uses twice the energy, gives twice the reward in half the time: when it can be used it must be used", with two
        // exceptions only: a new level (a loss there costs a double run: Ehsan 2026-11-12) and food close to its max level (the double run's XP is lost).
        // Quests that count clears, farm rows at any energy, the Campaign, keys: all Super Raid when it can be paid.
        // A push row (Progress) opens new levels until its goal is beaten; then it farms the goal, which is no longer new.
        if (t.Progress && !(t.Stage is { } goal && EnergyPlanner.HighestBeaten(t, w.Progress) is { } beatenTo && beatenTo >= goal)) return t with { SuperRaid = false };
        if (t.Food) return _account?.Champions is { } champions ? SmartFood(ctx, t, w, champions) : t;
        if ((t.Stage ?? EnergyPlanner.HighestReliable(t, w.Progress)) is not { } number) return t;
        var (resource, cost, known, _) = EnergyPlanner.Cost(t with { SuperRaid = false }, number, w);
        // An energy cost not known (no static data, not learnt yet): the row's own box (a Super Raid the energy cannot pay does not start).
        if (resource == "Energy" && !known) return t;
        return t with { SuperRaid = w.Resources.GetValueOrDefault(resource) >= cost * Math.Max(1, w.SuperRaidMultiplier) };
    }

    /// <summary>A food row: Super Raid by the food the planner puts in the team (<see cref="SuperRaidRules.UseForFood"/>); normal when the cost is not known.</summary>
    private static EnergyTarget SmartFood(PlayContext ctx, EnergyTarget t, EnergyWorld w, IReadOnlyList<ChampionOut> champions)
    {
        if ((t.Stage ?? EnergyPlanner.HighestReliable(t, w.Progress)) is not { } number) return t with { SuperRaid = false };
        var (resource, cost, known, _) = EnergyPlanner.Cost(t with { SuperRaid = false }, number, w);
        if (resource != "Energy" || !known) return t with { SuperRaid = false };
        var picks = FoodPlanner.Plan(t.Team, champions, ctx.Settings.Energy.Food, 4).Food.ToHashSet();
        var food = champions.Where(c => picks.Contains(c.Id)).ToList();
        var cap = ctx.LastResources?.EnergyCap ?? 124;
        var r = ctx.Settings.Rules;
        // Energy at its cap (Ehsan 2026-11-28: "everything Super Raid that helps energy not to build up"): Super Raid whatever the food, as long as it pays.
        // 165001576 farmed 12-3 in single 8-energy runs at 331 of 130 (no food, or food near its max level, made each run a normal one).
        var energy = w.Resources.GetValueOrDefault("Energy");
        if (energy >= cap && energy >= cost * Math.Max(1, w.SuperRaidMultiplier)) return t with { SuperRaid = true };
        // Any energy that pays for it (Ehsan 2026-11-23: no "plenty of energy" share any more); only food near its max level makes it a normal run.
        return t with { SuperRaid = SuperRaidRules.UseForFood(food, w.Resources.GetValueOrDefault("Energy"), cap, cost, w.SuperRaidMultiplier, share: 0) };
    }

    // Before the cap, not at it: a turn elsewhere can last minutes, and energy above the cap stops regenerating (Ehsan 2026-11-01).
    public bool Full(PlayContext ctx) => ctx.LastResources is { } r && (r.Energy >= (r.EnergyCap ?? 124) - ctx.Settings.Rules.EnergyMargin || OverflowsAway(ctx, r));

    /// <summary>
    /// With rotation, energy that would pass the cap before this account's next turn counts as full (2026-11-23, Ehsan: "energy was over loaded in all accounts"):
    /// the energy now, plus what comes until the turn ends, plus what comes while the other accounts play. Each account was left at 70-90 energy and filled
    /// to the cap hours before its next turn; regeneration stops there.
    /// </summary>
    public static bool OverflowsAway(PlayContext ctx, GameResources r)
    {
        if (ctx.Host.BannerTurn() is not { EndsUtc: { } ends } || ctx.Host.AwayAfterTurn() is not { } away) return false;
        var until = (ends > ctx.Utc ? ends - ctx.Utc : TimeSpan.Zero) + away;
        return r.Energy + until / EnergyPeriod > (r.EnergyCap ?? 124);
    }

    /// <summary>
    /// A pile of energy far over the cap (gifts, quest rewards: 2026-11-16, KaelStormVex at 561 and Smasher8465 at 375 while chores and the other areas
    /// took most of each 30-minute turn; Ehsan: "all the energy build up"): energy goes first, and only another urgent area breaks its chain.
    /// </summary>
    // Owner 2026-12-07: limited content first, energy last. A pile no longer takes the pick or breaks other areas' chains; energy gets the time that is left
    // (the overflow burn still picks the row that burns it down once energy plays).
    public bool Urgent(PlayContext ctx) => false;

    private bool _overflow;

    /// <summary>
    /// The overflow burn (<see cref="EnergyOverflowSettings"/>): on from its trigger share of the cap, off once the energy is down to its target share.
    /// Null: not burning. The host keeps the turn going while this says why.
    /// </summary>
    public string? OverflowWhy(PlayContext ctx)
    {
        var o = ctx.Settings.Energy.Overflow;
        if (!ctx.Settings.Energy.Enabled || !o.Enabled || ctx.LastResources is not { } r) { _overflow = false; return null; }
        var cap = r.EnergyCap ?? 124;
        if (r.Energy >= cap * o.TriggerPercent / 100.0) _overflow = true;
        else if (r.Energy <= cap * o.TargetPercent / 100.0) _overflow = false;
        if (!_overflow || OverflowRow(ctx.Settings.Energy) is not { } row) return null;
        return $"energy {r.Energy:0} of {cap:0}: {row.Id} burns it down to {o.TargetPercent}% of the cap";
    }

    /// <summary>The overflow row: the one named, else the first food farm, else the first farm (no climb) of the list.</summary>
    public static EnergyTarget? OverflowRow(EnergyPlaySettings s) =>
        (s.Overflow.RowId is { } id ? s.Targets.FirstOrDefault(t => t.Id == id) : null)
        ?? s.Targets.FirstOrDefault(t => t.Enabled && t.Food && !t.Progress)
        ?? s.Targets.FirstOrDefault(t => t.Enabled && !t.Progress);

    public Decision Decide(PlayContext ctx)
    {
        NewDay(ctx);
        var s = ctx.Settings.Energy;
        if (!EnergyGroups.Playable(s).Any(t => t.Enabled)) return Decision.Off("no place in the list is switched on");
        if (_account is null) return Decision.Now("reading the account");
        if (QuestSummon(ctx) > 0) return Decision.Now("a quest asks for a summon: Mystery shards");
        var expectedWorld = World(ctx, _account, expected: true);
        var plan = EnergyPlanner.Plan(Effective(ctx, expectedWorld), expectedWorld, EnergyPlanOrder.Rank);
        Publish(ctx, plan, expectedWorld);
        _plan = plan;
        switch (plan.Step)
        {
            case EnergyStep.Run or EnergyStep.Inbox or EnergyStep.BuyRefill or EnergyStep.RankUp or EnergyStep.Summon:
                return Decision.Now(plan.Why);
            case EnergyStep.Nothing:
                return Decision.Wait(ctx.Utc.Date.AddDays(1), plan.Why);
            default:
                var have = World(ctx, _account, expected: true).Resources.GetValueOrDefault(plan.Resource!);
                var at = plan.Resource == "Energy"
                    ? ctx.Clocks["Energy"].Out()?.WhenAt(plan.Needed!.Value) ?? ctx.Utc + EnergyPeriod * Math.Max(1, Math.Ceiling(plan.Needed!.Value - have))
                    : ctx.Utc + OtherResourceRecheck;
                if (at <= ctx.Utc) at = ctx.Utc + TimeSpan.FromMinutes(1);
                return Decision.Wait(at, plan.Why);
        }
    }

    /// <summary>
    /// Runs in one turn while each next one starts from the last one's result screen, until an urgent area wants to act or the account's turn is over
    /// (<see cref="PlayContext.ChainBreak"/>; Ehsan 2026-11-06: "you had 87 Energy, each run costs 16, you can do several before going back to base").
    /// Food rank-ups and summons wait for the end of the chain (they need the village). At most this many, as a safety.
    /// </summary>
    public const int MaxChain = 40;

    public async Task<string> RunTurnAsync(PlayContext ctx, CancellationToken ct)
    {
        await game.GearAfterAsync(ctx, AreaId, null, ct); // gear that came from elsewhere since is not this area's drop
        ctx.Report("Energy: chain of runs", _plan?.Why ?? "spending energy", 1, MaxChain, "one run from the village, the next from the result screen");
        var done = await OneStep(ctx, ct);
        // Groundwork (a rank-up, a summon, a gear review) is not the pick's end (2026-12-09 18:06, BlackLord: energy at 253 of 130, the pick ranked up
        // food for 5 min and handed over with no run; energy came back 33 min later): the runs follow in the same pick, after at most 3 such steps.
        for (var prep = 0; prep < 3 && !ctx.DryRun && IsGroundwork(done); prep++)
        {
            // Energy at its cap gets its run before a due area takes the pick (15 Dec 00:20, 165514614: 180 of 130, a rank-up that could not be done,
            // then Hydra "due for 12 min" took the pick with no run; the energy lost its place for the run and stayed capped two turns).
            if (!Full(ctx) && ctx.ChainBreak?.Invoke(Id) is { } why)
            {
                ctx.Event(AreaId, "chain", $"back after {done}: {why}");
                return done;
            }
            var after = await OneStep(ctx, ct);
            if (after.Length == 0) break;
            done = after;
        }
        var runs = 1;
        // A rank-up between runs (food maxed by the run) is groundwork: the chain goes on after it (15 Dec 00:16, 165514614: the chain ended after 1 run and its rank-up).
        while (runs < MaxChain && !ctx.DryRun && (done.StartsWith("Victory", StringComparison.Ordinal) || done.StartsWith("Defeat", StringComparison.Ordinal)
                   || runs > 0 && done.StartsWith("rank-up:", StringComparison.Ordinal)) && _account is { } account)
        {
            var world = World(ctx, account, expected: false);
            var effective = Effective(ctx, world);
            var next = EnergyPlanner.Plan(effective with { Food = effective.Food with { RankUp = false, SummonMystery = false } }, world, EnergyPlanOrder.Rank);
            if (next.Step != EnergyStep.Run || !game.CanChain(next.Run!) || QuestSummon(ctx) > 0) break;
            if (ctx.ChainBreak?.Invoke(Id) is { } why)
            {
                ctx.Event(AreaId, "chain", $"back after {runs} run(s): {why}");
                break;
            }
            ctx.Report("Energy: chain of runs", _plan?.Why ?? "spending energy", runs + 1, MaxChain, "next run from the result screen");
            var more = await OneStep(ctx, ct);
            if (more.Length == 0) break;
            done = more;
            runs++;
        }
        return runs > 1 ? $"{done} ({runs} runs from the result screen)" : done;
    }

    public static bool IsGroundwork(string done) =>
        done.StartsWith("rank-up:", StringComparison.Ordinal) || done.StartsWith("summon:", StringComparison.Ordinal)
        || done.StartsWith("quest summon:", StringComparison.Ordinal) || done.StartsWith("gear review:", StringComparison.Ordinal);

    /// <summary>One food rank-up pass (Fast Rank Up for grades 1 and 2, by hand for 3 and 4); a pass that ranks nothing pauses rank-ups for a while.</summary>
    private async Task<string> RankUpPass(PlayContext ctx, IReadOnlyList<RankUpPlan> rankUps, IReadOnlySet<int> pool, CancellationToken ct)
    {
        await ctx.ThinkAsync(ct);
        int done;
        try { done = await game.RankUpFoodAsync(rankUps, pool, ctx.DryRun, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // A rank-up that cannot be done (a screen not as expected) pauses rank-ups, never the farm or the other areas.
            _rankUpBlockedUntil = ctx.Utc + FoodRankUpRunner.PauseAfterFailure;
            ctx.Event(AreaId, "error", $"food rank-ups paused for {FoodRankUpRunner.PauseAfterFailure.TotalMinutes:0} minutes: {e.Message}");
            await game.ReadAccountAsync(ct);
            return "rank-up: paused";   // groundwork: the turn goes on to its runs (live 10 Dec 06:41, 165181897: a turn of 0 runs)
        }
        _rankedUp += done;
        var due = string.Join(", ", rankUps.Select(r => $"#{r.HeroId} {r.Rank}*"));
        ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "rankup", done > 0
            ? $"ranked up {done} food champion(s) ({due})"
            : $"no rank-up done ({rankUps.Count} due: {due}){(ctx.DryRun ? ": dry run" : "")}");
        if (done == 0) _rankUpBlockedUntil = ctx.Utc + FoodRankUpRunner.PauseAfterFailure;
        _account = await game.ReadAccountAsync(ct);
        _accountAt = ctx.Utc;
        // Nothing ranked is groundwork too (rank-ups are paused now): the turn goes on to its runs. Live 10 Dec 06:41, 165181897: the turn's energy chain at the cap
        // ended with "" after "no rank-up done", 0 runs.
        return done > 0 ? $"rank-up: {done} food" : "rank-up: none done";
    }

    private async Task<string> OneStep(PlayContext ctx, CancellationToken ct)
    {
        NewDay(ctx);
        var s = ctx.Settings.Energy;
        _account = await game.ReadAccountAsync(ct);
        _accountAt = ctx.Utc;
        _threeStars = new Dictionary<string, ThreeStarState>(game.LoadThreeStars());
        // A quest's summon first (Ehsan 2026-10-31: quests first): Mystery shards only, never another kind.
        if (QuestSummon(ctx) is var want and > 0)
        {
            int got;
            try { got = await game.SummonMysteryAsync(want, ctx.DryRun, ct); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ctx.Event(AreaId, "error", $"the quest's summon paused {PauseSummon(ctx)}: {e.Message}");
                return "";
            }
            if (got == 0) _summonBlockedUntil = ctx.Utc + TimeSpan.FromHours(1);
            _summoned += got;
            ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(n => n.Kind == QuestNeedKind.Summon ? n with { Remaining = n.Remaining - got } : n).Where(n => n.Remaining > 0)];
            if (got > 0) ctx.Event(AreaId, "summon", $"opened {got} Mystery shard(s) for a quest");
            _account = await game.ReadAccountAsync(ct);
            _accountAt = ctx.Utc;
            return got > 0 ? $"quest summon: {got}" : "";
        }
        var world = World(ctx, _account, expected: false);
        var plan = EnergyPlanner.Plan(Effective(ctx, world), world, EnergyPlanOrder.Rank);
        Publish(ctx, plan, world);
        _plan = plan;
        // Stuck food (Ehsan 2026-12-07, "option 1"): grade 3 and 4 food at its maximum with no never levelled food for it eats its own kind, also when
        // the planner has no rank-up due. Every team's farmers are kept out.
        if (plan.Step != EnergyStep.RankUp && s.Food.RankUp && ctx.Utc >= _rankUpBlockedUntil)
        {
            var farmers = s.Targets.SelectMany(t => t.Team).ToHashSet();
            var kept = game.FoodKept();
            var pool0 = (_account.Champions ?? []).Where(c => FoodPlanner.IsFood(c, s.Food, farmers) && !kept.Contains(c.Id)).Select(c => c.Id).ToHashSet();
            if (FoodRankUpRunner.StuckPlans(_account.Champions ?? [], pool0, [], training: s.Food.Training, keepMaxed3: s.Food.HoldSets3 + 1) is { Count: > 0 } stuck)
                return await RankUpPass(ctx, stuck, pool0, ct);
        }
        switch (plan.Step)
        {
            case EnergyStep.RankUp:
            {
                var row = plan.Rows[^1].Target;
                var farmers = s.Targets.SelectMany(t => t.Team).Concat(row.Team).ToHashSet();
                var kept = game.FoodKept();
                var pool = (_account.Champions ?? []).Where(c => FoodPlanner.IsFood(c, s.Food, farmers) && !kept.Contains(c.Id)).Select(c => c.Id).ToHashSet();
                return await RankUpPass(ctx, [.. plan.Food!.RankUps, .. FoodRankUpRunner.StuckPlans(_account.Champions ?? [], pool, plan.Food.RankUps, training: s.Food.Training, keepMaxed3: s.Food.HoldSets3 + 1)], pool, ct);
            }
            case EnergyStep.Summon:
            {
                var count = Math.Max(0, (_account.MysteryShards ?? 0) - s.Food.KeepMysteryShards);
                await ctx.ThinkAsync(ct);
                int opened;
                try { opened = await game.SummonMysteryAsync(Math.Min(count, 10), ctx.DryRun, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ctx.Event(AreaId, "error", $"Mystery shards paused {PauseSummon(ctx)}: {e.Message}");
                    return "";
                }
                _summoned += opened;
                ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "summon",
                    opened > 0 ? $"opened {opened} Mystery shard(s) for food" : $"no Mystery shard opened{(ctx.DryRun ? ": dry run" : "")}");
                if (opened == 0) _summonBlockedUntil = ctx.Utc.Date.AddDays(1);
                _account = await game.ReadAccountAsync(ct);
                _accountAt = ctx.Utc;
                return opened > 0 ? $"summon: {opened} Mystery shard(s)" : "";
            }
            case EnergyStep.Run:
            {
                var run = plan.Run!;
                if (GearDue(run.Target, ctx.Utc))
                {
                    // The row's team gets a gear review first, every GearEveryHours (a failure waits as long: never the run itself).
                    _gearedAt[run.Target.Id] = ctx.Utc;
                    try
                    {
                        var done = await game.GearRowTeamAsync(run.Target.Team, "Campaign: " + EnergyPlanner.Describe(run), ctx.DryRun, ct);
                        ctx.Event(AreaId, "gear", $"row {run.Target.Id}: {done}");
                        _account = await game.ReadAccountAsync(ct);
                        _accountAt = ctx.Utc;
                        return "gear review: " + done;
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        ctx.Event(AreaId, "gear-error", $"row {run.Target.Id}: gear review not done (again in {run.Target.GearEveryHours} h): {e.Message}");
                        await game.ReadAccountAsync(ct);
                        return "";
                    }
                }
                // A lost push stage again only when the team got stronger (RetryPowerPercent; Ehsan 2026-11-17): else the row waits its LossWaitHours.
                var lossKey = PushLosses.Key(run.Target.Id, run.Region, run.AtDifficulty ?? run.Target.Difficulty, run.Number);
                var powerNow = PushLosses.TeamPower(run.Target, _account.Champions ?? []);
                if (run.Target is { Progress: true, RetryPowerPercent: > 0 and var pct } && game.LoadPushLosses().TryGetValue(lossKey, out var lost) && !PushLosses.MayRetry(lost, powerNow, pct))
                {
                    var waitFor = TimeSpan.FromHours(run.Target.LossWaitHours is > 0 and var lh ? lh : 24);
                    var why = $"{EnergyPlanner.Describe(run)}: lost on {lost.Utc.ToLocalTime():MMM d} with team power {lost.Power:N0}; now {powerNow:N0}, needs +{pct}% ({lost.Power * (1 + pct / 100.0):N0}): looked at again in {waitFor.TotalHours:0} hour(s)";
                    ctx.Hold(PushKey(run.Target), ctx.Utc + waitFor, why);
                    ctx.Event(AreaId, "hold", why);
                    return "";
                }
                if (run.Target.Progress && !ctx.DryRun && PushGate.IsUnbeaten(run, _account.Progress) && await PushBlockedAsync(ctx, game, run, ct)) return "";
                var before = _account.Resources.GetValueOrDefault(run.Resource);
                var rosterBefore = _account.Champions;
                await ctx.ThinkAsync(ct);
                var started = ctx.Utc;
                _current = run.Target.Id;
                _labels[run.Target.Id] = EnergyPlanner.Where(run.Target);
                Publish(ctx, plan, World(ctx, _account, expected: true));
                BattleOutcome outcome;
                try { outcome = await game.RunStageAsync(run, ctx.DryRun, ct); }
                finally { _current = null; }
                // What the dungeon map showed shut today, all of it at once (bot round 2): no row visits those, nor taps their tiles.
                foreach (var shut in game.ClosedOnMap)
                    if (_closedToday.Add(shut) && EnergyPlaces.All.FirstOrDefault(p => p.Area == "Dungeon" && p.Region == shut) is { } place)
                        ctx.Event(AreaId, "skip", $"{place.Name} closed today (the dungeon map shows it shut)");
                var seconds = (ctx.Utc - started).TotalSeconds;
                var where = EnergyPlanner.Describe(run);
                if (outcome.Result is BattleResult.Retry)
                {
                    // Nothing fought; the game showed something the plan takes in first (a team member it will not take).
                    ctx.Event(AreaId, "skip", $"{where}: {outcome.Text}");
                    return "";
                }
                if (outcome.Result is BattleResult.NotStarted)
                {
                    // Closed today: remembered, and a "whichever is open today" row tries the next one of its group.
                    var closed = outcome.Text.Contains("closed today", StringComparison.Ordinal) || outcome.Text.Contains("not open today", StringComparison.Ordinal);
                    if (closed) _closedToday.Add(run.Region);
                    // Not enough energy for the start (2026-11-06: Super Raid left on doubled Hard 2-1's cost): the row waits a while, it is not set aside for the run.
                    if (!ctx.DryRun && outcome.Text.Contains("not enough energy", StringComparison.OrdinalIgnoreCase))
                        ctx.Hold(PushKey(run.Target), ctx.Utc + TimeSpan.FromMinutes(20), $"{where}: not enough energy to start; tried again in 20 minutes");
                    else if (!(closed && EnergyPlaces.Group(run.Target.Region) is not null)) _dryShown.Add(run.Target.Id);
                    ctx.Event(AreaId, ctx.DryRun ? "dry-run" : "skip", $"{where}: {outcome.Text}");
                    return "";
                }
                _runsToday[run.Target.Id] = _runsToday.GetValueOrDefault(run.Target.Id) + 1;
                if (outcome.Result == BattleResult.Victory) _wins++; else _losses++;
                var sk = StageKey(run.Target.Area, run.Region, run.AtDifficulty ?? run.Target.Difficulty, run.Number);
                var (sw, sl) = _stageResults.GetValueOrDefault(sk);
                _stageResults[sk] = outcome.Result == BattleResult.Victory ? (sw + 1, sl) : (sw, sl + 1);
                ctx.Event(AreaId, "battle", $"{outcome.Result} {where} [row {run.Target.Id}]. {outcome.Text}{outcome.TeamTag}");
                // The push's loss record (RetryPowerPercent): the team's power when it lost; a win clears it.
                if (run.Target is { Progress: true, RetryPowerPercent: > 0 } && outcome.Result is BattleResult.Defeat or BattleResult.Victory)
                {
                    var losses = game.LoadPushLosses();
                    if (outcome.Result == BattleResult.Defeat) losses[lossKey] = new PushLoss(ctx.Utc, powerNow);
                    else losses.Remove(lossKey);
                    game.SavePushLosses(losses);
                }
                // A battle ended as stuck (bot round 32): the row's stage waits until the reset, whatever the row's own wait (a team that cannot finish it today).
                if (game.TakeStall() is { } stuck)
                {
                    ctx.Hold(PushKey(run.Target), ClanBossRules.NextReset(ctx.Utc), $"{where}: the battle made no progress and was ended ({stuck}): held until the reset");
                    ctx.Event(AreaId, "hold", $"{where}: stuck battle ended; the row waits until the reset");
                }
                if (outcome.Result == BattleResult.Defeat && run.Target.Progress)
                {
                    // The row's own wait (a dungeon push: a day), else 45 minutes.
                    var wait = run.Target.LossWaitHours is > 0 and var h ? TimeSpan.FromHours(h) : TimeSpan.FromMinutes(45);
                    ctx.Hold(PushKey(run.Target), ctx.Utc + wait, $"{where} was lost: the rows below play, tried again in {(wait.TotalHours >= 1 ? $"{wait.TotalHours:0} hour(s)" : $"{wait.TotalMinutes:0} minutes")}");
                }
                // A farm row that keeps losing wastes the energy (2026-11-12 17:37-18:05, killer8465: 9 defeats in 11 at 12-3 Hard): three in a row and the
                // row waits until the reset; the rows below play.
                _defeatsInRow[run.Target.Id] = outcome.Result == BattleResult.Defeat ? _defeatsInRow.GetValueOrDefault(run.Target.Id) + 1 : 0;
                // A food farm row (Ehsan 2026-11-13): the row's step-down stage after its losses in a row, the same team, until the reset.
                var farmRow = run.Target is { Food: true, BestFarm: false, Area: "Story", Progress: false };
                var lossesBefore = farmRow ? Math.Max(1, run.Target.StepDownAfter) : 3;
                if (farmRow && _defeatsInRow[run.Target.Id] >= lossesBefore && FarmStepDown.Next(run.Target, run.Region, run.Number) is { } lower)
                {
                    _defeatsInRow[run.Target.Id] = 0;
                    var lowerName = $"{run.AtDifficulty ?? run.Target.Difficulty} {EnergyPlaces.StageName("Story", lower.Region, lower.Stage)}";
                    ctx.Hold(DownKey(run.Target), ClanBossRules.NextReset(ctx.Utc), $"{lower.Region}-{lower.Stage}: {where} was lost {lossesBefore} times in a row: {lowerName} farmed until the reset");
                    ctx.Event(AreaId, "farm", $"{where}: lost {lossesBefore} times in a row; farming {lowerName} with the same team until the reset");
                }
                else if (!run.Target.Progress && _defeatsInRow[run.Target.Id] >= lossesBefore)
                {
                    _defeatsInRow[run.Target.Id] = 0;
                    ctx.Hold(PushKey(run.Target), ClanBossRules.NextReset(ctx.Utc), $"{where} was lost 3 times in a row: the row waits until the reset (a team too weak for it)");
                    ctx.Event(AreaId, "hold", $"{where}: lost 3 times in a row; the row waits until the reset");
                }
                if (outcome.Result != BattleResult.Victory && run.Target.Id.StartsWith("quest-", StringComparison.Ordinal))
                {
                    if (_lossDay != DateOnly.FromDateTime(ctx.Utc)) { _questRowLosses.Clear(); _lossDay = DateOnly.FromDateTime(ctx.Utc); }
                    _questRowLosses[run.Target.Id] = _questRowLosses.GetValueOrDefault(run.Target.Id) + 1;
                }
                // A win of a mission's row: its missions' progress as read now, against the last win's; the same twice and the row stops.
                if (outcome.Result == BattleResult.Victory && run.Target.Id.StartsWith("quest-", StringComparison.Ordinal))
                {
                    var progress = string.Join("|", ctx.QuestNeeds.Where(n => n.Tab == "Mission" && run.Target.Id == $"quest-dungeon-{n.Region ?? "any"}").Select(n => $"{n.Text}:{n.Remaining}"));
                    if (progress.Length > 0)
                    {
                        var last = _missionWins.GetValueOrDefault(run.Target.Id);
                        _missionWins[run.Target.Id] = (progress, last.Progress == progress ? last.Stale + 1 : 0);
                        // Not while a quest of another tab still needs the row (2026-11-16, Smasher8465: "Beat a Dungeon Boss 15 times" at 3/15 and the
                        // any-dungeon row held for the day after 3 Dragon's Lair wins): those count each win.
                        var othersNeed = ctx.QuestNeeds.Any(n => n.Tab != "Mission" && n.Playable && n.Remaining > 0 && n.Kind == QuestNeedKind.DungeonBoss
                            && run.Target.Id == $"quest-dungeon-{n.Region ?? "any"}");
                        if (_missionWins[run.Target.Id].Stale >= MaxQuestRowLosses && !othersNeed)
                            ctx.Hold($"{AreaId}:mission:{run.Target.Id}", ClanBossRules.NextReset(ctx.Utc), $"{where}: the mission did not move after {MaxQuestRowLosses + 1} wins; left for today");
                    }
                }
                // A quest row's win counts against its quest at once (the next quest pass reads the real progress). A mission is not: a win may not be what
                // it asks ("Win a 5* Amulet"), so only the game says it is done, and it is asked again now.
                if (outcome.Result == BattleResult.Victory && run.Target.Id.StartsWith("quest-", StringComparison.Ordinal))
                {
                    var kind = run.Target.Id.StartsWith("quest-dungeon", StringComparison.Ordinal) ? QuestNeedKind.DungeonBoss : QuestNeedKind.CampaignBoss;
                    var region = run.Target.Id.StartsWith("quest-dungeon-", StringComparison.Ordinal) && run.Target.Id != "quest-dungeon-any" ? run.Target.Region : null;
                    ctx.QuestNeeds = [.. ctx.QuestNeeds.Select(n => n.Kind == kind && n.Region == region && n.Tab != "Mission" ? n with { Remaining = n.Remaining - 1 } : n).Where(n => n.Remaining > 0)];
                    ctx.QuestsStale = true;
                }
                // Drops sold when enough have come (the option and the area's switch; a failed sale stops only the sale, not the farm).
                if (s.SellGear.Enabled && outcome.Result == BattleResult.Victory)
                {
                    try
                    {
                        var sold = await game.GearAfterBattleAsync(run.Target.Area, s.SellGear, ctx.DryRun, ct);
                        _sold += sold;
                        if (sold > 0) ctx.Event(AreaId, "sell", $"sold {sold} drop(s)");
                    }
                    catch (PlayStopException e)
                    {
                        ctx.Event(AreaId, "sell", $"the gear sale stopped: {e.Message}");
                    }
                }
                // What the run really took (the regeneration during it is under one energy for a short battle): learnt when not exported.
                _account = await game.ReadAccountAsync(ct);
                _accountAt = ctx.Utc;
                if (!ctx.DryRun && run.Target is { ThreeStars: true, Progress: true, Area: "Story" } sweepRow) ThreeStarsAfter(ctx, sweepRow, run, outcome.Result);
                var spent = before - _account.Resources.GetValueOrDefault(run.Resource);
                AddSpent(run.Target.Id, spent > 0 ? Math.Round(spent) : run.Cost, run.Resource);
                { var w2 = World(ctx, _account, expected: false); Publish(ctx, EnergyPlanner.Plan(Effective(ctx, w2), w2, EnergyPlanOrder.Rank), w2); }
                if (!ctx.DryRun) MeasureFarm(ctx, run, outcome.Result, seconds, spent, rosterBefore);
                var key = EnergyPlanner.LearntKey(run.Target, run.Number);
                if (spent > 0 && Math.Abs(spent - run.Cost) >= 1 && (!run.CostKnown || _learnt.ContainsKey(key)))
                {
                    _learnt[key] = Math.Round(spent);
                    ctx.Event(AreaId, "cost", $"{key} costs {Math.Round(spent)} {run.Resource} (seen on a run)");
                }
                return $"{outcome.Result}: {where}";
            }
            case EnergyStep.Inbox:
            {
                _inboxAt = ctx.Utc;
                var got = await game.CollectInboxAsync(plan.Resource!, ctx.DryRun, ct);
                ctx.Event(AreaId, "inbox", got > 0 ? $"collected {got} {plan.Resource} from the inbox" : $"no {plan.Resource} in the inbox");
                if (got > 0) { _account = await game.ReadAccountAsync(ct); _accountAt = ctx.Utc; }
                return got > 0 ? $"inbox: {got} {plan.Resource}" : "";
            }
            case EnergyStep.BuyRefill:
            {
                var source = s.SourceFor(plan.Resource!);
                await ctx.ThinkAsync(ct);
                var r = await game.BuyRefillAsync(plan.Resource!, source.MaxGemsPerRefill, ctx.DryRun, ct);
                if (r.Bought && !ctx.DryRun) _refillsToday++;
                ctx.Event(AreaId, "refill", r.Bought
                    ? $"bought {r.Got} {plan.Resource} for {r.Gems} gems ({_refillsToday} of {source.MaxRefillsPerDay} today)"
                    : $"not bought: {r.Why}");
                // Not bought (the price above the limit, no refill offered): no more tries today.
                if (!r.Bought) _refillsToday = Math.Max(_refillsToday, source.MaxRefillsPerDay);
                if (r.Bought) { _account = await game.ReadAccountAsync(ct); _accountAt = ctx.Utc; }
                return r.Bought ? $"refill: {r.Got} {plan.Resource} for {r.Gems} gems" : "";
            }
            default:
                return "";
        }
    }

    /// <summary>A 3-star row's run: its stars read in the account now, the sweep moved on (<see cref="ThreeStarState.After"/>), saved, and told.</summary>
    private void ThreeStarsAfter(PlayContext ctx, EnergyTarget row, EnergyRun run, BattleResult outcome)
    {
        var stars = _account?.Progress.FirstOrDefault(a => a.Area == "Story")?.Regions.FirstOrDefault(r => r.Region == run.Region)?.Difficulties
            .FirstOrDefault(d => EnergyPlaces.SameDifficulty(run.Difficulty, d.Difficulty))?.Results.FirstOrDefault(r => r.Number == run.Number) is { Passed: true } result ? result.Stars : 0;
        // A result not read (2026-11-06: a champion-type box over the result screen, Hard 1-5 left as "Unknown" though it had 3 stars) is never a defeat:
        // the account's stars say it; without 3 stars there, nothing is counted (the stage is simply played again).
        if (outcome is not (BattleResult.Victory or BattleResult.Defeat))
        {
            if (stars < 3) { ctx.Event(AreaId, "three-stars", $"row {row.Id}: {ThreeStarState.Key(run.Region, run.Difficulty, run.Number)}: the result was not read; nothing counted"); return; }
            outcome = BattleResult.Victory;
        }
        var victory = outcome == BattleResult.Victory;
        var before = ThreeStarState.For(row, _threeStars);
        var (after, text) = ThreeStarState.After(row, before, ThreeStarState.Key(run.Region, run.Difficulty, run.Number), victory, stars, ctx.Utc);
        _threeStars[row.Id] = after;
        game.SaveThreeStars(_threeStars);
        ctx.Event(AreaId, "three-stars", $"row {row.Id}: {text}");
        if (after.Stopped is not null && before.Stopped is null) ctx.Event(AreaId, "stop", $"row {row.Id}: {after.Stopped}; the rows below get the energy (the app's Start over plays it again)");
    }

    /// <summary>The energy rows as the last plan saw them: runs done and left today, "cannot" for a row that cannot play today (closed, nothing beaten).</summary>
    public IReadOnlyList<DayItem>? DayItems(PlayContext ctx)
    {
        if (_plan is null) return null;
        var items = new List<DayItem>();
        foreach (var r in _plan.Rows.Where(r => r.State != "off"))
        {
            var t = r.Target;
            var id = $"{AreaId}:{t.Id}";
            var label = EnergyPlanner.Where(t);
            var done = r.RunsToday;
            if (r.State.StartsWith("done", StringComparison.Ordinal)) items.Add(new DayItem(id, "Energy", label, DayState.Done, done, 0, null));
            else if (r.State.StartsWith("every one is closed", StringComparison.Ordinal) || r.State.StartsWith("no stage beaten", StringComparison.Ordinal))
                items.Add(new DayItem(id, "Energy", label, DayState.Cannot, done, 0, r.State));
            else items.Add(new DayItem(id, "Energy", label, DayState.Todo, done, t.RunsPerDay is { } max ? Math.Max(0, max - done) : -1, r.State));
        }
        return items;
    }

    public AreaStatus Status(PlayContext ctx, Decision decision)
    {
        var s = ctx.Settings.Energy;
        var state = !s.Enabled ? AreaState.Off : decision.Act ? AreaState.Playing : decision.UntilUtc is null ? AreaState.Done : AreaState.Waiting;
        var counters = new Dictionary<string, int> { ["Wins"] = _wins, ["Losses"] = _losses, ["Refills"] = _refillsToday };
        if (s.Targets.Any(t => t.Food)) { counters["Food ranked up"] = _rankedUp; counters["Mystery opened"] = _summoned; }
        if (s.SellGear.Enabled) counters["Gear sold"] = _sold;
        foreach (var t in s.Targets) counters[$"{EnergyPlanner.Where(t)} runs"] = _runsToday.GetValueOrDefault(t.Id);
        var timers = new Dictionary<string, DateTime>();
        if (decision.UntilUtc is { } u) timers["Next try"] = u;
        if (ctx.Clocks["Energy"].Out() is { NextUtc: { } nt }) timers["Next energy"] = nt;
        var detail = decision.Why;
        return new AreaStatus(Id, Name, s.Enabled, state, detail, decision.UntilUtc, counters, timers);
    }

    /// <summary>The plan the last decision or turn made (rows and their states, for tests and the page).</summary>
    public EnergyPlan? LastPlan => _plan;
}
