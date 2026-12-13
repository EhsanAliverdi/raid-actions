using RaidActions.Game.Navigation;
using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidActions.Execution;
using RaidActions.Game.Dry;
using RaidActions.Game.Memory;
using RaidActions.Game.Window;
using RaidExtractor.Autoplay;

namespace RaidActions.App.Play;

/// <summary>
/// Auto Play's hands on the running game (plan/autoplay.md): the Classic Arena flow and the inbox, with clicks only on the play
/// targets (<see cref="PlayTargets"/>) and the back/close elements, each resolved fresh from memory right before it, sent only to
/// Raid's window and followed by a read that must show the expected change; anything else stops the turn (the engine sends the game
/// home). Never a gem: a refresh only when the game says it is free, and any purchase or refill window is closed. A dry run shows
/// the clicks that would spend something (overlay pictures) and presses none of them.
/// </summary>
public sealed partial class LivePlayGame(LiveGame game, UnityUi ui, string folder, WindowPolicy policy, Action<string> log, string extractorRoot = "", string outDir = "") : IPlayGame
{
    private readonly NavigatingDriver _nav = new(game, ui, null, folder, policy, log);
    private readonly Random _random = new();
    private int _shot;

    /// <summary>The kinds this game may click: the play targets and the ways back. Nothing else, ever.</summary>
    private static readonly HashSet<string> Allowed = [.. PlayTargets.Kinds, "back", "dialog-close", "screen-close", "gear-tab", "gear-slot"];   // gear-tab and gear-slot: opened by the Auto-Equip flow only

    private static readonly string[] BattleViews = ["Battle", "BattleHUD", "BattleLoadingDialog"];

    // ------------------------------------------------------------------ IPlayGame

    /// <summary>The account's resources, shards, items, gear and champions, for the rewards log (Ehsan 2026-11-06).</summary>
    public async Task<Holdings?> ReadHoldingsAsync(CancellationToken ct)
    {
        var data = await game.Account.ReadAsync(ct);
        var items = new Dictionary<string, double>(data.Account.Resources);
        foreach (var (kind, n) in data.Inventory?.Shards ?? []) items[$"{kind} shard"] = n;
        foreach (var (name, n) in data.Inventory?.Items ?? []) items[name] = items.GetValueOrDefault(name) + n;
        var gear = data.Artifacts.ToDictionary(a => a.Id, a => $"{a.Rarity} {a.Rank}★ {a.SetName ?? a.Set} {a.Slot}");
        var heroes = data.Champions.ToDictionary(c => c.Id, c => $"{c.Name ?? "#" + c.Id} ({c.Rarity})");
        return new Holdings(items, gear, heroes);
    }

    public async Task<GameResources> ReadResourcesAsync(CancellationToken ct)
    {
        var account = await game.Account.ReadAsync(ct);
        double R(string name) => account.Account.Resources.TryGetValue(name, out var v) ? v : 0;
        TimeSpan? timer = null;
        int? cap = null;
        // The HUD's own counter (the arena screens show the tokens with "next in" and "7/10").
        var (s, _, play) = await Read(ct);
        if (play.Hud.FirstOrDefault(h => h.Resource == "Token") is { } hud)
        {
            timer = GameText.TimeLeft(hud.Timer);
            cap = GameText.Amount(hud.Value)?.Max;
        }
        var all = new Dictionary<string, double>(account.Account.Resources);
        foreach (var (kind, n) in account.Inventory?.Shards ?? []) all[$"Shard_{kind}"] = n;   // bot round 43: shards are in the turn review's resource table
        return new GameResources(DateTime.UtcNow, R("Token"), R("Energy"), R("Gem"), timer, null, cap, All: all, Level: account.Account.Level);
    }

    public Task GoHomeAsync(CancellationToken ct) => GoHomeCore(ct, keepBattleMenu: false);

    private async Task GoHomeCore(CancellationToken ct, bool keepBattleMenu)
    {
        _nav.FitWindow();
        // A frozen game (2026-11-03: stuck in a Live Arena battle, no longer drawing, its UI unreadable): looked at again after 20 s, then restarted.
        try { await ReadState(ct); }
        catch (PlayStopException e) when (e.Message.StartsWith("The UI state could not be read", StringComparison.Ordinal))
        {
            await Task.Delay(20000, ct);
            try { await ReadState(ct); }
            catch (PlayStopException again) when (again.Message.StartsWith("The UI state could not be read", StringComparison.Ordinal))
            {
                log("autoplay: the game's UI cannot be read: the game is frozen; restarting it and playing on");
                LiveAutoplayHost.Relaunch(ExtractorOutput);
            }
        }
        await DismissLevelUp(ct);
        // The arena result has no back button (a tap closes it), so the gear driver's way home cannot leave it.
        if (Has(await ReadState(ct), PlayTargets.ArenaResultView)) await LeaveResult(ct);
        // A Live Arena match under way (a restart mid-draft, 2026-11-03): played to its end; the draft's X would leave it.
        if (InLiveMatch(await ReadState(ct)))
        {
            var outcome = await FinishLiveMatchAsync(AutoplaySettings.Load(ExtractorOutput).LiveArena, DateTime.UtcNow, ct);
            log($"autoplay: the Live Arena match under way ended: {outcome.Result}");
        }
        // After a hold: the Battle menu stays open when it is under the screens (bot round 34); never with a result or a battle up.
        if (keepBattleMenu && await ReadState(ct) is var left && Has(left, PlayTargets.BattleMenuView) && !left.InBattle && !ScreenGraph.ResultOpen([.. left.Active.Select(v => v.Name)]))
        {
            await Towards(left, NavScreen.BattleMenu, ct);
            return;
        }
        await HomeAsync(Action("go home"), ct);
    }

    public async Task<ArenaBoard> OpenClassicArenaAsync(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 8; hop++)
        {
            var s = await Settled(ct);
            if (s.InBattle && !Has(s, PlayTargets.ArenaResultView))
            {
                log("autoplay: a battle is running; waiting for it to end (no input)");
                await WaitBattle(ct);
                continue;
            }
            if (Has(s, PlayTargets.ArenaResultView)) { await LeaveResult(ct); continue; }
            if (OnArena(s))
            {
                await EnsureArenaDefence(ct);
                return await Board(ct);
            }
            if (Top(s) == PlayTargets.TeamView) { await Back(PlayTargets.TeamView, ct); continue; }
            if (Has(s, PlayTargets.ArenaMapView) && Top(s) is PlayTargets.ArenaMapView or PlayTargets.ArenaHudView)
            {
                // Reached by closing another arena's dialog (bot round 34): if the map's Classic item cannot be read, the old way (village, Battle, Arena) follows.
                if (_viaMapShortcut && !(await Read(ct)).Targets.Any(t => t.Kind == "arena-classic")) { await MapShortcutFailed("Classic Arena", ct); continue; }
                _viaMapShortcut = false;
                await Click("arena-classic", null, (s2, _) => OnArena(s2), "the Classic Arena opens", ct);
                continue;
            }
            if (Top(s) == PlayTargets.BattleMenuView)
            {
                // Dragged into view first like the other modes (11 Dec 09:17, 165514614: the Arena tile at x -11, off the window; 6 such misses).
                await DragIntoView("mode-arena", ct);
                await Click("mode-arena", null, (s2, _) => Has(s2, PlayTargets.ArenaMapView), "the arena map opens", ct);
                continue;
            }
            if (!NavigatingDriver.AtVillage(s)) { await Towards(s, NavScreen.ArenaMap, ct); continue; }
            await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView) || Has(s2, PlayTargets.ArenaMapView), "the battle menu opens", ct);
        }
        throw new PlayStopException("Could not reach the Classic Arena in 8 steps.");
    }

    /// <summary>
    /// A defence: the area's saved team when the Teams card has one, else the weakest champions by the game's own power (Ehsan 2026-11-17: "putting weak
    /// champions is a good strategy: we want to lose the defences so the account does not go so high"), one of each type, none in a vault or the Bathhouse.
    /// Only a defence with empty slots is ever set, so a full one (BlackLord65's) is never changed.
    /// </summary>
    private static List<int>? DefencePick(AreaTeams? teams, IReadOnlyList<RaidExtractor.ChampionOut> champions, int size)
    {
        if (teams?.Default is { Mode: TeamMode.Saved, Ids.Count: > 0 }) return TeamRules.Resolve(teams, TeamVariant.Default, [], champions, slots: size, fillEmpty: true).Team;
        var team = champions.Where(c => !c.InVault && !c.InBathhouse)
            .OrderBy(RaidExtractor.Autoplay.ArenaAffinityTeam.Strength).DistinctBy(c => c.BaseTypeId).Take(size).Select(c => c.Id).ToList();
        return team.Count > 0 ? team : null;
    }

    /// <summary>Whether the Classic Arena's defence may be filled (a real run; a dry run only looks).</summary>
    public bool SetsDefence { get; init; }

    private bool _defenceChecked;

    /// <summary>
    /// An empty defence (a new account: no champion in it) is set with the strongest geared champions (the area's saved team when there is one), once a
    /// run. A defence with anyone in it is never changed (Ehsan 2026-12-04: one champion of the main team stays there on purpose, on every account),
    /// unless the account's "Manage defence" switch is on: then its empty slots are filled.
    /// </summary>
    private async Task EnsureArenaDefence(CancellationToken ct)
    {
        if (_defenceChecked) return;
        _defenceChecked = true;
        var (_, tabs, _) = await Read(ct);
        if (!tabs.Any(t => t.Kind == "arena-tab" && t.Id == 2)) { log("autoplay: the arena's Defence tab is not found: the defence is left"); return; }
        try
        {
            await Click("arena-tab", t => t.Id == 2, (_, lazy) => true, "the Defence tab opens", ct);
            await Settled(ct);
            var (_, targets, _) = await Read(ct);
            var slots = targets.Where(t => t.Kind == "arena-defence-slot").ToList();
            var filled = slots.Count(t => t.Note == "filled");
            if (slots.Count == 0) { log("autoplay: the arena defence's slots were not read: left"); return; }
            if (filled >= slots.Count) { log($"autoplay: the arena defence is full ({filled} of {slots.Count}): left as it is"); return; }
            // Ehsan 2026-12-04: the defence is the player's. Every account keeps ONE champion of its main team there on purpose (it loses every defence
            // battle, so the next refresh brings easier opponents); filling the empty slots breaks that. Only an empty defence (a new account) is set,
            // unless the account's "Manage defence" switch (ClassicArenaSettings.ManageDefence) is on.
            if (filled > 0 && !AutoplaySettings.Load(ExtractorOutput).ClassicArena.ManageDefence)
            { log($"autoplay: the arena defence has {filled} of {slots.Count}: the player's own, left as it is (Manage defence is off)"); return; }
            var (data, _, _, _) = await Account(ct);
            var empty = slots.First(t => t.Note == "empty");
            await Click("arena-defence-slot", t => t.Id == empty.Id, (s2, _) => Top(s2) == PlayTargets.ArenaDefencePickView, "the defence picker opens", ct);
            List<int>? team = null;
            // A locked champion (2026-11-17, Smasher8465: Gliseah, state 3, training): every one the list shows locked is left out and the team built again.
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var champions = data.Champions.Where(c => !_unpickable.Contains(c.Id)).ToList();
                team = DefencePick(TeamsOf(ClassicArenaAreaId), champions, slots.Count);
                if (team is not { Count: > 0 }) break;
                log($"autoplay: STEP the arena defence has {filled} of {slots.Count}: setting {string.Join(", ", team.Select(Who))}");
                try { await SetTeam(team, ct, PlayTargets.ArenaDefencePickView, vault: null); break; }
                catch (LockedHeroException e)
                {
                    foreach (var (id, _) in e.Shown.Where(x => x.State >= 3)) _unpickable.Add(id);
                    _unpickable.Add(e.HeroId);
                    log($"autoplay: {Who(e.HeroId)} cannot be put in the arena defence (state {e.State}): left out, the team built again");
                    team = null;
                }
            }
            if (team is not { Count: > 0 })
            {
                log("autoplay: no team for the arena defence could be set on this account: left");
                await Back(PlayTargets.ArenaDefencePickView, ct);
                return;
            }
            await Click("defence-save", null, (s2, _) => Top(s2) != PlayTargets.ArenaDefencePickView, "the defence is saved", ct);
            log($"autoplay: arena defence set: {string.Join(", ", team.Select(Who))} (the game's defence power updates a little later)");
        }
        catch (PlayStopException e)
        {
            log($"autoplay: the arena defence was not set ({e.Message})");
            var s = await Settled(ct);
            if (Top(s) == PlayTargets.ArenaDefencePickView) await Back(PlayTargets.ArenaDefencePickView, ct);
        }
        finally
        {
            // Back on the battle tab for the board.
            try { await Click("arena-tab", t => t.Id == 0, (_, lazy) => true, "the Battle tab opens", ct); await Settled(ct); }
            catch (PlayStopException e) { log($"autoplay: the arena's Battle tab: {e.Message}"); }
        }
    }

    public string? TakeClickTiming() { LogTravelSummary(); return ClickTiming.Drain(); }

    public Task<BattleOutcome> FightArenaOpponentAsync(long userId, bool dryRun, CancellationToken ct) => FightArena(userId, dryRun, TeamVariant.Default, ct);

    public Task<BattleOutcome> FightArenaVariantAsync(long userId, TeamVariant variant, bool dryRun, CancellationToken ct) => FightArena(userId, dryRun, variant, ct);

    /// <summary>The last arena fight's 4-affinity quest: the team could not be built (the normal team fought), or its champions came out of a vault.</summary>
    private bool _affinityFailed, _affinityRetry;

    /// <summary>
    /// Champions the team list refused for the quest team (2026-11-16, Smasher8465: Gliseah, in no vault, "cannot be picked" (state 3; likely training
    /// in the Sparring Pit): Classic Arena paused twice); left out of the quest team for the rest of this bot's run.
    /// </summary>
    private readonly HashSet<int> _unpickable = [];

    /// <summary>Whether the last arena fight really used the 4-affinity team (read once by the arena area, then reset).</summary>
    public bool TookAffinityTeam()
    {
        var took = !_affinityFailed && !_affinityRetry;
        _affinityFailed = _affinityRetry = false;
        return took;
    }

    /// <summary>The arena team as it was before the 4-affinity quest fight: put back on the next arena fight (kept across restarts).</summary>
    private string ArenaTeamFile => Path.Combine(ExtractorOutput, "autoplay", "arena-team-before-quest.json");

    private List<int>? SavedArenaTeam()
    {
        try { return File.Exists(ArenaTeamFile) ? System.Text.Json.JsonSerializer.Deserialize<List<int>>(File.ReadAllText(ArenaTeamFile)) : null; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return null; }
    }

    private const string ClassicArenaAreaId = "classic-arena";

    /// <summary>The shown team noted for the page's "use the current team"; never a reason to stop.</summary>
    private void NoteTeam(string area, IReadOnlyList<int> team)
    {
        try { TeamsSeen.Note(ExtractorOutput, area, team); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"autoplay: the team seen was not saved: {e.Message}"); }
    }

    /// <summary>The page's teams for this area, read fresh so a change acts at once.</summary>
    private AreaTeams? TeamsOf(string area) => AutoplaySettings.Load(ExtractorOutput).Teams.GetValueOrDefault(area);

    private string TeamTriesFile => Path.Combine(ExtractorOutput, "autoplay", "team-tries.json");

    private Dictionary<string, List<TeamTry>> LoadTries()
    {
        try { return File.Exists(TeamTriesFile) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<TeamTry>>>(File.ReadAllText(TeamTriesFile), AutoplayJson.Options) ?? [] : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The team tried at the stage now (set by <see cref="ApplyDefaultTeam"/> when the bot chose it), recorded with the battle's result.</summary>
    private (string Key, List<int> Ids)? _trying;

    /// <summary>The team the screen showed when the last Start was pressed (for the battle events).</summary>
    private List<int>? _fielded;

    private void RecordTry(BattleResult result)
    {
        if (_trying is not { } t || result is not (BattleResult.Victory or BattleResult.Defeat)) return;
        _trying = null;
        var all = LoadTries();
        var list = all.TryGetValue(t.Key, out var l) ? l : all[t.Key] = [];
        list.Add(new TeamTry(t.Ids, result == BattleResult.Victory, DateTime.UtcNow));
        if (list.Count > 40) list.RemoveRange(0, list.Count - 40);
        try { Directory.CreateDirectory(Path.GetDirectoryName(TeamTriesFile)!); File.WriteAllText(TeamTriesFile, System.Text.Json.JsonSerializer.Serialize(all, AutoplayJson.Options)); }
        catch (IOException) { }
        log($"autoplay: team {string.Join(", ", t.Ids.Select(i => $"#{i}"))} {(result == BattleResult.Victory ? "won" : "lost")} at {t.Key}");
    }

    /// <summary>The team a stage with tries will field next (the same choice <see cref="ApplyDefaultTeam"/> makes), or null: none left, or no tries there.</summary>
    private async Task<List<int>?> NextTry(string area, string stage, string? contentArea, int size, CancellationToken ct)
    {
        var (d0, gd0, _, _) = await Account(ct, stable: true);
        var tried = LoadTries().GetValueOrDefault($"{area}|{stage}") ?? [];
        return TeamTries.Pick(BotTeams.Tries(d0, gd0, extractorRoot, contentArea ?? BotTeams.ContentArea(area), size), tried);
    }

    /// <summary>The team list's pick state (SelectableHeroState) in words, for the log.</summary>
    public static string HeroStateName(int state) => state switch
    {
        2 => "state 2: disabled, not allowed on this stage (a stage condition)",
        3 => "state 3: locked",
        99 => "state 99: the screen will not take it",
        _ => $"state {state}",
    };

    /// <summary>A pick shorter than the slots topped up with the strongest others, geared first, then levelled, one of each type (none refused, none unpickable).</summary>
    private List<int> TopUpTeam(RaidExtractor.SavedExport data, List<int> pick, int size, IReadOnlyCollection<int> refusedNow, string area)
    {
        if (pick.Count >= size) return pick;
        var types = pick.Select(id => data.Champions.FirstOrDefault(c => c.Id == id)?.BaseTypeId).ToHashSet();
        var more = data.Champions.Where(c => !pick.Contains(c.Id) && !refusedNow.Contains(c.Id) && !_unpickable.Contains(c.Id) && !_notPickable.Contains(c.Id) && !c.InBathhouse
                && !types.Contains(c.BaseTypeId) && (c.Artifacts.Count > 0 || c.Level > 1 || c.Rank > 1))
            .OrderByDescending(c => c.Artifacts.Count > 0).ThenByDescending(RaidExtractor.Autoplay.ArenaAffinityTeam.Strength)
            .DistinctBy(c => c.BaseTypeId).Take(size - pick.Count).Select(c => c.Id).ToList();
        if (more.Count > 0) log($"autoplay: {area}: the pick has {pick.Count} of {size}: {more.Count} more added");
        return [.. pick, .. more];
    }

    /// <summary>A team screen open: what it shows noted, and the area's default set when the page says so. False: the game refused a champion.</summary>
    /// <param name="key">The team's own key on the page (Ehsan 2026-11-13: Doom Tower's floors per difficulty, "doom-tower:Hard:floors"); its choice
    /// first, else the area's. The team shown is noted under both.</param>
    /// <param name="contentArea">The Content teams fight the bot's pick is built for; the area's when null.</param>
    /// <param name="simulated">The simulator's team for this stage, already geared up for it (Doom Tower bosses; 2026-11-23 13:49, BlackLord65: floor 40's
    /// simulated team was geared, then another team from the tries list fought and lost): the team that fights, also after a loss.</param>
    private async Task<bool> ApplyDefaultTeam(string area, string teamView, CancellationToken ct, string? stage = null, string? key = null, string? contentArea = null,
        IReadOnlyList<int>? simulated = null)
    {
        _trying = null;
        var teams = (key is null ? null : TeamsOf(key)) ?? TeamsOf(area);
        contentArea ??= BotTeams.ContentArea(area);
        // The bot chooses here and the stage is known (Doom Tower, Faction Wars): the team that won here, else the next one not lost here; the Content
        // teams pick first (vault champions included; Ehsan 2026-11-13).
        if (stage is not null && teams?.Default is { Mode: TeamMode.BotChooses })
        {
            var (_, _, p0) = await Read(ct);
            var (d0, gd0, _, _) = await Account(ct, stable: true);
            var tryKey = $"{area}|{stage}";
            var tried = LoadTries().GetValueOrDefault(tryKey) ?? [];
            var size = p0.TeamSlots is > 0 and var n ? n : 5;
            // At most three teams (Ehsan 2026-11-13): the needs team, the same with other fillers, the general pick; every one lost: the stage waits.
            var variants = BotTeams.Tries(d0, gd0, extractorRoot, contentArea, size);
            // Three losses in a day at a stage and it waits, whatever team would come next (2026-11-14: the Dark Fae lost four times in a day as the
            // teams changed with the gear).
            var lostToday = tried.Count(t => !t.Won && DateTime.UtcNow - t.Utc < TimeSpan.FromHours(24));
            if (lostToday >= 3 && !(tried.LastOrDefault(t => t.Won) is { } w && !tried.Any(t => !t.Won && t.Utc > w.Utc)))
            {
                log($"autoplay: {area}: {lostToday} teams lost at {stage} in the last 24 hours: waiting");
                await Back(teamView, ct);
                return false;
            }
            // The simulated team again after a loss too (a boss floor takes its key only for a win: three tries of a 60% team win 94%); the three losses a
            // day above still stop it.
            if ((simulated is { Count: > 0 } ? simulated.ToList() : TeamTries.Pick(variants, tried)) is not { } choice)
            {
                log($"autoplay: {area}: every team tried at {stage} lost: waiting");
                await Back(teamView, ct);
                return false;
            }
            // A team the game refuses (a champion not allowed on the floor, locked, or not takeable: 2026-11-21, Doom Tower floor 1 held the climb with
            // "the team was refused"): the refused champions are left out, the strongest team without them is built and tried, up to five times; every
            // free slot filled. Why each refusal is logged.
            var refusedHere = new HashSet<int>();
            for (var attempt = 0; ; attempt++)
            {
                choice = TopUpTeam(d0, choice, size, refusedHere, area);
                _trying = (tryKey, choice);
                log($"autoplay: STEP {area} {stage}: the bot's team {string.Join(", ", choice.Select(i => $"#{i}"))} ({tried.Count(t => !t.Won)} lost here so far)");
                if (choice.ToHashSet().SetEquals(p0.TeamIds ?? []) && choice.Count >= size) return true;
                try
                {
                    await SetTeam(choice, ct, teamView, true, null, choice[0]);
                    return true;
                }
                catch (LockedHeroException e) when (attempt < 4)
                {
                    refusedHere.Add(e.HeroId);
                    foreach (var (id, _) in e.Shown) refusedHere.Add(id);
                    log($"autoplay: {area} {stage}: team refused: {Who(e.HeroId)} cannot be picked here ({HeroStateName(e.State)}); not takeable now: {string.Join(", ", refusedHere.Select(Who))}; trying another team");
                    var left = d0 with { Champions = [.. d0.Champions.Where(c => !refusedHere.Contains(c.Id))] };
                    if (TeamTries.Pick(BotTeams.Tries(left, gd0, extractorRoot, contentArea, size), tried.Where(t => !t.Ids.Intersect(refusedHere).Any()).ToList()) is not { } another)
                    {
                        log($"autoplay: {area} {stage}: no other team without the refused champions");
                        await Back(teamView, ct);
                        return false;
                    }
                    choice = another;
                    p0 = (await Read(ct)).Play;
                }
                catch (LockedHeroException e)
                {
                    log($"autoplay: {area} {stage}: team refused again ({Who(e.HeroId)}: {HeroStateName(e.State)}); giving up for this turn");
                    await Back(teamView, ct);
                    return false;
                }
                catch (Exception e) when (e is not PlayStopException and not OperationCanceledException)
                {
                    throw new PlayStopException($"The team could not be set: {e.Message}. Screen dump: {DumpScreen("team not set")}");
                }
            }
        }
        var (_, _, play) = await Read(ct);
        var shown = play.TeamIds ?? [];
        NoteTeam(area, shown);
        if (key is not null) NoteTeam(key, shown);
        var (data, gd, _, _) = await Account(ct, stable: true);
        // The bot's pick (Content teams, vaults included) for a team set to "the bot picks the best".
        var pickSize = play.TeamSlots is > 0 and var slots ? slots : Math.Max(4, shown.Count);
        // Tag Team Arena: three teams of four.
        if (area == "tag-arena") pickSize = Math.Max(pickSize, 12);
        if (teams?.Default is { Mode: TeamMode.BotChooses } && BotTeams.Pick(data, gd, extractorRoot, contentArea, pickSize) is { Count: > 0 } best)
        {
            // A pick shorter than the screen (2026-11-17, Smasher8465's Tag Team Arena: the fight's needs gave 2 of 12, and Start did nothing): topped up with
            // the strongest others, geared first, then levelled, one of each type; again after each pick without a refused champion.
            List<int> TopUp(List<int> pick, IReadOnlyCollection<int> refusedNow) => TopUpTeam(data, pick, pickSize, refusedNow, area);
            best = TopUp(best, []);
            // A champion this screen will not take (2026-11-13 23:56, BlackLord65's Hydra: Dorothy, used there already, and the whole pick refused): left out
            // and the bot picks again without it, up to five times.
            var refused = new HashSet<int>();
            for (var attempt = 0; ; attempt++)
            {
                if (best.ToHashSet().SetEquals(shown)) return true;
                log($"autoplay: STEP {area}: the bot's pick {string.Join(", ", best.Select(Who))}");
                try
                {
                    await SetTeam(best, ct, teamView, true, null, area == "tag-arena" ? null : best[0]);
                    return true;
                }
                catch (LockedHeroException e) when (attempt < 4)
                {
                    refused.Add(e.HeroId);
                    foreach (var (id, _) in e.Shown) refused.Add(id);
                    log($"autoplay: {area}: not taken here: {string.Join(", ", refused.Select(Who))}; the bot picks again without them");
                    var left = data with { Champions = [.. data.Champions.Where(c => !refused.Contains(c.Id))] };
                    if (BotTeams.Pick(left, gd, extractorRoot, contentArea, pickSize) is not { Count: > 0 } next) { await Back(teamView, ct); return false; }
                    best = TopUp(next, refused);
                    shown = (await Read(ct)).Play.TeamIds ?? [];
                }
                catch (LockedHeroException)
                {
                    await Back(teamView, ct);
                    return false;
                }
            }
        }
        // An empty team screen with no team saved for it (Ehsan 2026-11-09: "when there is no team setup for an account for specific area, robot can
        // choose the team"): the strongest geared champions, as many as the screen's slots.
        // Champions a screen refused this run left out (2026-11-17, KaelStormVex's Tag Team: Thenasil, locked, refused the whole pick).
        var screenRefused = RefusedOn(teamView);
        var pickable = data.Champions.Where(c => !_unpickable.Contains(c.Id) && !_notPickable.Contains(c.Id) && !screenRefused.Contains(c.Id)).ToList();
        var pick = TeamRules.Resolve(teams, TeamVariant.Default, shown, pickable, slots: play.TeamSlots ?? 0, fillEmpty: play.TeamSlots is > 0);
        if (shown.Count == 0 && pick.Team is { Count: > 0 } chosen)
            log($"autoplay: {area}: no team on its screen and none saved: the bot chooses the {chosen.Count} strongest geared champions ({play.TeamSlots} slots)");
        if (pick.DontPlay)
        {
            log($"autoplay: {area}: a champion of the saved team is missing: not played (Teams card)");
            await Back(teamView, ct);
            return false;
        }
        if (pick.Team is not { } team || team.ToHashSet().SetEquals(shown)) return true;
        log($"autoplay: STEP {area}: the default team from the Teams card");
        // Slot 1 leads (its aura; Ehsan 2026-11-13: "it is important who sits in slot 1"); Tag Team's three teams keep their order.
        return await SetRunTeam(team, teamView, ct, leader: area == "tag-arena" || teams?.Default.Mode != TeamMode.Saved ? null : team[0], shared: false);
    }

    /// <summary>The team screen set to this team (the arena's own screen); Cursed City's remembered team is left as it was.</summary>
    private async Task SetArenaTeam(IReadOnlyList<int> team, CancellationToken ct)
    {
        var cc = _ccLastTeam;
        try { await SetTeam(team, ct, PlayTargets.TeamView); }
        finally { _ccLastTeam = cc; }
    }

    private async Task<BattleOutcome> FightArena(long userId, bool dryRun, TeamVariant variant, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var (s, _, play) = await Read(ct);
        if (!OnArena(s) || play.Arena is not { } board) throw new PlayStopException($"Expected the Classic Arena on top; the screen shows {Top(s)}.");
        var row = board.Rows.FirstOrDefault(r => r.UserId == userId) ?? throw new PlayStopException($"Opponent {userId} is not on the board.");
        if (row.Status != 0 || !row.Playable) throw new PlayStopException($"Opponent {row.Name} cannot be fought now (status {row.Status}, playable {row.Playable}).");
        // No defence team (its power reads 0; Ehsan 2026-11-07: "you need to setup defence if defence is not there, otherwise classic arena will not work"):
        // Battle does nothing until one is set. Read fresh (not the 30-minute cache): it is set once and then stays.
        // The defence's own power here (the limit uses the attack team's).
        int? defence = null;
        // Bot round 21: a defence power already read (up to 20 s ago, no gear flow since) stands; a 0 is always read again (the defence may have just been set).
        try
        {
            defence = (await game.Account.ReadStableAsync(ct, StableRead.MaxAge)).Progress?.ClassicArena?.DefensePower;
            if (defence is 0) defence = (await game.Account.ReadAsync(ct)).Progress?.ClassicArena?.DefensePower;
        }
        catch (Exception e) when (e is not OperationCanceledException) { log($"autoplay: the arena defence's power not read ({e.Message})"); }
        if (defence is 0)
            throw new PlayStopException("No Classic Arena defence team is set on this account: Battle does nothing until one is (the arena's Defence tab).");
        await ScrollTo(userId, ct);
        var who = $"{row.Name} ({row.Power:N0})";

        // The row's Battle: the team selection opens (or the game says something: out of tokens, set a defence team, ...).
        try
        {
            await Click("arena-opponent", t => t.Key == userId, (s2, _) => Top(s2) is PlayTargets.TeamView or PlayTargets.RefillView or UiState.MessageBoxView,
                $"the team selection for {who} opens", ct);
        }
        catch (PlayStopException e) when (ArenaBattleRefusal.IsRefusal(e.Message, _clickTopAfter))
        {
            // Bot round 17 (2026-11-25 17:20, 165001576, "zR BanE115 (7,550)"; also 14:04 BIGTHOLIN57): the game answered with no screen at all.
            // CurrentOpponentContext.OnStartClick only pushes a toast (this opponent is on cooldown, a champion is in quarantine, no defence team) or opens
            // a view; it never checks tokens (an empty token box opens the refill offer, handled below). The opponent is left for this board.
            var tokens = 0.0;
            try { tokens = (await ReadResourcesAsync(ct)).Tokens; } catch (Exception ex) when (ex is not OperationCanceledException) { tokens = -1; }
            var why = ArenaBattleRefusal.Describe(who, row.Status, row.Playable, row.Quarantined, tokens);
            log($"autoplay: {why}");
            return new BattleOutcome(BattleResult.Refused, why);
        }
        var after = await Settled(ct);
        if (Top(after) != PlayTargets.TeamView) await Refuse(after, $"Battle {who}", ct);

        // The quest "a team from 4 different Affinities" (Ehsan 2026-10-31): the team built from the one shown, which is saved first and
        // put back before the next arena fight. A dry run sets it and puts the old one back at once (nothing is saved without Start).
        var (_, _, teamRead) = await Read(ct);
        var shownTeam = teamRead.TeamIds ?? [];
        NoteTeam(ClassicArenaAreaId, shownTeam);
        var quest = variant != TeamVariant.Default;
        List<int>? questTeam = null;
        if (quest)
        {
            var (data0, _, _, _) = await Account(ct, stable: true);
            data0 = data0 with { Champions = [.. data0.Champions.Where(c => !_unpickable.Contains(c.Id))] };
            questTeam = TeamRules.Resolve(TeamsOf(ClassicArenaAreaId), variant, shownTeam, data0.Champions, fillEmpty: true).Team;
            // No team of four affinities on this account (2026-11-11: KaelStormVex's only Void champions are in the Bathhouse): the fight is played with
            // the arena team, so the arena goes on (it was an error that paused Classic Arena for an hour, twice a turn).
            // An affinity only in a vault (2026-11-16, Smasher8465: the quest was never done, four fights a day with the normal team): those champions taken
            // out of the vault first (as the team preparation does), then the team built again.
            if (questTeam is null && !dryRun)
            {
                var all = data0.Champions.Select(c => c with { InVault = false, InBathhouse = false }).ToList();
                if (TeamRules.Resolve(TeamsOf(ClassicArenaAreaId), variant, shownTeam, all, fillEmpty: true).Team is { } withVaults)
                {
                    var vaulted = withVaults.Where(id => data0.Champions.FirstOrDefault(c => c.Id == id) is { } c && (c.InVault || c.InBathhouse))
                        .Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
                    if (vaulted.Count > 0)
                    {
                        log($"autoplay: STEP the {variant} team needs {vaulted.Count} champion(s) from the vaults: taken out first");
                        await Back(PlayTargets.TeamView, ct);
                        await RunCommand(["vault-withdraw", .. vaulted], ct);
                        _affinityRetry = true;
                        return new BattleOutcome(BattleResult.Retry, "the 4-affinity team's champions were taken out of the vault: the fight next turn");
                    }
                }
            }
            if (questTeam is null)
            {
                log($"autoplay: no {variant} team can be built on this account, vaults included: the arena team fights (the quest stays open)");
                quest = false;
                _affinityFailed = true;
            }
        }
        var restore = !quest ? SavedArenaTeam() : null;
        if (quest)
        {
            var team = questTeam!;
            if (!dryRun && !File.Exists(ArenaTeamFile))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ArenaTeamFile)!);
                File.WriteAllText(ArenaTeamFile, System.Text.Json.JsonSerializer.Serialize(shownTeam));
            }
            log($"autoplay: STEP the {variant} team for the quest: {string.Join(", ", team.Select(i => $"#{i}"))} (the arena team was {string.Join(", ", shownTeam.Select(i => $"#{i}"))})");
            try { await SetArenaTeam(team, ct); }
            catch (LockedHeroException e)
            {
                // That champion out, the team built again next turn (the arena is not paused for it).
                _unpickable.Add(e.HeroId);
                log($"autoplay: #{e.HeroId} cannot be picked for the {variant} team (state {e.State}: busy, such as training in the Sparring Pit): left out, the team built again next turn");
                await Back(PlayTargets.TeamView, ct);
                _affinityRetry = true;
                return new BattleOutcome(BattleResult.Retry, $"#{e.HeroId} cannot be picked: the {variant} team without it next turn");
            }
            if (dryRun) await SetArenaTeam(shownTeam, ct);
        }
        else if (restore is { Count: > 0 } && !restore.ToHashSet().SetEquals(shownTeam))
        {
            log($"autoplay: STEP the arena team back after the quest fight: {string.Join(", ", restore.Select(i => $"#{i}"))}");
            await SetArenaTeam(restore, ct);
        }
        else
        {
            var pick = TeamRules.Resolve(TeamsOf(ClassicArenaAreaId), TeamVariant.Default, shownTeam, (await Account(ct, stable: true)).Data.Champions, fillEmpty: true);
            if (pick.DontPlay)
            {
                await Back(PlayTargets.TeamView, ct);
                return new BattleOutcome(BattleResult.NotStarted, "a champion of the saved team is missing: the Teams card says not to play");
            }
            if (pick.Team is { } chosen && !chosen.ToHashSet().SetEquals(shownTeam))
            {
                log($"autoplay: STEP the arena's default team: {string.Join(", ", chosen.Select(i => $"#{i}"))}");
                await SetArenaTeam(chosen, ct);
            }
        }

        if (dryRun)
        {
            var (_, _, team) = await Read(ct);
            var start = team.Targets.FirstOrDefault(t => t.Kind == "team-start");
            if (start?.Rect is { } r) Shot($"autoplay: WOULD CLICK Start vs {who} (dry run: NOT pressed)", r, always: true);
            await Back(PlayTargets.TeamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, start?.NotClickable is null && start is not null
                ? "Start shown, not pressed" : $"Start not identified: {start?.Note ?? "no team-start target"}");
        }

        await Click("team-start", null, (s2, _) => s2.Active.Any(v => BattleViews.Contains(v.Name)) || Top(s2) is PlayTargets.RefillView or UiState.MessageBoxView,
            "the battle starts", ct, within: TimeSpan.FromSeconds(25), shot: true);
        var inBattle = await ReadState(ct);
        if (!inBattle.Active.Any(v => BattleViews.Contains(v.Name))) await Refuse(inBattle, $"Start vs {who}", ct);
        log($"autoplay: battle vs {who} started");
        if (restore is not null) try { File.Delete(ArenaTeamFile); } catch (IOException) { }

        var result = (await WaitBattle(ct))?.Result;
        await LeaveResult(ct);
        var took = DateTime.UtcNow - started;
        var outcome = result?.ResultType switch { 1 => BattleResult.Victory, 2 => BattleResult.Defeat, 3 => BattleResult.Draw, _ => BattleResult.Unknown };
        return new BattleOutcome(outcome, $"{took.TotalSeconds:0} s" + (result?.EnemyPower is { } ep ? $", enemy power {ep:N0}" : "") + $", enemy {row.TeamText}");
    }

    public async Task<ArenaBoard?> RefreshArenaFreeAsync(bool dryRun, CancellationToken ct)
    {
        var (s, targets, play) = await Read(ct);
        if (!OnArena(s) || play.Arena is not { } board) throw new PlayStopException($"Expected the Classic Arena on top; the screen shows {Top(s)}.");
        if (board.FreeRefreshAvailable != true) return null; // never a paid refresh
        var before = board.Rows.Select(r => r.UserId).OrderBy(x => x).ToList();
        if (dryRun)
        {
            if (targets.FirstOrDefault(t => t.Kind == "arena-refresh") is { Rect: { } r } t) Shot($"autoplay: WOULD CLICK {t.Name} (free; dry run: NOT pressed)", r, always: true);
            return null;
        }
        await Click("arena-refresh", null, (_, lazy) => lazy().Arena is { } b && b.Loading != true && b.Rows.Count > 0
            && !b.Rows.Select(r => r.UserId).OrderBy(x => x).SequenceEqual(before), "a new board", ct, within: TimeSpan.FromSeconds(12),
            before: p => p.Arena?.FreeRefreshAvailable == true ? null : "the refresh is not free any more");
        return await Board(ct);
    }

    public async Task<int> CollectInboxTokensAsync(bool dryRun, CancellationToken ct)
    {
        // The tokens' "+" first (the refill window takes them from the inbox), then the inbox itself.
        await OpenClassicArenaAsync(ct);
        if (await RefillByPlus("Token", "Classic Arena tokens", dryRun, ct) is > 0 and var got) return got;
        if (!AutoplaySettings.Load(ExtractorOutput).Energy.RefillFor("Token").UseInbox) return 0;
        return (int)await CollectInbox(PlayTargets.IsArenaTokens, "Token", "arena tokens", dryRun, ct);
    }

    /// <summary>
    /// An inbox entry for the "left this time" set. Without its time left: that text ticks (2026-11-25 16:32 and 16:33, "Challenge Reward Silver": Collect did not take
    /// it, the entry came back as "29m" instead of "30m", was not recognised and was pressed a second time).
    /// </summary>
    public static string InboxEntryKey(InboxEntry e) => $"{e.Title}|{e.Message}|{e.Icon}";

    /// <summary>The entries the last <see cref="CollectInbox"/> really took (one left at the game's over-the-cap warning is not counted).</summary>
    private int _inboxTaken;

    /// <summary>Token resources whose last-day inbox entry sat at the cap in the last inbox visits (bot round 22); drained by <see cref="TakeCappedRefills"/>.</summary>
    private readonly HashSet<string> _cappedRefills = [];

    public IReadOnlyCollection<string> TakeCappedRefills()
    {
        var r = _cappedRefills.ToArray();
        _cappedRefills.Clear();
        return r;
    }

    /// <summary>Takes the last-day entries of one token kind (the arena spent a token, so the game accepts them; bot round 22).</summary>
    public async Task<int> CollectRefillAsync(string resource, bool dryRun, CancellationToken ct)
    {
        await CollectInbox(e => InboxCaps.TokenResource(e)?.Resource == resource && ChoreRules.ExpiresWithinADay(e.Expires), resource, $"{resource} refill in its last day", dryRun, ct);
        return _inboxTaken;
    }

    /// <summary>Collects every inbox entry <paramref name="match"/> takes; what the account gained of <paramref name="resource"/>.</summary>
    /// <summary>A booster in the inbox (XP, Silver, Energy, ...: its icon or text says "Booster" or "Boost").</summary>
    public static bool IsBooster(InboxEntry e) => System.Text.RegularExpressions.Regex.IsMatch($"{e.Title} {e.Message} {e.Icon}", "boost", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private async Task<double> CollectInbox(Func<InboxEntry, bool> asked, string resource, string what, bool dryRun, CancellationToken ct)
    {
        // Never a booster with time left (Ehsan 2026-11-17: XP boosters with 70+ days were claimed on BlackLord65; a claimed booster starts running): only in its
        // last day, whatever the caller asked for.
        // A collected entry stays listed for a moment, no longer valid (2026-11-16: "did not take it" was logged while the game had taken it): not counted.
        bool match(InboxEntry e) => e.Valid != false && asked(e) && (!IsBooster(e) || ChoreRules.ExpiresWithinADay(e.Expires));
        _inboxTaken = 0;
        var resources = new Dictionary<string, double>((await game.Account.ReadAsync(ct)).Account.Resources);
        var before = resources.GetValueOrDefault(resource);
        await GoHomeAsync(ct);
        await Click("village-inbox", null, (s2, _) => Has(s2, PlayTargets.InboxView), "the inbox opens", ct);
        await Pause(1500, ct);
        // The list is built after the dialog (2026-11-08 07:52: read with 0 entries while five Classic Arena refills were there): waited for, up to 8 s.
        for (var wait = 0; wait < 16 && (await Read(ct)).Play.Inbox.Count == 0; wait++) await Pause(500, ct);
        // Entries left this time (over a cap, or Collect did not take them): skipped, the next ones collected (2026-11-16, Smasher8465: one capped Quest
        // Reward stopped the whole inbox and eleven free gifts stayed).
        var left = new HashSet<string>();
        var capSaid = new HashSet<string>();
        static string KeyOf(InboxEntry e) => InboxEntryKey(e);
        for (var n = 0; n < 20; n++)
        {
            var (_, _, play) = await Read(ct);
            // Bot round 22: an entry in its last day that the game refuses at the cap is reported (RefillGate): the arena spends a token first, then takes it.
            if (n == 0)
                foreach (var e in play.Inbox.Where(e => e.Valid != false && ChoreRules.ExpiresWithinADay(e.Expires) && InboxCaps.AtCap(e, resources) is not null))
                    if (InboxCaps.TokenResource(e) is { } tr) _cappedRefills.Add(tr.Resource);
            // The soonest to expire first (Ehsan 2026-11-08: "many of them about to expire").
            // A token entry with its resource at the cap is refused by the game with a toast (bot round 19: InboxCaps); not pressed, said once.
            foreach (var capped in play.Inbox.Where(e => match(e) && InboxCaps.AtCap(e, resources) is not null && capSaid.Add(KeyOf(e))))
                log($"autoplay: inbox: [{capped.Title}|{capped.Message}|{capped.Icon}|{capped.Expires}] not pressed: {InboxCaps.AtCap(capped, resources)}; the arena spends them first, a later visit takes it");
            var entry = play.Inbox.Where(e => match(e) && e.Collect?.NotClickable is null && !left.Contains(KeyOf(e)) && InboxCaps.AtCap(e, resources) is null).OrderBy(e => ChoreRules.MinutesLeft(e.Expires) ?? double.MaxValue).FirstOrDefault();
            if (entry is null)
            {
                if (n == 0 && capSaid.Count == 0) log($"autoplay: inbox: no {what} ({play.Inbox.Count} entries: {string.Join("; ", play.Inbox.Select(e => $"[{e.Title}|{e.Message}|{e.Icon}|{e.Expires}]").Take(10))}). Screen dump: {DumpScreen("inbox")}");
                break;
            }
            if (dryRun)
            {
                Shot($"autoplay: WOULD CLICK {entry.Collect!.Name} (dry run: NOT pressed)", entry.Collect.Rect!.Value, always: true);
                break;
            }
            var count = play.Inbox.Count(match);
            // An entry the game keeps after Collect (2026-11-06: KaelStormVex's energy gifts, twice; the turn's error paused its energy farming): logged and
            // left, not the turn's error.
            try
            {
                await Click("inbox-collect", t => t.Id == entry.Collect!.Id, (s2, lazy) => Top(s2) != PlayTargets.InboxView || lazy().Inbox.Count(match) < count,
                    $"\"{entry.Title}\" is collected", ct);
            }
            catch (PlayStopException e)
            {
                log($"autoplay: inbox: Collect on [{entry.Title}|{entry.Message}|{entry.Icon}] did not take it ({e.Message}); left in the inbox. Screen dump: {DumpScreen("inbox collect")}");
                left.Add(KeyOf(entry));
                continue;
            }
            // The game's "the most is 10: claiming loses the rest" (MissingResourceOverlay, 2026-11-10 07:51: closed and claimed again ten times): closed, the
            // entry left in the inbox, nothing more of it claimed now (the tokens are spent first, the next inbox check claims it).
            var s3 = await Settled(ct);
            if (Top(s3) == "MissingResourceOverlay")
            {
                // An entry in its last two hours is claimed anyway (bot round 32, owner 26 Nov: "losing 1 is better than it expiring"): the overlay's OK runs the claim.
                if (InboxLoss.Accept(entry))
                {
                    var had = resources.GetValueOrDefault(InboxCaps.TokenResource(entry)!.Value.Resource);
                    try
                    {
                        await Click("inbox-accept-loss", null, (s2, _) => Top(s2) != "MissingResourceOverlay", "the claim with the loss is accepted", ct, within: TimeSpan.FromSeconds(8));
                        resources = new Dictionary<string, double>((await game.Account.ReadAsync(ct)).Account.Resources);
                        _inboxTaken++;
                        log($"autoplay: inbox: claimed [{entry.Title}|{entry.Message}|{entry.Icon}|{entry.Expires}] with the loss (it expires in {entry.Expires}): "
                            + InboxLoss.Lost(entry, had, resources.GetValueOrDefault(InboxCaps.TokenResource(entry)!.Value.Resource)));
                        continue;
                    }
                    catch (PlayStopException e)
                    {
                        log($"autoplay: inbox: the OK of the cap warning was not pressed ({e.Message}); the entry is left. Screen dump: {DumpScreen("missing resource overlay")}");
                    }
                }
                await Back("MissingResourceOverlay", ct);
                log($"autoplay: inbox: [{entry.Title}|{entry.Message}] would go over the cap (the game warns some would be lost): left in the inbox, the next one");
                left.Add(KeyOf(entry));
                continue;
            }
            _inboxTaken++;
            // What it filled changes the cap check of the next token entry.
            if (InboxCaps.TokenResource(entry) is not null) resources = new Dictionary<string, double>((await game.Account.ReadAsync(ct)).Account.Resources);
            log($"autoplay: inbox: collected [{entry.Title}|{entry.Message}|{entry.Icon}|{entry.Expires}] ({(InboxCaps.TokenResource(entry) is null ? what : InboxCaps.Describe(entry))})");
            if (Top(s3) == "GachaChestOverlay") { await CloseChestWindow(ct); s3 = await ReadState(ct); }
            if (Top(s3) is { } top && top != PlayTargets.InboxView && top.EndsWith("Overlay", StringComparison.Ordinal)) await Back(top, ct);
        }
        await GoHomeAsync(ct);
        var after = (await game.Account.ReadAsync(ct)).Account.Resources.GetValueOrDefault(resource);
        return Math.Max(0, Math.Round(after - before));
    }

    /// <summary>
    /// What Auto Play sees now, read only (autoplay-explore): the views, every play target and way back with whether it may be clicked
    /// and why, the arena board, the HUD counters and the inbox entries. For checking the target rules on a live screen.
    /// </summary>
    public List<string> Explore()
    {
        var (s, targets, play) = ReadSync();
        if (s is null) return ["The UI state could not be read."];
        var lines = new List<string> { $"top: {Top(s)}   battle: {(s.InBattle ? "yes" : "no")}   views: {string.Join(", ", s.Active.Where(v => v.Visible && !v.Name.EndsWith("NotificationsView", StringComparison.Ordinal)).Select(v => v.Name))}", "" };
        lines.Add("targets (Auto Play clicks only these kinds):");
        foreach (var t in targets.Where(t => Allowed.Contains(t.Kind)).OrderBy(t => t.View).ThenBy(t => t.Kind))
            lines.Add($"  {t.Kind,-15} {t.Name,-44} {t.View,-28} {t.Rect?.ToString() ?? "-",-22} {t.NotClickable ?? "ok"}{(t.Note is { } n ? $"   [{n}]" : "")}");
        if (play.Arena is { } a)
        {
            lines.Add("");
            lines.Add($"arena board: tab {a.Tab?.ToString() ?? "?"}, loading {a.Loading?.ToString() ?? "?"}, free refresh {(a.FreeRefreshAvailable == true ? "available" : $"not now ({a.FreeRefreshText ?? "?"})")}");
            foreach (var r in a.Rows)
                lines.Add($"  {r.Name,-22} power {r.Power,9:N0}  status {r.Status}  {(r.Playable ? "playable" : "not playable")}{(r.Quarantined ? ", quarantine" : "")}  {r.TeamText}  team power text \"{r.TeamPowerText}\"  battle: {r.Battle?.NotClickable ?? "ok"}");
        }
        if (play.AutoOn is { } auto) lines.Add($"battle: auto {(auto ? "on" : "off")}");
        if (play.CcDifficulty is { } ccd) lines.Add($"cursed city map: difficulty {ccd} (1 Normal, 2 Hard, 3 Brutal)");
        if (play.Result is { } res) lines.Add($"result: type {res.ResultType} (1 victory, 2 defeat, 3 draw), enemy {res.EnemyName} power {res.EnemyPower:N0}");
        if (play.Hud.Count > 0)
        {
            lines.Add("");
            lines.Add("HUD counters:");
            foreach (var h in play.Hud) lines.Add($"  {h.Resource,-14} \"{h.Value}\"   next: \"{h.Timer}\" → {GameText.TimeLeft(h.Timer)?.ToString() ?? "-"}");
        }
        if (play.Inbox.Count > 0)
        {
            lines.Add("");
            lines.Add("inbox:");
            foreach (var e in play.Inbox) lines.Add($"  {(PlayTargets.IsArenaTokens(e) ? "TOKENS " : "       ")}\"{e.Title}\" / \"{e.Message}\" icon {e.Icon}  collect: {e.Collect?.NotClickable ?? "ok"}");
        }
        if (play.Notes.Count > 0)
        {
            lines.Add("");
            lines.Add("read problems:");
            lines.AddRange(play.Notes.Select(n => "  " + n));
        }
        return lines;
    }

    // ------------------------------------------------------------------ flow pieces

    /// <summary>The board as the activity sees it, once the battle tab has loaded (at most 10 s).</summary>
    private readonly HashSet<(long, string)> _loggedOpponents = [];

    private async Task<ArenaBoard> Board(CancellationToken ct)
    {
        for (var i = 0; i < 20; i++)
        {
            var (s, targets, play) = await Read(ct);
            if (!OnArena(s)) throw new PlayStopException($"Expected the Classic Arena on top; the screen shows {Top(s)}.");
            if (play.Arena is { Tab: { } tab } && tab != 0)
            {
                await Click("arena-tab", t => t.Id == 0, (_, lazy) => lazy().Arena?.Tab == 0, "the battle tab is on", ct);
                continue;
            }
            if (play.Arena is { Loading: not true } b && b.Rows.Count > 0)
            {
                var rows = b.Rows.Where(r => r.Battle?.Active == true).DefaultIfEmpty().Where(r => r is not null).Select(r => r!).ToList();
                if (rows.Count == 0) rows = b.Rows;
                var left = GameText.TimeLeft(b.FreeRefreshText);
                foreach (var r in rows.DistinctBy(r => r.UserId))
                    if (_loggedOpponents.Add((r.UserId, r.TeamText)))
                        log($"autoplay: arena opponent {r.Name ?? "?"} ({r.UserId}) power {r.Power:N0}: {r.TeamText}");
                return new ArenaBoard(DateTime.UtcNow, [.. rows.DistinctBy(r => r.UserId).Select(r => new ArenaOpponentInfo(r.UserId, r.Name, r.Power,
                    r.Status switch { 1 => OpponentStatus.Defeated, 2 => OpponentStatus.Won, _ => OpponentStatus.None }, r.Playable && !r.Quarantined))],
                    b.FreeRefreshAvailable == true, left, await MyArenaPower(ct),
                    rows.Where(r => r.Team is { Count: > 0 }).DistinctBy(r => r.UserId).ToDictionary(r => r.UserId, r => new ArenaEnemyTeam(
                        [.. r.Team!.Select(h => new ArenaEnemyHero(h.Slot, h.TypeId, h.Level, h.Grade, h.DoubleAscend, h.Build is { } bd
                            ? new ArenaEnemyBuild(bd.Percent, bd.Flat, [.. bd.OwnSkills.Select(x => new SkillLevel(x.Id, x.Level))], [.. bd.ExtraSkills.Select(x => new SkillLevel(x.Id, x.Level))], bd.MasteryIds, bd.HasGear) : null))],
                        r.LeaderSlot, r.Power)));
            }
            await Pause(500, ct);
        }
        throw new PlayStopException("The Classic Arena board did not load in 10 s (no opponent rows read).");
    }

    /// <summary>Wheel-scrolls the board until the opponent's Battle button is fully visible (at most 12 turns).</summary>
    private async Task ScrollTo(long userId, CancellationToken ct, string kind = "arena-opponent")
    {
        for (var i = 0; i < 12; i++)
        {
            var (_, targets, _) = await Read(ct);
            var mine = targets.FirstOrDefault(t => t.Kind == kind && t.Key == userId);
            if (mine is null) throw new PlayStopException($"Opponent {userId} has no Battle target on the board.");
            if (mine.NotClickable is null) return;
            if (mine.Rect is null || mine.Interactable is null) throw new PlayStopException($"Opponent {userId}'s Battle button: {mine.NotClickable} ({mine.Note}).");
            var shown = targets.Where(t => t.Kind == kind && t.FullyVisible && t.Rect is not null).Select(t => t.Rect!.Value).ToList();
            if (shown.Count == 0) throw new PlayStopException("No opponent row is fully shown to scroll from.");
            var cx = shown.Average(r => r.Center.X);
            var cy = shown.Average(r => r.Center.Y);
            var (w, why) = GameWindow.Find();
            if (w is null) throw new PlayStopException(why!);
            var down = mine.Rect.Value.Center.Y > cy;
            // The wheel first; a board that does not follow it is dragged (2026-11-01, as the Tag Team board).
            if (i < 5)
            {
                if (MouseInput.Wheel(w, cx, cy, down ? -2 : 2) is { } notSent) throw new PlayStopException("Not scrolled: " + notSent);
            }
            else
            {
                var dy = Math.Clamp(mine.Rect.Value.Center.Y - cy, -w.Client.Height * 0.3f, w.Client.Height * 0.3f);
                if (MouseInput.Drag(w, cx, cy + dy / 2, cx, cy - dy / 2) is { } notDragged) throw new PlayStopException("Not dragged: " + notDragged);
            }
            log($"autoplay: scrolled the board {(down ? "down" : "up")} towards opponent {userId}");
            await Task.Delay(400, ct);
        }
        throw new PlayStopException($"Opponent {userId} not reachable by scrolling.");
    }

    /// <summary>A battle (other than an arena round or a long boss fight) that runs this long has stalled: skipped. Dungeon runs took 9-10 minutes at x1.</summary>
    private string? _stall;

    /// <summary>The last battle that was ended as stuck (BattleStall): its note, once; the area holds the stage for the day.</summary>
    public string? TakeStall() { var s = _stall; _stall = null; return s; }

    /// <summary>Waits for the battle to end (no input but the Auto button, once, when auto is off); the result screen's read, if any.</summary>
    private async Task<PlayScan?> WaitBattle(CancellationToken ct, string resultView = PlayTargets.ArenaResultView)
    {
        using var _ = ClickTiming.Time("battle wait (outer)");
        return await WaitBattleCore(ct, resultView);
    }

    private async Task<PlayScan?> WaitBattleCore(CancellationToken ct, string resultView)
    {
        var until = DateTime.UtcNow + TimeSpan.FromMinutes(20); // dungeon runs took 9-10 minutes at x1 (2026-10-30)
        // An arena round that stalls (healers on both sides, 2026-11-01: 20 minutes in round 1 of 3) is skipped: a defeat, the rest of the game goes on.
        // Tag Team Arena its own (Ehsan 2026-11-17: "skip battle if it is more than 2 minutes").
        var rules = AutoplaySettings.Load(ExtractorOutput).Rules;
        var skipMinutes = resultView == "BattleFinishArena3x3Dialog" ? rules.TagRoundSkipMinutes : rules.ArenaRoundSkipMinutes;
        var skipAt = skipMinutes > 0 && resultView is PlayTargets.ArenaResultView or "BattleFinishArena3x3Dialog" ? DateTime.UtcNow + TimeSpan.FromMinutes(skipMinutes) : (DateTime?)null;
        // Auto checked all battle long, not once (Ehsan 2026-11-17: Tag Team ran on manual; each of its three rounds starts with auto off): a few seconds
        // between tries, the battle never stopped for it.
        var autoCheckAt = DateTime.MinValue;
        var speedTries = 0;
        var atX2 = false;
        // Any other battle that never ends (2026-11-24, Ehsan: "we are not handling infinite loops in the game when the enemy and our team have similar
        // power and can not eliminate each other"): each battle of a run (Super Raid counts them) gets StallMinutes; the long boss fights (Clan Boss,
        // Hydra, Chimera) are left alone. The skip is a defeat; the run goes on with the next battle or area.
        var pveSkip = skipAt is null;
        var skipLate = DateTime.MinValue;   // a skip's pause menu that may still open
        string? battleCount = null;
        var battleStart = DateTime.UtcNow;
        var infoAt = DateTime.MinValue;
        while (DateTime.UtcNow < until)
        {
            // The account taken by another device mid-battle (2026-11-13 15:40: the bot waited 20 minutes behind the box): this account's turn ends.
            if (SessionTaken() is { } taken) throw new PlayStopException(taken);
            await Task.Delay(500, ct);
            var s = await ReadState(ct);
            // A tutorial step or a level-up in the middle of a battle (a new account's 1-7, 2026-11-03) holds it until it is answered.
            if (Top(s) == "WizardView" || TapAway(Top(s))) { await DismissLevelUp(ct); continue; }
            if (Has(s, resultView))
            {
                await Task.Delay(1200, ct); // the result's numbers fill in
                var (_, _, play) = await Read(ct);
                return play;
            }
            // Live Arena's result overlay before its result dialog (2026-11-05: the bot waited 20 minutes on it): tapped on, the dialog comes next.
            if (Top(s) == "LiveArenaBattleFinishOverlay" && resultView != "LiveArenaBattleFinishOverlay")
            {
                await Task.Delay(1500, ct);
                try { await Click("back", t => t.View == "LiveArenaBattleFinishOverlay", (s2, _) => Top(s2) != "LiveArenaBattleFinishOverlay", "the result overlay closes", ct, within: TimeSpan.FromSeconds(8)); }
                catch (PlayStopException e) { log($"autoplay: the live arena result overlay did not close ({e.Message}); waiting"); }
                continue;
            }
            if (!s.InBattle) return null; // the battle ended somewhere else (the game moved on)
            // The battle paused by a stray click (2026-12-03 07:33, 165078741: the Auto click opened the pause menu and the arena battle sat paused for
            // 15 minutes; the round skip then could not find Pause): Resume. The bot's own skips open this menu inside their own clicks, never here.
            // The pause menu of the bot's own skip, opened after the skip gave up waiting (13 Dec 15:42, Eli1990: the menu came after 6 s, the wait
            // resumed it, and the round went on): the skip goes on.
            if (Top(s) == "BattlePauseDialog" && DateTime.UtcNow < skipLate)
            {
                skipLate = DateTime.MinValue;
                try
                {
                    await Click("battle-giveup", null, (s2, _) => Top(s2) == UiState.MessageBoxView, "Skip Battle", ct, within: TimeSpan.FromSeconds(12));
                    await Task.Delay(500, ct);
                    await PressYes("the skip confirmed", ct);
                    log("autoplay: the skip's pause menu came late: the round is skipped");
                }
                catch (PlayStopException e) { log($"autoplay: the late skip did not go through ({e.Message})"); }
                continue;
            }
            if (Top(s) == "BattlePauseDialog")
            {
                try { await Click("battle-resume", null, (s2, _) => Top(s2) != "BattlePauseDialog", "the battle resumes", ct, within: TimeSpan.FromSeconds(6)); log("autoplay: the battle was paused (pause menu open): resumed"); }
                catch (PlayStopException e) { log($"autoplay: the paused battle did not resume ({e.Message})"); }
                continue;
            }
            // Between two Tag Team rounds (2026-11-17, BlackLord65: the series' first round ended at 2 minutes and the skip met this screen): the next
            // round gets its own limit from here.
            if (skipAt is not null && Top(s) is { } between && between.Contains("BetweenRounds", StringComparison.Ordinal))
            {
                skipAt = DateTime.UtcNow + TimeSpan.FromMinutes(skipMinutes);
                continue;
            }
            if (skipAt is { } skip && DateTime.UtcNow >= skip && Has(s, PlayTargets.BattleHudView) && !s.UiBlocked)
            {
                log($"autoplay: this arena round has run {skipMinutes} minutes: skipping it");
                skipAt = DateTime.UtcNow + TimeSpan.FromMinutes(skipMinutes); // the next round's own limit
                try
                {
                    await Click("battle-pause", null, (s2, _) => Top(s2) == "BattlePauseDialog", "the pause menu", ct, within: TimeSpan.FromSeconds(12));
                    await Task.Delay(500, ct);
                    await Click("battle-giveup", null, (s2, _) => Top(s2) == UiState.MessageBoxView, "Skip Battle", ct, within: TimeSpan.FromSeconds(6));
                    await Task.Delay(500, ct);
                    await PressYes("the skip confirmed", ct);
                }
                // The round ended under the click (or the pause menu did not open): the battle goes on, watched as before (auto, the result).
                catch (PlayStopException e) { log($"autoplay: the round was not skipped ({e.Message}); the battle goes on"); skipLate = DateTime.UtcNow + TimeSpan.FromSeconds(90); }
                until = DateTime.UtcNow + TimeSpan.FromMinutes(20);
                continue;
            }
            if (pveSkip && DateTime.UtcNow >= infoAt && Has(s, PlayTargets.BattleHudView) && !s.UiBlocked)
            {
                infoAt = DateTime.UtcNow + TimeSpan.FromSeconds(15);
                var (_, bt, _) = await Read(ct);
                if (bt.FirstOrDefault(t => t.Kind == "battle-info")?.Note is { } info)
                {
                    if (info.EndsWith("boss 1", StringComparison.Ordinal)) pveSkip = false;
                    else if (info != battleCount)
                    {
                        // A new battle of the run: its own limit, and the run's overall wait goes on from here.
                        (battleCount, battleStart) = (info, DateTime.UtcNow);
                        until = DateTime.UtcNow + TimeSpan.FromMinutes(20);
                    }
                    // The count not read: a Super Raid run cannot be told from one long battle, so nothing is skipped.
                    else if (BattleStall.Stalled(info, battleStart, DateTime.UtcNow, atX2))
                    {
                        log($"autoplay: this battle ({info}) has made no progress for {BattleStall.Limit(atX2).TotalMinutes:0} minutes (neither side can win): ended through Pause, Skip Battle, Yes; the stage is held for the day");
                        _stall = info;
                        try
                        {
                            await Click("battle-pause", null, (s2, _) => Top(s2) == "BattlePauseDialog", "the pause menu", ct, within: TimeSpan.FromSeconds(6));
                            await Task.Delay(500, ct);
                            await Click("battle-giveup", null, (s2, _) => Top(s2) == UiState.MessageBoxView, "Skip Battle", ct, within: TimeSpan.FromSeconds(6));
                            await Task.Delay(500, ct);
                            await PressYes("the skip confirmed", ct);
                        }
                        catch (PlayStopException e) { log($"autoplay: the battle was not skipped ({e.Message}); the battle goes on"); }
                        battleStart = DateTime.UtcNow;
                        until = DateTime.UtcNow + TimeSpan.FromMinutes(20);
                        continue;
                    }
                }
            }
            // Another battle's result screen (a name not known for this battle; 2026-10-31 the Iron Twins' waited 20 minutes): the end too.
            if (Top(s) is { } other && other.StartsWith("BattleFinish", StringComparison.Ordinal) && other != resultView)
            {
                log($"autoplay: the battle ended on {other} (expected {resultView})");
                await Task.Delay(1200, ct);
                var (_, _, play) = await Read(ct);
                await LeaveResult(ct, other);
                return play with { Pve = play.Pve ?? new PveResultRead(null, null, null, null) };
            }
            if (DateTime.UtcNow >= autoCheckAt && Has(s, PlayTargets.BattleHudView) && !s.UiBlocked)
            {
                autoCheckAt = DateTime.UtcNow + TimeSpan.FromSeconds(4);
                var (_, _, play) = await Read(ct);
                if (play.AutoOn == false)
                {
                    try
                    {
                        await Click("battle-auto", null, (_, lazy) => lazy().AutoOn == true, "auto is on", ct, view: PlayTargets.BattleHudView);
                        log("autoplay: auto switched on");
                    }
                    catch (PlayStopException e) { log($"autoplay: auto not switched on ({e.Message}); tried again in a moment"); }
                }
            }
            // Battle speed x2 (Ehsan 2026-10-30: the most the game offers); tried twice at most, a battle never stops for it.
            if (speedTries < 2 && Has(s, PlayTargets.BattleHudView) && !s.UiBlocked)
            {
                var (_, targets, _) = await Read(ct);
                var speed = targets.FirstOrDefault(t => t.Kind == "battle-speed");
                if (speed is null || AtX2(speed.Note)) { speedTries = 2; atX2 = speed is not null; }
                else if (speed.NotClickable is not null) { speedTries = 2; log($"autoplay: the speed button is not identified ({speed.Note}; {speed.NotClickable})"); }
                else
                {
                    speedTries++;
                    try
                    {
                        await Click("battle-speed", null, (_, lazy) => AtX2(lazy().Targets.FirstOrDefault(t => t.Kind == "battle-speed")?.Note), "speed x2", ct,
                            view: PlayTargets.BattleHudView, within: TimeSpan.FromSeconds(4));
                        log("autoplay: speed x2");
                        atX2 = true;
                        speedTries = 2;
                    }
                    catch (PlayStopException e) { log($"autoplay: speed not set to x2 ({e.Message})"); }
                }
            }
        }
        throw new PlayStopException("The battle did not end in 20 minutes.");
    }

    private (DateTime At, int? Power) _myArenaPower;

    /// <summary>My Classic Arena attack team's power (read at most every 30 minutes; the defence's when no attack team was seen yet; null when unknown).</summary>
    private async Task<int?> MyArenaPower(CancellationToken ct)
    {
        if (DateTime.UtcNow - _myArenaPower.At < TimeSpan.FromMinutes(30)) return _myArenaPower.Power;
        int? power = null;
        try
        {
            // The attack team's power, not the defence's (Ehsan 2026-11-17: "with up to my power it is not up to defence team power, it is up to attack
            // team power"; the referral accounts keep weak defences on purpose): the team last seen on the arena's team screen, its champions' power summed.
            // No attack team seen yet: null, so the limit is the setting's fixed number (never the defence's power: Ehsan 2026-12-04, the defence holds
            // one champion on purpose and its power would block every opponent).
            power = ArenaRules.AttackPower((await Account(ct)).Data, ExtractorOutput);
        }
        catch (Exception e) when (e is not OperationCanceledException) { log($"autoplay: my arena power not read ({e.Message})"); }
        _myArenaPower = (DateTime.UtcNow, power);
        return power;
    }

    /// <summary>The speed button's note says x2 ("speed x2 (2)"; the string's form to confirm live).</summary>
    private static bool AtX2(string? note) => note is { } n && System.Text.RegularExpressions.Regex.IsMatch(n, @"^speed \S*2");

    /// <summary>A result screen left by its way back (the arena's tap bar; else its back/return element, never Replay or Next).</summary>
    /// <summary>
    /// The account's level-up screen (a new account levels every few battles, 2026-11-03) over whatever was open: it has no button and closes on a tap, here in
    /// its top middle, where the result screen under it has no button (2026-11-03: a tap lower opened a champion of the result).
    /// </summary>
    private static bool TapAway(string? top) => top is "LevelUpOverlay" || top?.EndsWith("IntroOverlay", StringComparison.Ordinal) == true;

    /// <summary>
    /// What a new account puts on top, in any order (2026-11-03): the game's tutorial (Next, else where its arrow points), the account's level-up and a new
    /// feature's intro (no button: tapped at the top middle, where the screen under them has no button; a tap lower opened a champion of a result).
    /// </summary>
    private async Task DismissLevelUp(CancellationToken ct)
    {
        for (var i = 0; i < 30; i++)
        {
            var (st, targets, _) = await Read(ct);
            var top = Top(st);
            // The tutorial's arrow or Next over another screen counts too (2026-11-09, the third account's newly opened Chimera: the tutorial lay over the
            // Clan Boss screen, not on top, and swallowed every click on Close; Ehsan: "the game forces you to click on specific areas one after another").
            if (top == "WizardView" || targets.Any(t => t.Kind is "wizard-next" or "wizard-arrow"))
            {
                var step = targets.FirstOrDefault(t => t.Kind == "wizard-next") ?? targets.FirstOrDefault(t => t.Kind == "wizard-arrow");
                if (step is null) { log($"autoplay: a tutorial step with no Next and no arrow. Screen dump: {DumpScreen("tutorial")}"); return; }
                Shot($"autoplay: tutorial: {step.Name}", step.Rect!.Value, always: true);
                await Click(step.Kind, null, (_, _) => true, step.Name, ct);
            }
            else if (TapAway(top))
            {
                var (w, why) = GameWindow.Find();
                if (w is null) throw new PlayStopException(why!);
                if (MouseInput.EnsureForeground(w) is { } behind) throw new PlayStopException(behind);
                if (MouseInput.Click(w, w.Client.Width / 2f, w.Client.Height * 0.07f, new Random()) is { } notSent) throw new PlayStopException(notSent);
                log($"autoplay: tapped {top} away");
            }
            else return;
            await Pause(1500, ct);
        }
    }

    /// <summary>What a result screen has over it (the account's level-up, a drop, a feature unlocked) closed; the result itself stays.</summary>
    private async Task ClearOverResult(CancellationToken ct, string view)
    {
        await DismissLevelUp(ct);
        for (var i = 0; i < 4 && await ReadState(ct) is var st && Has(st, view) && Top(st) is { } over && over != view; i++)
        {
            try { await Back(over, ct); }
            catch (PlayStopException)
            {
                var (w, why) = GameWindow.Find();
                if (w is null) throw new PlayStopException(why!);
                if (MouseInput.Click(w, w.Client.Width / 2f, w.Client.Height * 0.07f, new Random()) is { } notSent) throw new PlayStopException(notSent);
                log($"autoplay: tapped {over} away");
            }
            await Pause(1200, ct);
            await DismissLevelUp(ct);
        }
    }

    private async Task LeaveResult(CancellationToken ct, string view = PlayTargets.ArenaResultView)
    {
        await DismissLevelUp(ct);
        // A window over the result (a champion's drop, a feature unlocked, 2026-11-03): its own close, else a tap at the top middle.
        for (var i = 0; i < 4 && await ReadState(ct) is var st && Has(st, view) && Top(st) is { } over && over != view; i++)
        {
            try { await Back(over, ct); }
            catch (PlayStopException)
            {
                var (w, why) = GameWindow.Find();
                if (w is null) throw new PlayStopException(why!);
                if (MouseInput.Click(w, w.Client.Width / 2f, w.Client.Height * 0.07f, new Random()) is { } notSent) throw new PlayStopException(notSent);
                log($"autoplay: tapped {over} away");
            }
            await Pause(1200, ct);
            await DismissLevelUp(ct);
        }
        if (!Has(await ReadState(ct), view)) return; // already left (WaitBattle leaves a result screen it did not expect)
        var (_, now, _) = await Read(ct);
        var kind = now.Any(x => x.Kind == "result-close" && x.View == view) ? "result-close" : "back";
        // The Classic Arena's result has two pages: BattleFinishArenaDialogContext.OnContinueClick turns the Reward and League page into the Stats page
        // (_dialogState 0 -> 1) and only the next tap closes it (1 -> CloseImpl, which opens the ArenaDialog by routing, with the UI blocked meanwhile).
        // Round 1 gave the first tap 2 s and sent the second at once, three taps in all; 2026-11-25 11:04 (165181897): all three came to nothing ("After clicking
        // arena result: Return to Arena, expected the result screen closes; the screen shows BattleFinishArenaDialog"): a tap during the page's animations
        // or while the UI is blocked is lost without a sound, so three taps are too few. Round 9: each tap waits for the UI to be ready first (the block
        // counter at 0, the screen alike on two reads), then its answer is the page turning (_dialogState read) or the dialog gone; a tap that did neither
        // is sent again, up to six, a little later each time; only the page-1 tap gets the long wait (the routing).
        if (view == PlayTargets.ArenaResultView) { await LeaveArenaResult(kind, view, ct); await Settled(ct); return; }
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Click(kind, null, (s2, _) => !Has(s2, view), "the result screen closes", ct, view: view, within: TimeSpan.FromSeconds(6));
                break;
            }
            catch (PlayStopException) when (attempt < 3)
            {
                log($"autoplay: the result screen is still open; tapping again ({attempt + 1} of 3)");
                await Task.Delay(1500 * attempt, ct);
            }
        }
        await Settled(ct);
    }

    /// <summary>The Classic Arena result's two pages closed (see <see cref="LeaveResult"/>): up to six taps, each after the UI is ready, each judged by the page turning or the dialog closing.</summary>
    private async Task LeaveArenaResult(string kind, string view, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (ready, ok, looks) = await Readiness.WaitAsync(() => ReadState(ct), ms => Task.Delay(ms, ct), () => clock.ElapsedMilliseconds);
            if (!Has(ready, view)) return;
            if (!ok) log($"autoplay: the arena result was not at rest after {clock.ElapsedMilliseconds} ms ({looks} looks); tapping anyway");
            var (_, now, play) = await Read(ct);
            var page = play.Result?.DialogState;
            if (!now.Any(x => x.Kind == kind && x.View == view)) { if (!Has(await ReadState(ct), view)) return; kind = "back"; }
            try
            {
                await Click(kind, null, (s2, scan) => !Has(s2, view) || page == 0 && scan().Result?.DialogState is 1, "the result screen closes or turns to its second page", ct, view: view,
                    within: TimeSpan.FromSeconds(page == 1 || page is null && attempt >= 3 ? 6 : 2.5));
                if (!Has(await ReadState(ct), view)) return;
            }
            catch (PlayStopException e) when (attempt < 6 && e.Message.StartsWith("After clicking", StringComparison.Ordinal))
            {
                log($"autoplay: the arena result did not answer the tap (page {(page?.ToString() ?? "?")}); tapping again ({attempt + 1} of 6)");
                await Task.Delay(250 * attempt, ct);
            }
        }
    }

    /// <summary>A screen's back or close element (its own; an overlay's BTN_Close1).</summary>
    private async Task Back(string view, CancellationToken ct)
    {
        // The Shop (its view is BankOverlay) can be too big to read and ignores a posted Esc in Use the PC mode (2026-11-26 18:06): a real Esc, nothing on it pressed.
        if (view == "BankOverlay")
        {
            if (Game.Window.GameWindow.Find().Window is { } bw) Input.MouseInput.SendRealEscape(bw);
            await Pause(1200, ct);
            if (Top(await ReadState(ct)) == "BankOverlay") throw new PlayStopException("BankOverlay: a real Esc did not close it.");
            return;
        }
        var (_, targets, _) = await Read(ct);
        // The champion screen's close is its own kind (2026-11-24, 165078741: HeroesInfoOverlay over a dungeon result, "back: not on screen", the bot
        // looped on going home): used when the screen has no dialog close.
        var kind = targets.Any(t => t.View == view && t.Kind == "dialog-close" && t.NotClickable is null) ? "dialog-close"
            : !targets.Any(t => t.View == view && t.Kind == "back" && t.NotClickable is null) && targets.Any(t => t.View == view && t.Kind == "screen-close" && t.NotClickable is null) ? "screen-close"
            : "back";
        try { await Click(kind, null, (s2, _) => Top(s2) != view, $"{view} closes", ct, view: view); }
        catch (PlayStopException e) when (e.Message.Contains("outside the client area", StringComparison.Ordinal))
        {
            // Its close is off the window: the game's back key instead (Esc closes the screen on top, nothing else).
            if (Game.Window.GameWindow.Find().Window is not { } w || Input.MouseInput.SendEscape(w) is { } why) throw;
            log($"autoplay: {view}: its close is off the window ({e.Message}): Esc sent");
            await Pause(1200, ct);
            // Up to 4 s more and one more Esc (10 Dec 17:50, 165181897: the third summon's PortalHeroInfoDialog was still there 1.2 s after its Esc; Mystery
            // shards paused until tomorrow, 15 times on the accounts): an animation can hold the screen a moment.
            for (var i = 0; i < 4 && Top(await ReadState(ct)) == view; i++)
            {
                // A real Esc this time (11 Dec 12:26, 165181897: the posted Esc was sent twice and the summon card stayed; the Shop ignores a posted Esc too).
                if (i == 1 && Game.Window.GameWindow.Find().Window is { } w2) { Input.MouseInput.SendRealEscape(w2); log($"autoplay: {view}: still open: a real Esc sent"); }
                await Pause(1000, ct);
            }
            if (Top(await ReadState(ct)) == view) throw;
        }
    }

    /// <summary>A screen that is not the one the click should open: a purchase/refill is closed, anything else is left; the turn stops.</summary>
    private async Task Refuse(UiState s, string what, CancellationToken ct)
    {
        var top = Top(s);
        if (top == PlayTargets.RefillView)
        {
            await Back(top, ct);
            throw new PlayStopException($"{what}: the game offered to buy arena tokens (out of tokens); closed, nothing bought.");
        }
        if (top == UiState.MessageBoxView) await RefuseBox(s, what, ct);
        throw new PlayStopException($"{what}: expected the next screen; the screen shows {top}.");
    }

    /// <summary>
    /// A message box where the click should have opened a screen (round 23, <see cref="MessageBoxTable"/>). Session and connection boxes: nothing pressed, the old
    /// stop (Re-log in is never pressed). Any other box: answered no (its close button, else Esc), logged with its full text, and the area rests (the table's time,
    /// an hour for a box the table does not know). A yes is never pressed here.
    /// </summary>
    private async Task RefuseBox(UiState s, string what, CancellationToken ct)
    {
        var text = s.MessageBox is { } m ? $"\"{m.Title}\": \"{m.Message}\"" : "(unread)";
        var rule = MessageBoxTable.Classify(s.MessageBox?.Title, s.MessageBox?.Message);
        var (_, targets, _) = await Read(ct);
        var buttons = targets.Where(t => t.View == UiState.MessageBoxView && t.Kind == "message-button").Select(t => t.Note ?? "?").ToList();
        // Re-log in is never pressed, whatever the text says.
        var relog = buttons.Any(b => b.Contains("Re-log", StringComparison.OrdinalIgnoreCase));
        if (relog || rule is { Class: BoxClass.LeaveAlone })
            throw new PlayStopException($"{what}: the game shows a message {text}; nothing pressed (buttons: {string.Join(", ", buttons)}). Answer it, then start Auto Play again.");
        if (!await CloseBox(ct))
            throw new PlayStopException($"{what}: the game shows a message {text}; it has no close button, nothing pressed (buttons: {string.Join(", ", buttons)}). Answer it, then start Auto Play again.");
        var hold = MessageBoxTable.HoldFor(rule);
        var known = rule is null ? "unknown message" : $"message {rule.Key}";
        var note = $"{what}: the game showed a {known} {text}; answered no (closed, nothing pressed); the area rests {hold.TotalMinutes:0} min";
        log("autoplay: " + note);
        throw new AreaHoldException(note, hold, rule?.Key);
    }

    /// <summary>Closes the message box on top by its close button, else Esc; false when it did not close.</summary>
    private async Task<bool> CloseBox(CancellationToken ct)
    {
        try { await Back(UiState.MessageBoxView, ct); }
        catch (PlayStopException)
        {
            if (Game.Window.GameWindow.Find().Window is { } w) Input.MouseInput.SendEscape(w);
            await Pause(800, ct);
        }
        return Top(await ReadState(ct)) != UiState.MessageBoxView;
    }

    /// <summary>The confirmation's yes (its second button) for the bot's own flows, refused when the table calls the box a purchase, a sale or anything it never confirms.</summary>
    private async Task PressYes(string expected, CancellationToken ct)
    {
        var s = await ReadState(ct);
        if (Top(s) == UiState.MessageBoxView && !MessageBoxTable.MayAnswerYes(s.MessageBox?.Title, s.MessageBox?.Message))
            throw new PlayStopException($"Refused: yes is never pressed on \"{s.MessageBox?.Title}\": \"{s.MessageBox?.Message}\" ({expected}).");
        await Click("battle-giveup-yes", null, (s2, _) => Top(s2) != UiState.MessageBoxView, expected, ct, within: TimeSpan.FromSeconds(6));
    }

    // ------------------------------------------------------------------ clicking and reading

    /// <summary>
    /// One click on a play target: allowed kind, no purchase window on top, exactly one clickable target (of <paramref name="which"/>),
    /// the window unchanged, then reads until <paramref name="expect"/> holds (its second argument walks the UI tree only when called).
    /// </summary>
    private async Task Click(string kind, Func<UiTarget, bool>? which, Func<UiState, Func<PlayScan>, bool> expect, string expected, CancellationToken ct,
        string? view = null, TimeSpan? within = null, Func<PlayScan, string?>? before = null, bool shot = false)
    {
        _clickTopBefore = _clickTopAfter = null;
        try { await ClickOnce(kind, which, expect, expected, ct, view, within, before, shot); }
        // An opening tap the game did not answer, the screen still the one it was made on (2026-11-25: village Battle, Clan "Demon Lord", the Doom
        // Tower difficulty list, the Tavern, the playtime gifts: a tap lost while the game blocked its UI): sent once more, after the UI is free.
        catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal) && ClickGate.MayRepeat(kind, _clickTopBefore, _clickTopAfter, false))
        {
            log($"autoplay: {kind}: the tap changed nothing (the screen still shows {_clickTopAfter}): sent once more");
            await Task.Delay(1000, ct);
            await ClickOnce(kind, which, expect, expected, ct, view, within, before, shot);
        }
    }

    /// <summary>The screen on top just before the last click and at the end of its wait (for the repeat of an opening tap).</summary>
    private string? _clickTopBefore, _clickTopAfter;

    private async Task ClickOnce(string kind, Func<UiTarget, bool>? which, Func<UiState, Func<PlayScan>, bool> expect, string expected, CancellationToken ct,
        string? view, TimeSpan? within, Func<PlayScan, string?>? before, bool shot)
    {
        if (!Allowed.Contains(kind)) throw new PlayStopException($"Refused: {kind} is not an Auto Play click.");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _nav.FitWindow();
        var fit = clock.ElapsedMilliseconds;
        var (s, targets, play) = await Read(ct);
        // BlockUi on (BlockingView up): the game takes no tap until it drops; waited for (at most 6 s), then the screen is read again.
        if (s.UiBlocked)
        {
            var (_, waited) = await ClickGate.WaitUnblockedAsync(s, () => ReadState(ct), ms => Task.Delay(ms, ct));
            if (waited > 3) log($"autoplay: the game's UI was blocked for {waited * ClickGate.PollMs} ms before {kind}");
            (s, targets, play) = await Read(ct);
        }
        var read = clock.ElapsedMilliseconds - fit;
        var top = Top(s);
        _clickTopBefore = top;
        if (top is { } t0 && kind is not ("dialog-close" or "back" or "market-item" or "market-get" or "shop-free" or "shop-gift" or "shop-claim" or "shop-section" or "shop-subtab") && IsPurchase(t0)) throw new PlayStopException($"Refused: a purchase window ({t0}) is on top.");
        if (view is not null && top != view && !(view == PlayTargets.BattleHudView && Has(s, view))) throw new PlayStopException($"Expected {view} on top; the screen shows {top}.");
        if (before?.Invoke(play) is { } changed) throw new PlayStopException(changed);
        var all = targets.Where(t => t.Kind == kind && (which is null || which(t)) && (view is null || t.View == view)).ToList();
        if (kind == "dialog-close") all = all.Where(t => t.View == top && t.Path.EndsWith("/BTN_Close1", StringComparison.Ordinal)).ToList();
        // The same element read twice is one target (13 Dec 14:53, 165514614: the pause menu's Resume came from both the UI scan and the play scan,
        // "2 clickable elements claim it", and a paused Tag Team battle sat 15 minutes).
        var ok = all.Where(t => t.NotClickable is null).DistinctBy(t => t.Path).ToList();
        if (ok.Count != 1)
        {
            var dump = DumpScreen($"{kind} not found");
            throw new PlayStopException((all.Count == 0 ? $"{kind}: not on screen (top {top})." : ok.Count > 1 ? $"{kind}: {ok.Count} clickable elements claim it; refused."
                : $"{kind}: {string.Join("; ", all.Select(t => $"{t.NotClickable} ({t.Note})").Distinct())}.") + $" Screen dump: {dump}");
        }
        var target = ok[0];
        if (kind == "team-start") _fielded = play.TeamIds?.ToList();
        var (w, why) = GameWindow.Find();
        if (w is null) throw new PlayStopException(why!);
        if (policy.Problem(w) is { } bad) throw new PlayStopException(bad);
        if (target.ClientWidth is { } cw && (cw != w.Client.Width || target.ClientHeight != w.Client.Height))
            throw new PlayStopException("The window changed size before the click.");
        var r = target.Rect!.Value;
        var x = r.X + r.Width * (0.3f + 0.4f * (float)_random.NextDouble());
        var y = r.Y + r.Height * (0.3f + 0.4f * (float)_random.NextDouble());
        if (shot) Shot($"autoplay: CLICK {target.Name} at {r}", r, always: true, deferred: true);
        await Task.Delay(_random.Next(20, 60), ct); // bot round 20: was 40-110 ms (Prepare waits 40 ms more)
        _beforeClick = Signature(s, targets);
        // A small window floating over the point (a screen recorder's; seen 2026-10-31): another point of the same target.
        var sent = MouseInput.Click(w, x, y, _random);
        foreach (var (fx, fy) in new[] { (0.15f, 0.15f), (0.85f, 0.15f), (0.15f, 0.85f), (0.85f, 0.85f) })
        {
            if (sent is null || !sent.StartsWith("The window under", StringComparison.Ordinal)) break;
            (x, y) = (r.X + r.Width * fx, r.Y + r.Height * fy);
            sent = MouseInput.Click(w, x, y, _random);
        }
        if (sent is { } notSent) throw new PlayStopException($"Not clicked ({target.Name}): {notSent}");
        _clickedUtc = MouseInput.LastSentUtc;
        if (StableReadKinds.Changes(kind)) LiveGame.InvalidateStable();
        var sentAt = clock.ElapsedMilliseconds;
        var gapMs = _lastClickDone == default ? -1 : (long)((DateTime.UtcNow - _lastClickDone).TotalMilliseconds - sentAt);
        var since = gapMs < 0 ? "" : $"{gapMs} ms before, ";
        log($"autoplay: clicked {target.Name} at ({x:0},{y:0}) [{since}fit {fit}, read {read}, sent {sentAt - fit - read} ms]");
        var answerClock = System.Diagnostics.Stopwatch.StartNew();
        try { await AnswerAsync(); }
        finally
        {
            _lastClickDone = DateTime.UtcNow;
            ClickTiming.Click(gapMs, fit + read, sentAt - fit - read, answerClock.ElapsedMilliseconds);
        }
        if (_lastAnswerMs > 1500) log($"autoplay: the game answered {target.Name} after {_lastAnswerMs} ms");
        return;

        async Task AnswerAsync()
        {
        var tutorialFollowed = false;
        var bgClosed = false;
        var answered = System.Diagnostics.Stopwatch.StartNew();

        // The village's Battle can take over 8 s to open its menu (2026-12-09: MoneyMaker's turn 13:16-13:45, 0 battles, every error a Battle tap
        // "changed nothing" and the menu up a moment later; the tap sent again then met it opening): 20 s for it before it counts as lost.
        var wait = within ?? (target.Kind == "village-battle" ? TimeSpan.FromSeconds(20) : TimeSpan.FromSeconds(8));
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(70, ct); // bot round 20: was 100 ms
            var s2 = await ReadState(ct);
            PlayScan? cache = null;
            if (expect(s2, () => cache ??= ReadSync().Play)) { _lastAnswerMs = answered.ElapsedMilliseconds; return; }
            // The game's background-battle status window popping over the screen the click opened (2026-11-21: every Tavern open while a background
            // run went on, KaelStormVex): closed once, then the click's screen is looked for again. A battle's Start keeps its own handling.
            if (!bgClosed && target.Kind is not ("team-start" or "battle-start" or "bg-result") && Top(s2) is { } bgTop && bgTop.StartsWith("BackgroundBattleStatus", StringComparison.Ordinal))
            {
                bgClosed = true;
                // A finished run's results waiting make the window come back on every tap (2026-11-22 07:35 and 12:06-12:08: four Tavern taps,
                // food rank-ups paused for an hour; collecting them at 12:10 ended it): its results first, then the window closed.
                var collected = await CollectBackgroundResults("the status window", ct);
                log($"autoplay: the background-battle window came up over {target.Name}: {(collected > 0 ? "its results collected, " : "")}closed, tapped again");
                var s3 = await ReadState(ct);
                if (Top(s3) is { } still && (still.StartsWith("BackgroundBattleStatus", StringComparison.Ordinal) || IsBackgroundRewardView(still))) await Back(still, ct);
                // Closing it takes the screen back to where the tap was made (2026-11-21: the Tavern tap ended on the champion screen): the tap once more.
                await Pause(600, ct);
                if (!expect(await ReadState(ct), () => ReadSync().Play) && MouseInput.Click(w, x, y, _random) is { } again)
                    log($"autoplay: the tap again was not sent: {again}");
                until = DateTime.UtcNow + wait;
                continue;
            }
            // A tutorial step, level-up or intro the click brought (a new account, 2026-11-03): answered, then the click's screen is waited for again.
            if (target.Kind is not ("wizard-next" or "wizard-arrow") && (Top(s2) == "WizardView" || TapAway(Top(s2))))
            {
                await DismissLevelUp(ct);
                until = DateTime.UtcNow + wait;
            }
        }
        // A tutorial over the screen (its arrow or Next, not on top) takes every tap until it is followed: followed, then the click's answer is
        // looked for once more (the click itself is not repeated: the tutorial may have done what it was for).
        if (target.Kind is not ("wizard-next" or "wizard-arrow") && !tutorialFollowed && (await Read(ct)).Targets.Any(t => t.Kind is "wizard-next" or "wizard-arrow"))
        {
            tutorialFollowed = true;
            log($"autoplay: a tutorial is up over {Top(await ReadState(ct))}: following it");
            await DismissLevelUp(ct);
            var after = await ReadState(ct);
            if (expect(after, () => ReadSync().Play)) return;
        }
        var end = await ReadState(ct);
        // The game's "not unlocked yet" (2026-11-04, a new account's Tag Team Arena): the area waits quietly (AreaLockedException); going home closes it.
        if (Top(end) == FeatureLockedView) throw new AreaLockedException($"{target.Name} is not unlocked on this account yet");
        // Clan Boss, Hydra and Chimera without a clan (2026-11-04, a new account): the same quiet wait; joining a clan is Ehsan's.
        if (Top(end)?.EndsWith("AllianceLessDialog", StringComparison.Ordinal) == true) throw new AreaLockedException($"{target.Name}: this account is not in a clan");
        _clickTopAfter = Top(end);
        // A message box's words say why (10 Dec 09:46, Doom Tower: taking #3 off the team brought a MessageBox, 10 times since 7 Dec, its words never logged).
        var said = end.MessageBox is { } mb && (mb.Title ?? mb.Message) is not null ? $" (\"{mb.Title}\": \"{mb.Message}\")" : "";
        throw new PlayStopException($"After clicking {target.Name}, expected {expected}; the screen shows {Top(end)}{said}.");
        }
    }

    /// <summary>When the last click's answer came (the gap to the next click is the time between) and how long that answer took.</summary>
    private DateTime _lastClickDone;
    private long _lastAnswerMs;

    /// <summary>What the game shows for a feature the account has not unlocked (its BTN_Close closes it).</summary>
    private const string FeatureLockedView = "FeatureLockedOverlay";

    /// <summary>
    /// The visible screens' elements (active ones: name, binding path, bound context, rectangle, clickable) to a text file in the run
    /// folder, so a target rule that found nothing can be fixed from one run. Returns the file.
    /// </summary>
    /// <summary>The screen's element trees to a file (autoplay-explore --tree; read only).</summary>
    public string DumpScreenFile(string why) => DumpScreen(why);

    private string DumpScreen(string why)
    {
        var file = Path.Combine(folder, $"{DateTime.Now:HHmmss}-screen.txt");
        try
        {
            var (s, _) = game.ReadUi();
            var (w, _) = GameWindow.Find();
            var lines = new List<string> { why, $"top: {s?.Top?.Name}" };
            if (s is not null && w is not null)
                foreach (var (name, view) in game.Views().Where(v => s.Active.Any(a => a.Visible && a.Name == v.Name) && !v.Name.EndsWith("NotificationsView", StringComparison.Ordinal)))
                {
                    try
                    {
                        var tree = ui.Read(view, name, w.Client.Width, w.Client.Height);
                        lines.Add($"== {name}");
                        // Red dots too (plain images: 2026-11-17, an event card's dot was not in the dump).
                        foreach (var n in tree.Nodes.Where(n => n.ActiveInHierarchy && (n.Interactable is not null || n.Context is not null || n.BindingPath is not null
                            || PlayTargets.RedDot(n.Name) || n.Name.Contains("Dot", StringComparison.OrdinalIgnoreCase) || n.Name.Contains("Notif", StringComparison.OrdinalIgnoreCase))))
                            lines.Add($"{new string(' ', Math.Min(n.Depth, 30))}{n.Name}  binding '{n.BindingPath}'  ctx {n.Context?.Class.Split('.')[^1]}  {n.Screen}  {(n.Interactable is { } ia ? (ia ? "CLICKABLE" : "disabled") : "")}");
                    }
                    catch (Exception e) when (e is UiReadException or RaidExtractor.ReadCheckException) { lines.Add($"== {name}: {e.Message}"); }
                }
            Directory.CreateDirectory(folder);
            File.WriteAllLines(file, lines);
            return file;
        }
        catch (IOException e) { return "(not written: " + e.Message + ")"; }
    }

    private static bool IsPurchase(string view) =>
        view.Contains("Bank", StringComparison.Ordinal) || view.Contains("Offer", StringComparison.Ordinal) || view.Contains("Shop", StringComparison.Ordinal)
        || view == PlayTargets.RefillView || view.Contains("Purchase", StringComparison.Ordinal)
        // A location that is closed today offers to open it for gems (seen 2026-10-31 on Void Keep): never paid, only closed.
        || view.Contains("Paid", StringComparison.Ordinal);

    private async Task<(UiState State, List<UiTarget> Targets, PlayScan Play)> Read(CancellationToken ct)
    {
        for (var i = 0; i < 15; i++)
        {
            ct.ThrowIfCancellationRequested();
            var r = ReadSync();
            if (r.State is not null) return (r.State, r.Targets, r.Play);
            await Task.Delay(300, ct);
        }
        throw new PlayStopException("The UI state could not be read.");
    }

    /// <summary>Every visible view's tree, once: the gear targets (for the ways back) and the play targets with their facts.</summary>
    private (UiState? State, List<UiTarget> Targets, PlayScan Play) ReadSync()
    {
        using var _ = ClickTiming.Time("ui walk");
        return ReadSyncCore();
    }

    private (UiState? State, List<UiTarget> Targets, PlayScan Play) ReadSyncCore()
    {
        var (s, _) = game.ReadUi();
        if (s is null) return (null, [], PlayScan.Empty);
        var (w, _) = GameWindow.Find();
        if (w is null || w.NotUsable is not null) return (s, [], PlayScan.Empty);
        var visible = s.Active.Where(v => v.Visible).Select(v => v.Name).ToHashSet();
        var targets = new List<UiTarget>();
        var play = PlayScan.Empty;
        foreach (var (name, view) in game.Views().Where(v => visible.Contains(v.Name) && !v.Name.EndsWith("NotificationsView", StringComparison.Ordinal)))
        {
            try
            {
                var tree = ui.Read(view, name, w.Client.Width, w.Client.Height);
                targets.AddRange(UiTargets.Find(tree, game.Objects));
                var p = PlayTargets.Scan(tree, game.Objects);
                targets.AddRange(p.Targets);
                play = play.Merge(p with { Targets = [] });
            }
            catch (Exception e) when (e is UiReadException or RaidExtractor.ReadCheckException) { }
        }
        return (s, targets, play with { Targets = targets.Where(t => PlayTargets.Kinds.Contains(t.Kind)).ToList() });
    }

    private async Task<UiState> ReadState(CancellationToken ct)
    {
        for (var i = 0; i < 15; i++)
        {
            ct.ThrowIfCancellationRequested();
            var clockUi = System.Diagnostics.Stopwatch.StartNew();
            var (s, _) = game.ReadUi();
            ClickTiming.Work("ui state", clockUi.ElapsedMilliseconds);
            if (s is not null) return s;
            await Task.Delay(300, ct);
        }
        throw new PlayStopException("The UI state could not be read.");
    }

    /// <summary>Reads until the top view has stayed the same for 0.8 s (popups that queue up have appeared), at most 8 s.</summary>
    private async Task<UiState> Settled(CancellationToken ct)
    {
        using var _ = ClickTiming.Time("settle (outer)");
        return await SettledCore(ct);
    }

    private async Task<UiState> SettledCore(CancellationToken ct)
    {
        var s = await ReadState(ct);
        var since = DateTime.UtcNow;
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(150, ct);
            var s2 = await ReadState(ct);
            if (Top(s2) != Top(s)) since = DateTime.UtcNow;
            s = s2;
            if (DateTime.UtcNow - since >= TimeSpan.FromSeconds(0.8)) break;
        }
        return s;
    }

    /// <summary>The screen as the last <see cref="Click"/> saw it just before clicking, and when that click was sent.</summary>
    private string? _beforeClick;
    private DateTime _clickedUtc = DateTime.MinValue;

    /// <summary>
    /// A wait for the game to answer the last click, at most <paramref name="ms"/> (Ehsan 2026-11-06: "you seem to be very slow between the clicks"; the
    /// fixed waits after every click made most of the time). It ends early once the screen differs from the one the click was made on and has
    /// then held still for two reads in a row (its views, the targets, where they are and whether they can be clicked). Any input sent since that click
    /// (a drag, a wheel, a raw tap), no click to compare with, or a screen that never changes: the whole wait, as before.
    /// </summary>
    private async Task Pause(int ms, CancellationToken ct)
    {
        using var _ = ClickTiming.Time("pause");
        await PauseCore(ms, ct);
    }

    private async Task PauseCore(int ms, CancellationToken ct)
    {
        var until = DateTime.UtcNow + TimeSpan.FromMilliseconds(ms);
        if (_beforeClick is not { } before || MouseInput.LastSentUtc > _clickedUtc || ms <= 300)
        {
            await Task.Delay(ms, ct);
            return;
        }
        await Task.Delay(100, ct); // bot round 20: was 150 ms
        string? last = null;
        var same = 0;
        while (DateTime.UtcNow < until)
        {
            var (s, targets, _) = ReadSync();
            var now = s is null ? null : Signature(s, targets);
            // The UI block counter above 0 (BlockingView up, bot round 9): a loading layer is no screen at rest, whatever the targets show under it.
            if (s is { UiBlocked: true }) { last = null; same = 0; }
            else if (now is not null && now != before && now == last)
            {
                if (++same >= 2) return;
            }
            else same = 0;
            last = s is { UiBlocked: true } ? null : now;
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return;
            await Task.Delay(left < TimeSpan.FromMilliseconds(80) ? left : TimeSpan.FromMilliseconds(80), ct);
        }
    }

    /// <summary>What the screen shows, as one string: its visible views and every target with its rectangle and clickability.</summary>
    private static string Signature(UiState s, List<UiTarget> targets) =>
        string.Join("|", s.Active.Where(v => v.Visible).Select(v => v.Name)) + "#"
        + string.Join("|", targets.Select(t => $"{t.Kind}:{t.Name}:{t.Rect}:{t.NotClickable is null}"));

    /// <summary>
    /// The game's background battle window or its result list on the screen (BackgroundBattleStatusOverlay, BackgroundBattleRewardListOverlay, ...;
    /// 2026-11-21 BlackLord65: a background run blocked every Start for 1.5 h and "Start did nothing" was read as no energy); null when none shows.
    /// </summary>
    /// Only the windows, not the game's notification layer (BackgroundBattleFinishedNotificationsView is always active, 2026-11-21: it made every
    /// area hold "a background battle is running" on accounts with none, the state reader saying UnStarted).
    public static string? BackgroundBattleView(UiState s) =>
        s.Active.Where(v => v.Visible).Select(v => v.Name).FirstOrDefault(n => n.StartsWith("BackgroundBattleStatus", StringComparison.Ordinal)
            || n.StartsWith("BackgroundBattleRewardList", StringComparison.Ordinal));

    /// <summary>A background battle on the screen: the turn ends with its name (the engine holds the area, never presses Start meanwhile).</summary>
    private bool _bgDumped;
    private bool _towerTeamDumped;

    private async Task ThrowIfBackgroundBattle(string where, CancellationToken ct)
    {
        // A finished run's window (2026-11-21, BlackLord65: a campaign background run, its ResultButton clickable on every Start): its results are
        // collected first; only a window still up afterwards (a run going on) holds the area.
        if (BackgroundBattleView(await ReadState(ct)) is { } first && first.StartsWith("BackgroundBattleStatus", StringComparison.Ordinal))
            await CollectBackgroundResults("the status window", ct);
        if (BackgroundBattleView(await ReadState(ct)) is { } bg)
        {
            // Its contents saved once per run while the window is up (2026-11-21: the state reader said "none" while the window came up on every Start).
            if (!_bgDumped) { _bgDumped = true; log($"autoplay: the background-battle window. Screen dump: {DumpScreen("background battle window")}"); }
            throw new PlayStopException($"{bg}: the game has a background battle (running, or its results waiting) over {where}: Start does nothing until it is over");
        }
    }

    private static bool Has(UiState s, string view) => s.Active.Any(v => v.Name == view);

    /// <summary>The Classic Arena dialog is the screen in front (its HUD may sit above it).</summary>
    private static bool OnArena(UiState s) => Top(s) == PlayTargets.ArenaDialogView || Has(s, PlayTargets.ArenaDialogView) && Top(s) == PlayTargets.ArenaHudView;

    /// <summary>The view on top, a HUD counted as the screen under it (ArenaHUD over ArenaMap, BattleHUD over the battle).</summary>
    private static string? Top(UiState s) => s.Top?.Name;

    private string? Shot(string caption, ClientRect r, bool always = false, bool deferred = false) =>
        always ? TimedShot(caption, r, deferred) : null;

    private string? TimedShot(string caption, ClientRect r, bool deferred)
    {
        using var _ = ClickTiming.Time(deferred ? "screenshot (capture)" : "screenshot");
        return Screen.Overlay(folder, $"{++_shot:000}-autoplay.png", caption, r, WindowPolicy.CaptureProblem, deferred);
    }

    /// <summary>
    /// The way home for every area: the account's level-up screen and a battle's result screen closed first (2026-11-03: the gear driver waits for a result
    /// screen to go by itself, and a Campaign result stays).
    /// </summary>
    /// <summary>A web page on top (an event's, the tournaments'): its X, a few taps (the page takes a moment to answer).</summary>
    private async Task CloseWebPages(CancellationToken ct)
    {
        // Any web page open, on top or not (2026-11-16: a tournament page left open covered the game while the game named a gift popup under it as
        // the top screen: three taps on the popup's close did nothing and Free rewards paused).
        static string? Web(UiState s) => Top(s) is { } t && t.EndsWith("WebView", StringComparison.Ordinal) ? t
            : s.Active.Select(v => v.Name).FirstOrDefault(n => n.EndsWith("WebView", StringComparison.Ordinal));
        for (var i = 0; i < 6 && Web(await ReadState(ct)) is { } top; i++)
        {
            await Click("event-close", null, (_, _) => true, $"{top}'s X", ct);
            await Pause(1500, ct);
        }
    }

    /// <summary>
    /// A chest's opening window (GachaChestOverlay) has no close: it waits, then Esc (as the Clan Boss chests, 2026-11-13). 2026-11-16: a tournament
    /// chest collected from the inbox opened one and going home failed ("no back/close element").
    /// </summary>
    private async Task CloseChestWindow(CancellationToken ct)
    {
        for (var k = 0; k < 4 && Top(await ReadState(ct)) == "GachaChestOverlay"; k++)
        {
            await Pause(1500, ct);
            if (Top(await ReadState(ct)) != "GachaChestOverlay") break;
            if (Game.Window.GameWindow.Find().Window is { } w && Input.MouseInput.SendEscape(w) is null) log("autoplay: the chest's window: Esc sent");
            await Pause(1200, ct);
        }
    }

    private async Task<List<string>> HomeAsync(UiAction a, CancellationToken ct, string? stopAt = null, IReadOnlySet<string>? stopViews = null, bool quiet = false)
    {
        await DismissLevelUp(ct);
        await CloseChestWindow(ct);
        await CloseWebPages(ct);
        // The Shop on a heavy tab can be too big to read (2026-11-16: BankOverlay's subtree of 20,629 nodes, no target at all, its close included):
        // its own close first, else Esc.
        for (var k = 0; k < 2 && Top(await ReadState(ct)) == PlayTargets.ShopView; k++)
        {
            try { await Back(PlayTargets.ShopView, ct); }
            catch (PlayStopException)
            {
                if (Game.Window.GameWindow.Find().Window is { } w && Input.MouseInput.SendEscape(w) is null) log("autoplay: the Shop could not be read: Esc sent");
            }
            await Pause(1200, ct);
        }
        var s = await ReadState(ct);
        // A window over the result (a champion's info, 2026-11-03) is closed by its own button, then the result.
        if (s.Active.Select(v => v.Name).FirstOrDefault(n => n.StartsWith("BattleFinish", StringComparison.Ordinal)) is { } result && !InLiveMatch(s))
        {
            for (var i = 0; i < 3 && Top(s) is { } over && over != result; i++)
            {
                await Back(over, ct);
                await Pause(800, ct);
                s = await ReadState(ct);
            }
            if (Top(s) == result) await LeaveResult(ct, result);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var left = await _nav.GoHome(a, ct, stopAt, stopViews);
        // The travel measured (plan/navigation.md): screens closed on the way back and the seconds it took.
        if (left.Count > 0) ClickTiming.Screen(sw.ElapsedMilliseconds / left.Count);
        if (left.Count > 0 && !quiet) log($"{a.Text.Replace("autoplay: ", "autoplay: travel: ", StringComparison.Ordinal)}: {left.Count} screen(s) closed in {sw.Elapsed.TotalSeconds:0.0} s");
        return left;
    }

    /// <summary>
    /// Towards an area under the Battle menu (Ehsan 2026-11-12: "as I can see you go to the village always before the next"): when the Battle menu is
    /// under the screens open, only the screens above it are closed (no village and Battle again); otherwise the village.
    /// </summary>
    private Task<List<string>> TowardsBattleMenu(UiState s, CancellationToken ct, NavScreen? place = null) => Towards(s, NavScreen.BattleMenu, ct, place);

    private static UiAction Action(string text) => new(ActionKind.OpenChampion, 0, "autoplay: " + text);
}
