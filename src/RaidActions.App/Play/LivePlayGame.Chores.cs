using RaidActions.Game.Window;
using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>
/// Chores on the live game (raid-extractor plan/chores.md, seen live 2026-10-31): the Market (a fixed village spot; a slot's price opens the
/// item, its BuyButton_h buys it), the Tavern's Upgrade Level tab (main champion, food, LevelUpButton), artifact upgrades through the
/// upgrade command's driver. The Shop (real money) is never opened.
/// </summary>
public sealed partial class LivePlayGame : IChoresGame
{
    public async Task<IReadOnlyList<string>> BuyAtMarketAsync(ChoresSettings s, bool quest, bool dryRun, CancellationToken ct)
    {
        await OpenMarket(ct);
        var (_, targets, _) = await Read(ct);
        var (data, _, _, _) = await Account(ct);
        var offers = targets.Where(t => t.Kind == "market-item").Select(t => new MarketOffer(t.Id ?? 0, (int)(NoteInt(t.Note, "type") ?? 0),
            t.Note?.Contains("silver", StringComparison.Ordinal) == true ? NoteInt(t.Note, "price") : null, t.Name)).ToList();
        log($"autoplay: the Market offers {string.Join("; ", offers.Select(o => $"{o.Name}: {o.Silver?.ToString("N0") ?? "not silver"}"))}");
        var buy = ChoreRules.Buy(offers, (long)data.Account.Resources.GetValueOrDefault("Silver"), s, quest);
        var bought = new List<string>();
        foreach (var o in buy)
        {
            if (dryRun) { log($"autoplay: WOULD BUY {o.Name} (dry run)"); bought.Add(o.Name); continue; }
            bool Mine(UiTarget t) => t.Kind == "market-item" && t.Id == o.Slot;
            // The slots run sideways, off to the right (seen 2026-10-31): dragged until this one is wholly shown.
            for (var i = 0; i < 6; i++)
            {
                var (_, now, _) = await Read(ct);
                var row = now.FirstOrDefault(Mine);
                if (row is null) throw new PlayStopException($"{o.Name} left the Market. Screen dump: {DumpScreen("market item")}");
                if (row.NotClickable is null) break;
                var (w, why) = Game.Window.GameWindow.Find();
                if (w is null) throw new PlayStopException(why!);
                var dx = Math.Clamp((row.Rect?.Center.X ?? 0) - w.Client.Width * 0.6f, -w.Client.Width * 0.4f, w.Client.Width * 0.4f);
                var x = w.Client.Width * 0.6f + dx / 2;
                if (Input.MouseInput.Drag(w, x, w.Client.Height * 0.55f, x - dx, w.Client.Height * 0.55f) is { } notSent) throw new PlayStopException("Not dragged: " + notSent);
                await Pause(900, ct);
            }
            await Click("market-item", Mine, (_, scan) => scan().Targets.Any(t => t.Kind == "market-get"), $"{o.Name} opens", ct, within: TimeSpan.FromSeconds(8));
            await Pause(800, ct);
            var (s0, _, _) = await Read(ct);
            var top = Top(s0)!;
            await Click("market-get", null, (_, scan) => !scan().Targets.Any(t => t.Kind == "market-get"), $"{o.Name} bought", ct, within: TimeSpan.FromSeconds(8), shot: true);
            await Pause(1000, ct);
            var (s1, _, _) = await Read(ct);
            if (Top(s1) == top) await Back(top, ct);
            bought.Add(o.Name);
            log($"autoplay: bought {o.Name} for {o.Silver:N0} silver");
            await Pause(800, ct);
        }
        await HomeAsync(Action("from the Market"), ct);
        return bought;
    }

    private static long? NoteInt(string? note, string word) =>
        note is not null && System.Text.RegularExpressions.Regex.Match(note, word + @" (\d+)") is { Success: true } m ? long.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>The village with no screen on it (GoHome stops on the champion screen).</summary>
    private async Task ToVillage(CancellationToken ct)
    {
        await HomeAsync(Action("to the village"), ct);
        for (var i = 0; i < 3; i++)
        {
            var s = await Settled(ct);
            if (Top(s) is PlayTargets.VillageHudView) return;
            await Back(Top(s)!, ct);
        }
    }

    /// <summary>The Market from the village: its fixed spot (the building has no screen rectangle), as the Portal.</summary>
    private async Task OpenMarket(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 4; hop++)
        {
            var (s, targets, _) = await Read(ct);
            if (targets.Any(t => t.Kind == "market-item")) return;
            if (Top(s) != PlayTargets.VillageHudView) { await ToVillage(ct); continue; }
            // The tap can end on the Missions screen seconds after coming back to the village (seen twice): the loop closes it and tries again.
            if (await TapBuilding("market", ct)) { await Pause(2500, ct); continue; }
            try { await Click("village-market", null, (_, scan) => scan().Targets.Any(t => t.Kind == "market-item"), "the Market opens", ct, within: TimeSpan.FromSeconds(12)); }
            catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { log($"autoplay: the Market did not open: {e.Message}"); }
            await Pause(1000, ct);
        }
        throw new PlayStopException($"The Market was not reached. Screen dump: {DumpScreen("market not reached")}");
    }

    public async Task<bool> LevelUpFoodAsync(FoodSettings food, IReadOnlyCollection<int> farmers, bool dryRun, CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        if (ChoreRules.LevelUp(data.Champions, food, farmers) is not { } pair) return false;
        var levels = data.Champions.ToDictionary(c => c.Id, c => c.Level);
        log($"autoplay: STEP Tavern level-up: {Who(pair.Main)} (level {levels[pair.Main]}) with {Who(pair.Food)}");
        await OpenTavernLevel(ct);
        var (_, t0, _) = await Read(ct);
        if (t0.Any(t => t.Kind == "tavern-deselect" && t.NotClickable is null))
        {
            await Click("tavern-deselect", null, (_, _) => true, "the main slot emptied", ct);
            await Pause(800, ct);
        }
        await SelectInTavern(pair.Main, ct);
        await SelectInTavern(pair.Food, ct);
        await Pause(800, ct);
        var (_, t1, _) = await Read(ct);
        var go = t1.FirstOrDefault(t => t.Kind == "tavern-levelup");
        if (go is null || go.NotClickable is not null) throw new PlayStopException($"The Upgrade button is not ready ({go?.NotClickable}). Screen dump: {DumpScreen("tavern upgrade")}");
        if (dryRun)
        {
            if (go.Rect is { } r) Shot($"autoplay: WOULD CLICK Upgrade, {Who(pair.Main)} with {Who(pair.Food)} (dry run: NOT pressed)", r, always: true);
            await HomeAsync(Action("from the Tavern"), ct);
            return true;
        }
        try { await Click("tavern-levelup", null, (s2, _) => Top(s2) == UiState.MessageBoxView, "the level-up", ct, within: TimeSpan.FromSeconds(4), shot: true); }
        catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { }
        await Pause(1500, ct);
        var after = await Settled(ct);
        if (Top(after) == UiState.MessageBoxView)
        {
            var dump = DumpScreen("tavern message box");
            await Back(UiState.MessageBoxView, ct);
            throw new PlayStopException($"The Tavern asked something (closed, nothing levelled). Screen dump: {dump}");
        }
        var now = (await Account(ct)).Data.Champions;
        // The food gone is the proof: one level-1 food is not always a whole level (2026-11-01: #3339 at 9 ate one and stayed 9, with the XP).
        if (now.First(c => c.Id == pair.Main).Level <= levels[pair.Main] && now.Any(c => c.Id == pair.Food))
            throw new PlayStopException($"Upgrade was pressed but {Who(pair.Main)} did not level. Screen dump: {DumpScreen("tavern not levelled")}");
        log($"autoplay: {Who(pair.Main)} is level {now.First(c => c.Id == pair.Main).Level}");
        await HomeAsync(Action("from the Tavern"), ct);
        return true;
    }

    /// <summary>A champion clicked in the Tavern's list (scrolled to: the 1-stars are far down).</summary>
    /// <summary>
    /// The champion list's clean-up (Ehsan 2026-12-07): <see cref="RaidActions.Autoplay.VaultCleanup.Pick"/> on the account as it is now, then the vault moves of
    /// the remove-gear command (through the Reserve Vault, which takes any gear off: "gear loss is fine"): to the Master Vault, to the Reserve Vault. A dry run
    /// shows the moves, presses nothing.
    /// </summary>
    public async Task<string> TidyVaultsAsync(RaidExtractor.Autoplay.AutoplaySettings settings, bool dryRun, CancellationToken ct)
    {
        var data = await game.Account.ReadAsync(ct);
        foreach (var c in data.Champions) _names[c.Id] = c.Name ?? $"#{c.Id}";
        // The farm teams and the Sparring Pit's champion (2026-12-07 on Eli: a pit champion ticked for a vault asks "remove them from the Pit?").
        // The arena defences too (2026-12-08 on 165514614: Graybeard in the Tag Arena defence asked "edit your Tag Arena Defense?"), and every champion
        // the game asked about before (vault-kept.json: the Tag defence is not read from memory yet).
        var busy = settings.Energy.Targets.SelectMany(t => t.Team).Concat(PitHeroes())
            .Concat(data.Progress?.ClassicArena?.DefenseHeroIds ?? []).Concat(data.Progress?.TagArena?.DefenseHeroIds ?? [])
            .Concat(VaultKept()).ToHashSet();
        var moves = RaidActions.Autoplay.VaultCleanup.Pick(data.Champions, settings, data.Teams, busy);
        if (moves.Count == 0) { log("autoplay: champion list clean-up: nothing to move"); return ""; }
        var said = new List<string>();
        foreach (var group in moves.GroupBy(m => m.To))
        {
            var where = group.Key == RaidExtractor.Autoplay.VaultPlace.Master ? "master" : "reserve";
            foreach (var m in group) log($"autoplay: clean-up: {Who(m.Id)} to the {(where == "master" ? "Master" : "Reserve")} Vault ({m.Why})");
            // In the game's list order (2026-12-07 on Smasher: by id, #684 sat above #669 in the list and the search, gone down for #669, never found it).
            var order = data.Champions.ToDictionary(c => c.Id, c => c.InGameOrder);
            var ids = group.OrderBy(m => order.GetValueOrDefault(m.Id, int.MaxValue)).Select(m => m.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            string[] args = ["remove-gear", .. ids, "--then", where, .. (dryRun ? new[] { "--dry-run" } : [])];
            try { await RunCommand(args, ct); }
            finally { if (!dryRun && Input.NavigatingDriver.LastSkipped.Count > 0) KeepInList(Input.NavigatingDriver.LastSkipped); }
            var left = dryRun ? 0 : group.Count(m => Input.NavigatingDriver.LastSkipped.Contains(m.Id));
            said.Add($"{group.Count() - left} to the {(where == "master" ? "Master" : "Reserve")} Vault" + (left > 0 ? $" ({left} in use, left)" : ""));
        }
        return $"champion list clean-up{(dryRun ? " (dry run)" : "")}: {string.Join(", ", said)}";
    }

    private string VaultKeptFile => Path.Combine(ExtractorOutput, "autoplay", "vault-kept.json");

    /// <summary>Champions the game asked about when the clean-up ticked them (in the pit, an arena defence, ...): never picked again.</summary>
    private HashSet<int> VaultKept()
    {
        try { return File.Exists(VaultKeptFile) ? System.Text.Json.JsonSerializer.Deserialize<HashSet<int>>(File.ReadAllText(VaultKeptFile)) ?? [] : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return []; }
    }

    private void KeepInList(IEnumerable<int> ids)
    {
        var all = VaultKept();
        all.UnionWith(ids);
        try { Directory.CreateDirectory(Path.GetDirectoryName(VaultKeptFile)!); File.WriteAllText(VaultKeptFile, System.Text.Json.JsonSerializer.Serialize(all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"autoplay: the clean-up's kept champions not saved: {e.Message}"); }
    }

    /// <summary>
    /// After a tick in the Tavern: the game's "this Champion can be used to Fuse another Champion" warning is cancelled (never Sacrifice), the champion kept
    /// out of the food for good (output autoplayuse-kept.json) and the rank-up skipped.
    /// </summary>
    private async Task FuseWarning(int id, CancellationToken ct)
    {
        await Pause(500, ct);
        var (s, _, _) = await Read(ct);
        if (!Has(s, PlayTargets.FuseWarningView)) return;
        var dump = DumpScreen("fuse warning");
        await Click("fuse-cancel", null, (s2, _) => !Has(s2, PlayTargets.FuseWarningView), "the fuse warning closes", ct, within: TimeSpan.FromSeconds(5));
        await Pause(600, ct);
        KeepFromFood(id);
        throw new RaidActions.Autoplay.FoodKeptException(id, $"{Who(id)} can be used to fuse another champion (the game's warning, cancelled): kept out of the food from now on. Screen dump: {dump}");
    }

    private HashSet<int>? _foodKept;
    private string FoodKeptFile => Path.Combine(ExtractorOutput, "autoplay", "fuse-kept.json");

    public IReadOnlySet<int> FoodKept()
    {
        if (_foodKept is null)
        {
            try { _foodKept = File.Exists(FoodKeptFile) ? System.Text.Json.JsonSerializer.Deserialize<HashSet<int>>(File.ReadAllText(FoodKeptFile)) ?? [] : []; }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { _foodKept = []; }
        }
        return _foodKept;
    }

    private void KeepFromFood(int id)
    {
        if (!((HashSet<int>)FoodKept()).Add(id)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(FoodKeptFile)!);
        File.WriteAllText(FoodKeptFile, System.Text.Json.JsonSerializer.Serialize(_foodKept!.Order()));
        log($"autoplay: {Who(id)} kept out of the food (it fuses another champion)");
    }

    private async Task SelectInTavern(int id, CancellationToken ct, bool fromTop = false, bool? tick = null)
    {
        bool Mine(UiTarget t) => t.Kind == "tavern-hero" && t.Id == id;
        var (w, why) = Game.Window.GameWindow.Find();
        if (w is null) throw new PlayStopException(why!);
        // Two lists hold the same champions once a main champion is picked (2026-12-07: the Rank Up tab's HeroesWithMaterialsScroll_h is shown and the
        // first list stays in memory, hidden): the shown copy of a champion is the one taken.
        UiTarget? Pick(IReadOnlyList<UiTarget> ts) => ts.Where(Mine).OrderBy(t => t.NotClickable is null ? 0 : t.Active ? 1 : 2).FirstOrDefault();
        string Visible(IEnumerable<UiTarget> ts) => string.Join(",", ts.Where(t => t.Kind == "tavern-hero" && t.Active).Select(t => t.Id));
        if (fromTop)
        {
            // The list keeps its scroll: a champion above the visible part was never found by scrolling down (2026-12-07 dry run: the food of #18 was
            // above it). Back to the top first, until the visible champions no longer change.
            string? seen = null;
            for (var up = 0; up < 20; up++)
            {
                var (_, top, _) = await Read(ct);
                if (Pick(top) is { NotClickable: null }) break;
                var now = Visible(top);
                if (now == seen) break;
                seen = now;
                if (Input.MouseInput.Wheel(w, 160, 400, 8) is { } notSentUp) throw new PlayStopException(notSentUp);
                await Pause(400, ct);
            }
        }
        string? last = null, refused = null;
        ClientRect? lastRect = null;
        var misses = 0;
        for (var i = 0; i < (fromTop ? 40 : 24); i++)
        {
            var (_, targets, _) = await Read(ct);
            var row = Pick(targets);
            // The list glides on after a wheel turn (2026-12-07: a click on a moving tile missed it): clicked only when the tile stands still.
            if (row is { NotClickable: null } && row.Rect != lastRect)
            {
                lastRect = row.Rect;
                await Pause(400, ct);
                continue;
            }
            if (row is { NotClickable: null })
            {
                await Click("tavern-hero", t => Mine(t) && t.NotClickable is null, (_, _) => true, $"{Who(id)} selected", ct);
                await FuseWarning(id, ct);
                await Pause(700, ct);
                if (tick is null) return;
                var (_, after, _) = await Read(ct);
                if (Pick(after) is { } now && (now.Note == "selected") == tick) return;
                if (++misses > 2) throw new PlayStopException($"{Who(id)} was clicked but is still {(tick == true ? "not ticked" : "ticked")}. Screen dump: {DumpScreen("tavern tick")}");
                log($"autoplay: {Who(id)} not {(tick == true ? "ticked" : "unticked")} by the click; again");
                lastRect = null;
                continue;
            }
            lastRect = null;
            if (row is not null) refused = row.NotClickable;
            var visible = Visible(targets);
            if (fromTop && visible == last) break;   // the end of the list
            last = visible;
            if (Input.MouseInput.Wheel(w, 160, 400, -4) is { } notSent) throw new PlayStopException(notSent);
            await Pause(500, ct);
        }
        throw new PlayStopException($"{Who(id)} was not found in the Tavern's list{(refused is null ? "" : $" (seen, not clickable: {refused})")}. Screen dump: {DumpScreen("tavern list")}");
    }

    private async Task OpenTavernLevel(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 8; hop++)
        {
            var s = await Settled(ct);
            var (_, targets, _) = await Read(ct);
            if (Has(s, PlayTargets.TavernView))
            {
                if (targets.FirstOrDefault(t => t.Kind == "tavern-level-tab") is { Note: "off" })
                {
                    await Click("tavern-level-tab", null, (_, scan) => scan().Targets.Any(t => t.Kind == "tavern-level-tab" && t.Note == "on"), "the Upgrade Level tab", ct);
                    await Pause(800, ct);
                    continue;
                }
                return;
            }
            if (targets.Any(t => t.Kind == "champion-tavern"))
            {
                await Click("champion-tavern", null, (s2, _) => Has(s2, PlayTargets.TavernView), "the Tavern opens", ct, within: TimeSpan.FromSeconds(10));
                continue;
            }
            if (!NavigatingDriver.AtVillage(s)) { await HomeAsync(Action("to the village"), ct); continue; }
            await Click("village-heroes", null, (s2, _) => Has(s2, "HeroesInfoOverlay"), "the champion screen opens", ct, within: TimeSpan.FromSeconds(10));
        }
        throw new PlayStopException($"The Tavern was not reached. Screen dump: {DumpScreen("tavern not reached")}");
    }

    public async Task<int> CollectExpiringTokensAsync(bool dryRun, CancellationToken ct)
    {
        // A Classic Arena Refill fills the tokens to the top (2026-11-03): Classic Arena takes it when they run out; here only in its last 2 hours.
        static bool LastHours(string? left) => ChoreRules.ExpiresWithinADay(left)
            && System.Text.RegularExpressions.Regex.Match(left!, @"(\d+)\s*h") is var h && (!h.Success || int.Parse(h.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) < 2);
        bool Soon(InboxEntry e) => InboxCaps.TokenResource(e) is not null && (InboxCaps.IsRefill(e) ? LastHours(e.Expires) : ChoreRules.ExpiresWithinADay(e.Expires));
        _cappedRefills.Clear();
        // The entries taken, not the token counts that rose (2026-11-10 09:36: one left at the over-the-cap warning was reported claimed, the regen counted).
        await CollectInbox(Soon, "Token", "tokens expiring within a day", dryRun, ct);
        var taken = _inboxTaken;
        // Other gifts only in their last day (Ehsan 2026-11-17: "you claimed xp banners which had 70 days plus to expire": every gift was collected on
        // BlackLord65, and a booster starts running when claimed). Nothing with more time left, nor one whose time cannot be read, is ever taken; tokens and
        // energy are their areas' (taken when needed).
        await CollectInbox(e => !PlayTargets.IsAnyTokens(e) && InboxCaps.TokenResource(e) is null && !PlayTargets.IsEnergy(e) && ChoreRules.ExpiresWithinADay(e.Expires), "Silver", "gifts in their last day", dryRun, ct);
        return taken + _inboxTaken;
    }

    private string MasteryFile => RaidExtractor.Battle.MasteryRequest.PathIn(ExtractorOutput);

    public bool MasteryRequested() => File.Exists(MasteryFile);

    /// <summary>
    /// The app's Apply: the champion, its masteries screen, and Learn on each mastery asked for, in order, checked in the account. Before anything is pressed, what the
    /// screen reads must be the champion's masteries in the account, so a wrong id can never be learned. Whatever happens the request is used once.
    /// </summary>
    public async Task<string> ApplyMasteriesAsync(CancellationToken ct)
    {
        RaidExtractor.Battle.MasteryRequest? request;
        try { request = System.Text.Json.JsonSerializer.Deserialize<RaidExtractor.Battle.MasteryRequest>(File.ReadAllText(MasteryFile), AutoplayJson.Options); }
        finally { File.Delete(MasteryFile); }
        if (request is null) return "the mastery request could not be read";
        log($"autoplay: STEP masteries for {Who(request.ChampionId)}: {string.Join(", ", request.Ids)}{(request.DryRun ? " (dry run)" : "")}");
        await _nav.ShowChampion(request.ChampionId, ct);
        await Pause(800, ct);
        await Click("mastery-tab", null, (_, scan) => scan().Targets.Any(t => t.Kind == "mastery-tab" && t.Note == "on"), "the masteries tab", ct, within: TimeSpan.FromSeconds(6));
        await Pause(800, ct);
        await Click("mastery-open", null, (s2, _) => Top(s2) == "MasteriesOverlay", "the masteries screen", ct, within: TimeSpan.FromSeconds(8));
        await Pause(1500, ct);
        var (_, nodes, _) = await Read(ct);
        var read = nodes.Where(t => t.Kind == "mastery-node" && t.Id is > 0).ToList();
        var (data, _, _, _) = await Account(ct);
        var mine = data.Champions.First(c => c.Id == request.ChampionId).Masteries.ToHashSet();
        var states = read.GroupBy(t => t.Note?.Split(' ')[^1] ?? "").ToDictionary(g => g.Key, g => g.Select(t => t.Id!.Value).ToHashSet());
        log($"autoplay: the masteries screen: {read.Count} nodes, by state {string.Join(", ", states.Select(kv => $"{kv.Key}:{kv.Value.Count}"))}; account {mine.Count}");
        var matched = mine.Count > 0 ? states.Any(kv => kv.Value.SetEquals(mine)) : read.Count == 66;
        if (read.Count != 66 || !matched || request.Ids.Any(id => read.All(t => t.Id != id)))
        {
            var dump = DumpScreen("masteries did not match the account");
            await HomeAsync(Action("from the masteries"), ct);
            return $"nothing learned: the screen did not match the account. Screen dump: {dump}";
        }
        if (request.DryRun)
        {
            var price = "";
            if (request.BuyWithGems && request.Ids.Count > 0)
            {
                await Click("mastery-node", t => t.Id == request.Ids[0], (s2, _) => Top(s2) == "MasteryInfoOverlay", "the first mastery opens", ct, within: TimeSpan.FromSeconds(6));
                await Pause(800, ct);
                log($"autoplay: mastery panel. Screen dump: {DumpScreen("mastery panel")}");
                if ((await Read(ct)).Targets.Any(t => t.Kind == "mastery-getmax"))
                {
                    await Click("mastery-getmax", null, (s2, _) => Top(s2) != "MasteryInfoOverlay", "the buy screen opens", ct, within: TimeSpan.FromSeconds(8));
                    await Pause(1000, ct);
                    var (s4, t4, p4) = await Read(ct);
                    price = $"; buy screen {Top(s4)}, {string.Join("; ", p4.Notes.Where(n => n.Contains("price", StringComparison.Ordinal)))}, buy button: {t4.Any(t => t.Kind == "mastery-buy")}";
                    log($"autoplay: buy screen. Screen dump: {DumpScreen("mastery buy")}");
                    Shot("autoplay: the buy screen, not pressed", new ClientRect(0, 0, 1, 1), always: true);
                }
            }
            await HomeAsync(Action("from the masteries"), ct);
            return $"dry run: the screen matches the account; {request.Ids.Count} mastery(ies) would be learned{price}";
        }
        // The scroll set, only when this request allows it and the champion cannot pay: the price is checked, then the account proves it.
        var champion = data.Champions.First(c => c.Id == request.ChampionId);
        if (request.BuyWithGems && request.Ids.Count > 0 && (champion.MasteryScrolls?.Values.Sum() ?? 0) == 0)
        {
            var gemsBefore = data.Account.Resources.GetValueOrDefault("Gem");
            await Click("mastery-node", t => t.Id == request.Ids[0], (s2, _) => Top(s2) == "MasteryInfoOverlay", "the first mastery opens", ct, within: TimeSpan.FromSeconds(6));
            await Pause(800, ct);
            await Click("mastery-getmax", null, (s2, _) => Top(s2) == "BuyMasteriesOverlay", "the scroll set opens", ct, within: TimeSpan.FromSeconds(8));
            await Pause(1000, ct);
            var (_, offer, _) = await Read(ct);
            var button = offer.FirstOrDefault(t => t.Kind == "mastery-buy");
            var price = int.TryParse((button?.Note ?? "").Replace(",", "", StringComparison.Ordinal), out var p) ? p : -1;
            log($"autoplay: the scroll set costs {price} gems, {gemsBefore:0} held, {request.MaxGems} allowed");
            if (button is null || price <= 0 || price > request.MaxGems || price > gemsBefore)
            {
                await HomeAsync(Action("from the masteries"), ct);
                return $"nothing bought: the scroll set costs {price} gems and {request.MaxGems} were allowed";
            }
            await Click("mastery-buy", null, (s2, _) => Top(s2) != "BuyMasteriesOverlay", "the scroll set is bought", ct, within: TimeSpan.FromSeconds(10));
            await Pause(2500, ct);
            var (after, _, _, _) = await Account(ct);
            var gemsAfter = after.Account.Resources.GetValueOrDefault("Gem");
            var scrolls = after.Champions.First(c => c.Id == request.ChampionId).MasteryScrolls;
            log($"autoplay: bought: gems {gemsBefore:0} to {gemsAfter:0}, scrolls {string.Join(", ", (scrolls ?? []).Select(kv => $"{kv.Key} {kv.Value}"))}");
            if (gemsBefore - gemsAfter > price || (scrolls?.Values.Sum() ?? 0) == 0)
            {
                var dump = DumpScreen("masteries after the purchase");
                await HomeAsync(Action("from the masteries"), ct);
                return $"stopped after the purchase: the account does not show what was expected. Screen dump: {dump}";
            }
            var (s5, _, _) = await Read(ct);
            if (Top(s5) == "MasteryInfoOverlay") { await Back("MasteryInfoOverlay", ct); await Pause(800, ct); }
        }
        var learned = 0;
        foreach (var id in request.Ids)
        {
            await Click("mastery-node", t => t.Id == id, (s2, _) => Top(s2) == "MasteryInfoOverlay", $"mastery {id} opens", ct, within: TimeSpan.FromSeconds(6));
            await Pause(700, ct);
            if (!(await Read(ct)).Targets.Any(t => t.Kind == "mastery-learn"))
            {
                await Back("MasteryInfoOverlay", ct);
                break;
            }
            await Click("mastery-learn", null, (_, _) => true, $"mastery {id}", ct);
            await Pause(1800, ct);
            // The build's second tree: a third tree holding nothing is what gets locked (the build was checked before it was sent).
            if (Top(await ReadState(ct)) == "OpenLastAvailableTreeOverlay")
            {
                await Click("mastery-unlock", null, (s2, _) => Top(s2) != "OpenLastAvailableTreeOverlay", "the second tree", ct, within: TimeSpan.FromSeconds(8));
                await Pause(1800, ct);
            }
            var (s6, _, _) = await Read(ct);
            if (Top(s6) == "MasteryInfoOverlay") { await Back("MasteryInfoOverlay", ct); await Pause(800, ct); }
            var now = (await Account(ct)).Data.Champions.First(c => c.Id == request.ChampionId).Masteries;
            if (!now.Contains(id)) { log($"autoplay: mastery {id} is not in the account after Learn: stopping"); break; }
            learned++;
        }
        await HomeAsync(Action("from the masteries"), ct);
        return $"{Who(request.ChampionId)}: {learned} of {request.Ids.Count} mastery(ies) learned";
    }

    /// <summary>The building above its label tapped; false when the label is not on screen, so the caller falls back to the fixed spot.</summary>
    private async Task<bool> TapBuilding(string name, CancellationToken ct)
    {
        var (w, why) = GameWindow.Find();
        if (w is null) throw new PlayStopException(why!);
        var path = Path.Combine(AppPaths.Config(), "village", name + ".png");
        if (!File.Exists(path)) return false;
        using var label = OpenCvSharp.Cv2.ImRead(path, OpenCvSharp.ImreadModes.Color);
        // A window on top leaves the capture blank: the game comes to the front first.
        if (MouseInput.EnsureForeground(w) is { } behind) { log($"autoplay: {behind}"); return false; }
        await Pause(500, ct);
        var scale = w.Client.Width / 1298f;
        // Not on screen: the village view is moved and looked at again (2026-11-15: the view opened shifted up, the Market and the Guardian Ring were below
        // the screen, and the fixed spots opened the Portal and a champion screen). The finger moves up (the lower buildings come in), then right, then left.
        (float, float)[] drags = [(0, 0), (0, -260), (300, 0), (-600, 0)];
        (float X, float Y)? spot = null;
        foreach (var (dx, dy) in drags)
        {
            if (dx != 0 || dy != 0)
            {
                float x0 = (dx < 0 ? 950 : dx > 0 ? 350 : 650) * scale, y0 = (dy < 0 ? 470 : 330) * scale;
                if (MouseInput.Drag(w, x0, y0, x0 + dx * scale, y0 + dy * scale) is { } dragFailed) { log($"autoplay: the village could not be moved: {dragFailed}"); break; }
                await Pause(1200, ct);
                if (Top(await ReadState(ct)) != PlayTargets.VillageHudView) { log($"autoplay: moving the village opened another screen"); return false; }
            }
            var (capture, problem) = WindowCapture.Take(w);
            if (capture is null) { log($"autoplay: the village could not be captured: {problem}"); return false; }
            using (capture) spot = VillageSpot.Find(capture.Image, label);
            if (spot is not null) break;
            log($"autoplay: the {name} label is not on screen{(dx != 0 || dy != 0 ? $" (view moved {dx:0},{dy:0})" : "")}");
        }
        if (spot is not { } at) return false;
        log($"autoplay: the {name} building, by its label at ({at.X:0},{at.Y:0})");
        // The Market's tent is tapped high: the game's "Progress Mission available" banner covers the part just above its label, and a tap there opens Missions.
        var above = (name == "market" ? 130 : 60) * scale;
        if (MouseInput.Click(w, at.X, at.Y - above, new Random()) is { } notSent) throw new PlayStopException(notSent);
        await Pause(800, ct);
        return true;
    }

    /// <summary>The champions training in the Sparring Pit, as the bot last saw the pit (Ehsan 2026-11-24: "the only time we cannot use a champion is when
    /// it is in the ring being upgraded"): never planned into a team. Kept per account across bots.</summary>
    private string PitFile => Path.Combine(ExtractorOutput, "autoplay", "pit-heroes.json");

    private HashSet<int> PitHeroes()
    {
        try { return File.Exists(PitFile) ? System.Text.Json.JsonSerializer.Deserialize<HashSet<int>>(File.ReadAllText(PitFile)) ?? [] : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return []; }
    }

    private void SavePitHeroes(IEnumerable<int> ids)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(PitFile)!); File.WriteAllText(PitFile, System.Text.Json.JsonSerializer.Serialize(ids.ToHashSet())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"autoplay: the Sparring Pit's champions not saved: {e.Message}"); }
    }

    public async Task<string?> FillSparringPitAsync(bool dryRun, CancellationToken ct)
    {
        _nav.FitWindow();
        var (s0, _, _) = await Read(ct);
        if (Top(s0) != PlayTargets.VillageHudView) await ToVillage(ct);
        var opened = false;
        if (await TapBuilding("guardian", ct))
        {
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < until && Top(await ReadState(ct)) != "AcademyDialog") await Task.Delay(500, ct);
            opened = Top(await ReadState(ct)) == "AcademyDialog";
            // 2026-11-24 (BlackLord65, Ehsan: "there is a red dot on the Guardian Ring and it doesn't check it"): the tap above the label opened nothing;
            // the view is set back to the village and the building's fixed spot is tried before giving up.
            if (!opened)
            {
                log("autoplay: a tap on the Guardian Ring's label opened nothing: trying the building's fixed spot");
                if (Top(await ReadState(ct)) != PlayTargets.VillageHudView) await ToVillage(ct);
            }
        }
        if (!opened) await Click("village-academy", null, (s2, _) => Top(s2) == "AcademyDialog", "the Guardian Ring opens", ct, within: TimeSpan.FromSeconds(10));
        await Pause(1500, ct);
        // "Level Ready" (the Guardian Ring's red dot; Ehsan 2026-11-17: "you need to click that whenever the champion reaches the top level"): its Level Up,
        // as many times as the game offers it.
        var levelled = 0;
        for (var k = 0; k < 10; k++)
        {
            var (_, lt, _) = await Read(ct);
            if (lt.FirstOrDefault(t => t.Kind == "pit-levelup" && t.NotClickable is null) is null) break;
            if (dryRun) { log("autoplay: Sparring Pit: Level Up shown (dry run: not pressed)"); break; }
            await Click("pit-levelup", null, (_, _) => true, "the champion levels up", ct);
            await Pause(1500, ct);
            var top = Top(await Settled(ct));
            if (top != "AcademyDialog" && top is { } overlay && overlay.EndsWith("Overlay", StringComparison.Ordinal)) await Back(overlay, ct);
            levelled++;
        }
        if (levelled > 0) log($"autoplay: Sparring Pit: levelled up {levelled} time(s)");
        // A filled slot does not open the list (2026-11-03): its champion is training, nothing to do.
        try { await Click("pit-slot", null, (s2, _) => Top(s2) == "TrainingCampHeroSelectionOverlay", "the Sparring Pit's list opens", ct, within: TimeSpan.FromSeconds(10)); }
        catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal))
        {
            log("autoplay: the Sparring Pit's slot is filled: training");
            await Back("AcademyDialog", ct);
            await Pause(1000, ct);
            return levelled > 0 ? $"levelled up {levelled} time(s)" : null;
        }
        await Pause(1000, ct);
        var (_, items, _) = await Read(ct);
        // HeroSelectionItemState: 0 free, 1 in this slot, 3 at max level, 4 blocked.
        var inSlot = items.FirstOrDefault(t => t.Kind == "pit-hero" && t.Note == "state 1");
        if (inSlot?.Id is { } training) SavePitHeroes([training]);
        string? put = null;
        var (data, _, _, _) = await Account(ct);
        // A champion at its rank's maximum (rank 1: 10, rank 2: 20, ...) trains no more (Ehsan 2026-11-17: "make sure it is not empty"): swapped for the next.
        var maxed = inSlot?.Id is { } here && data.Champions.FirstOrDefault(c => c.Id == here) is { } cur && cur.Level >= FwPushSettings.RankMax(cur.Rank);
        if (maxed) log($"autoplay: Sparring Pit: {Who(inSlot!.Id!.Value)} is at its rank's maximum: swapped for the next");
        // A champion that is not food in the slot (2026-12-02: Fahrakin, 6 stars, put there from the level-up list): swapped for food.
        var pitSettings = AutoplaySettings.Load(ExtractorOutput);
        var notFood = !maxed && inSlot?.Id is { } cur2 && data.Champions.FirstOrDefault(c => c.Id == cur2) is { } curChamp
            && !FoodPlanner.IsFood(curChamp, pitSettings.Energy.Food, [.. pitSettings.Energy.Food.ExtraIds]);
        if (notFood) log($"autoplay: Sparring Pit: {Who(inSlot!.Id!.Value)} is not food: swapped for food");
        if (inSlot is null || maxed || notFood)
        {
            var offered = items.Where(t => t.Kind == "pit-hero" && t.Note == "state 0" && t.Id is > 0).Select(t => t.Id!.Value).ToList();
            var settings = AutoplaySettings.Load(ExtractorOutput);
            if (ChoreRules.PitPick(offered, data.Champions, settings.Energy.Food, [.. settings.Energy.Food.ExtraIds]) is { } id)
            {
                log($"autoplay: STEP Sparring Pit: {Who(id)}");
                if (!dryRun)
                {
                    await DragIntoView("pit-hero", ct, t => t.Id == id);
                    await Click("pit-hero", t => t.Id == id, (_, _) => true, Who(id), ct);
                    await Pause(600, ct);
                    await Click("pit-confirm", null, (s2, _) => Top(s2) != "TrainingCampHeroSelectionOverlay", "the champion goes in", ct, within: TimeSpan.FromSeconds(8));
                    put = Who(id);
                    SavePitHeroes([id]);
                }
            }
        }
        var (s3, _, _) = await Read(ct);
        if (Top(s3) == "TrainingCampHeroSelectionOverlay") { await Back("TrainingCampHeroSelectionOverlay", ct); await Pause(800, ct); }
        await Back("AcademyDialog", ct);
        await Pause(1000, ct);
        return put;
    }

    private LoyaltyVisits? _loyaltyVisits;
    private string LoyaltyVisitsFile => Path.Combine(Path.GetDirectoryName(LockedFile)!, "loyalty-visits.json");
    private LoyaltyVisits LoyaltyVisitsNow => _loyaltyVisits ??= LoyaltyVisits.Load(LoyaltyVisitsFile);

    public async Task<int> ClaimPassRewardsAsync(bool dryRun, CancellationToken ct)
    {
        _nav.FitWindow();
        var claimed = 0;
        foreach (var (open, view, tab) in new[] { ("village-pass", "BattlePassDialog", "pass-tab"), ("village-challenges", "ChallengesDialog", "challenge-tab") })
        {
            var (s, _, _) = await Read(ct);
            if (Top(s) != PlayTargets.VillageHudView) await ToVillage(ct);
            const string Hub = "BattlePassAggregatorDialog";
            await Click(open, null, (s2, _) => Top(s2) == view || Top(s2) == Hub, $"{view} opens", ct, within: TimeSpan.FromSeconds(10));
            await Pause(1500, ct);
            if (Top(await ReadState(ct)) == Hub)
            {
                // Several passes (a new account): each card's pass in turn; a locked card opens nothing and is left.
                var cardTargets = (await Read(ct)).Targets.Where(t => t.Kind == "pass-card").ToList();
                var cards = cardTargets.Count;
                for (var k = 0; k < cards; k++)
                {
                    // Bot round 19: a pass the account level does not reach opens nothing (its click only toasts "reach level N"); not tapped at all.
                    if (PassHub.IsLocked(cardTargets.FirstOrDefault(t => t.Id == k)?.Note))
                    {
                        log($"autoplay: pass {k + 1} is locked ({cardTargets.First(t => t.Id == k).Note}): not tapped");
                        continue;
                    }
                    // A card outside the hub's scroll view is dragged in first (2026-11-24: "pass-card: not fully visible (outside its scroll
                    // viewport)" stopped the whole pass job for an hour, the Events and Tournaments rewards with it); one that still cannot be reached is left.
                    try
                    {
                        await DragIntoView("pass-card", ct, t => t.Id == k);
                        await Click("pass-card", t => t.Id == k, (s2, _) => Top(s2) == view, $"pass {k + 1} opens", ct, within: TimeSpan.FromSeconds(6));
                    }
                    catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal) || e.Message.Contains("not fully visible", StringComparison.Ordinal)
                        || e.Message.Contains("scroll", StringComparison.OrdinalIgnoreCase))
                    {
                        log($"autoplay: pass {k + 1} left: {e.Message}");
                        continue;
                    }
                    await Pause(1500, ct);
                    claimed += await ClaimOn(view, tab, dryRun, ct);
                    await Back(view, ct);
                    await Pause(1200, ct);
                }
                await Back(Hub, ct);
            }
            else
            {
                claimed += await ClaimOn(view, tab, dryRun, ct);
                await Back(view, ct);
            }
            await Pause(1500, ct);
        }
        // The rest of the free rewards (a new account, 2026-11-03): the side menu's, the events'. One failing leaves the others.
        try { claimed += await ClaimMenuRewardsAsync(dryRun, ct); }
        catch (PlayStopException e) { log($"autoplay: side menu rewards: {e.Message}"); await HomeAsync(Action("from the side menu"), ct); }
        try { claimed += await ClaimEventsAsync(dryRun, ct); }
        catch (PlayStopException e) { log($"autoplay: event rewards: {e.Message}"); await HomeAsync(Action("from the events"), ct); }
        try { await LookAtTournamentsAsync(ct); }
        catch (PlayStopException e) { log($"autoplay: tournaments: {e.Message}"); await HomeAsync(Action("from the tournaments"), ct); }
        return claimed;
    }

    /// <summary>The side menu's reward screens (Progression Rewards, Plarium Points and its Treasure Tickets): every Claim and Collect.</summary>
    private async Task<int> ClaimMenuRewardsAsync(bool dryRun, CancellationToken ct)
    {
        var claimed = 0;
        foreach (var item in new[] { "MilestoneReward", "PlariumProgram_h", "Loyalty7DayProgram_h", "Loyalty14DayProgram_h", "MonthlyGifts_h", "LoyaltyProgramsAggregator_h", "AdventCalendar_h" })
        {
            var loyalty = item != "MilestoneReward" && item != "PlariumProgram_h";
            // Bot round 18: a program already pressed today (or found empty a moment ago) is not opened again.
            if (loyalty && !dryRun && LoyaltyVisitsNow.Skip(item, DateTime.UtcNow)) continue;
            var (s, _, _) = await Read(ct);
            if (Top(s) != PlayTargets.VillageHudView) await ToVillage(ct);
            bool MenuShows(IReadOnlyList<UiTarget> ts) => ts.Any(t => t.Kind == "menu-item" && t.Note == item && t.Rect is { X: >= 0 });
            // The menu slides in: its buttons are tapped once they are on the screen (2026-11-03: a tap at x -214 was refused). Already open (the previous
            // item was absent): not tapped again, that would close it.
            // Open already (an earlier item was absent and the menu stayed out; 2026-11-20: tapping the toggle then hit (-37,379), off the window, and
            // the open menu then swallowed the Events tap): an item it does not show is left without touching the toggle.
            var shown = (await Read(ct)).Targets;
            if (shown.Any(t => t.Kind == "menu-item" && t.Rect is { X: >= 0 }) && !MenuShows(shown))
            {
                log($"autoplay: side menu: {item} is not in the menu: left");
                continue;
            }
            if (!MenuShows(shown))
                await Click("menu-open", null, (_, scan) => scan().Targets.Any(t => t.Kind == "menu-item" && t.Rect is { X: >= 0 }), "the side menu opens", ct,
                    within: TimeSpan.FromSeconds(6));
            await Pause(500, ct);
            // The login programs come and go (a season, a finished program): one not in the menu is left.
            if (loyalty && !MenuShows((await Read(ct)).Targets)) { log($"autoplay: side menu: {item} is not in the menu: left"); continue; }
            await Click("menu-item", t => t.Note == item, (s2, _) => Top(s2) != PlayTargets.VillageHudView, $"{item} opens", ct, within: TimeSpan.FromSeconds(8));
            await Pause(1500, ct);
            var view = Top(await ReadState(ct))!;
            if (loyalty)
            {
                var got = await ClaimLoyaltyAsync(item, view, dryRun, ct);
                claimed += got;
                if (!dryRun) { LoyaltyVisitsNow.Mark(item, DateTime.UtcNow, got > 0); LoyaltyVisitsNow.Save(LoyaltyVisitsFile); }
                await Back(view, ct);
                await Pause(1200, ct);
                continue;
            }
            var tabs = (await Read(ct)).Targets.Where(t => t.Kind == "reward-tab").Select(t => t.Path).ToList();
            foreach (var path in tabs.DefaultIfEmpty(""))
            {
                if (path.Length > 0) { await Click("reward-tab", t => t.Path == path, (_, _) => true, "the tab", ct); await Pause(1200, ct); }
                for (var i = 0; i < 12; i++)
                {
                    var (_, now, _) = await Read(ct);
                    var claim = now.FirstOrDefault(t => t.Kind == "reward-claim" && t.NotClickable is null);
                    if (claim is null) break;
                    if (dryRun) { log($"autoplay: WOULD CLAIM {claim.Name} (dry run)"); break; }
                    await Click("reward-claim", t => t.Path == claim.Path && t.Id == claim.Id && t.Rect == claim.Rect, (_, _) => true, claim.Name, ct);
                    log($"autoplay: claimed {claim.Name}");
                    claimed++;
                    await Pause(1800, ct);
                    await DismissLevelUp(ct);
                    var s3 = await Settled(ct);
                    if (Top(s3) is { } top && top != view) { await Back(top, ct); await Pause(800, ct); }
                }
            }
            await Back(view, ct);
            await Pause(1200, ct);
        }
        await CloseSideMenuAsync(ct);
        return claimed;
    }

    /// <summary>
    /// The side menu left open (its last items absent, or one that threw half way) covers the village: its out-of-panel catcher takes the first tap on anything
    /// else (bot round 19: the first Events tap of every visit, 8 of 8, only closed the menu and the bot waited 8 s before sending it again). Closed with a tap
    /// outside its panel (HiddenMenuContext.OnOutOfPanelClick), else its toggle. Never Esc: in the village the game's back key opens the exit box
    /// (2026-11-25: "Esc sent to close it" was followed by "clicked ExitMessageBox" on every visit, 3 s, and the menu stayed open).
    /// </summary>
    private async Task CloseSideMenuAsync(CancellationToken ct)
    {
        var (s, ts, _) = await Read(ct);
        if (Top(s) != PlayTargets.VillageHudView || !SideMenuOut(ts)) return;
        if (ts.Any(t => t.Kind == "menu-close" && t.NotClickable is null))
        {
            try { await Click("menu-close", null, (_, scan) => !SideMenuOut(scan().Targets), "the side menu closes", ct, within: TimeSpan.FromSeconds(4)); await Pause(400, ct); return; }
            catch (PlayStopException e) { log($"autoplay: side menu: the tap outside its panel did not close it: {e.Message}"); }
        }
        if (ts.FirstOrDefault(t => t.Kind == "menu-open") is { Rect: { X: >= 0 } })
            try { await Click("menu-open", null, (_, scan) => !SideMenuOut(scan().Targets), "the side menu closes", ct, within: TimeSpan.FromSeconds(4)); await Pause(400, ct); return; }
            catch (PlayStopException) { }
        log("autoplay: side menu: still open (no way to close it found)");
        await Pause(300, ct);
    }

    /// <summary>The side menu is out: one of its items is on the screen (not slid off to the left).</summary>
    public static bool SideMenuOut(IEnumerable<UiTarget> targets) => targets.Any(t => t.Kind == "menu-item" && t.Rect is { X: >= 0 });

    /// <summary>
    /// An opened daily login program (7/14-day, monthly, 90-day, advent calendar): every enabled Collect, once each (a day item that stays after its tap is
    /// not tapped again), never a button that buys, unlocks or shares (PlayTargets.LoyaltyPaidName). Logs what it took.
    /// </summary>
    private async Task<int> ClaimLoyaltyAsync(string item, string view, bool dryRun, CancellationToken ct)
    {
        var claimed = 0;
        var tried = new HashSet<(string, int?)>();
        // A program list (the aggregator) may only open the program: look once at what is shown, then the program's own screen.
        for (var i = 0; i < 12; i++)
        {
            var (_, now, _) = await Read(ct);
            var claim = now.FirstOrDefault(t => t.Kind == "loyalty-claim" && t.NotClickable is null && t.Rect is { X: >= 0 } && !tried.Contains((t.Path ?? "", t.Id)));
            if (claim is null) break;
            tried.Add((claim.Path ?? "", claim.Id));
            if (dryRun) { log($"autoplay: WOULD CLAIM {claim.Name} on {view} ({item}) (dry run)"); continue; }
            await Click("loyalty-claim", t => t.Path == claim.Path && t.Id == claim.Id, (_, _) => true, claim.Name, ct, shot: true);
            await Pause(1500, ct);
            await DismissLevelUp(ct);
            var s3 = await Settled(ct);
            // A reward box (or the next screen of a list) is closed; the program's own screen stays.
            if (Top(s3) is { } top && top != view && !top.EndsWith("NotificationView", StringComparison.Ordinal)) { await Back(top, ct); await Pause(800, ct); }
            log($"autoplay: loyalty: pressed {claim.Name} on {view} ({item})");
            claimed++;
            // One day a day: the program lets one day be taken per day, and Loyalty90DItemContext's own state (an IntProperty with no named values in the dump)
            // cannot be read, so the first item the game marks claimable is pressed and the visit stops (2026-11-20: all 12 day items were pressed, 45 s).
            break;
        }
        if (claimed == 0 && !dryRun) log($"autoplay: loyalty: {item} ({view}): nothing to collect");
        return claimed;
    }


    /// <summary>
    /// The Tournaments button's red dot (Ehsan 2026-11-17: a village dot with none inside means a new one started or starts soon): the page opened, so the
    /// game counts it seen, and closed. Its cards are a web page the bot cannot read, so nothing is claimed there yet.
    /// </summary>
    private async Task LookAtTournamentsAsync(CancellationToken ct)
    {
        var (s, _, _) = await Read(ct);
        if (Top(s) != PlayTargets.VillageHudView) await ToVillage(ct);
        if ((await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "event-card" && t.Id == -2) is not { Note: "open dot" }) return;
        // Bot round 6 (TournamentsButtonContext.Refresh in the dump): the dot is lit by new teasers, new level-locked or new active tournaments (cleared by
        // opening the page) or by HasAnyAvailableReward, a reward that is claimed inside the web page, which the bot cannot read. A dot that survives a look is
        // that reward: looked at again only after 6 hours (it was every pass run, a page load and a way home each).
        if (_tournamentsLookedAt.TryGetValue(ExtractorOutput, out var looked) && DateTime.UtcNow - looked < TimeSpan.FromHours(6)) return;
        _tournamentsLookedAt[ExtractorOutput] = DateTime.UtcNow;
        await Click("event-card", t => t.Id == -2, (s2, _) => Top(s2) == "TournamentsWebView", "the tournaments open", ct, within: TimeSpan.FromSeconds(10));
        await Pause(3000, ct);
        log("autoplay: tournaments: the red dot was looked at (a new tournament; nothing claimed there: a web page)");
        await CloseWebPages(ct);
    }

    private readonly Dictionary<string, DateTime> _tournamentsLookedAt = [];

    /// <summary>Each event's milestones: its card, its page's Claim All (a web page: its fixed spot), its X.</summary>
    private async Task<int> ClaimEventsAsync(bool dryRun, CancellationToken ct)
    {
        var (s, _, _) = await Read(ct);
        if (Top(s) != PlayTargets.VillageHudView) await ToVillage(ct);
        // Bot round 19: a side menu still out swallows the first tap on the Events button (its out-of-panel catcher); closed first, whatever left it open.
        await CloseSideMenuAsync(ct);
        // Only when the village's Events button has its red dot, and then only the cards with theirs (Ehsan 2026-11-17: "you should not go to every event.
        // just the one has red dot and claim if there is anything to claim").
        if ((await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "event-card" && t.Id == -1) is not { Note: "open dot" })
        {
            log("autoplay: events: no red dot on the Events button: not opened");
            return 0;
        }
        // Bot round 2 (2026-11-25): with one event started the button opens that event's own screen (ThreelineEventDialogIndependent, UniversalEvent...,
        // BingoEvent..., CooperationEvent..., ConquestEventDialog), with none it opens nothing (SoloEvents.OpenListOrSingle returns Undefined): the bot
        // waited only for the list or the web page (12 of 12 opens "never showed" it, 8 s and a way home each).
        if (_eventsOpenedNothing.TryGetValue(ExtractorOutput, out var nothingUntil) && DateTime.UtcNow < nothingUntil)
        {
            log($"autoplay: events: the button opened nothing last time (no event started): not tried again before {nothingUntil.ToLocalTime():HH:mm}");
            return 0;
        }
        try { await Click("event-card", t => t.Id == -1, (s2, _) => EventViews.Opened(Top(s2)), "the events open", ct, within: TimeSpan.FromSeconds(8)); }
        catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal) && EventViews.NothingToOpen(_clickTopBefore, _clickTopAfter))
        {
            _eventsOpenedNothing[ExtractorOutput] = DateTime.UtcNow + TimeSpan.FromHours(4);
            log("autoplay: events: the Events button opened nothing twice (no event is started; the red dot is a reward or a new event it cannot open): left, not tried for 4 hours");
            return 0;
        }
        await Pause(1500, ct);
        var opened = Top(await ReadState(ct));
        if (EventViews.IsCooperation(opened))
        {
            var coop = await ClaimEventScreenAsync(opened!, dryRun, ct);
            if (Top(await ReadState(ct)) == opened) await Back(opened!, ct);
            return coop;
        }
        if (EventViews.IsNative(opened))
        {
            return await ClaimNativeEventAsync(opened!, dryRun, ct) ? 1 : 0;
        }
        // One event left (2026-11-03): the button opens its page straight away.
        if (Top(await ReadState(ct)) == "SoloEventInfoWebView")
        {
            await Pause(2500, ct);
            if (!dryRun) await Click("event-claimall", null, (_, _) => true, "the event's Claim All", ct);
            await Pause(2000, ct);
            await CloseWebPages(ct);
            log("autoplay: events: Claim All tapped on the one event");
            return dryRun ? 0 : 1;
        }
        var dotted = (await Read(ct)).Targets.Where(t => t.Kind == "event-card" && t.Id >= 0 && t.Note == "dot").Select(t => t.Id!.Value).ToList();
        log($"autoplay: events: {(dotted.Count == 0 ? "no card has a red dot" : $"red dot on card(s) {string.Join(", ", dotted.Select(k => k + 1))}")}");
        var tapped = 0;
        foreach (var k in dotted)
        {
            // A card below the shown part of the list is brought into view first.
            await DragIntoView("event-card", ct, t => t.Id == k);
            await Click("event-card", t => t.Id == k, (s2, _) => EventViews.CardOpened(Top(s2)), $"event {k + 1} opens", ct, within: TimeSpan.FromSeconds(8));
            // Any co-op event (the Demon Coalition and its kin), its own screen: left like that.
            if (Top(await ReadState(ct)) is { } coop && EventViews.IsCooperation(coop))
            {
                tapped += await ClaimEventScreenAsync(coop, dryRun, ct);
                if (Top(await ReadState(ct)) == coop) await Back(coop, ct);
                await Pause(1000, ct);
                continue;
            }
            // An event with a screen of its own (not a web page): its Claim All button.
            if (Top(await ReadState(ct)) is { } own && EventViews.IsNative(own))
            {
                if (await ClaimNativeEventAsync(own, dryRun, ct)) tapped++;
                await Pause(1000, ct);
                continue;
            }
            await Task.Delay(3500, ct); // the page loads
            if (dryRun) log("autoplay: WOULD TAP the event's Claim All (dry run)");
            else { await Click("event-claimall", null, (_, _) => true, "the event's Claim All", ct); tapped++; await Pause(2000, ct); }
            var s3 = await Settled(ct);
            if (Top(s3) is { } over && over != "SoloEventInfoWebView") { await Back(over, ct); await Pause(800, ct); }
            await CloseWebPages(ct);
            await Pause(1000, ct);
        }
        await Back("SoloEventsDialog", ct);
        log($"autoplay: events: Claim All tapped on {tapped} event(s)");
        return tapped;
    }

    /// <summary>
    /// A co-op or Conquest event's own screen (bot round 17; Ehsan 2026-11-25: every reward behind a red dot, events included): the reward items the game's own flags
    /// call ready are pressed one by one, then each tab with a red dot is opened and its items looked at. Only claims (EventRewards): never an offer, a pass or a
    /// purchase. The names of the tab buttons have not been seen live: the log says what was found so the next look can name them. Returns the rewards claimed.
    /// </summary>
    private async Task<int> ClaimEventScreenAsync(string view, bool dryRun, CancellationToken ct)
    {
        var claimed = await ClaimReadyEventRewardsAsync(view, dryRun, ct);
        var tried = new HashSet<string>();
        for (var tab = 0; tab < EventRewards.MaxTabs; tab++)
        {
            if (Top(await ReadState(ct)) != view) break;
            var next = (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "event-tab" && t.View == view && t.NotClickable is null && !tried.Contains(t.Path));
            if (next is null) break;
            tried.Add(next.Path);
            if (dryRun) { log($"autoplay: WOULD OPEN {next.Name} on {view} (a red dot is on it; dry run)"); continue; }
            try { await Click("event-tab", t => t.Path == next.Path, (_, _) => true, next.Name, ct, view: view); }
            catch (PlayStopException e) { log($"autoplay: events: {next.Name} on {view}: {e.Message}"); continue; }
            await ReadyAsync(ct, floorMs: 500);
            claimed += await ClaimReadyEventRewardsAsync(view, dryRun, ct);
        }
        var (_, left, _) = await Read(ct);
        var unknown = left.Count(t => t.Kind == "event-reward" && t.Note == "unknown");
        var waiting = left.Count(t => t.Kind == "event-reward" && t.Note == "ready");
        // 2026-11-29 (165078741: "0 claimed, 5 still ready"): why each ready one was not pressed, for the fix.
        foreach (var r in left.Where(t => t.Kind == "event-reward" && t.Note == "ready").Take(8))
            log($"autoplay: events: {view}: ready {r.Name} (id {r.Id}) at {r.Rect}: {(r.NotClickable ?? "clickable")}; path {r.Path}");
        log($"autoplay: events: {view}: {claimed} reward(s) claimed{(waiting > 0 ? $", {waiting} still ready (not pressed)" : "")}{(unknown > 0 ? $", {unknown} item(s) whose flags could not be read (left)" : "")}");
        return claimed;
    }

    /// <summary>The ready reward items on the open event screen, one press each (a reward box that follows is closed). At most <see cref="EventRewards.MaxPresses"/>.</summary>
    private async Task<int> ClaimReadyEventRewardsAsync(string view, bool dryRun, CancellationToken ct)
    {
        var claimed = 0;
        var pressed = new HashSet<(string, int?)>();
        for (var k = 0; k < EventRewards.MaxPresses; k++)
        {
            var (s, now, _) = await Read(ct);
            if (Top(s) != view) break;
            var reward = now.FirstOrDefault(t => t.Kind == "event-reward" && t.View == view && t.Note == "ready" && t.NotClickable is null && !pressed.Contains((t.Path, t.Id)));
            if (reward is null) break;
            pressed.Add((reward.Path, reward.Id));
            if (dryRun) { log($"autoplay: WOULD CLAIM {reward.Name} on {view} (dry run)"); continue; }
            try
            {
                await Click("event-reward", t => t.Path == reward.Path && t.Id == reward.Id, (s3, scan) => Top(s3) != view || !scan().Targets.Any(t => t.Kind == "event-reward" && t.Path == reward.Path && t.Id == reward.Id && t.Note == "ready"),
                    $"{reward.Name} claimed", ct, view: view, within: TimeSpan.FromSeconds(6));
            }
            catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { log($"autoplay: events: {reward.Name}: the game did not take it ({e.Message})"); continue; }
            claimed++;
            log($"autoplay: claimed {reward.Name} on {view}");
            await DismissLevelUp(ct);
            var after = await ReadyAsync(ct, floorMs: 400);
            if (Top(after) is { } over && over != view && !over.EndsWith("NotificationView", StringComparison.Ordinal)) { await Back(over, ct); await Pause(600, ct); }
        }
        return claimed;
    }

    /// <summary>Accounts whose Events button opened nothing (no event started), and until when it is not tried again.</summary>
    private readonly Dictionary<string, DateTime> _eventsOpenedNothing = [];

    /// <summary>
    /// One event's own screen (a Universal, Threeline, Bingo or Conquest event; bot round 2): its Claim All, when the screen shows one that is clickable
    /// (UniversalEventRewardModule.OnClaimAllClick). The names of its elements have not been seen live: without one the screen is only closed and
    /// the log says what it held, so the next look can name it. True when Claim All was tapped.
    /// </summary>
    private async Task<bool> ClaimNativeEventAsync(string view, bool dryRun, CancellationToken ct)
    {
        await Pause(1500, ct);
        // Reward items the game lists on the screen (Conquest milestones) and the tabs with a red dot (bot round 17), before the screen's Claim All.
        var items = await ClaimEventScreenAsync(view, dryRun, ct);
        var (_, targets, _) = await Read(ct);
        var claim = targets.Where(t => t.Kind == "event-claimall" && t.View == view && t.NotClickable is null).ToList();
        var tapped = false;
        if (claim.Count == 0)
            log($"autoplay: events: {view} is open: no Claim All button found (its buttons: {string.Join(", ", targets.Where(t => t.View == view && t.NotClickable is null).Select(t => t.Name).Distinct().Take(12).DefaultIfEmpty("none"))}); closed");
        else if (dryRun) log($"autoplay: WOULD TAP {claim[0].Name} on {view} (dry run)");
        else
        {
            try
            {
                await Click("event-claimall", t => t.View == view, (_, _) => true, $"{view}'s Claim All", ct, view: view);
                tapped = true;
                await Pause(2000, ct);
                await DismissLevelUp(ct);
                var s = await Settled(ct);
                // The reward box (or the next screen) over the event is closed; the event's own screen stays for its close.
                if (Top(s) is { } over && over != view && !over.EndsWith("NotificationView", StringComparison.Ordinal)) { await Back(over, ct); await Pause(800, ct); }
                log($"autoplay: events: Claim All tapped on {view}");
            }
            catch (PlayStopException e) { log($"autoplay: events: {view}: {e.Message}"); }
        }
        if (Top(await ReadState(ct)) == view) await Back(view, ct);
        return tapped || items > 0;
    }

    /// <summary>Every claim of an open pass or challenges screen, tab by tab.</summary>
    private async Task<int> ClaimOn(string view, string tab, bool dryRun, CancellationToken ct)
    {
        var claimed = 0;
        // A pass's challenges first (Daily, Weekly, Apprentice: their points), its Rewards (LevelReward) last, which those points unlock (Ehsan 2026-11-04).
        var tabs = (await Read(ct)).Targets.Where(t => t.Kind == tab).OrderBy(t => t.Name.Contains("LevelReward", StringComparison.Ordinal)).Select(t => t.Path).ToList();
        foreach (var path in tabs.DefaultIfEmpty(""))
        {
            if (path.Length > 0)
            {
                await Click(tab, t => t.Path == path, (_, _) => true, "the tab", ct);
                await Pause(1000, ct);
            }
            for (var i = 0; i < 12; i++)
            {
                var (_, now, _) = await Read(ct);
                var claim = now.FirstOrDefault(t => t.Kind == "pass-claim" && t.NotClickable is null);
                if (claim is null) break;
                if (dryRun) { log($"autoplay: WOULD CLAIM {claim.Name} (dry run)"); break; }
                await Click("pass-claim", t => t.Path == claim.Path, (_, _) => true, $"{claim.Name}", ct);
                await Pause(1500, ct);
                // A challenge's card opens its window: its own Claim takes the reward (closing it, as before, took nothing).
                var confirmed = Top(await ReadState(ct)) == "ChallengeQuestOverlay" && (await Read(ct)).Targets.Any(t => t.Kind == "challenge-confirm" && t.NotClickable is null);
                if (confirmed) await Click("challenge-confirm", null, (_, _) => true, "the challenge's Claim", ct);
                // The reward's popup is waited for by Settled (a fixed 2 s here made every claim take 6 s; Ehsan 2026-11-06: "very slow between the clicks").
                var s3 = await Settled(ct);
                // Collect All stays clickable with nothing left (Ehsan 2026-11-06: "it was clicking on claim 100 times while there was nothing to
                // claim"): a tap that brings no reward box took nothing, and the tab is done. A game notification on top (the Clan Boss's element) is no box.
                var box = Top(s3) is { } top && top != view && !top.EndsWith("NotificationView", StringComparison.Ordinal) ? top : null;
                // A challenge's Claim opens no box: it only adds pass points (Ehsan 2026-11-16: three Daily Challenges claimed, no window; the bot left the
                // tab after the first). Its button gone, or one Claim fewer on the tab, is the claim taken.
                var left = (await Read(ct)).Targets.Where(t => t.Kind == "pass-claim" && t.NotClickable is null).ToList();
                var taken = claim.Name != "claim: CollectAllRewardsButton" && (left.All(t => t.Path != claim.Path) || left.Count < now.Count(t => t.Kind == "pass-claim" && t.NotClickable is null));
                if (box is null && !confirmed && !taken)
                {
                    log($"autoplay: {claim.Name} on {view}: nothing came of it, nothing left to claim on this tab");
                    break;
                }
                log($"autoplay: claimed {claim.Name} on {view}");
                claimed++;
                if (box is not null) await Back(box, ct);
                await Pause(800, ct);
            }
            // The challenge's own prize at the top of the tab (bot round 9; Ehsan 2026-11-25: "same as Challenges"): lit when the challenge's quests are all done.
            if (view == "ChallengesDialog") claimed += await ClaimGroupReward("challenge-prize", $"the prize of challenge tab {(path.Length > 0 ? path[(path.LastIndexOf('/') + 1)..] : "")}", [], dryRun, ct);
        }
        return claimed;
    }

    /// <summary>
    /// The game's Quick Join for an account without a clan (Ehsan 2026-11-06: "for a new account use quick clan join"): battle menu → the Clan Boss card →
    /// the "no clan" screen → Quick Join; the account says whether it worked. Nothing that creates a clan or costs is ever a target.
    /// </summary>
    /// <summary>The village's red dots: at the village, every active indicator with the button it sits on (read only).</summary>
    public async Task<IReadOnlyList<(string Button, string Dot)>> VillageRedDotsAsync(CancellationToken ct)
    {
        await HomeAsync(Action("to the village"), ct);
        var (_, _, play) = await Read(ct);
        var list = VillageDots(play.RedDots ?? [], logUnknown: true);
        log($"autoplay: red dots on the village: {(list.Count == 0 ? "none" : string.Join(", ", list.Select(d => d.Button)))}");
        return list;
    }

    private string _lastPeekedDots = "";

    /// <summary>The village's red dots with no input (one memory read): null when the top view is not the village.</summary>
    public async Task<IReadOnlyList<(string Button, string Dot)>?> PeekVillageRedDotsAsync(CancellationToken ct)
    {
        var (s, _, play) = await Read(ct);
        if (Top(s) != PlayTargets.VillageHudView) return null;
        var list = VillageDots(play.RedDots ?? [], logUnknown: false);
        var said = string.Join(", ", list.Select(d => d.Button));
        if (said != _lastPeekedDots) { _lastPeekedDots = said; log($"autoplay: village arrival: red dots: {(list.Count == 0 ? "none" : said)}"); }
        return list;
    }

    private IReadOnlyList<(string Button, string Dot)> VillageDots(List<RedDotRead> dots, bool logUnknown)
    {
        // A dot on a bare "Image" takes the name of the button above it (2026-11-16: …/PlariumProgram_h/Image/Indicator_h, the side menu's Plarium Points).
        static string Named(RedDotRead d) => d.Button is not "Image" ? d.Button
            : d.Path.Split('/').Reverse().Skip(2).FirstOrDefault() ?? d.Button;   // the node right above the Image (MilestoneReward has no _h)
        dots = [.. dots.Select(d => d with { Button = Named(d) })];
        // The village's bar and buttons (VillageHUD) and its buildings (the Village scene: Academy, Market, ...).
        static bool OnVillage(RedDotRead d) => d.View is PlayTargets.VillageHudView or "Village";
        var list = dots.Where(OnVillage).Select(d => (d.Button, d.Dot)).Distinct().ToList();
        // A dot no rule knows: its full path, so it can be told apart (2026-11-16: a bare "Image" button).
        if (logUnknown)
            foreach (var d in dots.Where(d => OnVillage(d) && RaidActions.Autoplay.RedDots.For(d.Button, d.Dot) is { Job: null, Ignore: null }).DistinctBy(d => d.Path))
                log($"autoplay: red dot not known: {d.Button} ({d.Dot}) at {d.Path}");
        return list;
    }

    /// <summary>
    /// The clan's daily check-in (Ehsan 2026-11-16: "you always miss it; it is something you need to do always"): village → Clan → Members → the
    /// account's own row's Check In (its red dot). "already" when the button is not there (checked in, or no clan).
    /// </summary>
    public async Task<string> ClanCheckInAsync(bool dryRun, CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        if (data.Progress?.Clan is not { AllianceId: not null }) return "already: no clan";
        await HomeAsync(Action("to the village"), ct);
        await Click("village-clan", null, (s2, _) => Top(s2) == "AllianceOverlay", "the Clan screen opens", ct, within: TimeSpan.FromSeconds(10));
        await Pause(1200, ct);
        await Click("clan-tab", t => t.Id == 2, (_, scan) => scan().Targets.Any(t => t.Kind == "clan-checkin") || scan().Targets.Any(t => t.Kind == "clan-tab" && t.Id == 2), "Members opens", ct,
            within: TimeSpan.FromSeconds(8));
        await Pause(1500, ct);
        var button = (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "clan-checkin" && t.NotClickable is null);
        string result;
        if (button is null) result = "already: no Check In on the Members page (checked in today)";
        else if (dryRun) { log("autoplay: WOULD CLICK the clan's Check In (dry run)"); result = "dry run"; }
        else
        {
            await Click("clan-checkin", t => t.Path == button.Path, (_, scan) => scan().Targets.All(t => t.Kind != "clan-checkin" || t.Path != button.Path), "checked in", ct,
                within: TimeSpan.FromSeconds(8), shot: true);
            await Pause(1500, ct);
            var top = Top(await Settled(ct));
            if (top is not null && top != "AllianceOverlay") { await Back(top, ct); await Pause(800, ct); }
            result = "checked in";
        }
        await HomeAsync(Action("from the clan"), ct);
        return result;
    }

    /// <summary>
    /// Clan vs Clan (shown by Ehsan 2026-11-19 on KaelStormVex): village → Clan vs Clan → Milestones (a Claim under each reached, untaken column; no popup:
    /// the button goes) → Personal Milestones and Versus (a Claim/Collect only after the event ends, personal only when the clan won) → closed.
    /// Never anything that spends (the dialog has none; activity 138 "spend gems" is never chased).
    /// </summary>
    public async Task<string> ClaimCvcAsync(bool dryRun, CancellationToken ct)
    {
        await HomeAsync(Action("to the village"), ct);
        var (_, vt, _) = await Read(ct);
        if (!vt.Any(t => t.Kind == "village-cvc" && t.NotClickable is null)) return "nothing: no Clan vs Clan button on the village";
        log("autoplay: STEP Clan vs Clan: claiming its rewards");
        // Between events the button opens a teaser of the next one: nothing to claim (17 errors 8-15 Dec, every account, 3 a day).
        await Click("village-cvc", null, (s2, _) => Top(s2) is "CvcTournamentDialog" or "CvcTeaserOverlay", "Clan vs Clan opens", ct, within: TimeSpan.FromSeconds(10));
        if (Top(await Settled(ct)) == "CvcTeaserOverlay")
        {
            await HomeAsync(Action("from the Clan vs Clan teaser"), ct);
            return "nothing: Clan vs Clan is between events (its teaser shows)";
        }
        await Pause(1200, ct);
        var claimed = 0;
        foreach (var tab in new[] { "Milestones", "PersonalMilestones_h", "Versus" })
        {
            var (_, tt, _) = await Read(ct);
            if (tt.FirstOrDefault(t => t.Kind == "cvc-tab" && t.Name == $"cvc: tab {tab}") is null) continue;
            await Click("cvc-tab", t => t.Name == $"cvc: tab {tab}", (_, _) => true, $"the {tab} tab", ct);
            await Pause(1000, ct);
            if (tab == "Versus") claimed += await ClaimCvcVersusAsync(dryRun, ct);
            for (var i = 0; i < 12; i++)
            {
                var (w, _) = Game.Window.GameWindow.Find();
                var width = w?.Client.Width ?? 1298;
                var (_, ct2, _) = await Read(ct);
                // A Claim on screen (the milestone list scrolls sideways: off-screen columns are left for the next look).
                var claim = ct2.FirstOrDefault(t => t.Kind == "cvc-claim" && t.NotClickable is null && t.Rect is { } r && r.X >= 0 && r.X + r.Width <= width);
                if (claim is null) break;
                if (dryRun) { log($"autoplay: WOULD CLICK {claim.Name} on {tab} (dry run)"); break; }
                await Click("cvc-claim", t => t.Path == claim.Path, (_, scan) => !scan().Targets.Any(t => t.Path == claim.Path && t.NotClickable is null),
                    $"{tab}: claimed", ct, within: TimeSpan.FromSeconds(6), shot: true);
                claimed++;
                await Pause(1200, ct);
                var top = Top(await Settled(ct));
                if (top is not null && top != "CvcTournamentDialog") { await Back(top, ct); await Pause(800, ct); }
            }
        }
        await HomeAsync(Action("from Clan vs Clan"), ct);
        // A prize that went to the inbox (Ehsan approved collecting Clan vs Clan rewards): its entry, named after the event.
        if (claimed > 0 && !dryRun)
            await CollectInbox(e => (e.Title ?? "").Contains("Clan vs Clan", StringComparison.OrdinalIgnoreCase) || (e.Message ?? "").Contains("Clan vs Clan", StringComparison.OrdinalIgnoreCase),
                "Silver", "Clan vs Clan rewards", dryRun, ct);
        return claimed > 0 ? $"Clan vs Clan: claimed {claimed} reward(s)" : "nothing to claim in Clan vs Clan";
    }

    /// <summary>
    /// The Versus tab's gear slots of our clan (never the opponent's): each ClaimAvailable slot is clicked (the game's own claim: CvcVersusRewardContext.TryCollectReward
    /// sends it and takes the prize from the inbox), the reward box read and closed, and the gear won logged. Returns the slots claimed.
    /// </summary>
    private async Task<int> ClaimCvcVersusAsync(bool dryRun, CancellationToken ct)
    {
        var got = 0;
        for (var i = 0; i < 6; i++)
        {
            var (_, vt, _) = await Read(ct);
            var slots = vt.Where(t => t.Kind == "cvc-reward").ToList();
            if (i == 0) log($"autoplay: Clan vs Clan Versus: {slots.Count} slot(s) of ours, states [{string.Join(",", slots.Select(t => t.Id))}] (0 inactive, 1 active, 2 claim available, 3 claimed)");
            var slot = slots.FirstOrDefault(t => t.Id == 2 && t.NotClickable is null);
            if (slot is null) break;
            if (dryRun) { log($"autoplay: WOULD CLICK {slot.Name} (dry run)"); break; }
            await Click("cvc-reward", t => t.Name == slot.Name, (_, _) => true, $"{slot.Name} claimed", ct, within: TimeSpan.FromSeconds(4), shot: true);
            await Pause(1500, ct);
            var top = Top(await Settled(ct));
            if (top is not null && top != "CvcTournamentDialog")
            {
                log($"autoplay: Clan vs Clan gear won in {slot.Name}: reward screen {top}. Screen dump: {DumpScreen("cvc versus reward")}");
                await Back(top, ct);
                await Pause(800, ct);
            }
            else log($"autoplay: Clan vs Clan gear won in {slot.Name} (no reward box; the prize goes to the inbox)");
            got++;
        }
        return got;
    }

    /// <summary>
    /// The mission "Get a Referral Link" (every account's first; Ehsan 2026-11-18: "open referral from the village and create the referral code"): the
    /// village's Referral Programs (top left), the first slot's Get Referral Link, closed. The game copies the link to the Windows clipboard: what was
    /// there is put back.
    /// </summary>
    public async Task<string> GetReferralLinkAsync(bool dryRun, CancellationToken ct)
    {
        log("autoplay: STEP referral: the mission Get a Referral Link");
        await HomeAsync(Action("to the village"), ct);
        await Click("village-referral", null, (s2, _) => Top(s2) == "SocialActivityDialog", "the Referral Program opens", ct, within: TimeSpan.FromSeconds(10));
        await Pause(1200, ct);
        var button = (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "referral-getlink" && t.NotClickable is null);
        string result;
        if (button is null) result = "no Get Referral Link on the Referral Program";
        else if (dryRun) { log("autoplay: WOULD CLICK Get Referral Link (dry run)"); result = "dry run"; }
        else
        {
            var clip = Clipboard.Read();
            // The button stays: the click is checked by the screen staying put, the mission by the next quest read.
            await Click("referral-getlink", t => t.Path == button.Path, (_, _) => true, "Get Referral Link pressed", ct, within: TimeSpan.FromSeconds(4), shot: true);
            await Pause(1500, ct);
            if (clip is not null) Clipboard.Write(clip);
            result = "got the referral link";
        }
        var top = Top(await Settled(ct));
        if (top is not null && top != "Village" && top != "VillageHUD") await Back(top, ct);
        await HomeAsync(Action("from the referral program"), ct);
        return result;
    }

    public async Task<string> JoinClanAsync(bool dryRun, CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        if (data.Progress?.Clan is { AllianceId: not null } clan) return $"already in a clan ({clan.Name})";
        log("autoplay: STEP auto join clan: the account has no clan");
        await HomeAsync(Action("to the village"), ct);
        await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView), "the battle menu opens", ct);
        await DragIntoView("mode-clan", ct);
        await Click("mode-clan", null, (s2, _) => Top(s2)?.EndsWith("AllianceLessDialog", StringComparison.Ordinal) == true || Has(s2, PlayTargets.ClanMapView),
            "the clan screen opens", ct, within: TimeSpan.FromSeconds(12));
        await Pause(1500, ct);
        var (s, targets, _) = await Read(ct);
        var dump = DumpScreen("no clan screen");
        log($"autoplay: the clan screen ({Top(s)}). Screen dump: {dump}");
        var join = targets.FirstOrDefault(t => t.Kind == "clan-quickjoin" && t.NotClickable is null);
        if (join is null)
        {
            await HomeAsync(Action("from the clan screen"), ct);
            return $"no Quick Join recognised on {Top(s)}: nothing pressed (screen dump {dump})";
        }
        if (dryRun)
        {
            await HomeAsync(Action("from the clan screen"), ct);
            return $"dry run: Quick Join ({join.Note}) shown, not pressed";
        }
        await Click("clan-quickjoin", null, (_, _) => true, "Quick Join", ct);
        await Task.Delay(4000, ct);
        var afterDump = DumpScreen("after Quick Join");
        var (after, _, _, _) = await Account(ct);
        await HomeAsync(Action("from the clan screen"), ct);
        return after.Progress?.Clan is { AllianceId: not null } joined
            ? $"joined the clan {joined.Name} [{joined.Tag}] with Quick Join"
            : $"Quick Join pressed, but the account has no clan yet (screen dump {afterDump})";
    }

    /// <summary>
    /// The gem Mine (bot round 29, owner 26 Nov: "the bot never really collects it"). The game's own building context says whether gems wait and how many; the bubble
    /// is found by that context (never by a screen position unless the context cannot be read); the tap is confirmed by the account's gem count rising.
    /// </summary>
    public async Task<GemMineOutcome> CollectGemMineAsync(bool dryRun, CancellationToken ct)
    {
        _nav.FitWindow();
        var (s, _, _) = await Read(ct);
        if (Top(s) != PlayTargets.VillageHudView) await ToVillage(ct);
        var (_, targets, play) = await Read(ct);
        var mine = play.GemMine;
        var bubble = targets.FirstOrDefault(t => t.Kind == "village-gems" && t.NotClickable is null);
        string kind;
        if (mine is not null)
        {
            if (mine.Locked == true) return new GemMineOutcome("the Mine is locked", 0, true, false, mine);
            if (!mine.Waiting) return new GemMineOutcome($"nothing waits ({mine.Describe()})", 0, true, false, mine);
            if (bubble is null) return new GemMineOutcome($"gems wait ({mine.Describe()}) but the bubble was not found on screen: not tapped", 0, true, false, mine);
            kind = "village-gems";
        }
        else
        {
            // The context could not be read (offsets, or the village scene was not among the views read): the old fixed spot, confirmed by the gem count all the same.
            if (bubble is not null)
            {
                log("autoplay: the gem Mine's context was not read; its bubble is tapped (found by the building's binding) and the gem count decides");
                kind = "village-gems";
            }
            else
            {
                log("autoplay: the gem Mine's context and bubble were not read; its old spot is tapped and the gem count decides");
                kind = "village-gems-spot";
            }
        }
        if (dryRun) return new GemMineOutcome($"dry run: the Mine would be tapped ({mine?.Describe() ?? "state not read"})", 0, mine is not null, false, mine);
        var before = await GemCount(ct);
        await Click(kind, null, (_, _) => true, "the gem bubble", ct);
        // The collect is a server command: the count follows within a second or two.
        var after = before;
        for (var i = 0; i < 8; i++)
        {
            await Pause(500, ct);
            after = await GemCount(ct);
            if (after > before) break;
        }
        var top = Top(await ReadState(ct));
        if (top != PlayTargets.VillageHudView)
        {
            await Back(top!, ct); // no gems were waiting: the tap opened the Mine's window
            await Pause(1500, ct);
            await Settled(ct);
        }
        var gained = (int)Math.Max(0, after - before);
        var text = gained > 0
            ? $"collected {gained:N0} gems from the Mine ({mine?.Describe() ?? "state not read"}; {before:N0} to {after:N0})"
            : $"the Mine was tapped ({mine?.Describe() ?? "state not read"}) but the gem count did not rise ({before:N0})";
        log("autoplay: " + text);
        return new GemMineOutcome(text, gained, mine is not null, true, mine);
    }

    private async Task<double> GemCount(CancellationToken ct) =>
        (await game.Account.ReadAsync(ct)).Account.Resources.TryGetValue("Gem", out var v) ? v : 0;

    /// <summary>The Market's next refresh from the game's stored last refresh (memory, no input); null when it cannot be read.</summary>
    public DateTime? MarketNextRefreshUtc()
    {
        try { return game.ReadMarketLastRefresh() is { } last ? ChoresActivity.MarketNextRefresh(last) : null; }
        catch (Exception e) when (e is RaidExtractor.ReadCheckException or KeyNotFoundException or InvalidOperationException or RaidActions.Game.Memory.UiReadException) { return null; }
    }

    private DateOnly _shopWalkDay;

    public async Task<int> CollectFreeAsync(bool dryRun, CancellationToken ct)
    {
        _nav.FitWindow();
        var (s, _, _) = await Read(ct);
        if (Top(s) != PlayTargets.VillageHudView) await ToVillage(ct);
        await Click("village-shop", null, (s2, _) => Top(s2) == PlayTargets.ShopView, "the Shop opens", ct, within: TimeSpan.FromSeconds(10));
        await Pause(2000, ct);
        var claimed = await ClaimShopFree(dryRun, ct);
        // Every section and each section's tabs (Ehsan 2026-11-16: the daily free gift is in a section the Shop does not open on).
        foreach (var section in (await Read(ct)).Targets.Where(t => t.Kind == "shop-section").Select(t => t.Note).ToList())
        {
            // An offer that pops up over the Shop (2026-11-26: RetentionGiveOfferOverlay 19:24, AggressiveOfferOverlay 21:16: "shop-section: not on screen") is
            // closed first; a Shop that is gone (the offer closed it) ends the walk.
            for (var i = 0; i < 3 && Top(await ReadState(ct)) is { } over && over != PlayTargets.ShopView && over.EndsWith("Overlay", StringComparison.Ordinal); i++)
            {
                log($"autoplay: an offer ({over}) over the Shop: closed");
                await Back(over, ct);
                await Pause(800, ct);
            }
            if (Top(await ReadState(ct)) != PlayTargets.ShopView) { log("autoplay: the Shop closed under an offer: its walk ends here"); break; }
            await Click("shop-section", t => t.Note == section, (_, _) => true, $"the Shop's {section}", ct);
            await Pause(1500, ct);
            var onPage = await ClaimShopFree(dryRun, ct);
            claimed += onPage;
            // Only the tabs with a red dot, plus every tab once a day (2026-11-20: all 11 tabs every visit took 30 s).
            var fullWalk = _shopWalkDay != DateOnly.FromDateTime(DateTime.UtcNow);
            if (onPage == 0 && fullWalk) log($"autoplay: the Shop's {section} page, nothing free found: {DumpScreen($"shop {section}: nothing free")}");
            foreach (var tab in (await Read(ct)).Targets.Where(t => t.Kind == "shop-subtab" && (fullWalk || t.Name.EndsWith(PlayTargets.ShopDotSuffix, StringComparison.Ordinal))).Select(t => t.Id).ToList())
            {
                // A tab read with the section can be gone by its turn (2026-11-16: the Daily tabs scrolled; "not on screen"): skipped.
                if (!(await Read(ct)).Targets.Any(t => t.Kind == "shop-subtab" && t.Id == tab)) { log($"autoplay: the Shop's {section} tab {tab} is not on screen: skipped"); continue; }
                try { await Click("shop-subtab", t => t.Id == tab, (_, _) => true, $"{section} tab {tab}", ct); }
                catch (PlayStopException e) when (e.Message.Contains("not on screen", StringComparison.Ordinal)) { log($"autoplay: the Shop's {section} tab {tab}: {e.Message}"); continue; }
                await Pause(1200, ct);
                var got = await ClaimShopFree(dryRun, ct);
                claimed += got;
                // A tab with a red dot and nothing taken (2026-12-08, Ehsan: the Limited tab's daily "Winter Gift" was never claimed, the dot stayed lit
                // 100+ times): its screen is dumped (the context types) so the offer the bot does not know can be added.
                if (got == 0 && (await Read(ct)).Targets.Any(t => t.Kind == "shop-subtab" && t.Id == tab && t.Name.EndsWith(PlayTargets.ShopDotSuffix, StringComparison.Ordinal)))
                    log($"autoplay: the Shop's {section} tab {tab} has a red dot and nothing free was found: {DumpScreen($"shop {section} tab {tab}: dot, nothing free")}");
            }
        }
        _shopWalkDay = DateOnly.FromDateTime(DateTime.UtcNow);
        // A Shop too big to read has no close to find (2026-11-16): Esc, as on the way home.
        try { await Back(PlayTargets.ShopView, ct); }
        catch (PlayStopException)
        {
            if (Top(await ReadState(ct)) != PlayTargets.ShopView) throw;
            if (Game.Window.GameWindow.Find().Window is { } w && Input.MouseInput.SendEscape(w) is null) log("autoplay: the Shop could not be read: Esc sent");
            await Pause(1200, ct);
        }
        return claimed;
    }

    /// <summary>Every offer the open Shop page shows free: its tile, then the "Get this for free?" window's Claim.</summary>
    private async Task<int> ClaimShopFree(bool dryRun, CancellationToken ct)
    {
        var claimed = 0;
        {
            var (_, seen, _) = await Read(ct);
            var offers = seen.Where(t => t.Kind == "shop-offer" && t.Rect is not null).Select(t => $"{t.Name} [{t.Note}]").Distinct().Take(10).ToList();
            if (offers.Count > 0) log($"autoplay: shop page offers (not free by the game's flags): {string.Join("; ", offers)}");
        }
        for (var i = 0; i < 4; i++)
        {
            var (_, targets, _) = await Read(ct);
            var gift = targets.FirstOrDefault(t => t.Kind == "shop-gift" && t.NotClickable is null);
            if (gift is not null)
            {
                // A free gift (GiftOfferContext the game's own free test passed; Ehsan 2026-11-20: a good bag and a small pack every day). Its button may
                // give the reward at once or ask "Get this for free?" first; the confirm is only pressed here, after a tile proven free.
                if (dryRun) { log($"autoplay: WOULD CLAIM {gift.Name} (dry run)"); break; }
                await Click("shop-gift", t => t.Path == gift.Path, (_, _) => true, $"{gift.Name} claimed", ct, within: TimeSpan.FromSeconds(8), shot: true);
                await Pause(1500, ct);
                if (Top(await Settled(ct)) == "StaticOfferInfoOverlay")
                {
                    await Click("shop-claim", null, (s2, _) => Top(s2) != "StaticOfferInfoOverlay", $"{gift.Name} confirmed", ct, within: TimeSpan.FromSeconds(8), shot: true);
                    await Pause(2000, ct);
                }
                for (var j = 0; j < 3; j++)
                {
                    var s3 = await Settled(ct);
                    if (Top(s3) is not { } top || top == PlayTargets.ShopView) break;
                    await Back(top, ct); // the reward box
                }
                // The same tile can show the next gift; one that stays is a gift that was not taken: leave it.
                if ((await Read(ct)).Targets.Any(t => t.Kind == "shop-gift" && t.Path == gift.Path)) { log($"autoplay: {gift.Name} is still free after the claim: left"); break; }
                claimed++;
                log($"autoplay: claimed free gift {gift.Name} ({gift.Path})");
                continue;
            }
            var offer = targets.FirstOrDefault(t => t.Kind == "shop-free" && t.NotClickable is null);
            if (offer is null) break;
            if (dryRun) { log($"autoplay: WOULD CLAIM {offer.Name} (dry run)"); break; }
            // The tile opens "Get this for free?" (seen 2026-11-01); its Claim is the same button a paid offer's Buy would be, so it is only
            // ever pressed here, right after a tile the game marks free opened it.
            await Click("shop-free", t => t.Path == offer.Path, (s2, _) => Top(s2) == "StaticOfferInfoOverlay", $"{offer.Name} opens", ct, within: TimeSpan.FromSeconds(8));
            await Pause(800, ct);
            await Click("shop-claim", null, (s2, _) => Top(s2) != "StaticOfferInfoOverlay", $"{offer.Name} claimed", ct, within: TimeSpan.FromSeconds(8), shot: true);
            await Pause(2000, ct);
            for (var j = 0; j < 3; j++)
            {
                var s3 = await Settled(ct);
                if (Top(s3) is not { } top || top == PlayTargets.ShopView) break;
                await Back(top, ct);
            }
            if ((await Read(ct)).Targets.Any(t => t.Kind == "shop-free" && t.Path == offer.Path)) throw new PlayStopException($"{offer.Name} is still free after Claim. Screen dump: {DumpScreen("shop claim")}");
            claimed++;
            log($"autoplay: claimed {offer.Name}");
        }
        return claimed;
    }

    private NavigatingDriver? _upgrader;

    /// <summary>
    /// The gear upgrade (Ehsan 2026-11-17; Core <see cref="GearUpgradeSettings"/>): after the bot gears <paramref name="champions"/>, each piece they wear of a
    /// ticked star count and rarity goes up to the level, the highest-starred first; every attempt keeps the silver above <see cref="AutoplaySettings.KeepSilver"/>
    /// (its price plus the floor must be there). A dry run only lists them. Empty when there is nothing to do.
    /// </summary>
    /// <param name="area">The area preparing the team: its Auto Upgrade switches (gear, accessories) apply (plan/auto-upgrade.md); null (the command): the slot rules alone.</param>
    public async Task<string> UpgradeWornAsync(IReadOnlyCollection<int> champions, string tag, string? area, bool dryRun, CancellationToken ct)
    {
        var settings = AutoplaySettings.Load(ExtractorOutput);
        var gu = settings.Upgrades();
        if (champions.Count == 0 || !gu.Slots.Values.Any(r => r.Enabled)) return "";
        var (data, gd, _, _) = await Account(ct);
        if (gd.ArtifactRules is not { } rules) return "";
        var keep = Math.Max(0, settings.KeepSilver);
        // A champion in a vault cannot have its gear changed: its pieces wait.
        var ids = champions.Where(id => data.Champions.FirstOrDefault(c => c.Id == id) is { InVault: false, InBathhouse: false }).ToHashSet();
        var picks = gu.Picks(data.Artifacts, ids, area);
        if (picks.Count == 0) return "";
        log($"autoplay: STEP gear upgrade for {tag}: {string.Join(", ", picks.Select(p => $"#{p.Piece.Id} {p.Piece.Rank}* {p.Piece.Rarity} {p.Piece.Slot} +{p.Piece.Level} to +{p.Target} ({Who(p.Piece.OwnerHeroId!.Value)})"))}");
        if (dryRun) return $"gear upgrade: {picks.Count} piece(s) would be upgraded (dry run)";
        _upgrader ??= new NavigatingDriver(game, ui, null, folder, policy, log, upgrade: true);
        // The floor in the price: an attempt starts only when the silver after it stays at or above what is kept.
        long? PriceOf(ArtifactOut a) => GearRating.AttemptPrice(a, rules) is { } p ? p + keep : keep;
        int done = 0, levels = 0;
        long silver = 0;
        string? stopped = null;
        string? interrupted = null;
        GearGate.Begin(GearPoll, ct, log);
        try
        {
        for (var i = 0; i < picks.Count; i++)
        {
            var (piece, target) = picks[i];
            NavigatingDriver.UpgradeResult r;
            try { r = await _upgrader.UpgradePiece(piece.Id, piece.Slot, target, real: true, PriceOf, i + 1, picks.Count, ct, data.Account.Level); }
            catch (NavigatingDriver.StopException e) { stopped = e.Message; log($"autoplay: gear upgrade stopped at #{piece.Id}: {e.Message}"); break; }
            levels += r.To - r.From;
            silver += r.SilverSpent;
            if (r.Done) done++;
            log($"autoplay: gear upgrade #{piece.Id} {piece.Slot} +{r.From} to +{r.To} (target +{target}): {r.Outcome}, {r.Attempts} attempt(s), {r.SilverSpent:N0} silver");
            if (r.Outcome.StartsWith("out of silver", StringComparison.Ordinal)) { stopped = $"silver kept at {keep:N0}"; break; }
        }
        }
        finally { interrupted = GearGate.TakeInterrupted(); GearGate.End(); }
        await HomeAsync(Action("from the gear upgrade"), ct);
        if (interrupted is not null) throw new RaidActions.Autoplay.AreaInterruptedException($"gear upgrade: {interrupted}; stopped after {done} piece(s), the rest later");
        return $"gear upgrade: {done} of {picks.Count} piece(s) to their slot's level, {levels} level(s), {silver:N0} silver" + (stopped is null ? "" : $" (stopped: {stopped})");
    }

    public async Task<ArtifactOutcome?> UpgradeArtifactAsync(int? minLevel, bool attempts, long keepSilver, bool dryRun, CancellationToken ct, int attemptsLeft = 1)
    {
        var (data, gd, _, _) = await Account(ct);
        if (gd.ArtifactRules is not { } rules || data.Account.Resources.GetValueOrDefault("Silver") <= keepSilver) return null;
        var stage = GearRating.Stage(data, null);
        var protection = GearAdvice.Protection(data, ExtractorOutput);
        var context = AdviceContext.From(data);
        var advice = data.Artifacts.Select(a => GearAdvice.Advise(a, rules, gd, stage.Stage, protection.GetValueOrDefault(a.Id), context: context)).ToList();
        // A piece worn by a champion in a vault cannot be reached from the champion list (2026-11-18, killer8465: Incubus's weapon): left out.
        var vaulted = data.Champions.Where(c => c.InVault || c.InBathhouse).Select(c => c.Id).ToHashSet();
        var pieces = data.Artifacts.Where(a => a.OwnerHeroId is not { } o || !vaulted.Contains(o)).ToDictionary(a => a.Id);
        // A piece whose price would take the silver under the floor is not started (2026-11-02: one went from 500K to 420K).
        var maxSilver = keepSilver > 0 ? data.Account.Resources.GetValueOrDefault("Silver") - keepSilver : double.MaxValue;
        if (ChoreRules.Upgrade(advice, pieces, minLevel, attempts, maxSilver, attemptsLeft) is not { } pick) return null;
        var piece = pieces[pick.Id];
        log($"autoplay: STEP upgrade {piece.SetName} {piece.Slot} #{pick.Id} +{piece.Level} to +{pick.Target}: {pick.Reason}");
        _upgrader ??= new NavigatingDriver(game, ui, null, folder, policy, log, upgrade: true);
        long? PriceOf(ArtifactOut a) => GearRating.AttemptPrice(a, rules);
        NavigatingDriver.UpgradeResult r;
        try { r = await _upgrader.UpgradePiece(pick.Id, pick.Slot, pick.Target, real: !dryRun, PriceOf, 1, 1, ct, data.Account.Level); }
        catch (NavigatingDriver.StopException e) { throw new PlayStopException(e.Message); }
        await HomeAsync(Action("from the upgrade"), ct);
        return new ArtifactOutcome($"#{pick.Id} {piece.Slot} +{r.From} to +{r.To} (target +{pick.Target}): {r.Outcome}, {r.Attempts} attempt(s), {r.SilverSpent:N0} silver", r.Attempts, r.To);
    }
}
