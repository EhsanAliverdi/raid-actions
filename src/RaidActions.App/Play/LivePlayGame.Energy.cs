using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.App.Play;

/// <summary>
/// Energy on the live game (plan/energy.md): the account read (resources, stage costs, beaten stages), a dungeon run (village → Battle →
/// Dungeons → the dungeon's tile → difficulty → the stage → team screen with Super Raid as the row says → Start → result), the inbox's
/// energy. Built from the dump on 2026-10-30 with the game closed: **every target rule is to confirm with autoplay-explore** before
/// a dry run (Ehsan: no game use until he says so). Gem refills are not done live until the refill window is explored.
/// </summary>
public sealed partial class LivePlayGame : IEnergyGame
{
    private const string MultiRefillView = "ResourceMultiRefillOverlay";

    public async Task<EnergyAccount> ReadAccountAsync(CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        // Champions a team screen refused count as locked (never food) for this run.
        var champions = data.Champions.Select(c => _notPickable.Contains(c.Id) ? c with { Locked = true } : c).ToList();
        return new EnergyAccount(data.Account.Resources, data.Progress?.StageCosts ?? [], data.Progress?.Areas ?? [], 2, champions,
            data.Inventory?.Shards.GetValueOrDefault("Mystery"));
    }

    public BotOptions LoadBotOptions() => BotOptions.Load(ExtractorOutput);

    public IReadOnlyDictionary<string, ThreeStarState> LoadThreeStars() => ThreeStarState.Load(ExtractorOutput);

    public void SaveThreeStars(IReadOnlyDictionary<string, ThreeStarState> states) => AutoplayJson.WriteAtomic(ThreeStarState.PathIn(ExtractorOutput), states);

    public Dictionary<string, PushLoss> LoadPushLosses() => PushLosses.Load(ExtractorOutput);

    public void SavePushLosses(IReadOnlyDictionary<string, PushLoss> losses) => AutoplayJson.WriteAtomic(PushLosses.PathIn(ExtractorOutput), losses);

    public FarmBook LoadFarm() => FarmBook.Load(ExtractorOutput);

    public void SaveFarm(FarmBook book) => AutoplayJson.WriteAtomic(FarmBook.PathIn(ExtractorOutput), book);

    /// <summary>The dungeon whose stage list this bot opened (as Faction Wars' crypt: a list it did not open is never trusted).</summary>
    private string? _openDungeon;

    /// <summary>A dungeon closed today offers to open it for gems (never paid): the window is closed and the row waits for another day.</summary>
    private const string PaidLocationView = "PaidLocationOpeningOverlay";

    private sealed class ClosedTodayException(string region) : Exception($"{region} is closed today")
    {
        public string Region => region;
    }

    /// <summary>The dungeons screen the battle menu's Dungeons card opens (seen live 2026-10-30).</summary>
    private const string DungeonsView = "DungeonsHUD";

    public async Task<BattleOutcome> RunStageAsync(EnergyRun run, bool dryRun, CancellationToken ct)
    {
        var outcome = await RunStageCoreAsync(run, dryRun, ct);
        RecordStageTeam(run, outcome, dryRun);
        return outcome;
    }

    private static string StageKey(EnergyRun run) => StageTeamMemory.KeyOf(run.Region, run.Difficulty, run.Number);

    /// <summary>A won or lost fight at a stage with a bot-chosen team: the team fielded is remembered (bot round 4: the team that last won stays).</summary>
    private void RecordStageTeam(EnergyRun run, BattleOutcome outcome, bool dryRun)
    {
        if (dryRun || run.Target.Food || outcome.Result is not (BattleResult.Victory or BattleResult.Defeat) || outcome.Team is not { Count: > 0 } team) return;
        if (!BotOptions.Load(ExtractorOutput).StageTeamMemory) return;
        try
        {
            var book = StageTeamMemory.Load(ExtractorOutput);
            var key = StageKey(run);
            book[key] = StageTeamMemory.Record(book.GetValueOrDefault(key), team, outcome.Result == BattleResult.Victory, DateTime.UtcNow);
            StageTeamMemory.Save(ExtractorOutput, book);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"autoplay: the stage's team was not saved: {e.Message}"); }
    }

    /// <summary>
    /// The team the stage's memory wants (the one that last won here, one set by hand, or after losses a simulator-forecast alternative); null: nothing
    /// remembered, the default pick. The alternative is a team of the Content teams' tries or a variant of the strongest, each simulated on the stage
    /// (100 runs, 45 s at most), better than 50% and better than the current team's own forecast.
    /// </summary>
    private async Task<List<int>?> RememberedStageTeam(EnergyRun run, int slots, CancellationToken ct)
    {
        if (!BotOptions.Load(ExtractorOutput).StageTeamMemory) return null;
        var key = StageKey(run);
        var book = StageTeamMemory.Load(ExtractorOutput);
        var shown = (await Read(ct)).Play.TeamIds ?? [];
        var (d, g, _, _) = await Account(ct);
        // No entry yet (a stage the bot never remembered): seeded from the account's battle history, the team with the best record there (bot round 14).
        if (!book.ContainsKey(key))
        {
            try
            {
                var usable = d.Champions.Where(c => !c.InVault && !c.InBathhouse && !_notPickable.Contains(c.Id)).Select(c => c.Id).ToHashSet();
                if (StageTeamHistory.Seed(key, StageTeamHistory.Read(ExtractorOutput), usable.Contains, DateTime.UtcNow) is { } seeded)
                {
                    book[key] = seeded;
                    log($"autoplay: stage team {key}: seeded from the battle history: {string.Join(", ", (seeded.Current ?? []).Select(i => $"#{i}"))}");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var contentArea = BotTeams.ContentArea(run.Target.Area, run.Region, run.AtDifficulty ?? run.Target.Difficulty);
        List<int>? Alternative(IReadOnlyList<List<int>> leaveOut)
        {
            if (run.StageId is not { } stageId) return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var pool = BotTeams.Tries(d, g, extractorRoot, contentArea, slots, 6)
                .Concat(TeamTries.Variants(d.Champions.Where(c => !c.InVault && !_notPickable.Contains(c.Id)).ToList(), slots, 6)).ToList();
            // Bot round 11: the engine of the area (dungeons, or the Campaign) judges the alternatives, a few runs each (30 runs, 4 s at most); the old simulator answers where the engine cannot.
            var rateArea = run.Target.Area == "Story" ? EngineChoice.Campaign : EngineChoice.Dungeon;
            var engineWords = "";
            double Rate(List<int> team)
            {
                try { var sc = ForecastTeam(rateArea, 0, d, g, stageId, team, null, runs: 30, seconds: 4); engineWords = sc.Engine; return sc.Rate; }
                catch (Exception e) when (e is not OperationCanceledException) { return 0; }
            }
            var currentRate = leaveOut.Count > 0 ? Rate(leaveOut[^1]) : 0;
            (List<int>? Team, double Rate) best = (null, Math.Max(0.5, currentRate));
            foreach (var team in pool)
            {
                if (watch.Elapsed > TimeSpan.FromSeconds(45)) break;
                if (leaveOut.Any(x => StageTeamMemory.Same(x, team))) continue;
                var rate = Rate(team);
                if (rate > best.Rate) best = (team, rate);
            }
            log($"autoplay: stage team forecast at {key} ({(engineWords == "" ? "no engine" : engineWords)}): current team {currentRate:P0}, {(best.Team is null ? "no other team over it and 50%" : $"other team {string.Join(",", best.Team.Select(i => $"#{i}"))} {best.Rate:P0}")}");
            return best.Team;
        }
        var decision = StageTeamMemory.Decide(book.GetValueOrDefault(key), shown, slots, StageTeamMemory.RegionFielded(book, key), Alternative, DateTime.UtcNow);
        log($"autoplay: stage team {key}: {decision.Why}{(decision.Team is { } t ? $": {string.Join(", ", t.Select(i => $"#{i}"))}" : "")}");
        if (decision.Entry is { } entry && !Equals(entry, book.GetValueOrDefault(key)))
        {
            book[key] = entry;
            try { StageTeamMemory.Save(ExtractorOutput, book); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return decision.Team;
    }

    private async Task<BattleOutcome> RunStageCoreAsync(EnergyRun run, bool dryRun, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var where = EnergyPlanner.Describe(run);
        // "The bot picks the best" with gear up (the row's, or the place's on Iron Twins / Keeps): geared before the stage opens (Ehsan 2026-11-13).
        var placeTeam = run.Target.RegionTeams.GetValueOrDefault(run.Region);
        var rowChoice = placeTeam ?? new TeamChoice
        {
            Mode = run.Target.Team.Count == 0 && (run.Target.BotTeam || !run.Target.Food) ? TeamMode.BotChooses : TeamMode.Current, GearUp = run.Target.GearUp, PutBack = run.Target.PutBack,
        };
        await PrepareTeam($"{where} team", "energy", BotTeams.ContentArea(run.Target.Area, run.Region, run.AtDifficulty ?? run.Target.Difficulty), EnergyPlaces.Slots(run.Target.Area),
            rowChoice, dryRun, ct, targetFor: d => EnergyGearTarget(d, run));
        log($"autoplay: STEP going to {where}");
        var story = run.Target.Area == "Story";
        var resultView = story ? PlayTargets.StoryResultView
            : run.Region.EndsWith("DoubleAscendDungeon", StringComparison.Ordinal) ? PlayTargets.TwinsResultView : PlayTargets.DungeonResultView;
        // From the last run's result screen, left open (Ehsan 2026-11-05: "don't go back to base after each play"): Replay for the same stage with the same
        // team, Next for the stage after it; anything else, or a button that does not do it, goes the long way.
        var (chainedView, chainedBattle) = await FromResult(run, resultView, ct);
        if (chainedBattle) return await Fought(run, where, resultView, null, started, ct);
        var atTeam = chainedView is { } chained && Top(await ReadState(ct)) == chained;
        if (atTeam) { }
        else if (story) await OpenCampaign(run.Region, run.Difficulty, run.StageId, ct);
        else
        {
            try { await OpenDungeon(run.Region, ct); }
            catch (ClosedTodayException) { return new BattleOutcome(BattleResult.NotStarted, "closed today (the game offers to open it for gems: never)"); }
            try { await SetDifficulty(run.Difficulty, run.StageId, ct); }
            catch (ClosedTodayException)
            {
                await Back(Top(await ReadState(ct))!, ct);
                _openDungeon = null;
                return new BattleOutcome(BattleResult.NotStarted, "not open today (the screen shows another day's stages)");
            }
        }

        if (!atTeam)
        {
            var stage = await FindStage(run.Number, ct, "dungeon-stage", run.StageId);
            await Click("dungeon-stage", t => t.Id == stage.Id, (s2, _) => s2.Top?.Name is { } top && (PlayTargets.IsTeamView(top) || top is PlayTargets.RefillView or UiState.MessageBoxView),
                $"the team screen for {where}", ct);
        }
        var after = await Settled(ct);
        if (Top(after) == PlayTargets.RefillView)
        {
            // Not enough energy: the game offers a refill. Closed (refills are the planner's, not this click's).
            await Back(PlayTargets.RefillView, ct);
            return new BattleOutcome(BattleResult.NotStarted, "not enough energy for this stage (the refill offer was closed)");
        }
        var teamView = Top(after) ?? "";
        if (!PlayTargets.IsTeamView(teamView)) await Refuse(after, where, ct);

        // The place's own team on a "whichever is open today" row (Iron Twins, the Keeps), and "the bot picks the best" (Content teams, vaults included;
        // Ehsan 2026-11-13); the team shown noted per place for the page's "last used in the game".
        NoteTeam($"energy:{run.Region}", (await Read(ct)).Play.TeamIds ?? []);
        var placeChoice = run.Target.RegionTeams.GetValueOrDefault(run.Region);
        if (placeChoice is { Mode: TeamMode.Current }) run = run with { Team = null };
        else if (placeChoice is { Mode: TeamMode.Saved, Ids.Count: > 0 }) run = run with { Team = placeChoice.Ids };
        else if (placeChoice is { Mode: TeamMode.BotChooses } || run.Target is { Food: false, Team.Count: 0 })
        {
            var (bd, bgd, _, _) = await Account(ct);
            // The stage's memory first: the team that won here stays, a team set by hand stands, another only after losses and only when forecast to win.
            if (!run.Target.Food && await RememberedStageTeam(run, EnergyPlaces.Slots(run.Target.Area), ct) is { Count: > 0 } remembered) run = run with { Team = remembered };
            else
            {
            var pick = BotTeams.Pick(bd, bgd, extractorRoot, BotTeams.ContentArea(run.Target.Area, run.Region, run.AtDifficulty ?? run.Target.Difficulty), EnergyPlaces.Slots(run.Target.Area));
            // Every free slot filled (2026-11-21: 4- and 2-champion teams played from the slots the last fight left).
            pick = TopUpTeam(bd, pick, EnergyPlaces.Slots(run.Target.Area), [], "energy");
            if (pick.Count > 0) run = run with { Team = pick };
            }
        }
        if (run.Team is { Count: > 0 } planned)
        {
            // A row's own team without the champions it cannot have (Ehsan 2026-11-04: helpers moved to the reserve vault, and the bot searched the list
            // for them a minute at a time): in a vault, gone from the account, or refused by a team screen this run.
            var champs = (await Account(ct)).Data.Champions.ToDictionary(c => c.Id);
            // Food the planner took from a vault ("Food from the vaults too") stays: the team list shows the vaults for it. The row's own team never comes from one.
            // Vault champions are picked too (the list's vault filters are ticked; Ehsan 2026-11-13: "it can bring champions out of the vaults").
            // A champion training in the Sparring Pit cannot fight (Ehsan 2026-11-24): left out like a vault's.
            foreach (var p in PitHeroes()) _notPickable.Add(p);
            var gone = planned.Where(id => !champs.TryGetValue(id, out var c) || c.InBathhouse || _notPickable.Contains(id)).ToList();
            if (gone.Count > 0) log($"autoplay: left out of the team (in a vault, gone, or refused here): {string.Join(", ", gone.Select(Who))}");
            // A food row never plays without its own farmer (2026-11-08: BlackLord65's Kael not found once in the list, then every Brutal and Hard stage
            // was played with four food, lost, and the farm judge left them all). The refusal is forgotten so the next turn looks for him again.
            if (run.Target.Food && gone.Where(run.Target.Team.Contains).ToList() is { Count: > 0 } farmersGone)
            {
                foreach (var id in farmersGone) _notPickable.Remove(id);
                log($"autoplay: the row's farmer is not in the team ({string.Join(", ", farmersGone.Select(Who))}): not played");
                await Back(teamView, ct);
                return new BattleOutcome(BattleResult.NotStarted, $"the row's farmer {string.Join(", ", farmersGone.Select(Who))} is not available");
            }
            var team = planned.Except(gone).ToList();
            // A slot freed by a left-out champion is filled again (2026-11-21: Thenasil not pickable at Arcane Keep 13, the team went in with 4 of 5).
            if (!run.Target.Food && gone.Count > 0)
                team = TopUpTeam((await Account(ct)).Data, team, EnergyPlaces.Slots(run.Target.Area), gone, "energy");
            // A champion already in the team stays until it is maxed, food or not (Ehsan 2026-11-06: "you keep removing existing champions from campaign
            // heroes even if not maxed"; "I am trying to level up an epic and you remove it"): the planned food only fills the slots that are empty or hold
            // a maxed champion. The row's own team (the farmers chosen in the settings, Kael and Pelops) always plays. Every Campaign row, the 3-star sweep too.
            // Not on a 3-star row without food (Ehsan 2026-11-16: "kael and pelops you should be able to push ... 3 star"): the food left in the slots
            // died and every Brutal 5-1 win had 1 star; only the row's own team plays there.
            if (run.Target.Food || run.Target.Area == "Story" && !(run.Target.ThreeStars && run.Target.Progress))
            {
                var slots = EnergyPlaces.Slots(run.Target.Area);
                var farmers = team.Where(run.Target.Team.Contains).ToList();
                var kept = ((await Read(ct)).Play.TeamIds ?? []).Where(id => !farmers.Contains(id) && champs.TryGetValue(id, out var c) && !FoodPlanner.Maxed(c)
                    && !c.InBathhouse && !_notPickable.Contains(id)).ToList();
                var merged = farmers.Concat(kept).Concat(team.Where(id => !farmers.Contains(id) && !kept.Contains(id))).Distinct().Take(slots).ToList();
                if (kept.Count > 0) log($"autoplay: kept in the team (not maxed): {string.Join(", ", kept.Select(Who))}");
                team = merged;
                // A slot freed by a left-out food champion is filled with other food (2026-11-24, 165078741 Ice Golem 13: Gliseah not pickable, the
                // run went in with 4 of 5; Ehsan: "bot with only 4 champions not 5, why?").
                if (team.Count < slots && gone.Count > 0)
                {
                    var rules = AutoplaySettings.Load(ExtractorOutput).Energy.Food with { UseVault = true };
                    var more = champs.Values.Where(c => !team.Contains(c.Id) && !c.InBathhouse && !_notPickable.Contains(c.Id) && !_unpickable.Contains(c.Id)
                            && !FoodPlanner.Maxed(c) && FoodPlanner.IsFood(c, rules, run.Target.Team))
                        .OrderByDescending(c => c.Level > 1).ThenBy(c => c.Rank).Take(slots - team.Count).Select(c => c.Id).ToList();
                    if (more.Count > 0) log($"autoplay: the team had {team.Count} of {slots}: food added: {string.Join(", ", more.Select(Who))}");
                    team = [.. team, .. more];
                }
            }
            if (team.Count == 0)
            {
                await Back(teamView, ct);
                return new BattleOutcome(BattleResult.NotStarted, "none of the row's team can be picked (in a vault, gone, or refused)");
            }
            // A level-1 food champion is any level-1 food of its rank (the list's shown ones first); a levelled one is wanted by name (its levels count).
            var foodRules = AutoplaySettings.Load(ExtractorOutput).Energy.Food;
            var farmerIds = run.Target.Team;
            int? StandIn(int id, IReadOnlyList<TeamPickRead> picks, IReadOnlyCollection<int> inTeam)
            {
                if (!run.Target.Food || farmerIds.Contains(id) || !champs.TryGetValue(id, out var want) || want.Level > 1) return null;
                return picks.Where(p => p.State is 0 or null && p.Pick is { NotClickable: null } && !inTeam.Contains(p.HeroId) && !_notPickable.Contains(p.HeroId))
                    .Select(p => champs.GetValueOrDefault(p.HeroId)).FirstOrDefault(c => c is { Level: 1 } && c.Rank == want.Rank && !c.InBathhouse
                        && FoodPlanner.IsFood(c, foodRules with { UseVault = true }, farmerIds))?.Id;
            }
            // The row's first farmer leads (slot 1: his leader skill; Ehsan 2026-11-08: "Kael should be leader, why was he on position 4").
            // Every chosen team: its slot 1 leads (Ehsan 2026-11-13); the food row's farmer first.
            var leader = (run.Target.Food ? run.Target.Team : planned).FirstOrDefault(team.Contains) is var f and not 0 ? f : (int?)null;
            if (leader is { } l) team = [l, .. team.Where(id => id != l)];
            if (!await SetRunTeam(team, teamView, ct, standIn: StandIn, leader: leader))
                return new BattleOutcome(BattleResult.Retry, $"not pickable here, left out from now on: {string.Join(", ", _notPickable.Select(Who))}");
        }
        // A run with its own team (the food farm) keeps it; any other uses the Teams card.
        if (run.Team is not { Count: > 0 } && !await ApplyDefaultTeam("energy", teamView, ct))
            return new BattleOutcome(BattleResult.NotStarted, "the Teams card's team was refused here");
        await ThrowIfBackgroundBattle(where, ct);
        if ((await Read(ct)).Play is { TeamSlots: > 0 } shownTeam && (shownTeam.TeamIds?.Count ?? 0) < shownTeam.TeamSlots)
            log($"autoplay: WARNING team of {shownTeam.TeamIds?.Count ?? 0} of {shownTeam.TeamSlots} slots at Start: {string.Join(", ", (shownTeam.TeamIds ?? []).Select(Who))}");
        await SetSuperRaid(run.Target.SuperRaid, teamView, ct);
        // An empty team screen (no team ever saved there; seen 2026-10-31 on the Hydra): nothing to start with, the row waits.
        if (((await Read(ct)).Play.TeamIds ?? []).Count == 0)
        {
            await Pause(1000, ct);
            if (((await Read(ct)).Play.TeamIds ?? []).Count == 0)
            {
                await Back(teamView, ct);
                return new BattleOutcome(BattleResult.NotStarted, "no team saved there: set one in the game once");
            }
        }
        if (dryRun)
        {
            var (_, targets, _) = await Read(ct);
            var start = targets.FirstOrDefault(t => t.Kind == "team-start" && t.View == teamView);
            if (start?.Rect is { } r) Shot($"autoplay: WOULD CLICK Start, {where} (dry run: NOT pressed)", r, always: true);
            else log($"autoplay: Start not identified on {teamView}. Screen dump: {DumpScreen("team start")}");
            await Back(teamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, start?.NotClickable is null && start is not null ? "Start shown, not pressed" : $"Start not identified: {start?.Note ?? "no team-start target"}");
        }
        try
        {
            await Click("team-start", t => t.View == teamView, (s2, _) => s2.Active.Any(v => BattleViews.Contains(v.Name)) || Top(s2) is PlayTargets.RefillView or MultiRefillView or UiState.MessageBoxView,
                "the battle starts", ct, within: TimeSpan.FromSeconds(25), shot: true);
        }
        catch (PlayStopException)
        {
            var nothing = await ReadState(ct);
            if (BackgroundBattleView(nothing) is { } bg)
            {
                // A finished run's results are collected first (its ResultButton); the area then waits a moment and plays on its next turn.
                if (bg.StartsWith("BackgroundBattleStatus", StringComparison.Ordinal) && await CollectBackgroundResults("the status window", ct) > 0)
                    throw new PlayStopException("BackgroundBattleRewardListOverlay: a finished run's results were collected from the status window; the area again shortly");
                log($"autoplay: Start did nothing: the game's background battle is on the screen ({bg}); the area waits");
                if (!_bgDumped) { _bgDumped = true; log($"autoplay: the background-battle window. Screen dump: {DumpScreen("background battle window")}"); }
                throw new PlayStopException($"{bg}: the game has a background battle (running, or its results waiting) over {where}: Start does nothing until it is over");
            }
            // 2026-11-06 (Brutal 12-3, BlackLord65): the game's Energy box (an inbox potion and a gem refill) opened but was not the expected view:
            // the screen is dumped to learn its name, then closed with the team screen.
            var dump = DumpScreen("start did nothing");
            var have = (await ReadAccountAsync(ct)).Resources.GetValueOrDefault(run.Resource);
            log($"autoplay: Start did nothing; the screen shows {string.Join(" > ", nothing.Active.Select(v => v.Name))}; {run.Resource} read {have}, the run costs {run.Cost}. Screen dump: {dump}");
            if (Top(nothing) != teamView && !Has(nothing, teamView)) throw;
            if (Top(nothing) != teamView) await Back(Top(nothing)!, ct);
            await Back(teamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, StartNothingText(have, run.Cost, run.Resource));
        }
        return await Fought(run, where, resultView, teamView, started, ct);
    }

    /// <summary>The run whose result screen is still open (the next run may start from it), with its team and Super Raid; null when it was left.</summary>
    private (string Region, string Difficulty, int Number, string Team, bool Super)? _parked;

    // The same champions in another order are the same team (2026-11-06: the food plan reorders them, and Replay was never used).
    private static string TeamKey(EnergyRun run) => string.Join(",", (run.Team ?? []).Order());

    /// <summary>The result screen of the last run is still open, in the same place: the next run starts from it (no trip to the village).</summary>
    public bool CanChain(EnergyRun run) => _parked is { } p && p.Region == run.Region && p.Difficulty == run.Difficulty;

    /// <summary>
    /// From the result screen left open (Ehsan 2026-11-05: "don't go back to base after each play"): Replay for the same stage with the same team and
    /// Super Raid (the battle starts at once), Next for the stage after it, and otherwise the result's team button ("the exit team then close will go back
    /// to list"): its team screen for the same stage with another team, or closed for the stage list. Returns the team screen it reached, or that the
    /// battle started; (null, false) when none was used (the result is then left the usual way, and the long way is taken).
    /// </summary>
    private async Task<(string? TeamView, bool Battle)> FromResult(EnergyRun run, string resultView, CancellationToken ct)
    {
        var parked = _parked;
        _parked = null;
        if (parked is not { } p) return (null, false);
        if (Top(await ReadState(ct)) != resultView) return (null, false);
        if (p.Region != run.Region || p.Difficulty != run.Difficulty) { await LeaveResult(ct, resultView); return (null, false); }
        var same = p.Number == run.Number;
        var kinds = same && p.Team == TeamKey(run) && p.Super == run.Target.SuperRaid ? new[] { "result-replay", "result-team" }
            : run.Number == p.Number + 1 ? ["result-next", "result-team"] : ["result-team"];
        var (_, targets, _) = await Read(ct);
        var kind = kinds.FirstOrDefault(k => targets.Any(t => t.Kind == k && t.View == resultView && t.NotClickable is null));
        if (kind is null)
        {
            log($"autoplay: none of {string.Join("/", kinds)} on {resultView}: the long way. Screen dump: {DumpScreen("result buttons")}");
            await LeaveResult(ct, resultView);
            return (null, false);
        }
        try
        {
            await Click(kind, t => t.View == resultView, (s2, _) => Top(s2) is { } top && (PlayTargets.IsTeamView(top) || top is PlayTargets.RefillView or MultiRefillView or UiState.MessageBoxView)
                || s2.Active.Any(v => BattleViews.Contains(v.Name)) && !Has(s2, resultView), $"{kind} leads on", ct, within: TimeSpan.FromSeconds(15));
        }
        catch (PlayStopException e)
        {
            log($"autoplay: {kind} did not lead on ({e.Message}): the long way. Screen dump: {DumpScreen("result " + kind)}");
            return (null, false);
        }
        var after = await Settled(ct);
        if (after.Active.Any(v => BattleViews.Contains(v.Name)) && !Has(after, resultView))
        {
            // Replay starts the battle with the team it had: only pressed when the team and Super Raid are the same.
            log($"autoplay: {kind}: the battle started from the result screen");
            return (null, true);
        }
        if (Top(after) is PlayTargets.RefillView or MultiRefillView)
        {
            await Back(Top(after)!, ct);
            return (null, false);
        }
        var teamView = Top(after);
        if (teamView is null || !PlayTargets.IsTeamView(teamView)) return (null, false);
        // The team screen is for the stage just played: kept for that stage (Next opens the next one's), closed for any other: back on the stage list.
        if (same || kind == "result-next")
        {
            log($"autoplay: {kind}: on {teamView} without going back to the village");
            return (teamView, false);
        }
        await Back(teamView, ct);
        log($"autoplay: {kind}, then closed: on {Top(await ReadState(ct))} without going back to the village");
        return (null, false);
    }

    /// <summary>
    /// A started battle to its end. Its result screen is left open after a win or a loss (anything over it closed), for the next run to start from
    /// (<see cref="FromResult"/>); any other end leaves it the usual way.
    /// </summary>
    private async Task<BattleOutcome> Fought(EnergyRun run, string where, string resultView, string? teamView, DateTime started, CancellationToken ct)
    {
        var inBattle = await ReadState(ct);
        // The game's offer to buy what the stage costs, energy or keys (2026-11-02: Iron Twins, its multi-refill screen): closed, never pressed; the row rests.
        if (Top(inBattle) is PlayTargets.RefillView or MultiRefillView)
        {
            await Back(Top(inBattle)!, ct);
            if (teamView is not null) await Back(teamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, "not enough energy or keys (the refill offer was closed)");
        }
        // Minotaur's Labyrinth with every champion at today's scroll cap (2026-11-15: "All selected Champions have already earned the maximum number of
        // Scrolls. Do you wish to continue?"): not continued (no scrolls, the energy goes elsewhere); closed, and the labyrinth is closed for today.
        if (Top(inBattle) == UiState.MessageBoxView && MessageBoxTable.Classify(inBattle.MessageBox?.Title, inBattle.MessageBox?.Message)?.Key == MessageBoxTable.MaxScrollsKey)
        {
            await Back(UiState.MessageBoxView, ct);
            if (teamView is not null && Top(await ReadState(ct)) == teamView) await Back(teamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, "closed today: every champion has today's maximum of scrolls");
        }
        if (!inBattle.Active.Any(v => BattleViews.Contains(v.Name))) await Refuse(inBattle, $"Start {where}", ct);
        log($"autoplay: {where} started");
        var result = await WaitBattle(ct, resultView);
        var pve = result?.Pve;
        var outcome = pve?.ResultType switch { 1 => BattleResult.Victory, 2 => BattleResult.Defeat, 3 => BattleResult.Draw, _ => BattleResult.Unknown };
        await ClearOverResult(ct, resultView);
        if (outcome is BattleResult.Victory or BattleResult.Defeat && Top(await ReadState(ct)) == resultView)
            _parked = (run.Region, run.Difficulty, run.Number, TeamKey(run), run.Target.SuperRaid);
        else await LeaveResult(ct, resultView);
        return new BattleOutcome(outcome, $"{(DateTime.UtcNow - started).TotalSeconds:0} s", _fielded);
    }

    /// <summary>The dungeon map's point name for a region (RegionTypeId name) where they differ (seen live 2026-10-31).</summary>
    private static string MapPoint(string region) => region switch
    {
        "IceGolemCave" => "IceGolemsPeak",
        "FireGolemCave" => "FireKnightsCastle",
        "SpiderCave" => "SpidersKeep",
        "ArtifactAscendDungeon" => "ArtifactAscend",
        "AccessoryAscendDungeon" => "AccessoryAscend",
        _ when region.EndsWith("DoubleAscendDungeon", StringComparison.Ordinal) => "DoubleAscend",
        _ => region,
    };

    /// <summary>The dungeons the map showed shut on this UTC day (a Keep not open today, a dungeon locked by level), by region name.</summary>
    private (DateOnly Day, HashSet<string> Regions) _closedOnMap;

    public IReadOnlySet<string> ClosedOnMap => _closedOnMap.Day == DateOnly.FromDateTime(DateTime.UtcNow) ? _closedOnMap.Regions : new HashSet<string>();

    /// <summary>Map points to regions (the Iron Twins' tile is one for four fortresses and says nothing about today's, so it is left out).</summary>
    private void NoteClosedOnMap(IReadOnlySet<string> points)
    {
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        if (_closedOnMap.Day != day) _closedOnMap = (day, []);
        foreach (var p in RaidExtractor.Autoplay.EnergyPlaces.All)
            if (p.Area == "Dungeon" && !p.Region.EndsWith("DoubleAscendDungeon", StringComparison.Ordinal) && !p.Region.StartsWith("Any", StringComparison.Ordinal)
                && p.Region != "EventDungeon" && points.Contains(MapPoint(p.Region)))
                _closedOnMap.Regions.Add(p.Region);
    }

    /// <summary>
    /// Bot round 38: a dungeon result on top and the next stop is a dungeon: the result's WorldMapButton opens the Dungeons map (one tap), where OpenDungeon reads the tiles,
    /// instead of Lobby (village, an offer, Battle, Dungeons). False when the button is not there or the map did not open (the Lobby way follows).
    /// </summary>
    private async Task<bool> TryResultToMap(UiState s, CancellationToken ct)
    {
        if (Top(s) != PlayTargets.DungeonResultView) return false;
        if (!(await Read(ct)).Item2.Any(t => t.Kind == "result-map" && t.NotClickable is null)) return false;
        try
        {
            await Click("result-map", null, (s2, _) => !Has(s2, PlayTargets.DungeonResultView), "the dungeon result's map button opens the Dungeons map", ct, view: PlayTargets.DungeonResultView, within: TimeSpan.FromSeconds(8));
        }
        catch (PlayStopException e) when (!ct.IsCancellationRequested)
        {
            log($"autoplay: travel: the result's map button did not work ({Short(e.Message)}): the Lobby way");
            return false;
        }
        _openDungeon = null;
        await Settled(ct);
        log("autoplay: travel: from the dungeon result to the Dungeons map by its map button (1 tap)");
        _trips.Add(new NavTrip("the dungeon result", "the Dungeons map", "the result's map button", 1, 2.2, 4));
        return true;
    }

    /// <summary>The dungeon's stage list on top, from wherever the game is (village → Battle → Dungeons → the dungeon's tile).</summary>
    private async Task OpenDungeon(string region, CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 12; hop++)
        {
            var s = await Settled(ct);
            if (s.InBattle && !Has(s, PlayTargets.DungeonResultView)) { await WaitBattle(ct, PlayTargets.DungeonResultView); continue; }
            if (Has(s, PlayTargets.DungeonResultView)) { if (!await TryResultToMap(s, ct)) await LeaveResult(ct, PlayTargets.DungeonResultView); continue; }
            if (Has(s, PlayTargets.TwinsResultView)) { await LeaveResult(ct, PlayTargets.TwinsResultView); continue; }
            if (Top(s) is { } top && PlayTargets.IsTeamView(top)) { await Back(top, ct); continue; }
            var (_, targets, _) = await Read(ct);
            if (targets.Any(t => t.Kind == "dungeon-stage"))
            {
                if (_openDungeon == region) { await CollectBackgroundResults($"{region}'s stages", ct); return; }
                _openDungeon = null;
                await Back(Top(s)!, ct); // a stage list this bot did not open (or another dungeon's): back to the dungeons
                continue;
            }
            // The dungeon's tile: its note names the map point ("region (DragonsLair)"); some points have their own names (seen 2026-10-31).
            var point = MapPoint(region);
            bool Mine(UiTarget t) => t.Note?.Contains($"({point})", StringComparison.Ordinal) == true;
            if (targets.Any(t => t.Kind == "dungeon-region"))
            {
                if (!targets.Any(t => t.Kind == "dungeon-region" && Mine(t)))
                    throw new PlayStopException($"{region}: no such dungeon tile ({string.Join(", ", targets.Where(t => t.Kind == "dungeon-region").Select(t => t.Name))}). Screen dump: {DumpScreen("dungeon-region not found")}");
                // The map says which dungeons are shut today (bot round 2): DungeonRegionItemContext._regionState, the tile's DungeonRegionState. A Keep closed
                // today is not tapped (the tap only brought the game's offer to open it for gems, closed again); every shut tile is remembered for the day.
                var shut = DungeonMapStates.ClosedPoints(targets.Where(t => t.Kind == "dungeon-region").Select(t => t.Note));
                if (shut.Count > 0) NoteClosedOnMap(shut);
                if (shut.Contains(point))
                {
                    log($"autoplay: the dungeon map shows {region} shut today ({string.Join(", ", shut)}): not opened");
                    throw new ClosedTodayException(region);
                }
                await DragIntoView("dungeon-region", ct, Mine);
                await Click("dungeon-region", Mine, (s2, scan) => !Has(s2, DungeonsView) || Top(s2) == PaidLocationView || scan().Targets.Any(t => t.Kind == "dungeon-stage"),
                    $"{region}'s stages open", ct, within: TimeSpan.FromSeconds(15));
                await Pause(800, ct);
                if (Top(await ReadState(ct)) == PaidLocationView)
                {
                    await Back(PaidLocationView, ct);
                    throw new ClosedTodayException(region);
                }
                if (!(await Read(ct)).Item2.Any(t => t.Kind == "dungeon-stage"))
                    throw new PlayStopException($"{region} opened but no stage is recognised. Screen dump: {DumpScreen("dungeon stages not recognised")}");
                _openDungeon = region;
                await CollectBackgroundResults($"{region}'s stages", ct);
                continue;
            }
            // The dungeons screen (DungeonsHUD, seen live 2026-10-30) open but no tile recognised: the rule is to fix from the dump.
            if (Has(s, DungeonsView))
                throw new PlayStopException($"The dungeons screen is open but no dungeon tile is recognised. Screen dump: {DumpScreen("dungeon tiles not recognised")}");
            if (Top(s) == PlayTargets.BattleMenuView)
            {
                await DragIntoView("mode-dungeon", ct);
                await Click("mode-dungeon", null, (s2, scan) => Has(s2, DungeonsView) || scan().Targets.Any(t => t.Kind == "dungeon-region"), "the dungeons open", ct, within: TimeSpan.FromSeconds(15));
                continue;
            }
            if (!Input.NavigatingDriver.AtVillage(s)) { await TowardsBattleMenu(s, ct); continue; }
            await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView), "the battle menu opens", ct);
        }
        throw new PlayStopException($"Could not open {region}'s stages in 12 steps. Screen dump: {DumpScreen("dungeon not reached")}");
    }

    /// <summary>
    /// The dungeon's difficulty shown: the list shows one difficulty, whose stage ids are its own, so the wanted stage's id in the list
    /// means the right one. Otherwise the dropdown (bottom left, seen live 2026-10-30) is opened and the item named for it clicked.
    /// </summary>
    private async Task SetDifficulty(string difficulty, int? stageId, CancellationToken ct)
    {
        if (stageId is not { } sid) throw new PlayStopException($"No stage id for {difficulty}: the export has no stage costs for this dungeon.");
        for (var tries = 0; tries < 4; tries++)
        {
            var (_, targets, _) = await Read(ct);
            // A stage of the same difficulty in view is enough (stage ids are region, difficulty, number: 2062004 is Hard 4, 2069004 Normal 4); the wanted
            // stage may be further down the list (seen 2026-10-31: Void Keep 20, no difficulty switch at all).
            if (targets.Any(t => t.Kind == "dungeon-stage" && t.Id is { } id && id / 1000 == sid / 1000)) return;
            var item = targets.FirstOrDefault(t => t.Kind == "cc-difficulty-item" && t.NotClickable is null && SameName(t.Note, difficulty));
            if (item is not null)
            {
                log($"autoplay: STEP switching the dungeon to {difficulty}");
                await Click("cc-difficulty-item", t => t == item || t.Name == item.Name, (_, scan) => scan().Targets.Any(t => t.Kind == "dungeon-stage" && t.Id == sid),
                    $"the dungeon shows {difficulty}", ct, within: TimeSpan.FromSeconds(10));
                await Pause(800, ct);
                continue;
            }
            // No difficulty switch and other stages shown: the screen is another dungeon's day (Iron Twins: one fortress a day; seen
            // 2026-10-31), so this one is not open today.
            if (!targets.Any(t => t.Kind == "dungeon-dropdown" && t.NotClickable is null) && targets.Any(t => t.Kind == "dungeon-stage"))
                throw new ClosedTodayException($"stage id {sid}");
            await Click("dungeon-dropdown", null, (_, scan) => scan().Targets.Any(t => t.Kind == "cc-difficulty-item"), "the difficulty list opens", ct, within: TimeSpan.FromSeconds(8));
            await Pause(500, ct);
        }
        throw new PlayStopException($"The dungeon does not show {difficulty} (stage id {sid} not in the list). Screen dump: {DumpScreen("dungeon difficulty")}");

        // The export says "None" for Normal; the dropdown's text may carry more than the name.
        static bool SameName(string? text, string want) => text is { } x && (x.Trim().Contains(want, StringComparison.OrdinalIgnoreCase)
            || want == "Normal" && x.Trim().Contains("None", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The team screen's Super Raid box set as the row says (none shown: fine only when the row does not want it).</summary>
    /// <summary>Super Raid on or off; true when the box is on for this run.</summary>
    /// <summary>Why a Start did nothing: "not enough energy" only when the resource read is under the cost (never a guess).</summary>
    public static string StartNothingText(double have, double cost, string resource) =>
        have < cost ? $"Start did nothing (not enough energy: {resource} {have:0.#} of {cost:0.#})"
            : $"Start did nothing ({resource} {have:0.#} covers the {cost:0.#} cost: not an energy problem)";

    private async Task<bool> SetSuperRaid(bool wanted, string teamView, CancellationToken ct)
    {
        // The box's state settles after the team screen opens (2026-10-30, Campaign: read "on", then "unavailable"): read after a pause.
        await Pause(1200, ct);
        var (_, targets, _) = await Read(ct);
        var box = targets.FirstOrDefault(t => t.Kind == "super-raid" && t.View == teamView);
        if (box is null)
        {
            if (!wanted) return false;
            throw new PlayStopException($"The Super Raid box is not found on the team screen. Screen dump: {DumpScreen("super raid")}");
        }
        if (box.Note == (wanted ? "on" : "off")) return wanted;
        if (box.Note is not ("on" or "off"))
        {
            // Read as not offered (seen 2026-10-31 on Campaign and Dragon's Lair: "unavailable"). 2026-11-23: the Faction Wars crypts (0 of 178 battles) and
            // Doom Tower (0 of 65) always read so while the dungeons' box works, so the reading is doubted: "unavailable" or "unknown" is clicked once and
            // read again (a box the game really disables ignores the click); "locked" is left (its click may open the unlock popup). Else a normal run.
            if (!wanted) return false;
            if (box.Note is "unavailable" or "unknown")
            {
                log($"autoplay: STEP Super Raid reads {box.Note}: one click to see if the game takes it");
                try
                {
                    await Click("super-raid", t => t.Path == box.Path, (_, scan) => scan().Targets.Any(t => t.Kind == "super-raid" && t.Path == box.Path && t.Note == "on"),
                        "Super Raid on (box read as " + box.Note + ")", ct, within: TimeSpan.FromSeconds(4));
                    log("autoplay: Super Raid took the click: on");
                    return true;
                }
                catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal))
                {
                    var now = (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "super-raid" && t.Path == box.Path)?.Note;
                    if (now == "on") { log("autoplay: Super Raid took the click: on"); return true; }
                    log($"autoplay: Super Raid still {now ?? "not read"} after a click: a normal run");
                    return false;
                }
            }
            log($"autoplay: Super Raid is {box.Note} here now: a normal run");
            return false;
        }
        log($"autoplay: STEP Super Raid {(wanted ? "on" : "off")}");
        // The box did not follow a click once (2026-11-01): one more try; left on or off, the run still goes (it costs and pays double).
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Click("super-raid", t => t.Path == box.Path, (_, scan) => scan().Targets.Any(t => t.Kind == "super-raid" && t.Path == box.Path && t.Note == (wanted ? "on" : "off")),
                    $"Super Raid {(wanted ? "on" : "off")}", ct, within: TimeSpan.FromSeconds(4));
                return wanted;
            }
            catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal))
            {
                var now = (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "super-raid" && t.Path == box.Path)?.Note;
                if (now == (wanted ? "on" : "off")) return wanted;
                if (attempt >= 2) { log($"autoplay: Super Raid stays {now}: the run goes on"); return now == "on"; }
                await Pause(1000, ct);
            }
        }
    }

    public Task<double> CollectInboxAsync(string resource, bool dryRun, CancellationToken ct) =>
        resource == "Energy"
            ? AutoplaySettings.Load(ExtractorOutput).Energy.SourceFor("Energy").InboxOnlyExpiring
                ? CollectInbox(e => PlayTargets.IsEnergy(e) && ChoreRules.ExpiresWithinADay(e.Expires), "Energy", "energy expiring within a day", dryRun, ct)
                : CollectInbox(PlayTargets.IsEnergy, "Energy", "energy", dryRun, ct)
            : Task.FromResult(0d);

    /// <summary>Not done in the live game yet: the refill window's price must be explored first (plan/energy.md step 7).</summary>
    public Task<RefillResult> BuyRefillAsync(string resource, int maxGems, bool dryRun, CancellationToken ct) =>
        Task.FromResult(new RefillResult(false, 0, 0, "gem refills are not explored in the game yet (plan/energy.md step 7)"));
}
