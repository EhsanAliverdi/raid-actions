using RaidActions.Game.Navigation;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.App.Play;

/// <summary>
/// Tag Team Arena on the live game (raid-extractor plan/tag-arena.md): village → Battle → Arena → the arena map's Tag Team Arena
/// (`ArenaMapContext._arena3x3`) → its battle tab (`Arena3x3BattleTabContext`: opponents, the free refresh) → Battle → the three teams
/// the game has set → Start → three rounds → result. Built from the dump on 2026-10-31; the screens' names are to confirm live.
/// </summary>
public sealed partial class LivePlayGame : ITagArenaGame
{
    public async Task<double> ReadTagTokensAsync(CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        return data.Account.Resources.GetValueOrDefault("Arena3x3Token");
    }

    public async Task<int> CollectInboxTagTokensAsync(bool dryRun, CancellationToken ct)
    {
        await OpenTagArenaAsync(ct);
        if (await RefillByPlus("Arena3x3Token", "Tag Team tokens", dryRun, ct) is > 0 and var got) return got;
        if (!AutoplaySettings.Load(ExtractorOutput).Energy.RefillFor("Arena3x3Token").UseInbox) return 0;
        return (int)await CollectInbox(PlayTargets.IsTagTokens, "Arena3x3Token", "Tag Team tokens", dryRun, ct);
    }

    public async Task<ArenaBoard> OpenTagArenaAsync(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 10; hop++)
        {
            var s = await Settled(ct);
            // A result on top first: the series' result keeps the battle flag up (seen 2026-10-31), so it is left before any wait.
            if (Top(s) is { } r && r.StartsWith("BattleFinish", StringComparison.Ordinal)) { await LeaveResult(ct, r); continue; }
            if (s.InBattle) { log("autoplay: a battle is running; waiting for it to end (no input)"); await WaitBattle(ct, "BattleFinishArena3x3Dialog"); continue; }
            var (_, targets, play) = await Read(ct);
            if (play.Tag is { } board && targets.Any(t => t.Kind is "tag-opponent" or "tag-refresh")) return TagBoard(board);
            if (Top(s) is { } top && PlayTargets.IsTeamView(top)) { await Back(top, ct); continue; }
            if (targets.Any(t => t.Kind == "arena-tag"))
            {
                _viaMapShortcut = false;
                await Click("arena-tag", null, (_, scan) => scan().Targets.Any(t => t.Kind is "tag-opponent" or "tag-refresh"), "the Tag Team Arena opens", ct, within: TimeSpan.FromSeconds(12));
                await Pause(1000, ct);
                continue;
            }
            // The Classic Arena (or its HUD) over the map hides the Tag Team Arena's item (seen 2026-10-31): back to the map first.
            if (Top(s) is PlayTargets.ArenaDialogView or PlayTargets.ArenaHudView) { await Back(Top(s)!, ct); continue; }
            if (_viaMapShortcut) { await MapShortcutFailed("Tag Team Arena", ct); continue; }
            if (Has(s, PlayTargets.ArenaMapView)) throw new PlayStopException($"The arena map is open but its Tag Team Arena is not recognised. Screen dump: {DumpScreen("tag arena")}");
            if (Top(s) == PlayTargets.BattleMenuView)
            {
                // Dragged into view first like the other modes (11 Dec 09:17, 165514614: the Arena tile at x -11, off the window; 6 such misses).
                await DragIntoView("mode-arena", ct);
                await Click("mode-arena", null, (s2, _) => Has(s2, PlayTargets.ArenaMapView), "the arena map opens", ct);
                continue;
            }
            if (Top(s) is { } other && other != PlayTargets.VillageHudView && !Input.NavigatingDriver.AtVillage(s)) { await Towards(s, NavScreen.ArenaMap, ct); continue; }
            await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView) || Has(s2, PlayTargets.ArenaMapView), "the battle menu opens", ct);
        }
        throw new PlayStopException($"Could not reach the Tag Team Arena in 10 steps. Screen dump: {DumpScreen("tag arena not reached")}");
    }

    private static ArenaBoard TagBoard(ArenaBoardRead b) => new(DateTime.UtcNow,
        [.. b.Rows.Select(r => new ArenaOpponentInfo(r.UserId, r.Name, r.Power, (OpponentStatus)Math.Max(0, r.Status), r.Playable && r.Status is 0))],
        b.FreeRefreshAvailable == true, GameText.TimeLeft(b.FreeRefreshText));

    public async Task<BattleOutcome> FightTagOpponentAsync(long userId, bool dryRun, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var (_, targets, _) = await Read(ct);
        var row = targets.FirstOrDefault(t => t.Kind == "tag-opponent" && t.Key == userId)
            ?? throw new PlayStopException($"Tag Team Arena: opponent {userId} is not on the board.");
        log($"autoplay: STEP Tag Team Arena: {row.Name}");
        // The board does not take the wheel (seen 2026-10-31): it is dragged until the row's Battle is on screen.
        for (var i = 0; i < 6; i++)
        {
            var (_, now, _) = await Read(ct);
            var mine = now.FirstOrDefault(t => t.Kind == "tag-opponent" && t.Key == userId);
            if (mine is null || mine.NotClickable is null) break;
            var (w, why) = Game.Window.GameWindow.Find();
            if (w is null) throw new PlayStopException(why!);
            var dy = Math.Clamp((mine.Rect?.Center.Y ?? w.Client.Height) - w.Client.Height * 0.5f, -w.Client.Height * 0.45f, w.Client.Height * 0.45f);
            var x = w.Client.Width * 0.45f;
            var y1 = w.Client.Height * 0.55f + dy / 2;
            if (Input.MouseInput.Drag(w, x, y1, x, y1 - dy) is { } notSent) throw new PlayStopException("Not dragged: " + notSent);
            log($"autoplay: dragged the Tag Team board {-dy:0} px towards {row.Name}");
            await Pause(900, ct);
        }
        await Click("tag-opponent", t => t.Key == userId, (s2, _) => s2.Top?.Name is { } top && (PlayTargets.IsTeamView(top) || top is PlayTargets.RefillView or UiState.MessageBoxView or SetDefenceView),
            "the team screen", ct, within: TimeSpan.FromSeconds(10));
        var after = await Settled(ct);
        // No defence teams set on this account (2026-11-09, KaelStormVex): the game asks for them before any attack. Setting them is a flow the
        // bot does not have yet (a new screen: explored, dry run, then Ehsan's go-ahead), so the popup is closed and the area held like a locked one.
        if (Top(after) == SetDefenceView)
        {
            await Back(SetDefenceView, ct);
            // Set here (2026-11-17, Ehsan: "you can't even setup defend team"): the Defence tab, a slot opens the picker, 3 squads of 4, Save.
            if (dryRun || !await SetTagDefence(ct))
                throw new AreaLockedException("Tag Team Arena asks for its defence teams first" + (dryRun ? " (a dry run does not set them)" : " (they could not be set: see the log)"));
            return new BattleOutcome(BattleResult.NotStarted, "the defence teams were set; the battles from the next turn");
        }
        if (Top(after) == PlayTargets.RefillView)
        {
            await Back(PlayTargets.RefillView, ct);
            return new BattleOutcome(BattleResult.NotStarted, "no Tag Team token (the refill offer was closed)");
        }
        var teamView = Top(after) ?? "";
        if (!PlayTargets.IsTeamView(teamView)) await Refuse(after, "Tag Team Arena battle", ct);
        if (!await ApplyDefaultTeam("tag-arena", teamView, ct)) return new BattleOutcome(BattleResult.NotStarted, "the Teams card's team was refused here");
        var (_, t2, _) = await Read(ct);
        var start = t2.FirstOrDefault(t => t.Kind == "team-start" && t.View == teamView);
        if (dryRun || start is null)
        {
            if (start?.Rect is { } r) Shot($"autoplay: WOULD CLICK Start, Tag Team Arena (dry run: NOT pressed)", r, always: true);
            else log($"autoplay: Start not identified on {teamView}. Screen dump: {DumpScreen("tag team start")}");
            await Back(teamView, ct);
            return new BattleOutcome(BattleResult.NotStarted, start is null ? "Start not identified" : "Start shown, not pressed");
        }
        await Click("team-start", t => t.View == teamView, (s2, _) => s2.Active.Any(v => BattleViews.Contains(v.Name)) || Top(s2) is PlayTargets.RefillView or UiState.MessageBoxView,
            "the battle starts", ct, within: TimeSpan.FromSeconds(25), shot: true);
        // Three rounds: each a battle; the result screens in between and at the end are left until the arena's board is back.
        PlayScan? last = null;
        for (var round = 0; round < 4; round++)
        {
            var s = await ReadState(ct);
            if (!s.InBattle && !(Top(s)?.StartsWith("BattleFinish", StringComparison.Ordinal) ?? false)) break;
            if (Top(s) is { } shown && shown.StartsWith("BattleFinish", StringComparison.Ordinal))
            {
                var (_, _, seen) = await Read(ct);
                last = seen.Result is not null || seen.Pve is not null ? seen : last;
                // The series' screen without a result read (2026-10-31: every series "Unknown"): what the reader said, for the next fix.
                if (shown == "BattleFinishArena3x3Dialog" && seen.Result is null)
                    log($"autoplay: the Tag Team series result was not read: {string.Join("; ", seen.Notes.Where(x => x.Contains("Arena3x3", StringComparison.Ordinal) || x.Contains("_enemyUserName", StringComparison.Ordinal)).DefaultIfEmpty("no note"))}");
                await LeaveResult(ct, shown);
                await Pause(1500, ct);
                continue;
            }
            last = await WaitBattle(ct, "BattleFinishArena3x3Dialog") ?? last;
            var r = await ReadState(ct);
            if (Top(r) is { } fin && fin.StartsWith("BattleFinish", StringComparison.Ordinal)) await LeaveResult(ct, fin);
            await Pause(1500, ct);
        }
        var outcome = last?.Result?.ResultType switch { 1 => BattleResult.Victory, 2 => BattleResult.Defeat, 3 => BattleResult.Draw, _ => (last?.Pve?.ResultType) switch
        {
            1 => BattleResult.Victory, 2 => BattleResult.Defeat, 3 => BattleResult.Draw, _ => BattleResult.Unknown,
        } };
        return new BattleOutcome(outcome, $"{(DateTime.UtcNow - started).TotalSeconds:0} s");
    }

    public async Task<ArenaBoard?> RefreshTagFreeAsync(bool dryRun, CancellationToken ct)
    {
        var (_, targets, play) = await Read(ct);
        var refresh = targets.FirstOrDefault(t => t.Kind == "tag-refresh");
        if (refresh is null || play.Tag?.FreeRefreshAvailable != true) return null;
        if (dryRun)
        {
            if (refresh.Rect is { } r) Shot("autoplay: WOULD CLICK the Tag Team Arena's free refresh (dry run: NOT pressed)", r, always: true);
            return null;
        }
        var before = string.Join(",", (play.Tag?.Rows ?? []).Select(x => x.UserId));
        await Click("tag-refresh", null, (_, scan) => string.Join(",", (scan().Tag?.Rows ?? []).Select(x => x.UserId)) != before, "a new board", ct,
            within: TimeSpan.FromSeconds(10), before: p => p.Tag?.FreeRefreshAvailable == true ? null : "the refresh is not free now");
        await Pause(800, ct);
        var (_, _, now) = await Read(ct);
        return now.Tag is { } b ? TagBoard(b) : null;
    }

    /// <summary>
    /// Tag Team Arena's defence teams set from the strongest champions (the area's saved teams when there are), 3 squads of 4 in the order the picker fills
    /// them; true when saved. Run only when the game asks for them, so a defence set by hand is never changed.
    /// </summary>
    private async Task<bool> SetTagDefence(CancellationToken ct)
    {
        try
        {
            await Click("tag-tab", t => t.Id == 2, (_, _) => true, "the Defence tab opens", ct);
            await Settled(ct);
            var (_, targets, _) = await Read(ct);
            var slot = targets.FirstOrDefault(t => t.Kind == "arena-defence-slot" && t.View == PlayTargets.TagDialogView);
            if (slot is null) { log($"autoplay: Tag Team defence: no slot read. Screen dump: {DumpScreen("tag defence slots")}"); return false; }
            var (data, _, _, _) = await Account(ct);
            await Click("arena-defence-slot", t => t.Id == slot.Id && t.View == PlayTargets.TagDialogView, (s2, _) => Top(s2) == PlayTargets.TagDefencePickView, "the defence picker opens", ct);
            List<int>? team = null;
            // A locked champion (2026-11-17, Smasher8465: Gliseah, state 3, training): every one the list shows locked is left out and the team built again.
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var champions = data.Champions.Where(c => !_unpickable.Contains(c.Id)).ToList();
                team = DefencePick(TeamsOf("tag-arena"), champions, 12);
                if (team is not { Count: > 0 }) break;
                log($"autoplay: STEP Tag Team defence: {string.Join(", ", team.Select(Who))}");
                try { await SetTeam(team, ct, PlayTargets.TagDefencePickView, vault: null); break; }
                catch (LockedHeroException e)
                {
                    foreach (var (id, _) in e.Shown.Where(x => x.State >= 3)) _unpickable.Add(id);
                    _unpickable.Add(e.HeroId);
                    log($"autoplay: {Who(e.HeroId)} cannot be put in the Tag Team defence (state {e.State}): left out, the teams built again");
                    team = null;
                }
            }
            if (team is not { Count: > 0 })
            {
                log("autoplay: Tag Team defence: no team could be set on this account");
                await Back(PlayTargets.TagDefencePickView, ct);
                return false;
            }
            // The picker stays open after its Save (seen 2026-11-17: the teams were saved): closed here, then the Defence tab's slots say whether it took.
            await Click("defence-save", t => t.View == PlayTargets.TagDefencePickView, (_, _) => true, "the defence teams are saved", ct);
            await Pause(1500, ct);
            if (Top(await Settled(ct)) == PlayTargets.TagDefencePickView) await Back(PlayTargets.TagDefencePickView, ct);
            var (_, after, _) = await Read(ct);
            var filled = after.Count(t => t.Kind == "arena-defence-slot" && t.View == PlayTargets.TagDialogView && t.Note == "filled");
            log($"autoplay: Tag Team defence {(filled > 0 ? "set" : "NOT saved")}: {string.Join(", ", team.Select(Who))} ({filled} slot(s) of the first team filled)");
            return filled > 0;
        }
        catch (PlayStopException e)
        {
            log($"autoplay: the Tag Team defence was not set ({e.Message})");
            if (Top(await Settled(ct)) == PlayTargets.TagDefencePickView) await Back(PlayTargets.TagDefencePickView, ct);
            return false;
        }
        finally
        {
            try { await Click("tag-tab", t => t.Id == 0, (_, _) => true, "the Battle tab opens", ct); await Settled(ct); }
            catch (PlayStopException e) { log($"autoplay: Tag Team's Battle tab: {e.Message}"); }
        }
    }

    /// <summary>The popup the game shows on an attack while the Tag Team Arena's defence teams are not set.</summary>
    private const string SetDefenceView = "Arena3x3SetDefenceOverlay";
}
