using RaidActions.Game.Navigation;
using System.Globalization;
using System.Text.RegularExpressions;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>
/// Campaign on the live game (raid-extractor plan/campaign.md): the chapter's stage list (village → Battle → Campaign → the chapter on
/// the campaign map), food rank-ups in the Tavern's Fast Rank Up, Mystery shards in the Portal. Built from the dump on 2026-10-30 with
/// the game in Ehsan's hands: **every target rule is to confirm with autoplay-explore** (from 03:00) before a dry run.
/// </summary>
public sealed partial class LivePlayGame
{
    /// <summary>The campaign map's HUD (the battle menu's Campaign card opens it; seen live 2026-10-30).</summary>
    private const string CampaignMapView = "MapHUD";

    /// <summary>The difficulty this bot set on the campaign map (null: not set this run; the game keeps the last one).</summary>
    private string? _campaignDifficulty;

    /// <summary>The Campaign chapter's stage list on top (its region, "Region12"), from wherever the game is.</summary>
    private async Task OpenCampaign(string region, string difficulty, int? stageId, CancellationToken ct)
    {
        var switched = 0;
        var key = "Story:" + region;
        var rid = int.TryParse(region.Replace("Region", "", StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? 100 + c : 0;
        if (rid == 0) throw new PlayStopException($"{region}: not a Campaign chapter.");
        _nav.FitWindow();
        for (var hop = 0; hop < 12; hop++)
        {
            var s = await Settled(ct);
            if (s.InBattle && !Has(s, PlayTargets.StoryResultView)) { await WaitBattle(ct, PlayTargets.StoryResultView); continue; }
            if (Has(s, PlayTargets.StoryResultView)) { await LeaveResult(ct, PlayTargets.StoryResultView); continue; }
            if (Top(s) is { } top && PlayTargets.IsTeamView(top)) { await Back(top, ct); continue; }
            var (_, targets, _) = await Read(ct);
            if (targets.Any(t => t.Kind == "dungeon-stage"))
            {
                // The difficulty is the map's (its Dropdown, bottom left; seen 2026-10-30): the wanted stage id in the list means the right one.
                if (_openDungeon == key && (stageId is null || targets.Any(t => t.Kind == "dungeon-stage" && t.Id == stageId))) return;
                if (_openDungeon == key && switched >= 2)
                    throw new PlayStopException($"{region} does not show {difficulty} (stage id {stageId} not in the list). Screen dump: {DumpScreen("campaign difficulty")}");
                if (_openDungeon == key) _campaignDifficulty = null; // the list shows another difficulty: set it on the map
                _openDungeon = null;
                await Back(Top(s)!, ct); // a stage list this bot did not open (or another chapter's, or difficulty): back to the map
                continue;
            }
            if (targets.Any(t => t.Kind == "campaign-region"))
            {
                bool Mine(UiTarget t) => t.Id == rid;
                var mine = targets.FirstOrDefault(t => t.Kind == "campaign-region" && Mine(t));
                if (mine is null)
                {
                    // The map shows a few chapters at a time: dragged towards the higher chapters (or back), then read again.
                    var shown = targets.Where(t => t.Kind == "campaign-region" && t.Id is not null).Select(t => t.Id!.Value).ToList();
                    if (shown.Count == 0) throw new PlayStopException($"The campaign map shows no chapter. Screen dump: {DumpScreen("campaign chapters")}");
                    await DragMap(rid > shown.Max() ? -1 : 1, ct);
                    continue;
                }
                if (mine.Note?.Contains("locked", StringComparison.Ordinal) == true) throw new PlayStopException($"{region} is locked in the game.");
                if (_campaignDifficulty != difficulty)
                {
                    // Set once per run (the map keeps it): the dropdown opened, the item named for the difficulty clicked.
                    switched++;
                    log($"autoplay: STEP the campaign map to {difficulty}");
                    var item = targets.FirstOrDefault(t => t.Kind == "cc-difficulty-item" && t.Note?.Contains(difficulty, StringComparison.OrdinalIgnoreCase) == true);
                    if (item is null)
                    {
                        await Click("dungeon-dropdown", null, (_, scan) => scan().Targets.Any(t => t.Kind == "cc-difficulty-item"), "the difficulty list opens", ct, within: TimeSpan.FromSeconds(8));
                        await Pause(500, ct);
                        (_, targets, _) = await Read(ct);
                        item = targets.FirstOrDefault(t => t.Kind == "cc-difficulty-item" && t.Note?.Contains(difficulty, StringComparison.OrdinalIgnoreCase) == true)
                            ?? throw new PlayStopException($"The campaign map's difficulty list has no {difficulty} ({string.Join(", ", targets.Where(t => t.Kind == "cc-difficulty-item").Select(t => t.Note))}).");
                    }
                    await Click("cc-difficulty-item", t => t.Path == item.Path, (_, scan) => !scan().Targets.Any(t => t.Kind == "cc-difficulty-item"), $"the map shows {difficulty}", ct, within: TimeSpan.FromSeconds(8));
                    await Pause(1500, ct);
                    _campaignDifficulty = difficulty;
                    continue;
                }
                await DragIntoView("campaign-region", ct, Mine);
                await Pause(1200, ct); // the map glides after a drag
                await Click("campaign-region", Mine, (_, scan) => scan().Targets.Any(t => t.Kind == "dungeon-stage"), $"{region}'s stages open", ct, within: TimeSpan.FromSeconds(15), shot: true);
                await Pause(800, ct);
                _openDungeon = key;
                continue;
            }
            // The campaign map (MapHUD, seen live 2026-10-30) open but no chapter recognised: the rule is to fix from the dump.
            if (Has(s, CampaignMapView))
                throw new PlayStopException($"The campaign map is open but no chapter is recognised. Screen dump: {DumpScreen("campaign chapters not recognised")}");
            if (Top(s) == PlayTargets.BattleMenuView)
            {
                await DragIntoView("mode-campaign", ct);
                await Click("mode-campaign", null, (s2, scan) => Has(s2, CampaignMapView) || scan().Targets.Any(t => t.Kind is "campaign-region" or "dungeon-stage"),
                    "the campaign map opens", ct, within: TimeSpan.FromSeconds(15));
                await Pause(1000, ct);
                continue;
            }
            if (!Input.NavigatingDriver.AtVillage(s)) { await TowardsBattleMenu(s, ct, NavScreen.Campaign); continue; }
            await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView), "the battle menu opens", ct);
        }
        throw new PlayStopException($"Could not open {region}'s stages in 12 steps. Screen dump: {DumpScreen("campaign not reached")}");
    }

    /// <summary>One sideways drag of a map (towards the higher chapters: -1, the content moves left).</summary>
    private async Task DragMap(int direction, CancellationToken ct)
    {
        var (w, why) = Game.Window.GameWindow.Find();
        if (w is null) throw new PlayStopException(why!);
        var dx = direction * w.Client.Width * 0.45f;
        var (x1, y1) = (w.Client.Width / 2f - dx / 2, w.Client.Height * 0.55f);
        if (Input.MouseInput.Drag(w, x1, y1, x1 + dx, y1) is { } notSent) throw new PlayStopException("Not dragged: " + notSent);
        log($"autoplay: dragged the map {dx:0} px");
        await Pause(700, ct);
    }

    /// <summary>
    /// The team screen's squad set to the run's team (the farmer first, then food), Cursed City's list search; a champion the screen
    /// will not take stops the turn.
    /// </summary>
    /// <summary>Champions a team screen refused (not food for this run's planning).</summary>
    private readonly HashSet<int> _notPickable = [];

    /// <summary>
    /// Champions one area's team screen refused, kept for that screen only (10 Dec 23:34, 165001576: the Hydra screen refused its team with Kael in it,
    /// Kael went into the shared set, and the food farm, where he is free, was left with energy at its cap: "the row's farmer Kael (#1) is not available").
    /// </summary>
    private readonly Dictionary<string, HashSet<int>> _refusedOn = [];

    private HashSet<int> RefusedOn(string teamView) => _refusedOn.TryGetValue(teamView, out var set) ? set : _refusedOn[teamView] = [];

    /// <returns>False when a planned champion could not be picked (the team screen closed; the next plan leaves it out).</returns>
    private async Task<bool> SetRunTeam(IReadOnlyList<int> team, string teamView, CancellationToken ct, bool vault = true,
        Func<int, IReadOnlyList<TeamPickRead>, IReadOnlyCollection<int>, int?>? standIn = null, int? leader = null, bool shared = true)
    {
        log($"autoplay: STEP team: {string.Join(", ", team.Select(Who))}{(leader is { } l ? $" ({Who(l)} leads)" : "")}");
        try { await SetTeam(team, ct, teamView, vault, standIn, leader); }
        catch (LockedHeroException e)
        {
            // Food the screen will not take (state 99 seen 2026-10-31): never planned again this run, nor any other the list showed so.
            // An area's own screen (Hydra, the arenas, ...) keeps its refusals to itself: its locks are its own.
            var refused = shared ? _notPickable : RefusedOn(teamView);
            refused.Add(e.HeroId);
            foreach (var (id, _) in e.Shown) if (!team.Take(1).Contains(id)) refused.Add(id);
            await Back(teamView, ct);
            return false;
        }
        catch (Exception e) when (e is not PlayStopException and not OperationCanceledException)
        {
            throw new PlayStopException($"The team could not be set: {e.Message}. Screen dump: {DumpScreen("team not set")}");
        }
        return true;
    }

    /// <summary>
    /// A list item below or above its list's viewport scrolled into view with the wheel (2026-11-06: a ticked rank-up 4th in the Fast Rank Up list was out
    /// of view, and every rank-up waited an hour). Its own rectangle gives the direction; the shown items of the same kind give where to turn the wheel.
    /// </summary>
    private async Task WheelIntoView(string kind, int id, CancellationToken ct)
    {
        // A row the game has just added (2026-11-16: an untick in Fast Rank Up re-pairs, and the champion that was food becomes a new row) is
        // "not active" until the list is laid out again: waited for before any scrolling (all the rows fitted on the screen; scrolling did nothing).
        for (var w0 = 0; w0 < 6; w0++)
        {
            var (_, t0, _) = await Read(ct);
            if (t0.FirstOrDefault(t => t.Kind == kind && t.Id == id) is not { NotClickable: "not active" }) break;
            await Task.Delay(500, ct);
        }
        for (var i = 0; i < 8; i++)
        {
            var (_, targets, _) = await Read(ct);
            if (targets.FirstOrDefault(t => t.Kind == kind && t.Id == id) is not { Rect: { } r } item || item.NotClickable is null) return;
            var shown = targets.Where(t => t.Kind == kind && t.NotClickable is null && t.Rect is not null).Select(t => t.Rect!.Value).ToList();
            if (shown.Count == 0) return;
            var (w, why) = Game.Window.GameWindow.Find();
            if (w is null) throw new PlayStopException(why!);
            // The wheel near the list's left edge, not its centre (2026-11-16: Fast Rank Up's food filter panel stays drawn over the middle of the list
            // after Apply and took the wheel; #210 never came into view and the food rank-ups paused three times).
            // Near the rows' right end: clear of the filter panel over the middle and of the tick boxes on the left.
            var (cx, cy) = (shown.Max(x => x.X + x.Width) - 60, shown.Average(x => x.Center.Y));
            var down = r.Center.Y > cy;
            if (i % 2 == 0)
            {
                if (Input.MouseInput.Wheel(w, cx, cy, down ? -2 : 2) is { } notSent) throw new PlayStopException("Not scrolled: " + notSent);
            }
            else
            {
                // The wheel did not move it: a drag (up to show what is below).
                var (top, bottom) = (shown.Min(x => x.Y) + 20, shown.Max(x => x.Y + x.Height) - 20);
                if (Input.MouseInput.Drag(w, cx, down ? bottom : top, cx, down ? top : bottom) is { } notSent) throw new PlayStopException("Not scrolled: " + notSent);
            }
            log($"autoplay: scrolled the list {(down ? "down" : "up")} ({(i % 2 == 0 ? "wheel" : "drag")}) to bring #{id} into view");
            await Task.Delay(400, ct);
        }
    }

    /// <summary>
    /// Food rank-ups (Ehsan 2026-12-07): grades 1 and 2 through Fast Rank Up, grades 3 and 4 by hand in the Tavern's Rank Up tab (FoodRankUpRunner
    /// routes, checks the food rules, counts failures and logs the summary line of each grade).
    /// </summary>
    public Task<int> RankUpFoodAsync(IReadOnlyList<RankUpPlan> rankUps, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct)
    {
        _tavernVault = null; // the filter as the game kept it is read again each pass (another account may have left it either way)
        return FoodRankUpRunner.RunAsync(new RankUpScreens(this), rankUps, pool.Union(_notPickable).ToHashSet(), dryRun, log, ct);
    }

    private sealed class RankUpScreens(LivePlayGame g) : IRankUpScreens
    {
        public Task<int> FastAsync(IReadOnlyList<RankUpPlan> plans, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct) => g.FastRankUpFoodAsync(plans, pool, dryRun, ct);
        public Task<bool> ManualAsync(RankUpPlan plan, bool dryRun, CancellationToken ct) => g.RankUpByHandAsync(plan, dryRun, ct);
        public async Task<IReadOnlyList<RaidExtractor.ChampionOut>> ChampionsAsync(CancellationToken ct) => (await g.Account(ct)).Data.Champions;
        public Task FinishAsync(CancellationToken ct) => g.LeaveTavernAsync(ct);
    }

    private async Task<int> FastRankUpFoodAsync(IReadOnlyList<RankUpPlan> rankUps, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct)
    {
        log($"autoplay: STEP food rank-ups: {string.Join(", ", rankUps.Select(r => $"{Who(r.HeroId)} {r.Rank}* with {string.Join("+", r.FoodIds.Select(Who))}"))}");
        await OpenFastRankUp(ct);
        var done = 0;
        var champions = (await Account(ct)).Data.Champions;
        // The vaults only when a planned rank-up takes a champion from them (2026-11-16: the food counts both vaults; BlackLord65's 26 maxed Rares in the
        // reserve vault would be listed and fed first).
        var planned = rankUps.SelectMany(r => r.FoodIds.Append(r.HeroId)).ToHashSet();
        await FoodVault(champions.Any(c => (c.InVault || c.InBathhouse) && planned.Contains(c.Id)), ct);
        foreach (var grade in rankUps.Select(r => r.Rank).Distinct().Order())
        {
            if (!await SelectGrade(grade, ct)) continue;
            // Read again each grade: a champion ranked up on the grade below is level-1 food here.
            var levels = (await Account(ct)).Data.Champions.ToDictionary(c => c.Id, c => c.Level);
            // Only the planned rank-ups (Ehsan 2026-11-16: "one at a time"): the game ticks every maxed champion it can feed.
            var heroes = rankUps.Where(r => r.Rank == grade).Select(r => r.HeroId).ToHashSet();
            // Only food: every champion the game ticked, and every food it picked, must be in the pool; anything else is unticked.
            // Champions only a team screen refused (state 99) are still food here. The food the game picked must never have been levelled
            // (Ehsan 2026-10-31: it took a level 16 common for a rank-up): any other is unticked with its rank-up.
            bool Food(int id) => pool.Contains(id) || _notPickable.Contains(id);
            bool Eatable(int id) => Food(id) && levels.TryGetValue(id, out var lv) && lv <= 1;
            bool Fine(RankUpItemRead r) => Food(r.HeroId) && r.FoodIds.Count > 0 && r.FoodIds.All(Eatable);
            var missed = new HashSet<int>();
            for (var i = 0; i < 12; i++)
            {
                var (_, _, play) = await Read(ct);
                var wrong = (play.RankUps ?? []).FirstOrDefault(r => r.Active == true && !Fine(r));
                if (wrong is null) break;
                log($"autoplay: {Who(wrong.HeroId)} (food {string.Join(", ", wrong.FoodIds.Select(id => $"{Who(id)} L{levels.GetValueOrDefault(id)}"))}) is not food or eats levelled food: unticked");
                await WheelIntoView("fastrankup-item", wrong.HeroId, ct);
                try
                {
                    await Click("fastrankup-item", t => t.Id == wrong.HeroId, (_, scan) => scan().RankUps?.FirstOrDefault(r => r.HeroId == wrong.HeroId)?.Active != true,
                        $"{Who(wrong.HeroId)} unticked", ct);
                }
                // One missed click is tried again (seen 2026-11-09: the first untick right after the filter's Apply did not take); a second stops.
                catch (Exception e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal) && missed.Add(wrong.HeroId))
                {
                    log($"autoplay: {Who(wrong.HeroId)} stayed ticked: trying once more");
                    await Pause(1000, ct);
                }
                // The row gone or not clickable (2026-11-16 23:39, BlackLord65: Tunnel Steward, just ranked up, re-paired on the grade above with two new
                // champions; the untick found no row and the rank-ups paused for an hour): this grade is left (nothing pressed: the check below sees it).
                catch (Exception e) when (e.Message.Contains("fastrankup-item: not", StringComparison.Ordinal))
                {
                    log($"autoplay: {Who(wrong.HeroId)} could not be unticked ({e.Message}): grade {grade} is left");
                    break;
                }
            }
            // More ticked than planned: the ones not planned are unticked (each a champion the plan keeps for later, or one it does not need now).
            for (var i = 0; i < 12; i++)
            {
                var (_, _, play) = await Read(ct);
                var active = (play.RankUps ?? []).Where(r => r.Active == true).ToList();
                if (active.Count <= heroes.Count) break;
                var extra = active.FirstOrDefault(r => !heroes.Contains(r.HeroId)) ?? active[^1];
                log($"autoplay: {Who(extra.HeroId)} is not a planned rank-up ({heroes.Count} planned at grade {grade}): unticked");
                await WheelIntoView("fastrankup-item", extra.HeroId, ct);
                try
                {
                    await Click("fastrankup-item", t => t.Id == extra.HeroId, (_, scan) => scan().RankUps?.FirstOrDefault(r => r.HeroId == extra.HeroId)?.Active != true,
                        $"{Who(extra.HeroId)} unticked", ct);
                }
                catch (Exception e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal) && missed.Add(extra.HeroId))
                {
                    log($"autoplay: {Who(extra.HeroId)} stayed ticked: trying once more");
                    await Pause(1000, ct);
                }
                // The row gone or not clickable (2026-11-16 23:39, BlackLord65: Tunnel Steward, just ranked up, re-paired on the grade above with two new
                // champions; the untick found no row and the rank-ups paused for an hour): this grade is left (nothing pressed: the check below sees it).
                catch (Exception e) when (e.Message.Contains("fastrankup-item: not", StringComparison.Ordinal))
                {
                    log($"autoplay: {Who(extra.HeroId)} could not be unticked ({e.Message}): grade {grade} is left");
                    break;
                }
            }
            var (_, targets, now) = await Read(ct);
            var ticked = (now.RankUps ?? []).Where(r => r.Active == true).ToList();
            if (ticked.Count == 0 || ticked.Any(r => !Fine(r)))
            {
                log($"autoplay: grade {grade}: nothing to rank up within the food ({(now.RankUps ?? []).Count} listed). Screen dump: {DumpScreen("fast rank up: nothing within the food")}");
                continue;
            }
            var go = targets.FirstOrDefault(t => t.Kind == "fastrankup-go");
            // A row left over from the grade before (2026-11-08 03:11: #107, just ranked up on grade 1, still listed ticked on grade 3 with Rank Up off,
            // "available False, price 0"): nothing of this grade is ticked.
            var rankNow = (await Account(ct)).Data.Champions.ToDictionary(c => c.Id, c => c.Rank);
            if (ticked.All(r => rankNow.TryGetValue(r.HeroId, out var rk) && rk != grade) || go?.Note?.StartsWith("available False", StringComparison.Ordinal) == true)
            {
                log($"autoplay: grade {grade}: nothing of this grade ticked ({string.Join(", ", ticked.Select(r => Who(r.HeroId)))}; {go?.Note}): skipped");
                continue;
            }
            log($"autoplay: grade {grade}: ranking up {string.Join(", ", ticked.Select(r => Who(r.HeroId)))} ({go?.Note})");
            if (dryRun)
            {
                if (go?.Rect is { } r) Shot($"autoplay: WOULD CLICK Rank Up, grade {grade} (dry run: NOT pressed)", r, always: true);
                continue;
            }
            var ids = ticked.Select(r => r.HeroId).ToHashSet();
            var ranks = (await Account(ct)).Data.Champions.Where(c => ids.Contains(c.Id)).ToDictionary(c => c.Id, c => c.Rank);
            // The list keeps the ranked-up champions shown (seen 2026-10-31): the click is checked on the account, after a short wait.
            try
            {
                await Click("fastrankup-go", null, (s2, _) => Top(s2) == UiState.MessageBoxView, "the champions ranked up", ct, within: TimeSpan.FromSeconds(4), shot: true,
                    before: p => (p.RankUps ?? []).Any(r => r.Active == true && !Fine(r)) ? "a champion that is not food is ticked" : null);
            }
            catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { }
            var after = await Settled(ct);
            if (Top(after) == UiState.MessageBoxView)
            {
                // A confirmation the dump does not tell (artifacts to remove, missing silver, ...): not answered yet; closed, the step stops.
                var dump = DumpScreen("rank-up message box");
                await Back(UiState.MessageBoxView, ct);
                throw new PlayStopException($"Fast Rank Up asked something (closed, nothing ranked up). Screen dump: {dump}");
            }
            var now2 = (await Account(ct)).Data.Champions.ToDictionary(c => c.Id, c => c.Rank);
            var up = ids.Count(id => now2.TryGetValue(id, out var r) && r > ranks.GetValueOrDefault(id));
            if (up == 0) throw new PlayStopException($"Rank Up was pressed but no champion's rank changed in the account. Screen dump: {DumpScreen("rank-up not done")}");
            done += up;
            log($"autoplay: ranked up {up} champion(s) of grade {grade}");
            await Pause(1500, ct);
        }
        await HomeAsync(Action("from the Tavern"), ct);
        return done;
    }

    /// <summary>
    /// One champion of grade 3 or 4 ranked up by hand (Ehsan 2026-12-07): the Tavern's Rank Up tab, the champion chosen by the plan, exactly the plan's
    /// food ticked (checked against the list's selection before pressing), Rank Up, then the account must show the rank up and the food gone.
    /// Stays in the Tavern for the next entry. True when ranked up; false in a dry run (the click is shown, not pressed).
    /// </summary>
    private async Task<bool> RankUpByHandAsync(RankUpPlan plan, bool dryRun, CancellationToken ct)
    {
        var champions = (await Account(ct)).Data.Champions;
        var rank0 = champions.First(c => c.Id == plan.HeroId).Rank;
        log($"autoplay: STEP manual rank-up: {Who(plan.HeroId)} {plan.Rank}* with {string.Join("+", plan.FoodIds.Select(Who))}");
        await OpenTavernRankUp(ct);
        var (_, t0, _) = await Read(ct);
        if (t0.Any(t => t.Kind == "tavern-deselect" && t.NotClickable is null))
        {
            await Click("tavern-deselect", null, (_, _) => true, "the main slot emptied", ct);
            await Pause(800, ct);
        }
        // Vault champions are listed only with the filter's vault boxes on (Ehsan 2026-12-07: "take them out of the vault"); off again for a plan without them.
        await TavernVault(champions.Any(c => (c.InVault || c.InBathhouse) && (c.Id == plan.HeroId || plan.FoodIds.Contains(c.Id))), ct);
        if (plan.FoodIds.FirstOrDefault(FoodKept().Contains) is var keptId and > 0)
            throw new RaidActions.Autoplay.FoodKeptException(keptId, $"{Who(keptId)} fuses another champion (kept out of the food)");
        await SelectInTavern(plan.HeroId, ct, fromTop: true);
        // Ticks left from an entry that failed (2026-12-07 dry run: #485 stayed ticked under the next champion) are taken off first.
        var (_, tm, _) = await Read(ct);
        foreach (var stray in tm.Where(t => t.Kind == "tavern-hero" && t.Active && t.Note == "selected" && t.Id is { } i && i != plan.HeroId && !plan.FoodIds.Contains(i)).Select(t => t.Id!.Value).Distinct().ToList())
        {
            await SelectInTavern(stray, ct, fromTop: true, tick: false);
            log($"autoplay: {Who(stray)} unticked (left from an earlier entry)");
        }
        foreach (var food in plan.FoodIds) await SelectInTavern(food, ct, fromTop: true, tick: true);
        await Pause(800, ct);
        var (_, t1, _) = await Read(ct);
        // Exactly the plan's champions ticked, nobody else (the game may pick material by itself): otherwise nothing is pressed.
        // The main champion sits in the main slot, not ticked in the material list (2026-12-07 dry run): the ticks are exactly the plan's food.
        var wanted = plan.FoodIds.ToHashSet();
        var ticked = t1.Where(t => t.Kind == "tavern-hero" && t.Active && t.Note == "selected" && t.Id is not null && t.Id != plan.HeroId).Select(t => t.Id!.Value).ToHashSet();
        if (!ticked.SetEquals(wanted))
            throw new PlayStopException($"The Tavern's selection is {string.Join(",", ticked.Order().Select(i => "#" + i))}, not the plan's {string.Join(",", wanted.Order().Select(i => "#" + i))}. Screen dump: {DumpScreen("manual rank-up selection")}");
        var go = t1.FirstOrDefault(t => t.Kind == "tavern-rankup-go");
        if (go is null || go.NotClickable is not null)
            throw new PlayStopException($"The Rank Up button is not ready ({go?.NotClickable ?? "not found"}). Screen dump: {DumpScreen("manual rank-up button")}");
        if (dryRun)
        {
            if (go.Rect is { } r) Shot($"autoplay: WOULD CLICK Rank Up, {Who(plan.HeroId)} with {string.Join("+", plan.FoodIds.Select(Who))} (dry run: NOT pressed)", r, always: true);
            return false;
        }
        try { await Click("tavern-rankup-go", null, (s2, _) => Top(s2) == UiState.MessageBoxView, "the rank-up", ct, within: TimeSpan.FromSeconds(4), shot: true); }
        catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { }
        await Pause(1500, ct);
        var after = await Settled(ct);
        if (Top(after) == UiState.MessageBoxView)
        {
            // A confirmation the dump does not tell: not answered yet; closed, this entry fails.
            var dump = DumpScreen("manual rank-up message box");
            await Back(UiState.MessageBoxView, ct);
            throw new PlayStopException($"The Tavern asked something (closed, nothing ranked up). Screen dump: {dump}");
        }
        var now = (await Account(ct)).Data.Champions;
        var hero = now.FirstOrDefault(c => c.Id == plan.HeroId);
        if (hero is null || hero.Rank <= rank0 || plan.FoodIds.Any(f => now.Any(c => c.Id == f)))
            throw new PlayStopException($"Rank Up was pressed but {Who(plan.HeroId)} is {(hero is null ? "gone" : $"rank {hero.Rank}")} and the food {(plan.FoodIds.Any(f => now.Any(c => c.Id == f)) ? "is still there" : "is gone")}. Screen dump: {DumpScreen("manual rank-up not done")}");
        log($"autoplay: ranked up {Who(plan.HeroId)} to {hero.Rank}*, food gone");
        await Pause(1200, ct);
        return true;
    }

    private bool? _tavernVault;

    /// <summary>
    /// Home from the Tavern. The vault boxes are the game's one champion filter (2026-12-07: left on, the champion screen listed all 116 and a gear run
    /// lost Lady Annabelle): switched off first.
    /// </summary>
    private async Task LeaveTavernAsync(CancellationToken ct)
    {
        if (_tavernVault != false)
            try
            {
                // A Vault champion in the main slot keeps the vault boxes on (2026-12-07: the untick did not take): the slot is emptied first.
                var (_, t0, _) = await Read(ct);
                if (t0.Any(t => t.Kind == "tavern-deselect" && t.NotClickable is null))
                {
                    await Click("tavern-deselect", null, (_, _) => true, "the main slot emptied", ct);
                    await Pause(800, ct);
                }
                await TavernVault(false, ct);
            }
            catch (PlayStopException e) { log($"autoplay: the Tavern filter's vault boxes were not switched off: {e.Message}"); }
        await HomeAsync(Action("from the Tavern"), ct);
    }

    /// <summary>
    /// The Tavern list with the vaults or without (2026-12-07): the filter opened, each vault box set, the panel closed by its Apply (or the filter again).
    /// Known state skipped; the first time it is read from the panel.
    /// </summary>
    private async Task TavernVault(bool include, CancellationToken ct)
    {
        if (_tavernVault == include) return;
        var (_, targets, _) = await Read(ct);
        if (!targets.Any(t => t.Kind == "team-filter-vault"))
        {
            if (!targets.Any(t => t.Kind == "tavern-filter" && t.NotClickable is null))
            {
                if (!include) return;
                throw new PlayStopException($"The Tavern's champion filter was not found (Vault champions cannot be listed). Screen dump: {DumpScreen("tavern filter")}");
            }
            await Click("tavern-filter", null, (_, scan) => scan().Targets.Any(t => t.Kind == "team-filter-vault"), "the filter shows its vault boxes", ct, within: TimeSpan.FromSeconds(6));
            await Pause(800, ct);
        }
        var changed = false;
        var (from, to) = include ? ("off", "on") : ("on", "off");
        for (var i = 0; i < 4; i++)
        {
            var (_, now, _) = await Read(ct);
            var box = now.FirstOrDefault(t => t.Kind == "team-filter-vault" && t.Note == from && t.NotClickable is null);
            if (box is null) break;
            await Click("team-filter-vault", t => t.Path == box.Path, (_, scan) => scan().Targets.Any(t => t.Kind == "team-filter-vault" && t.Path == box.Path && t.Note == to),
                $"{box.Name} {(include ? "ticked" : "unticked")}", ct, within: TimeSpan.FromSeconds(5));
            changed = true;
        }
        var (_, after, _) = await Read(ct);
        var left = after.Count(t => t.Kind == "team-filter-vault" && t.Note == from);
        log($"autoplay: Tavern filter: vaults {(include ? "included" : "left out")}{(changed ? "" : " already")}{(left > 0 ? $", {left} box(es) not set" : "")}");
        if (after.FirstOrDefault(t => t.Kind == "tavern-filter-apply" && t.NotClickable is null) is not null)
            await Click("tavern-filter-apply", null, (_, _) => true, "the filter closes", ct);
        else if (after.Any(t => t.Kind == "team-filter-vault" && t.NotClickable is null))
            await Click("tavern-filter", null, (_, _) => true, "the filter closes", ct);
        await Pause(1200, ct);
        if (left > 0) throw new PlayStopException($"The Tavern filter's vault boxes could not all be set. Screen dump: {DumpScreen("tavern filter boxes")}");
        _tavernVault = include;
    }

    /// <summary>The Tavern's Rank Up tab on top (village → Tavern → Rank Up tab), by the shortest way from wherever the game is.</summary>
    private async Task OpenTavernRankUp(CancellationToken ct)
    {
        _nav.FitWindow();
        var failedClicks = 0;
        for (var hop = 0; hop < 10; hop++)
        {
            var s = await Settled(ct);
            var (_, targets, _) = await Read(ct);
            if (Has(s, PlayTargets.TavernView))
            {
                if (targets.FirstOrDefault(t => t.Kind == "tavern-rankup-tab") is { Note: "off" })
                {
                    await Click("tavern-rankup-tab", null, (_, scan) => scan().Targets.Any(t => t.Kind == "tavern-rankup-tab" && t.Note == "on"), "the Rank Up tab", ct);
                    await Pause(800, ct);
                    continue;
                }
                return;
            }
            try
            {
                if (targets.Any(t => t.Kind == "champion-tavern"))
                    await Click("champion-tavern", null, (s2, _) => Has(s2, PlayTargets.TavernView), "the Tavern opens", ct, within: TimeSpan.FromSeconds(10));
                else if (!Input.NavigatingDriver.AtVillage(s)) await HomeAsync(Action("to the village"), ct);
                else if (targets.Any(t => t.Kind == "village-tavern" && t.NotClickable is null))
                    await Click("village-tavern", null, (s2, _) => Has(s2, PlayTargets.TavernView), "the Tavern opens", ct, within: TimeSpan.FromSeconds(10));
                else
                    await Click("village-heroes", null, (s2, _) => Has(s2, "HeroesInfoOverlay"), "the champion screen opens", ct, within: TimeSpan.FromSeconds(10));
            }
            // 2026-12 logs: "After clicking champion screen: Tavern, expected the Tavern opens; the screen shows HeroesInfoOverlay": the click was too early or
            // missed. Not an error of the rank-up: home and again, from the village (the village's own Tavern button), up to twice.
            catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal) && ++failedClicks <= 2)
            {
                log($"autoplay: the Tavern did not open ({e.Message}); going home and trying again");
                await HomeAsync(Action("to the village"), ct);
            }
        }
        throw new PlayStopException($"The Tavern's Rank Up tab was not reached in 10 steps. Screen dump: {DumpScreen("tavern rank up not reached")}");
    }

    /// <summary>
    /// Fast Rank Up with the vaults or without (2026-10-31: a maxed 2★ in the vault took the food a maxed food champion needed, so without them unless the
    /// food may come from them): the filter panel opened, each vault box set, the panel closed.
    /// </summary>
    private async Task FoodVault(bool include, CancellationToken ct)
    {
        var (_, targets, _) = await Read(ct);
        if (!targets.Any(t => t.Kind == "team-filter-vault"))
        {
            await Click("fastrankup-filter", null, (_, scan) => scan().Targets.Any(t => t.Kind == "team-filter-vault"), "the food filter opens", ct, within: TimeSpan.FromSeconds(6));
            await Pause(800, ct);
        }
        var changed = false;
        for (var i = 0; i < 4; i++)
        {
            var (_, now, _) = await Read(ct);
            var (from, to) = include ? ("off", "on") : ("on", "off");
            var box = now.FirstOrDefault(t => t.Kind == "team-filter-vault" && t.Note == from && t.NotClickable is null);
            if (box is null) break;
            await Click("team-filter-vault", t => t.Path == box.Path, (_, scan) => scan().Targets.Any(t => t.Kind == "team-filter-vault" && t.Path == box.Path && t.Note == to),
                $"{box.Name} {(include ? "ticked" : "unticked")}", ct, within: TimeSpan.FromSeconds(5));
            log($"autoplay: {(include ? "ticked" : "unticked")} {box.Name}");
            changed = true;
        }
        log($"autoplay: Fast Rank Up's food filter: vaults {(include ? changed ? "now included" : "already included" : changed ? "now left out" : "already left out")}");
        // The panel closed by its Apply (seen 2026-10-31) when it is open; it stays loaded when closed, so "open" is its Apply in view.
        static bool Open(UiTarget t) => t.Kind == "food-filter-apply" && t.NotClickable is null && t.FullyVisible
            && t.Rect is { } r && t.ClientWidth is { } w && r.X >= 0 && r.X + r.Width <= w;
        var (_, after, _) = await Read(ct);
        if (after.Any(Open))
        {
            await Click("food-filter-apply", Open, (_, _) => true, "the food filter closes", ct);
            await Pause(1200, ct);
        }
    }

    /// <summary>The Tavern's Fast Rank Up on top (village → Tavern → Rank Up tab → Fast Rank Up).</summary>
    private async Task OpenFastRankUp(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 10; hop++)
        {
            var s = await Settled(ct);
            var (_, targets, _) = await Read(ct);
            if (targets.Any(t => t.Kind == "fastrankup-grade")) return;
            if (Has(s, PlayTargets.TavernView))
            {
                if (targets.FirstOrDefault(t => t.Kind == "tavern-rankup-tab") is { Note: "off" })
                {
                    await Click("tavern-rankup-tab", null, (_, scan) => scan().Targets.Any(t => t.Kind == "tavern-rankup-tab" && t.Note == "on"), "the Rank Up tab", ct);
                    continue;
                }
                await Click("tavern-fast-rankup", null, (_, scan) => scan().Targets.Any(t => t.Kind == "fastrankup-grade"), "Fast Rank Up opens", ct, within: TimeSpan.FromSeconds(10));
                continue;
            }
            // The champion screen's Tavern button (the village's Tavern building has no screen rect).
            if (targets.Any(t => t.Kind == "champion-tavern"))
            {
                await Click("champion-tavern", null, (s2, _) => Has(s2, PlayTargets.TavernView), "the Tavern opens", ct, within: TimeSpan.FromSeconds(10));
                continue;
            }
            if (Has(s, "HeroesInfoOverlay"))
                throw new PlayStopException($"The champion screen is open but its Tavern button is not recognised ("
                    + string.Join(" | ", (await Read(ct)).Play.Notes.Where(n => n.StartsWith("champion screen", StringComparison.Ordinal)))
                    + $"). Screen dump: {DumpScreen("champion tavern")}");
            if (!Input.NavigatingDriver.AtVillage(s)) { await HomeAsync(Action("to the village"), ct); continue; }
            if (targets.Any(t => t.Kind == "village-tavern" && t.NotClickable is null))
                await Click("village-tavern", null, (s2, _) => Has(s2, PlayTargets.TavernView), "the Tavern opens", ct, within: TimeSpan.FromSeconds(10));
            else
                await Click("village-heroes", null, (s2, _) => Has(s2, "HeroesInfoOverlay"), "the champion screen opens", ct, within: TimeSpan.FromSeconds(10));
        }
        throw new PlayStopException($"Fast Rank Up not reached in 10 steps. Screen dump: {DumpScreen("fast rank up not reached")}");
    }

    /// <summary>
    /// Selects Fast Rank Up's grade tab. False (logged, nothing ranked) when the game has the tab locked (seen 2026-11-08 on a level 32
    /// account: grade 4 would not select) or the click does not select it: that grade is skipped, the other grades still run.
    /// </summary>
    private async Task<bool> SelectGrade(int grade, CancellationToken ct)
    {
        var (_, targets, _) = await Read(ct);
        var tab = targets.FirstOrDefault(t => t.Kind == "fastrankup-grade" && t.Id == grade)
            ?? throw new PlayStopException($"Fast Rank Up shows no grade {grade} ({string.Join(", ", targets.Where(t => t.Kind == "fastrankup-grade").Select(t => $"{t.Id}: {t.Note}"))}).");
        if (tab.Note?.StartsWith("selected", StringComparison.Ordinal) == true) return true;
        if (tab.Note?.Contains("locked", StringComparison.Ordinal) == true)
        {
            log($"autoplay: grade {grade}: the game has this grade locked ({tab.Note}): skipped");
            return false;
        }
        try
        {
            await Click("fastrankup-grade", t => t.Id == grade, (_, scan) => scan().Targets.Any(t => t.Kind == "fastrankup-grade" && t.Id == grade
                && t.Note?.StartsWith("selected", StringComparison.Ordinal) == true), $"grade {grade} selected", ct);
        }
        catch (Exception e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal))
        {
            var now = (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "fastrankup-grade" && t.Id == grade)?.Note;
            log($"autoplay: grade {grade}: the tab did not select ({now ?? "not shown"}): skipped. Screen dump: {DumpScreen($"grade {grade} not selected")}");
            return false;
        }
        await Pause(600, ct);
        return true;
    }

    public async Task<int> SummonMysteryAsync(int count, bool dryRun, CancellationToken ct)
    {
        log($"autoplay: STEP opening up to {count} Mystery shard(s) for food");
        await OpenPortal(ct);
        const int Mystery = 1;
        var opened = 0;
        for (var k = 0; k < count; k++)
        {
            // The last summon's champion card over the Portal (2026-11-24, 165001576: "the selected shard is , not Mystery"): closed first.
            for (var c = 0; c < 3 && Top(await Settled(ct)) is "PortalHeroInfoDialog" or "HeroInfoDialog"; c++)
            {
                await Back(Top(await ReadState(ct))!, ct);
                await Pause(1000, ct);
            }
            var (_, targets, play) = await Read(ct);
            if (play.SelectedShard != Mystery)
            {
                await Click("portal-shard", t => t.Id == Mystery, (_, scan) => scan().SelectedShard == Mystery, "Mystery shards selected", ct);
                (_, targets, play) = await Read(ct);
            }
            var left = targets.FirstOrDefault(t => t.Kind == "portal-shard" && t.Id == Mystery)?.Note is { } note
                && Regex.Match(note, @"count (\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : (int?)null;
            if (left is not > 0) { log($"autoplay: no Mystery shard left ({left?.ToString(CultureInfo.InvariantCulture) ?? "count not read"})"); break; }
            var summon = targets.FirstOrDefault(t => t.Kind == "portal-summon1");
            if (dryRun)
            {
                if (summon?.Rect is { } r) Shot($"autoplay: WOULD CLICK Summon x1 with a Mystery shard ({left} left; dry run: NOT pressed)", r, always: true);
                else log($"autoplay: Summon x1 not identified: {summon?.Note ?? "no portal-summon1 target"}");
                break;
            }
            await Click("portal-summon1", null, (_, scan) => !scan().Targets.Any(t => t.Kind == "portal-shard" && t.Id == Mystery && t.Note == $"type {Mystery}, count {left}, selected"),
                "a champion summoned", ct, within: TimeSpan.FromSeconds(20), shot: true,
                before: p => p.SelectedShard == Mystery ? null : $"the selected shard is {p.SelectedShard}, not Mystery");
            opened++;
            await Pause(2500, ct); // the summon's show starts after the click
            // The new champion's card (PortalHeroInfoDialog, seen 2026-10-31) slides in: its close is tried until it is on screen.
            for (var i = 0; i < 14; i++)
            {
                await Pause(1500, ct);
                var (s2, t2, _) = await Read(ct);
                if (Top(s2) == "PortalDialog" && t2.Any(t => t.Kind == "portal-summon1" && t.NotClickable is null)) break;
                if (Top(s2) == "PortalHeroInfoDialog")
                {
                    // Its CloseButton is off the window (2026-11-20): the game's back key (never its own Summon button).
                    if (Game.Window.GameWindow.Find().Window is { } w && Input.MouseInput.SendEscape(w) is null) log("autoplay: PortalHeroInfoDialog: Esc sent");
                    continue;
                }
                if (Top(s2) is { } top && top != "PortalDialog")
                {
                    try { await Back(top, ct); }
                    catch (PlayStopException e) { log($"autoplay: {top} not closed yet ({e.Message}); trying again"); }
                }
            }
        }
        // Home again; the last champion's card may still be sliding in: one more try after a pause.
        try { await HomeAsync(Action("from the Portal"), ct); }
        catch (Exception e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal))
        {
            log($"autoplay: going home from the Portal failed once ({e.Message}); trying again");
            await Pause(2500, ct);
            await HomeAsync(Action("from the Portal"), ct);
        }
        return opened;
    }

    /// <summary>
    /// A gear review of a campaign row's own team (Ehsan 2026-11-05: "every now and then review gear"): Prepare from the inventory only (unequipped pieces,
    /// nobody else loses one), as for Cursed City. A champion in a vault is left as it is (the row's team plays from the list).
    /// </summary>
    public async Task<string> GearRowTeamAsync(IReadOnlyList<int> team, string fight, bool dryRun, CancellationToken ct)
    {
        var (data, gd, ratings, locks) = await Account(ct);
        var campaignChoice = MakeGearUp(data, gd, ratings, locks, team, fight, fight, new GearTarget("Story"), ct);
        log("autoplay: " + campaignChoice.Line);
        var made = campaignChoice.Plan;
        var picked = made.Members.Where(m => m.Changes && !m.InVault).ToList();
        string? geared = null;
        if (picked.Count > 0)
        {
            var (commands, _, problem) = Prepare.BotCommands(data, gd, fight, picked, ExtractorOutput, dryRun);
            if (commands is null) geared = problem ?? "nothing to equip";
            else
            {
                log($"autoplay: STEP gear review for {fight}: {string.Join(", ", picked.Select(m => $"{m.Name} ({m.Moves.Count} piece(s))"))}");
                foreach (var args in commands) await RunCommand(args, ct);
                var pieces = picked.Sum(m => m.Moves.Count);
                geared = $"{pieces} piece{(pieces == 1 ? "" : "s")} for {string.Join(", ", picked.Select(m => m.Name))}" + (dryRun ? " (dry run)" : "");
            }
        }
        var upgraded = await UpgradeWornAsync([.. team], fight, "energy", dryRun, ct);
        return (geared ?? "nothing better in the inventory; the team keeps its gear") + (upgraded.Length > 0 ? $"; {upgraded}" : "");
    }

    /// <summary>The clean-up's pieces per sale.</summary>
    public const int CleanupBatch = 100;

    public async Task<int> CleanupGearAsync(GearCleanupSettings s, bool dryRun, CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        var all = GearSale.Cleanup(data.Artifacts, s);
        if (all.Count == 0) { log("autoplay: gear clean-up: nothing matches the rules"); return 0; }
        // At most a batch per sale (2026-11-12: 447 pieces at a click each; the chore comes back while pieces remain).
        var pieces = all.Take(CleanupBatch).ToList();
        if (all.Count > pieces.Count) log($"autoplay: gear clean-up: {all.Count} pieces match; {pieces.Count} now, the rest in the next batches");
        log($"autoplay: STEP gear clean-up: {pieces.Count} piece(s): {string.Join(", ", pieces.Take(30).Select(a => $"#{a.Id} {a.Rank}* {a.Rarity} {a.Slot} +{a.Level}"))}{(pieces.Count > 30 ? ", ..." : "")}");
        var plan = RaidExtractor.Battle.SellPlan.Make(data, pieces.Select(a => (a, "gear clean-up (Auto Play)")), $"gear clean-up: {pieces.Count} pieces");
        var (saved, path) = plan.SaveNew(ExtractorOutput, data);
        await RunCommand(["sell", path, "--confirm", saved.Code, .. (dryRun ? new[] { "--dry-run" } : [])], ct);
        return dryRun ? 0 : pieces.Count;
    }

    private string GearDropsFile => Path.Combine(ExtractorOutput, "autoplay", "gear-drops.json");

    public async Task<int> GearAfterBattleAsync(string? area, GearSellSettings settings, bool dryRun, CancellationToken ct)
    {
        if (!settings.Enabled) return 0;
        var (data, _, _, _) = await Account(ct);
        GearDrops drops;
        try { drops = File.Exists(GearDropsFile) ? System.Text.Json.JsonSerializer.Deserialize<GearDrops>(File.ReadAllText(GearDropsFile), AutoplayJson.Options) ?? new() : new(); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { drops = new(); }
        var first = drops.Mark < 0;
        drops = drops.Note(area, data.Artifacts, settings);
        Directory.CreateDirectory(Path.GetDirectoryName(GearDropsFile)!);
        File.WriteAllText(GearDropsFile, System.Text.Json.JsonSerializer.Serialize(drops, AutoplayJson.Options));
        if (first) { log($"autoplay: gear dropped from now on (artifact ids above {drops.Mark}) may be sold"); return 0; }
        var pieces = GearSale.Pick(data.Artifacts, drops.Ids.ToHashSet(), settings);
        if (pieces.Count < settings.Every) return 0;
        log($"autoplay: STEP selling {pieces.Count} drop(s): {string.Join(", ", pieces.Select(a => $"#{a.Id} {a.Rank}* {a.Rarity} {a.Slot}"))}");
        var plan = RaidExtractor.Battle.SellPlan.Make(data, pieces.Select(a => (a, "battle drop (Auto Play)")), $"sell {pieces.Count} drops");
        var (saved, path) = plan.SaveNew(ExtractorOutput, data);
        await RunCommand(["sell", path, "--confirm", saved.Code, .. (dryRun ? new[] { "--dry-run" } : [])], ct);
        return dryRun ? 0 : pieces.Count;
    }

    /// <summary>The Portal's summon tab on top (village → Portal).</summary>
    private async Task OpenPortal(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 6; hop++)
        {
            var s = await Settled(ct);
            var (_, targets, _) = await Read(ct);
            if (targets.Any(t => t.Kind == "portal-shard")) return;
            // A summoned champion's card over the Portal (2026-11-24, 165078741: "portal-shard: not on screen (top PortalHeroInfoDialog)" paused the
            // summon quest for the day): closed, and the Portal looked at again.
            if (Top(s) is "PortalHeroInfoDialog" or "HeroInfoDialog")
            {
                await Back(Top(s)!, ct);
                await Pause(1000, ct);
                continue;
            }
            if (!Input.NavigatingDriver.AtVillage(s)) { await HomeAsync(Action("to the village"), ct); continue; }
            if (await TapBuilding("portal", ct)) await Pause(1500, ct);
            else try
            {
                await Click("village-portal", null, (s2, scan) => !Input.NavigatingDriver.AtVillage(s2) || scan().Targets.Any(t => t.Kind == "portal-shard"), "the Portal opens", ct,
                    within: TimeSpan.FromSeconds(15), shot: true);
            }
            catch (PlayStopException) { }
            await Pause(1500, ct);
            var (s3, t3, _) = await Read(ct);
            if (t3.Any(t => t.Kind == "portal-shard")) return;
            // The spot opened something else (the village was scrolled?): closed, and no more tries.
            if (!Input.NavigatingDriver.AtVillage(s3) && Top(s3) is { } other)
            {
                var dump = DumpScreen("portal spot opened something else");
                await Back(other, ct);
                throw new PlayStopException($"The Portal's spot opened {other}, not the Portal (closed). Screen dump: {dump}");
            }
            throw new PlayStopException($"A click on the Portal's spot opened nothing. Screen dump: {DumpScreen("portal spot")}");
        }
        throw new PlayStopException($"The Portal's shards were not reached. Screen dump: {DumpScreen("portal not reached")}");
    }
}
