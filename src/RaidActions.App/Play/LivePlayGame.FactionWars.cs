using RaidActions.Game.Navigation;
using System.Text.RegularExpressions;
using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>
/// Faction Wars on the live game: the day's plan from a fresh account read, the team's gear with Manage team's own commands (run in this
/// process: the same plan, vault and remove-gear flows tested on 2026-10-29), and the crypt screens: village → Battle → Faction Wars →
/// the crypt on the map → the stage → the team screen (the saved team must be the one shown) → Start → result.
/// </summary>
public sealed partial class LivePlayGame : IFactionWarsGame
{
    private string ExtractorOutput => RaidExtractor.OutputLayout.ForAccount(Path.Combine(extractorRoot, "output"));

    /// <summary>
    /// Why the game cannot be played now, read only: the account is open on another device (the game's "logged into from another
    /// device" box). Re-log in is never pressed (it would log the person out where they play); Auto Play waits. Null when it can.
    /// </summary>
    public string? SessionTaken()
    {
        var (s, _) = game.ReadUi();
        // The connection error over a battle comes in the game's AlwaysVisibleMessageBox (2026-11-27 09:59, 165181897: "Retry to resend Battle results"), not the plain
        // message box: both are read, so the host presses its Retry (never Re-log in) instead of waiting 30 minutes on a "battle that stays open".
        if (s?.Top?.Name is not (UiState.MessageBoxView or "AlwaysVisibleMessageBox")) return null;
        var text = $"{s.MessageBox?.Title} {s.MessageBox?.Message}";
        if (ConnectionLost(text)) return ConnectionLostText;
        return text.Contains("another device", StringComparison.OrdinalIgnoreCase) || text.Contains("AnotherUserSession", StringComparison.OrdinalIgnoreCase)
            ? "the account is open on another device; waiting (Re-log in is never pressed: it would log you out there)" : null;
    }

    /// <summary>What <see cref="SessionTaken"/> says while the game cannot reach its server (the host then presses Retry now and then).</summary>
    public const string ConnectionLostText = "the game cannot reach its server (Connection error); pressing Retry every 2 minutes";

    public static bool ConnectionLost(string boxText) =>
        Regex.IsMatch(boxText, @"connection error|server connection failed|connection (was |has been )?lost", RegexOptions.IgnoreCase);

    /// <summary>The game's UI can be read now (a game still loading cannot).</summary>
    public bool UiReadable()
    {
        try { return game.ReadUi().Item1 is not null; }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    /// <summary>Presses the connection error box's Retry; null when pressed.</summary>
    public string? RetryConnection()
    {
        try { return _nav.RetryConnection(Action("retry the connection"), CancellationToken.None).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is not OperationCanceledException) { return e.Message; }
    }

    public async Task<FactionWarsDay> PlanDayAsync(CancellationToken ct)
    {
        var (data, gd, ratings, locks) = await Account(ct);
        data = FwRoster(data);
        var day = FactionWarsPlanner.Plan(data, gd, extractorRoot, ratings, locks, DateTime.UtcNow);
        // A faction set to "the bot picks the best" (Ehsan 2026-11-13: every account): the crypt team is the bot's pick (your saved crypt team as it is,
        // else the built members of the suggestion, vaults included), so the team geared is the team played.
        var byId = data.Champions.ToDictionary(c => c.Id);
        return day with
        {
            Open = [.. day.Open.Select(c =>
            {
                c = FactionWarsKeyCost.Known(c);
                if (FactionChoice(c.Faction) is not { Mode: TeamMode.BotChooses }) return c;
                var pick = BotTeams.Pick(data, gd, extractorRoot, "factionwars", Math.Max(5, c.Team.Count), c.Faction);
                if (pick.Count == 0) return c;
                return c with
                {
                    Team = pick, TeamNames = [.. pick.Select(id => byId.TryGetValue(id, out var h) ? h.Name ?? $"#{id}" : $"#{id}")],
                    TeamKind = "bot", InVault = [.. pick.Where(id => byId.TryGetValue(id, out var h) && (h.InVault || h.InBathhouse))],
                    Removable = [.. pick.Where(id => !locks.IsLocked(id))],
                };
            })],
        };
    }

    /// <summary>
    /// The roster the bot builds crypt teams from: without Common and Uncommon champions when the Faction Wars setting says so (on by default; Ehsan
    /// 2026-12-08: "on faction wars you should never use common and uncommon").
    /// </summary>
    private RaidExtractor.SavedExport FwRoster(RaidExtractor.SavedExport data) =>
        AutoplaySettings.Load(ExtractorOutput).FactionWars.NoLowRarity ? data with { Champions = [.. data.Champions.Where(c => !LowRarity(c.Rarity))] } : data;

    private static bool LowRarity(string? rarity) => rarity is "Common" or "Uncommon";

    /// <summary>The team choice for a faction's crypt: its own on the Faction Wars page, else the area's.</summary>
    private TeamChoice? FactionChoice(string faction) => TeamsOf($"faction-wars:{faction}")?.Default ?? TeamsOf("faction-wars")?.Default;

    /// <summary>The crypt team prepared by the shared team preparation (the faction's picker: gear up, put back; plan/team-prep.md).</summary>
    public async Task<string> GearTeamAsync(CryptPlan crypt, bool dryRun, CancellationToken ct)
    {
        // Geared first (it also takes the team out of the vaults: 2026-11-17, KaelStormVex's Courtier was skipped by the push while still in one), then the
        // push (referral accounts) levels it with XP brews.
        // Gear mode GameAutoEquip: the game's own Auto-Equip button gears the team (its restore is recorded); null: not applicable, the bot gears as before.
        var auto = RaidActions.Autoplay.AutoEquipPlan.Uses(AutoplaySettings.Load(ExtractorOutput).FactionWars) ? await AutoEquipTeamAsync(crypt, FactionChoice(crypt.Faction), dryRun, ct) : null;
        var done = auto ?? await PrepareTeam($"Faction Wars: {crypt.Name}", "faction-wars", "factionwars", Math.Max(5, crypt.Team.Count), FactionChoice(crypt.Faction), dryRun, ct,
            team: crypt.Team, faction: crypt.Faction, targetFor: _ => FactionWarsGearTarget(crypt));
        string? pushed = null;
        try { pushed = await PushTeamAsync(crypt.Team, dryRun, ct); }
        catch (PlayStopException e) { log($"autoplay: Faction Wars push: {e.Message}"); await HomeAsync(Action("from the Tavern"), ct); }
        return (done.Length == 0 ? "already prepared today" : done) + (pushed is null ? "" : $"; push: {pushed}");
    }

    private const string BrewView = "InstantBrewLevelUpOverlay";
    private static readonly string[] BrewOrder = ["Magic", "Force", "Spirit", "Void"];

    /// <summary>
    /// The Faction Wars push (Ehsan 2026-11-17; plan/requests-2026-11-17.md): each team member of a ticked rarity below the push level gets XP brews of its own
    /// affinity on the Tavern's Brew screen (its rank's tab, its brew at amount 1, the champion, Upgrade), one brew at a time and checked in the account, until
    /// it reaches the level (never past its rank's maximum: no rank-ups) or the brews run out. Null when nothing was done.
    /// </summary>
    /// <param name="area">The area whose team it is: the account's champion upgrade (Auto Upgrade page, plan/auto-upgrade.md) applies only where that area's
    /// "champions" switch is on.</param>
    public async Task<string?> PushTeamAsync(IReadOnlyList<int> team, bool dryRun, CancellationToken ct, string area = "faction-wars")
    {
        if (AutoplaySettings.Load(ExtractorOutput).Upgrades().ChampionFor(area) is not { } push) return null;
        var done = new List<string>();
        foreach (var id in team)
        {
            var brews = 0;
            for (var round = 0; round < 8; round++)
            {
                var (data, _, _, _) = await Account(ct);
                if (data.Champions.FirstOrDefault(c => c.Id == id) is not { } c || push.TargetFor(c.Rarity, c.Rank, c.Level) is not { } to) break;
                // In a vault (2026-11-17, Smasher8465: Valerie in the Bathhouse): the Brew screen does not list it; the crypt takes it out, the next push levels it.
                if (c.InVault || c.InBathhouse) { log($"autoplay: push: {Who(id)} is in a vault: levelled after it comes out"); break; }
                var affinity = Array.IndexOf(BrewOrder, c.Element);
                var left = data.Inventory?.Items.GetValueOrDefault($"HeroLevelUpItem{c.Element}") ?? 0;
                if (affinity < 0 || left <= 0) { log($"autoplay: push: {Who(id)} needs {c.Element} brews, none left"); break; }
                log($"autoplay: STEP push: {Who(id)} level {c.Level} → {to} ({c.Rarity} {c.Rank}★, {c.Element} brew {left} left)");
                if (dryRun) break;
                await OpenTavernLevel(ct);
                await Click("brew-open", null, (s2, _) => Top(s2) == BrewView, "the Brew screen opens", ct, within: TimeSpan.FromSeconds(8));
                await Pause(1200, ct);
                await Click("brew-grade", t => t.Id == c.Rank, (_, _) => true, $"the {c.Rank}★ tab", ct);
                await Pause(800, ct);
                // "The selected brews and champions will be reset": confirmed (a fresh screen has none; nothing is spent by it).
                if (Top(await Settled(ct)) == UiState.MessageBoxView) { await PressYes("the reset confirmed", ct); await Pause(600, ct); }
                await Click("brew-item", t => t.Id == affinity, (_, _) => true, $"the {c.Element} brew", ct);
                await Pause(600, ct);
                await DragIntoView("brew-hero", ct, t => t.Id == id);
                if (!(await Read(ct)).Targets.Any(t => t.Kind == "brew-hero" && t.Id == id))
                {
                    log($"autoplay: push: {Who(id)} is not on the Brew screen's {c.Rank}★ list: left. Screen dump: {DumpScreen("push hero not listed")}");
                    await Click("brew-close", null, (s2, _) => Top(s2) != BrewView, "the Brew screen closes", ct);
                    break;
                }
                await Click("brew-hero", t => t.Id == id, (_, _) => true, Who(id), ct);
                await Pause(600, ct);
                await Click("brew-upgrade", null, (_, _) => true, "Upgrade", ct);
                await Pause(2500, ct);
                // Whatever the game shows after (a level-up window), then the Brew screen closed.
                for (var k = 0; k < 3; k++)
                {
                    var top = Top(await Settled(ct));
                    if (top is null || top == PlayTargets.TavernView) break;
                    if (top == BrewView) await Click("brew-close", null, (s2, _) => Top(s2) != BrewView, "the Brew screen closes", ct);
                    else await Back(top, ct);
                    await Pause(700, ct);
                }
                var after = (await Account(ct)).Data.Champions.FirstOrDefault(x => x.Id == id)?.Level ?? c.Level;
                if (after <= c.Level) { log($"autoplay: push: {Who(id)} stayed at level {c.Level} after Upgrade: stopped. Screen dump: {DumpScreen("push no level")}"); break; }
                brews++;
            }
            if (brews > 0)
            {
                var now = (await Account(ct)).Data.Champions.FirstOrDefault(x => x.Id == id)?.Level;
                done.Add($"{Who(id)} to level {now} ({brews} brew(s))");
            }
            // Ascension: Rare champions only (Ehsan 2026-11-17: "ascend only rare"), as far as the owned potions pay (MAX); never Epic or Legendary.
            if (push.AscendRareOnly && !dryRun && (await Account(ct)).Data.Champions.FirstOrDefault(x => x.Id == id) is { Rarity: "Rare", InVault: false, InBathhouse: false } rare && rare.Ascension < rare.Rank
                // Only once the levelling is done (2026-11-17: Courtier at 27 of 30 after a pass's 8 brews was not ascended though Ascend was pressed).
                && push.TargetFor(rare.Rarity, rare.Rank, rare.Level) is null)
            {
                try
                {
                    await OpenTavernLevel(ct);
                    await SelectInTavern(id, ct);
                    await Click("ascend-tab", null, (_, _) => true, "the Ascend tab", ct);
                    await Pause(1200, ct);
                    // The tab settles first (2026-11-18: Courtier and Valerie "cannot ascend (no potions)" while their Arcane and affinity potions were there:
                    // read once at 1.2 s, and MAX demanded though it is only there when more than one star is paid). Ascend alone is enough.
                    IReadOnlyList<UiTarget> at = [];
                    for (var r = 0; r < 4; r++)
                    {
                        (_, at, _) = await Read(ct);
                        if (at.FirstOrDefault(t => t.Kind == "ascend-go") is { NotClickable: null }) break;
                        await Pause(800, ct);
                    }
                    if (at.FirstOrDefault(t => t.Kind == "ascend-go") is { NotClickable: null })
                    {
                        // One star at a time, never MAX (2026-11-18, Smasher8465: MAX asked for every star at once, 10 of one potion short, and nothing was
                        // ascended though one star may be paid): the next star on the next pass.
                        // Every required potion there (2026-11-17: Courtier and Valerie were not ascended though Ascend was pressed: their potions were short;
                        // the "+" beside each buys, never pressed).
                        var (_, need, _) = await Read(ct);
                        var reqs = need.Where(t => t.Kind == "required-item").ToList();
                        if (reqs.Count > 0 && reqs.Any(t => t.Note?.Contains("enough True", StringComparison.Ordinal) != true))
                        {
                            log($"autoplay: push: {Who(id)} cannot ascend: potions short ({string.Join(", ", reqs.Select(t => t.Note))})");
                            await HomeAsync(Action("from the Tavern"), ct);
                            goto ascended;
                        }
                        await Click("ascend-go", null, (_, _) => true, "Ascend", ct);
                        await Pause(2500, ct);
                        // The result (2026-11-17: the new stars and stats over the Tavern, its panel moved off to the right; a tap anywhere closes it), a
                        // confirmation (its second button) or another window, then the Tavern as it was.
                        for (var k = 0; k < 4; k++)
                        {
                            var top = Top(await Settled(ct));
                            if (top == UiState.MessageBoxView) { await PressYes("the ascension confirmed", ct); continue; }
                            if (top is { } other && other != PlayTargets.TavernView) { await Back(other, ct); await Pause(1000, ct); continue; }
                            var (w, why) = Game.Window.GameWindow.Find();
                            if (w is null) throw new PlayStopException(why!);
                            var (_, rt, _) = await Read(ct);
                            if (rt.FirstOrDefault(t => t.Kind == "ascend-tab")?.Rect is not { } tab || tab.X < w.Client.Width * 0.95f) break;
                            if (Input.MouseInput.Click(w, w.Client.Width * 0.5f, w.Client.Height * 0.4f, new Random()) is { } notSent) throw new PlayStopException(notSent);
                            await Pause(1500, ct);
                        }
                        var asc = (await Account(ct)).Data.Champions.FirstOrDefault(x => x.Id == id)?.Ascension ?? rare.Ascension;
                        if (asc > rare.Ascension) done.Add($"{Who(id)} ascended {rare.Ascension}→{asc}");
                        else log($"autoplay: push: {Who(id)} was not ascended (still {rare.Ascension}). Screen dump: {DumpScreen("push ascend")}");
                    }
                    else
                    {
                        // The game's own reason is an alert in the middle of the tab (2026-11-18, Ordinator 3* 30 asc 0: Ascend disabled, no potion list): a
                        // screenshot of the window keeps it, as the dump has no text.
                        var shot = at.FirstOrDefault(t => t.Kind == "ascend-go")?.Rect is not null ? Shot($"push: {Who(id)} cannot ascend (the game's alert)", new ClientRect(0, 0, 1298, 732), always: true) : null;
                        log($"autoplay: push: {Who(id)} cannot ascend now (Ascend not pressable: {string.Join("; ", at.Where(t => t.Kind is "ascend-go" or "ascend-max" or "required-item").Select(t => $"{t.Kind} {t.Note} {t.NotClickable}"))}). Screen dump: {DumpScreen("push ascend")}; screenshot: {shot ?? "none"}");
                    }
                    ascended:;
                }
                catch (PlayStopException e) { log($"autoplay: push: ascending {Who(id)}: {e.Message}"); }
            }
        }
        if (done.Count > 0) await HomeAsync(Action("from the Tavern"), ct);
        return done.Count == 0 ? null : string.Join(", ", done);
    }

    public async Task<string> RemoveGearAsync(IReadOnlyList<int> ids, bool dryRun, CancellationToken ct)
    {
        if (ids.Count == 0) return "nobody";
        await StripGear(ids, "reserve", dryRun, ct);
        return dryRun ? "(dry run)" : "done";
    }

    /// <summary>
    /// The champions' gear off through a vault (remove-gear, then <paramref name="then"/>). Some champions are not in the vault screen's
    /// list at all (2026-10-30: Zelotah, used in Cursed City this rotation): the gear still worn then comes off on the champion screen
    /// (unequip) and those champions stay in the list.
    /// </summary>
    private async Task StripGear(IReadOnlyList<int> ids, string then, bool dryRun, CancellationToken ct)
    {
        // Never a locked champion (protected, frozen, the Clan Boss team) nor one wearing a protected piece (Ehsan 2026-11-13: "it must respect the
        // locks, this is very important"): whoever calls this, those are left out.
        var (lockData, _, _, locks) = await Account(ct);
        var refused = ids.Where(id => locks.IsLocked(id) || lockData.Artifacts.Any(a => a.OwnerHeroId == id && locks.ProtectedArtifacts.Contains(a.Id))).ToList();
        if (refused.Count > 0) log($"autoplay: gear not removed (locked, or a protected piece): {string.Join(", ", refused.Select(Who))}");
        ids = [.. ids.Except(refused)];
        if (ids.Count == 0) return;
        var args = ids.Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        try { await RunCommand(["remove-gear", .. args, "--then", then, .. (dryRun ? new[] { "--dry-run" } : [])], ct); }
        catch (PlayStopException e) when (!dryRun)
        {
            var (data, _, _, _) = await Account(ct);
            var worn = data.Champions.Where(c => ids.Contains(c.Id) && c.Artifacts.Count > 0).Select(c => c.Id).ToList();
            if (worn.Count == 0) return;
            log($"autoplay: STEP the vault did not take {string.Join(", ", worn.Select(Who))} ({e.Message}); their gear comes off on the champion screen, they stay in the list");
            await RunCommand(["unequip", .. worn.Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))], ct);
        }
    }

    /// <summary>In a crypt battle's text when it ran as a normal battle (the Super Raid box not there or not set).</summary>
    public const string NormalRunMark = ", normal run";

    private bool _cryptAgain;

    /// <summary>The push already ran for this crypt battle (it opens the crypt again after; never twice in a row).</summary>
    private bool _pushedHere;

    private static readonly Dictionary<string, int> FactionNumber = new()
    {
        ["BannerLords"] = 1, ["HighElves"] = 2, ["SacredOrder"] = 3, ["OgrynTribes"] = 5, ["LizardMen"] = 6, ["Skinwalkers"] = 7, ["Orcs"] = 8,
        ["Demonspawn"] = 9, ["UndeadHordes"] = 10, ["DarkElves"] = 11, ["KnightsRevenant"] = 12, ["Barbarians"] = 13, ["SylvanWatchers"] = 14,
        ["Samurai"] = 15, ["Dwarves"] = 16,
    };

    /// <summary>The push gate: the crypt team, geared as the bot will gear it, simulated on the stage (id 5 + faction 2 digits + 9 + stage 3 digits).</summary>
    /// <summary>The village's Clan vs Clan button (state and countdown, read from its context; no window opened). Null: no button or no state.</summary>
    public async Task<CvcStatus?> ReadCvcAsync(CancellationToken ct)
    {
        await HomeAsync(Action("to the village"), ct);
        var (_, vt, _) = await Read(ct);
        return CvcStatus.FromNote(vt.FirstOrDefault(t => t.Kind == "cvc-status")?.Note, DateTime.UtcNow);
    }

    /// <summary>The gear-up target of a crypt: the highest stage beaten (farming: the team plays it again; a new stage is pushed only when it forecasts a win), the stage Faction Wars holds after two real losses.</summary>
    private GearTarget FactionWarsGearTarget(CryptPlan crypt)
    {
        if (!FactionNumber.TryGetValue(crypt.Faction, out var n)) return new GearTarget(FactionWarsActivity.AreaId);
        var stage = Math.Max(1, crypt.HighestPassed);
        return new GearTarget(FactionWarsActivity.AreaId, StageId: 5_000_000 + n * 10_000 + 9_000 + stage, Cleared: crypt.HighestPassed >= stage, LossLabel: $"{crypt.Name} stage {stage}", LossArea: FactionWarsActivity.AreaId);
    }

    public async Task<StageForecast?> ForecastStageAsync(CryptPlan crypt, int stage, CancellationToken ct)
    {
        if (!FactionNumber.TryGetValue(crypt.Faction, out var n) || crypt.Team.Count == 0) return null;
        var stageId = 5_000_000 + n * 10_000 + 9_000 + stage;
        var (d, g, r, l) = await Account(ct);
        var plan = RaidExtractor.Battle.Prepare.Make(d, g, r, crypt.Team, $"Faction Wars: {crypt.Name}", locks: l);
        var sc = ForecastTeam(FactionWarsActivity.AreaId, 0, d, g, stageId, crypt.Team, plan);
        var (rate, why) = (sc.Rate, sc.Why);
        if (EngineOf(FactionWarsActivity.AreaId) == EngineKind.Old && !why.Contains("not in the static data", StringComparison.Ordinal)) SecondOpinion(FactionWarsActivity.AreaId, stageId, crypt.Team, plan, rate, d, g);
        if (why.Contains("not in the static data", StringComparison.Ordinal)) return null;
        // With the gear the team wears now too, when the gear-up wins: that rate decides whether the gear move can be left out (13 Dec, 165001576: Dwarves bare, lost).
        double? now = rate >= GearBudget.ForecastWins ? ForecastTeam(FactionWarsActivity.AreaId, 0, d, g, stageId, crypt.Team, null).Rate : null;
        return new StageForecast(rate, $"{sc.Engine}: {why}" + (now is { } worn ? $"; with the gear worn now {worn * 100:0}%" : ""), now);
    }

    public async Task<BattleOutcome> FightCryptAsync(CryptPlan crypt, int stage, bool dryRun, CancellationToken ct, bool superRaid = false)
    {
        var started = DateTime.UtcNow;
        await OpenCrypt(crypt, ct);
        // The stage: its button on the crypt's list (scrolled into view).
        var target = await FindStage(stage, ct);
        await Click("fw-stage", t => t.Id == target.Id, (s2, _) => Top(s2) is PlayTargets.FwTeamView or PlayTargets.RefillView or UiState.MessageBoxView,
            $"the team screen for stage {stage}", ct);
        var after = await Settled(ct);
        if (Top(after) == PlayTargets.RefillView)
        {
            // Not enough keys for this stage (higher stages cost more: 2, then 3): the game offers to buy some. Closed; the crypt is done today.
            await Back(PlayTargets.RefillView, ct);
            return new BattleOutcome(BattleResult.NotStarted, "not enough keys for this stage (the offer to buy keys was closed)");
        }
        if (Top(after) != PlayTargets.FwTeamView) await Refuse(after, $"{crypt.Name} stage {stage}", ct);

        // The team the game shows must be the saved crypt team (phase 1 does not change teams).
        var (_, targets, team) = await Read(ct);
        var shown = team.TeamIds ?? [];
        if (shown.Count == 0) log($"autoplay: the team slots were not read; screen dump: {DumpScreen("team slots not read")}");
        _trying = null;
        // The bot chooses (Teams card, Ehsan 2026-11-12: "with a loss you don't waste a key"): the crypt team first, then the faction's other teams,
        // never one that lost at this stage.
        // The faction's own choice on the Faction Wars page (Ehsan 2026-11-13: one team per faction, each "my team", "last used" or "the bot chooses"),
        // else the area's: the bot's, or the crypt team (Content teams).
        var choiceHere = TeamsOf($"faction-wars:{crypt.Faction}")?.Default ?? (TeamsOf("faction-wars")?.Default is { Mode: TeamMode.BotChooses } area ? area : null);
        var wanted = choiceHere switch
        {
            { Mode: TeamMode.Saved, Ids.Count: > 0 } mine => mine.Ids,
            { Mode: TeamMode.Current } when shown.Count > 0 => [.. shown],
            _ => crypt.Team,
        };
        if (choiceHere is { Mode: TeamMode.BotChooses })
        {
            var (fd, _, _, _) = await Account(ct);
            var key = $"faction-wars|{crypt.Name} stage {stage}";
            var tried = LoadTries().GetValueOrDefault(key) ?? [];
            fd = FwRoster(fd);
            var variants = new List<List<int>> { crypt.Team }.Concat(TeamTries.Variants(fd.Champions.Where(c => c.Faction == crypt.Faction).ToList(), Math.Max(1, crypt.Team.Count))).ToList();
            if (TeamTries.Pick(variants, tried) is not { } choice)
            {
                await Back(PlayTargets.FwTeamView, ct);
                return new BattleOutcome(BattleResult.NotStarted, $"every {crypt.Name} team tried at stage {stage} lost");
            }
            (wanted, _trying) = (choice, (key, choice));
            log($"autoplay: STEP {crypt.Name} stage {stage}: the bot's team {string.Join(", ", choice.Select(Who))} ({tried.Count(t => !t.Won)} lost here so far)");
        }
        // A leader with an aura that works here in slot 1 (2026-11-17 00:51, killer8465: Start asked "no aura skill, continue?" and the crypt was left):
        // the team's best aura first; with none in the team, its weakest swapped for the faction's best built aura champion.
        {
            var (ld, lgd, _, _) = await Account(ct);
            var facPool = FwRoster(ld).Champions.Where(c => c.Faction == crypt.Faction && !c.InVault && !c.InBathhouse).ToList();
            var led = RaidExtractor.Autoplay.BotTeams.Led([.. wanted], ld, lgd, "factionwars", facPool);
            if (!led.SequenceEqual(wanted))
            {
                log($"autoplay: STEP {crypt.Name}: the leader with an aura first: {string.Join(", ", led.Select(Who))}");
                wanted = led;
            }
        }
        // The push on the team that will fight (Ehsan 2026-11-17: "you still do Faction Wars with level-1 champions": the gearing step had run earlier in the
        // day, and the team chosen here is not always the geared one): a member below the push level is brewed first, then the crypt opened again.
        if (!dryRun && !_pushedHere && AutoplaySettings.Load(ExtractorOutput).Upgrades().ChampionFor("faction-wars") is { } push)
        {
            var (pd, _, _, _) = await Account(ct);
            if (wanted.Any(id => pd.Champions.FirstOrDefault(c => c.Id == id) is { } c && push.TargetFor(c.Rarity, c.Rank, c.Level) is not null))
            {
                await Back(PlayTargets.FwTeamView, ct);
                _pushedHere = true;
                try
                {
                    var pushed = await PushTeamAsync(wanted, dryRun, ct);
                    log($"autoplay: {crypt.Name}: push before the battle: {pushed ?? "nothing could be levelled"}");
                    return await FightCryptAsync(crypt, stage, dryRun, ct, superRaid);
                }
                finally { _pushedHere = false; }
            }
        }
        // A member in a vault (2026-11-13 23:58, BlackLord65: Umetogi, Chani, Vagabond, Odachi in the reserve vault, no gear: the crypt's team screen does
        // not list them, and the stage-10 battle before was played ungeared): out of the vault (and geared when the faction's picker says so), then again.
        var (vd, _, _, _) = await Account(ct);
        var inVault = wanted.Where(id => vd.Champions.FirstOrDefault(c => c.Id == id) is { InVault: true } or { InBathhouse: true }).ToList();
        if (inVault.Count > 0 && !_cryptAgain && !dryRun)
        {
            log($"autoplay: STEP {crypt.Name}: {string.Join(", ", inVault.Select(Who))} in a vault: taken out first");
            await Back(PlayTargets.FwTeamView, ct);
            // Only out of the vault, no gear move here: the crypt's gear step (GearTeamAsync) has run already today, or the turn's gear check left it out
            // or put it off (10 Dec 11:19, 165514614 Demonspawn: "no gear move needed", then a full gear-up here took 18 min and the turn played 1 battle).
            await RunCommand(["vault-withdraw", .. inVault.Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))], ct);
            await HomeAsync(Action("after the vault"), ct);
            _cryptAgain = true;
            try { return await FightCryptAsync(crypt, stage, dryRun, ct, superRaid); }
            finally { _cryptAgain = false; }
        }
        // Empty slots too (2026-11-16: every referral account's crypt opened with no team; Start did nothing all day and 12 keys a crypt sat full).
        if (!shown.ToHashSet().SetEquals(wanted) || shown.Count > 0 && wanted.Count > 0 && shown[0] != wanted[0])
        {
            // Another team in the slots (2026-10-30: the last one played by hand), or none: the crypt team is set here (Cursed City's routine).
            log($"autoplay: STEP setting {crypt.Name}'s crypt team: {string.Join(", ", wanted.Select(Who))}");
            // A member the crypt's list shows locked is left out and the rest set (2026-11-18, killer8465: Sniper locked in Dark Elves, the crypt skipped);
            // at most two left out, never an empty team.
            for (var dropped = 0; ; dropped++)
            {
                try { await SetTeam(wanted, ct, PlayTargets.FwTeamView, leader: wanted.Count > 0 ? wanted[0] : null); break; }
                catch (LockedHeroException e) when (dropped < 2 && wanted.Count > 1 && wanted.Contains(e.HeroId))
                {
                    log($"autoplay: {crypt.Name}: {Who(e.HeroId)} is locked in this crypt (state {e.State}): the team plays without it");
                    wanted = [.. wanted.Where(id => id != e.HeroId)];
                }
                catch (LockedHeroException e)
                {
                    // Not an error: the crypt cannot field a team today, so it is done for the day (14 Dec 20:22, killer8465: a third member locked in Banner Lords
                    // after a loss; the error came back each pick and Faction Wars was held after 2 errors).
                    await Back(PlayTargets.FwTeamView, ct);
                    return new BattleOutcome(BattleResult.NotStarted, $"{Who(e.HeroId)} cannot be put in the crypt team (state {e.State}), the third member locked here: no team today");
                }
            }
            (_, targets, _) = await Read(ct);
        }
        // Super Raid or a normal run (CryptKeys: Ehsan 2026-11-11); the box not found on this screen: a normal run, logged (the box's names on the
        // crypt's team screen are still to be seen live).
        try { superRaid = await SetSuperRaid(superRaid, PlayTargets.FwTeamView, ct); }
        catch (PlayStopException e) when (e.Message.StartsWith("The Super Raid box is not found", StringComparison.Ordinal))
        {
            log($"autoplay: {crypt.Name}: {e.Message}; a normal run");
            superRaid = false;
        }
        (_, targets, _) = await Read(ct);
        if (dryRun)
        {
            var start = targets.FirstOrDefault(t => t.Kind == "team-start" && t.View == PlayTargets.FwTeamView);
            if (start?.Rect is { } r) Shot($"autoplay: WOULD CLICK Start, {crypt.Name} stage {stage} (dry run: NOT pressed)", r, always: true);
            await Back(PlayTargets.FwTeamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, (start?.NotClickable is null && start is not null ? "Start shown, not pressed" : $"Start not identified: {start?.Note ?? "no team-start target"}")
                + (shown.Count == 0 ? "; the team slots were not read" : "; the saved team is set"));
        }
        try
        {
            await Click("team-start", t => t.View == PlayTargets.FwTeamView, (s2, _) => s2.Active.Any(v => BattleViews.Contains(v.Name)) || Top(s2) is PlayTargets.RefillView or UiState.MessageBoxView
                    or PlayTargets.NoAuraView,
                "the battle starts", ct, within: TimeSpan.FromSeconds(25), shot: true);
            // "No aura skill: start anyway?" (no aura champion in the faction): its one button that is not the close (the screen dumped to check it).
            if (Top(await ReadState(ct)) == PlayTargets.NoAuraView)
            {
                log($"autoplay: {crypt.Name}: the game asks to start without an aura; started anyway. Screen dump: {DumpScreen("no aura confirmation")}");
                // Its "Continue" starts the battle a few seconds later (2026-11-17 02:47: the team screen showed first, then the battle).
                await Click("noaura-confirm", null, (s2, _) => s2.Active.Any(v => BattleViews.Contains(v.Name)),
                    "the battle starts", ct, within: TimeSpan.FromSeconds(25), shot: true);
            }
        }
        catch (PlayStopException)
        {
            await ThrowIfBackgroundBattle(crypt.Name, ct);
            if (Top(await ReadState(ct)) != PlayTargets.FwTeamView) throw;
            // Start pressed and the team screen stays (2026-10-30: stage 9 costs 2 keys, 1 left; the game does nothing): not enough keys for
            // this stage. Left; the crypt is done for today.
            await Back(PlayTargets.FwTeamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, "not enough keys for this stage (Start did nothing)");
        }
        var inBattle = await ReadState(ct);
        if (!inBattle.Active.Any(v => BattleViews.Contains(v.Name))) await Refuse(inBattle, $"Start {crypt.Name} stage {stage}", ct);
        log($"autoplay: {crypt.Name} stage {stage} started");

        return await FinishCryptBattle(started, superRaid, ct);
    }

    /// <summary>A started crypt battle to its end. After a win the result screen is left open for Replay (the activity closes it at the chain's end), anything else leaves it.</summary>
    private async Task<BattleOutcome> FinishCryptBattle(DateTime started, bool superRaid, CancellationToken ct)
    {
        var result = await WaitBattle(ct, PlayTargets.FwResultView);
        var pve = result?.Pve;
        var outcome = pve?.ResultType switch { 1 => BattleResult.Victory, 2 => BattleResult.Defeat, 3 => BattleResult.Draw, _ => BattleResult.Unknown };
        var open = false;
        if (outcome == BattleResult.Victory)
        {
            await ClearOverResult(ct, PlayTargets.FwResultView);
            open = Top(await ReadState(ct)) == PlayTargets.FwResultView;
        }
        _fwResultOpen = open;
        if (!open) await LeaveResult(ct, PlayTargets.FwResultView);
        var took = DateTime.UtcNow - started;
        RecordTry(outcome);
        return new BattleOutcome(outcome, $"{took.TotalSeconds:0} s" + (superRaid ? "" : NormalRunMark) + (open ? FactionWarsActivity.ResultOpenMark : "")
            + (pve?.Stars is { } st && outcome == BattleResult.Victory ? $", {st} star{(st == 1 ? "" : "s")}" : ""), _fielded);
    }

    private bool _fwResultOpen;

    public async Task LeaveCryptResultAsync(CancellationToken ct)
    {
        if (!_fwResultOpen) return;
        _fwResultOpen = false;
        if (Top(await ReadState(ct)) == PlayTargets.FwResultView) await LeaveResult(ct, PlayTargets.FwResultView);
    }

    /// <summary>Replay from the crypt's result screen (bot round 33); null (the screen closed, the long way) when it is gone, Replay is missing or does not lead on.</summary>
    public async Task<BattleOutcome?> ReplayCryptAsync(CryptPlan crypt, int stage, bool superRaid, CancellationToken ct)
    {
        if (!_fwResultOpen) return null;
        _fwResultOpen = false;
        var started = DateTime.UtcNow;
        if (Top(await ReadState(ct)) != PlayTargets.FwResultView) return null;
        var (_, targets, _) = await Read(ct);
        if (!targets.Any(t => t.Kind == "result-replay" && t.View == PlayTargets.FwResultView && t.NotClickable is null))
        {
            log($"autoplay: no Replay on the crypt result: the long way. Screen dump: {DumpScreen("crypt result")}");
            await LeaveResult(ct, PlayTargets.FwResultView);
            return null;
        }
        try
        {
            await Click("result-replay", t => t.View == PlayTargets.FwResultView, (s2, _) => Top(s2) is { } top && (PlayTargets.IsTeamView(top) || top is PlayTargets.RefillView or UiState.MessageBoxView)
                || s2.Active.Any(v => BattleViews.Contains(v.Name)) && !Has(s2, PlayTargets.FwResultView), "Replay leads on", ct, within: TimeSpan.FromSeconds(15));
        }
        catch (PlayStopException e)
        {
            log($"autoplay: crypt Replay did not lead on ({e.Message}): the long way");
            return null;
        }
        var after = await Settled(ct);
        if (!after.Active.Any(v => BattleViews.Contains(v.Name)) || Has(after, PlayTargets.FwResultView))
        {
            // No keys for it (the refill offer) or a team screen: closed, and the long way says what it is.
            if (Top(after) is { } over && over != PlayTargets.FwResultView) await Back(over, ct);
            if (Has(await ReadState(ct), PlayTargets.FwResultView)) await LeaveResult(ct, PlayTargets.FwResultView);
            return null;
        }
        log($"autoplay: {crypt.Name} stage {stage} replayed from the result screen{(superRaid ? " (Super Raid)" : "")}");
        return await FinishCryptBattle(started, superRaid, ct);
    }

    /// <summary>The crypt's stage list on top: from wherever the game is (village → Battle → Faction Wars → the crypt).</summary>
    private async Task OpenCrypt(CryptPlan crypt, CancellationToken ct)
    {
        _nav.FitWindow();
        bool mapRetried = false, tileRetried = false;
        for (var hop = 0; hop < 10; hop++)
        {
            var s = await Settled(ct);
            if (s.InBattle && !Has(s, PlayTargets.FwResultView)) { await WaitBattle(ct, PlayTargets.FwResultView); continue; }
            if (Has(s, PlayTargets.FwResultView)) { await LeaveResult(ct, PlayTargets.FwResultView); continue; }
            if (Has(s, PlayTargets.ArenaResultView)) { await LeaveResult(ct); continue; }
            if (Top(s) == PlayTargets.FwTeamView) { await Back(PlayTargets.FwTeamView, ct); continue; }
            if (Top(s) == PlayTargets.FwDialogView || Has(s, PlayTargets.FwDialogView) && Top(s) == "FractionWarsHUD")
            {
                var (_, _, play) = await Read(ct);
                if (play.Stages is { Count: > 0 } && OnCrypt(play, crypt)) return;
                _openCrypt = null;
                await Back(Top(s)!, ct); // another crypt's list (or one this bot did not open): back to the map
                continue;
            }
            if (Has(s, PlayTargets.FwMapView) && Top(s) is PlayTargets.FwMapView or "FractionWarsHUD")
            {
                var (_, _, play) = await Read(ct);
                var mine = play.Crypts?.FirstOrDefault(c => IsFaction(c, crypt));
                // Bot round 39: just after the game's daily reset (21:00 local) the map refreshes its crypts; once the tile is not there (yet), the map settles
                // for a moment and is read again, once.
                if (mine?.Open is null && !mapRetried)
                {
                    mapRetried = true;
                    log($"autoplay: {crypt.Name} is not on the Faction Wars map yet: waiting for the map to settle, then read again");
                    await Task.Delay(2500, ct);
                    continue;
                }
                if (mine?.Open is null)
                    throw new PlayStopException($"{crypt.Name}: not found on the Faction Wars map ({string.Join(", ", (play.Crypts ?? []).Select(c => $"{c.FactionId} {c.Name}"))}). Screen dump: {DumpScreen("fw-crypt not found")}");
                // The map runs past the window (2026-10-30: Lizardmen at x -222): dragged until the crypt is inside.
                await DragIntoView("fw-crypt", ct, t => t.Id == mine.FactionId);
                try { await Click("fw-crypt", t => t.Id == mine.FactionId, (s2, _) => Has(s2, PlayTargets.FwDialogView), $"{crypt.Name}'s stages open", ct); }
                // Live 26 Nov 21:05 (165001576): after a defeat that ended past the reset the crypt tile took the tap and the map stayed (the repeat of an
                // opening tap now covers it too); if that also fails the map is given time to settle, read again, and the tile tapped once more.
                catch (PlayStopException e) when (!tileRetried && e.Message.StartsWith("After clicking", StringComparison.Ordinal))
                {
                    tileRetried = true;
                    log($"autoplay: {crypt.Name}: the tap on the crypt did not open it ({e.Message}) {DumpScreen("fw-crypt tap lost")}: waiting for the map to settle, then once more");
                    await Task.Delay(2500, ct);
                    continue;
                }
                _openCrypt = crypt.Name;
                continue;
            }
            if (Top(s) == PlayTargets.BattleMenuView)
            {
                // The card can be off the window (the battle menu scrolls sideways; 2026-11-13 18:35 at x -103): dragged into view first, as Doom Tower's.
                await DragIntoView("mode-fw", ct);
                await Click("mode-fw", null, (s2, _) => Has(s2, PlayTargets.FwMapView), "the Faction Wars map opens", ct);
                continue;
            }
            if (!NavigatingDriver.AtVillage(s)) { await TowardsBattleMenu(s, ct, NavScreen.FactionWars); continue; }
            await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView), "the battle menu opens", ct);
        }
        throw new PlayStopException($"Could not reach {crypt.Name}'s stages in 10 steps.");
    }

    /// <summary>Whether a map item is the crypt's faction: the game's enum name for its id, else its shown name.</summary>
    private bool IsFaction(CryptRead c, CryptPlan crypt) =>
        game.Objects.EnumName("SharedModel.Meta.Heroes.HeroFraction", c.FactionId) is { } n ? n == crypt.Faction
        : c.Name?.Replace(" ", "", StringComparison.Ordinal).Contains(crypt.Name.Replace(" ", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Whether the open stage list is the crypt's (the map remembers the opened faction).</summary>
    /// <summary>The crypt whose stage list is open: the one this bot opened (2026-10-30: on a stage list the map's crypts are not read, so
    /// "no crypt read" said yes for any crypt and Demonspawn's list was taken for Lizardmen's). Unknown (another crypt, a restart): no.</summary>
    private bool OnCrypt(PlayScan play, CryptPlan crypt) =>
        _openCrypt == crypt.Name && (play.Crypts is not { Count: > 0 } || play.Crypts.Any(c => IsFaction(c, crypt)));

    private string? _openCrypt;

    /// <summary>The stage's button on the list, scrolled into view: by the number in its name, else its place in the list.</summary>
    /// <param name="kind">"fw-stage" (crypts) or "dungeon-stage"; <paramref name="stageId"/>: the game's stage id, preferred to the name.</param>
    private async Task<UiTarget> FindStage(int stage, CancellationToken ct, string kind = "fw-stage", int? stageId = null)
    {
        for (var i = 0; i < 40; i++)
        {
            var (_, targets, play) = await Read(ct);
            var stages = play.Stages ?? [];
            if (stages.Count == 0) throw new PlayStopException($"No stage read on the crypt's list. Screen dump: {DumpScreen("fw-stage not found")}");
            var byName = stages.Where(x => StageNumber(x.Name) == stage).ToList();
            var mine = stageId is { } wanted && stages.FirstOrDefault(x => x.Id == wanted) is { } exact ? exact
                : byName.Count == 1 ? byName[0] : stages.OrderBy(x => x.Id).ElementAtOrDefault(stage - 1);
            if (mine?.Start is not { } t) throw new PlayStopException($"Stage {stage} not on the list ({string.Join(", ", stages.Select(x => x.Name ?? x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))}).");
            var live = targets.FirstOrDefault(x => x.Kind == kind && x.Id == t.Id) ?? t;
            if (live.NotClickable is null) return live;
            if (live.Rect is null || live.Interactable is null) throw new PlayStopException($"Stage {stage}'s button: {live.NotClickable} ({live.Note}). Screen dump: {DumpScreen("fw-stage not clickable")}");
            var shown = targets.Where(x => x.Kind == kind && x.FullyVisible && x.Rect is not null).Select(x => x.Rect!.Value).ToList();
            if (shown.Count == 0) throw new PlayStopException("No stage is fully shown to scroll from.");
            var (w, why) = Game.Window.GameWindow.Find();
            if (w is null) throw new PlayStopException(why!);
            var cx = shown.Average(r => r.Center.X);
            var cy = shown.Average(r => r.Center.Y);
            var down = live.Rect.Value.Center.Y > cy;
            var right = live.Rect.Value.Center.X > cx;
            // A list that runs sideways scrolls with the wheel as well (Unity scroll rects take it on their axis).
            if (Input.MouseInput.Wheel(w, cx, cy, down || right ? -4 : 4) is { } notSent) throw new PlayStopException("Not scrolled: " + notSent);
            await Task.Delay(400, ct);
        }
        throw new PlayStopException($"Stage {stage} not reachable by scrolling.");
    }

    private static int? StageNumber(string? name) => name is not null && Regex.Match(name, @"\d+") is { Success: true } m ? int.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <param name="stable">Bot round 21: the champions and gear as read up to 20 s ago are enough (a team pick right after a navigation click; no gear flow ran since).</param>
    private async Task<(SavedExport Data, GameDataLookup Gd, ChampionRatings Ratings, Locks Locks)> Account(CancellationToken ct, bool stable = false)
    {
        if (extractorRoot.Length == 0) throw new PlayStopException("raid-extractor is not known (Auto Play needs its folder for the teams and gear).");
        var data = stable ? await game.Account.ReadStableAsync(ct, StableRead.MaxAge) : await game.Account.ReadAsync(ct);
        foreach (var c in data.Champions) _names[c.Id] = c.Name ?? $"#{c.Id}";
        var gd = StaticData.GameData(ExtractorOutput);
        return (data, gd, StaticData.Ratings(extractorRoot), WithPrepared(Prepare.LocksFor(data, LockStore.Load(ExtractorOutput)), data));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _names = [];

    /// <summary>A champion as the log names it: "Kael (#1)".</summary>
    private string Who(int id) => _names.TryGetValue(id, out var n) ? $"{n} (#{id})" : $"#{id}";

    /// <summary>Runs one of this repo's own commands in this process (the gear flows), its lines in the log; a failure stops the turn.</summary>
    private async Task RunCommand(string[] args, CancellationToken ct)
    {
        log("autoplay: " + string.Join(" ", args));
        using var writer = new LogWriter(line => log("  " + line));
        Cli.InsideAutoplay = true;
        using var _gear = ClickTiming.Time("gear command (outer)");
        int exit;
        // Bot round 21: the champions and gear change here, a "stable" account read made before is stale (also when the command fails half way).
        // Bot round 40: Pause holds, Stop and Next account end the command between pieces (GearGate).
        Input.GearGate.Begin(GearPoll, ct, l => log("  " + l));
        string? interrupted;
        try { exit = await Cli.RunAsync([.. args, "--output", outDir], writer, TextReader.Null, interactive: false); }
        finally { LiveGame.InvalidateStable(); interrupted = Input.GearGate.TakeInterrupted(); Input.GearGate.End(); }
        ct.ThrowIfCancellationRequested();
        if (interrupted is not null) throw new RaidActions.Autoplay.AreaInterruptedException($"{args[0]}: {interrupted}; stopped between pieces, the gear stays as it is");
        if (exit != Cli.Ok) throw new PlayStopException($"{args[0]} stopped (exit {exit}); see the log above.");
    }

    /// <summary>What the banner asks now, for the gear gate: Stop (stop.request in the account folder or the shared output), Next account, Pause.</summary>
    private Input.GearSignal GearPoll()
    {
        try
        {
            if (File.Exists(RaidExtractor.Autoplay.AutoplayStatus.StopPathIn(ExtractorOutput)) || (outDir.Length > 0 && File.Exists(RaidExtractor.Autoplay.AutoplayStatus.StopPathIn(outDir)))) return Input.GearSignal.Stop;
            if (Input.GearGate.NextAllowed() && File.Exists(RaidActions.Autoplay.HeldTurns.RequestPathIn(ExtractorOutput))) return Input.GearSignal.Next;
        }
        catch (IOException) { }
        return RaidActions.Autoplay.PauseGate.IsPaused?.Invoke() == true ? Input.GearSignal.Pause : Input.GearSignal.None;
    }

    /// <summary>A TextWriter that hands each line to the log.</summary>
    private sealed class LogWriter(Action<string> line) : StringWriter
    {
        public override void WriteLine(string? value) => line(value ?? "");
        public override void Write(string? value) { if (!string.IsNullOrEmpty(value)) line(value.TrimEnd('\r', '\n')); }
    }
}
