using RaidActions.Game.Navigation;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.App.Play;

/// <summary>
/// Live Arena on the live game (raid-extractor plan/live-arena.md): the battle menu's Live Arena button → LiveArenaDialog → Find Opponent → the
/// draft (LiveArenaDraftDialog, its phases HeroPick, HeroBan, LeaderSlotSelection) → Start → auto → the result. The dialog is seen live; the draft
/// is from the dump, a match needs a token and the arena's hours: each new phase leaves a screen dump for the first live match.
/// </summary>
public sealed partial class LivePlayGame : ILiveArenaGame
{
    private const string LiveDraftView = "LiveArenaDraftDialog", LiveResultView = "BattleFinishLiveArenaDialog", LiveDialogView = "LiveArenaDialog";

    public async Task<double?> ReadLiveTokensAsync(CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        return data.Account.Resources.TryGetValue("LiveArenaToken", out var n) ? n : null;
    }

    public async Task<LiveArenaState> ReadLiveArenaAsync(CancellationToken ct)
    {
        // The village badge is not trusted to say "closed" (8-12 Dec, BlackLord65: no badge read for four days while Live Arena was open; no match played and
        // its Advanced quests were missed): the battle menu's Live Arena button is what tells.
        // Out of its hours the battle menu has no Live Arena button (seen 2026-11-01): closed, not an error.
        if (!await OpenLiveArena(ct)) return new LiveArenaState(false, false);
        var (_, targets, _) = await Read(ct);
        var can = targets.Any(t => t.Kind == "live-find" && t.NotClickable is null && t.Note == "enabled");
        // The hours' context is not always read (2026-11-03: open for 2h, read as closed every time); an enabled Find Opponent is the game saying it is open.
        var active = can || targets.FirstOrDefault(t => t.Kind == "live-state")?.Note == "active";
        return new LiveArenaState(active, can);
    }

    private async Task<bool> OpenLiveArena(CancellationToken ct)
    {
        _nav.FitWindow();
        for (var hop = 0; hop < 8; hop++)
        {
            var s = await Settled(ct);
            var (_, targets, _) = await Read(ct);
            if (targets.Any(t => t.Kind == "live-find")) return true;
            if (Top(s) == PlayTargets.BattleMenuView)
            {
                if (!targets.Any(t => t.Kind == "live-open")) return false;
                await DragIntoView("live-open", ct);
                await Click("live-open", null, (s2, scan) => Top(s2) == LiveDialogView || scan().Targets.Any(t => t.Kind == "live-find"), "Live Arena opens", ct, within: TimeSpan.FromSeconds(10));
                await Pause(1000, ct);
                // The dialog open with no Find Opponent (2026-11-07 23:36 and 00:28, after its hours, right after five matches): closed now, not an error.
                for (var wait = 0; wait < 6 && !(await Read(ct)).Targets.Any(t => t.Kind == "live-find"); wait++) await Pause(500, ct);
                if (!(await Read(ct)).Targets.Any(t => t.Kind == "live-find"))
                {
                    log($"autoplay: Live Arena opened with no Find Opponent: closed now. Screen dump: {DumpScreen("live arena without find opponent")}");
                    await HomeAsync(Action("from Live Arena"), ct);
                    return false;
                }
                continue;
            }
            if (!Input.NavigatingDriver.AtVillage(s)) { await Towards(s, NavScreen.BattleMenu, ct); continue; }
            await Click("village-battle", null, (s2, _) => Has(s2, PlayTargets.BattleMenuView), "the battle menu opens", ct);
        }
        throw new PlayStopException($"Live Arena was not reached. Screen dump: {DumpScreen("live arena not reached")}");
    }

    /// <summary>
    /// The Live Arena dialog's rewards that are ready (its quest panel and daily-wins chests: Ehsan 2026-11-10), each clicked and its reward window closed. Never
    /// the reason a match is not played: a click that does not take is logged and left. True when something was clicked (the dialog is read again after).
    /// </summary>
    private async Task<bool> CollectLiveRewards(bool dryRun, CancellationToken ct)
    {
        var clicked = false;
        var tried = new HashSet<string>();
        for (var n = 0; n < 8; n++)
        {
            var (_, targets, _) = await Read(ct);
            var r = targets.FirstOrDefault(t => t.Kind == "live-reward" && t.NotClickable is null && !tried.Contains(t.Path));
            if (r is null) break;
            tried.Add(r.Path);
            if (dryRun) { if (r.Rect is { } rr) Shot($"autoplay: WOULD CLICK {r.Name} (dry run: NOT pressed)", rr, always: true); continue; }
            try
            {
                await Click("live-reward", t => t.Path == r.Path, (s2, scan) => Top(s2) != LiveDialogView || !scan().Targets.Any(t => t.Kind == "live-reward" && t.Path == r.Path),
                    $"{r.Name} taken", ct, within: TimeSpan.FromSeconds(6));
                clicked = true;
                _liveRewardsTaken++;
                log($"autoplay: Live Arena: took {r.Name}");
                await Pause(1200, ct);
                // The reward's window over the dialog: closed with its own close.
                for (var k = 0; k < 3 && Top(await Settled(ct)) is { } top && top != LiveDialogView; k++) { await Back(top, ct); await Pause(800, ct); }
            }
            catch (PlayStopException e)
            {
                log($"autoplay: Live Arena: {r.Name} was not taken ({e.Message}). Screen dump: {DumpScreen("live arena reward")}");
                clicked = true;
            }
        }
        return clicked;
    }

    public async Task<int> CollectLiveArenaRewardsAsync(bool dryRun, CancellationToken ct)
    {
        if (!await OpenLiveArena(ct)) return 0;
        _liveRewardsTaken = 0;
        await CollectLiveRewards(dryRun, ct);
        await HomeAsync(Action("from Live Arena's rewards"), ct);
        return _liveRewardsTaken;
    }

    private int _liveRewardsTaken;

    public async Task<bool> RefillLiveArenaTokensAsync(bool dryRun, CancellationToken ct)
    {
        if (!await OpenLiveArena(ct)) return false;
        var got = await RefillByPlus("LiveArenaToken", "Live Arena tokens", dryRun, ct);
        if (got == 0) await HomeAsync(Action("from Live Arena"), ct);
        return got > 0;
    }

    /// <summary>
    /// A resource's "+" on the screen open, and the refill window's Confirm only with the inbox's items selected (never the gem offer: Ehsan 2026-11-12,
    /// "still should use refill for arena classic, and live, tag arena"); the tokens it gave (0: none in the inbox, or a dry run). The screen is left as
    /// it was (the refill window closed).
    /// </summary>
    private async Task<int> RefillByPlus(string resource, string label, bool dryRun, CancellationToken ct)
    {
        if (!AutoplaySettings.Load(ExtractorOutput).Energy.RefillFor(resource).UseInbox)
        {
            log($"autoplay: {label}: the inbox refill is off (Auto Play page)");
            return 0;
        }
        var (s0, targets, _) = await Read(ct);
        var back = Top(s0);
        if (targets.FirstOrDefault(t => t.Kind == "resource-add" && t.Note == resource && t.NotClickable is null) is not { } plus)
        {
            log($"autoplay: {label}: no \"+\" on {back}");
            return 0;
        }
        var before = (await Account(ct)).Data.Account.Resources.GetValueOrDefault(resource);
        await Click("resource-add", t => t.Path == plus.Path, (s2, _) => Top(s2) is PlayTargets.MultiRefillView or PlayTargets.RefillView or PlayTargets.ShopView,
            $"the {label} refill window opens", ct, within: TimeSpan.FromSeconds(6));
        await Pause(800, ct);
        var (s, after, _) = await Read(ct);
        var use = after.FirstOrDefault(t => t.Kind == "refill-use" && t.NotClickable is null);
        if (Top(s) != PlayTargets.MultiRefillView || use is null)
        {
            log($"autoplay: {label}: none in the inbox ({Top(s)}): closed, nothing bought");
            await Back(Top(s)!, ct);
            return 0;
        }
        if (dryRun)
        {
            if (use.Rect is { } r) Shot($"autoplay: WOULD CLICK {use.Name} (dry run: NOT pressed)", r, always: true);
            await Back(PlayTargets.MultiRefillView, ct);
            return 0;
        }
        await Click("refill-use", t => t.Path == use.Path, (s2, _) => Top(s2) != PlayTargets.MultiRefillView, $"{use.Name} confirmed", ct, within: TimeSpan.FromSeconds(8));
        await Pause(1200, ct);
        // A reward window may follow: closed by its own close, back to the screen the "+" was on.
        for (var k = 0; k < 3 && Top(await Settled(ct)) is { } top && top != back; k++) { await Back(top, ct); await Pause(800, ct); }
        var now = (await Account(ct)).Data.Account.Resources.GetValueOrDefault(resource);
        var got = Math.Max(1, (int)Math.Round(now - before));
        log($"autoplay: {label}: {use.Name} used: +{got} ({before:0} → {now:0})");
        return got;
    }

    public async Task<BattleOutcome> PlayLiveArenaAsync(LiveArenaSettings s, bool dryRun, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        if (InLiveMatch(await ReadState(ct))) return await FinishLiveMatchAsync(s, started, ct);
        if (!await OpenLiveArena(ct)) return new BattleOutcome(BattleResult.NotStarted, "closed now");
        if (await CollectLiveRewards(dryRun, ct) && !await OpenLiveArena(ct)) return new BattleOutcome(BattleResult.NotStarted, "closed now");
        if (dryRun)
        {
            var (_, t0, _) = await Read(ct);
            if (t0.FirstOrDefault(t => t.Kind == "live-find")?.Rect is { } r) Shot("autoplay: WOULD CLICK Find Opponent (dry run: NOT pressed)", r, always: true);
            return new BattleOutcome(BattleResult.NotStarted, "Find Opponent shown, not pressed");
        }
        await Click("live-find", null, (s2, _) => Has(s2, LiveDraftView) || Top(s2) == "LiveArenaMatchMakingDialog" || Top(s2) is PlayTargets.RefillView or UiState.MessageBoxView || PlayTargets.LiveOverlayAction(Top(s2), 0) != "none", "the match is searched", ct, within: TimeSpan.FromSeconds(5));
        await HandleLiveOverlays(ct);
        // Out of tokens the game offers to buy some (2026-11-03: Find Opponent stays enabled at 0): closed, nothing bought, no match.
        var (after, _, _) = await Read(ct);
        if (Top(after) is PlayTargets.RefillView or UiState.MessageBoxView)
        {
            await HomeAsync(Action("from the token offer"), ct);
            if (await RefillLiveArenaTokensAsync(dryRun, ct)) return new BattleOutcome(BattleResult.NotStarted, "took Live Arena tokens from the inbox (the tokens' \"+\")");
            if (s.CollectInboxTokens && AutoplaySettings.Load(ExtractorOutput).Energy.RefillFor("LiveArenaToken").UseInbox && await CollectInbox(PlayTargets.IsLiveTokens, "LiveArenaToken", "Live Arena tokens", dryRun, ct) is var got and > 0)
                return new BattleOutcome(BattleResult.NotStarted, $"took {got:0} Live Arena token(s) from the inbox");
            return new BattleOutcome(BattleResult.NotStarted, "out of Live Arena tokens (the game offered to buy some; closed, nothing bought; none in the inbox)");
        }
        log("autoplay: looking for a Live Arena opponent");
        return await FinishLiveMatchAsync(s, started, ct);
    }

    /// <summary>
    /// Screens over the Live Arena's search: the win-streak overlay is registered with a ticket (never "don't ask again", never gems: its price is the
    /// ticket alone), closed without; any other unknown overlay is closed. Never a pause: a close that does not take is logged and the flow goes on.
    /// </summary>
    private async Task HandleLiveOverlays(CancellationToken ct)
    {
        for (var n = 0; n < 4; n++)
        {
            var (s, targets, _) = await Read(ct);
            var top = Top(s);
            var tickets = top == PlayTargets.LiveWinStreakView ? (await Account(ct)).Data.Account.Resources.GetValueOrDefault("LiveArenaWinStreakTicket") : 0;
            var action = PlayTargets.LiveOverlayAction(top, tickets);
            if (action == "none" || top is null) return;
            try
            {
                if (action == "register" && targets.FirstOrDefault(t => t.Kind == "live-register" && t.NotClickable is null) is not null)
                {
                    await Click("live-register", null, (s2, _) => Top(s2) != top, "the win streak registered", ct, within: TimeSpan.FromSeconds(8));
                    await Pause(1000, ct);
                    var now = (await Account(ct)).Data.Account.Resources.GetValueOrDefault("LiveArenaWinStreakTicket");
                    log($"autoplay: registered for the Live Arena win streak (ticket {tickets:0} -> {now:0})");
                    continue;
                }
                log($"autoplay: Live Arena: {top} closed{(top == PlayTargets.LiveWinStreakView ? " (no ticket to register)" : " (not known to the flow)")}");
                await CloseLiveOverlay(top, ct);
            }
            catch (Exception e) when (e is PlayStopException)
            {
                log($"autoplay: Live Arena: {top} was not handled ({e.Message}); going on. Screen dump: {DumpScreen("live arena overlay")}");
                return;
            }
        }
    }

    private async Task CloseLiveOverlay(string view, CancellationToken ct)
    {
        try { await Back(view, ct); }
        catch (PlayStopException)
        {
            if (Game.Window.GameWindow.Find().Window is { } w && Input.MouseInput.SendEscape(w) is null) { log($"autoplay: {view}: Esc sent"); await Pause(1200, ct); }
        }
    }

    private bool InLiveMatch(UiState state) => Has(state, LiveDraftView) || Has(state, "LiveArenaMatchMakingDialog") || Has(state, LiveResultView);

    /// <summary>From the search on: the draft, the battle and its result.</summary>
    private async Task<BattleOutcome> FinishLiveMatchAsync(LiveArenaSettings s, DateTime started, CancellationToken ct)
    {
        var (data, _, _, _) = await Account(ct);
        var phasesSeen = new HashSet<string>();
        var leaders = new List<int>();
        var until = DateTime.UtcNow + LiveArenaResult.MatchLimit;
        var fought = false;
        var opponentsTurn = false;
        while (DateTime.UtcNow < until)
        {
            await Pause(700, ct);
            var state = await ReadState(ct);
            if (state.Active.Any(v => BattleViews.Contains(v.Name))) fought = true;
            if (fought || Has(state, LiveResultView)) break;
            if (!Has(state, LiveDraftView))
            {
                if (PlayTargets.LiveOverlayAction(Top(state), 0) != "none") await HandleLiveOverlays(ct);
                continue; // still searching
            }
            var (_, targets, play) = await Read(ct);
            var phase = targets.FirstOrDefault(t => t.Kind == "live-phase");
            var parts = (phase?.Note ?? "").Split('|');
            var name = parts.ElementAtOrDefault(0);
            if (phasesSeen.Add(name ?? "?")) log($"autoplay: Live Arena phase '{name}' ({phase?.Note}). Screen dump: {DumpScreen($"live arena {name}")}");
            // The opponent's turn seen after our last confirm: if the match then ends without a fight, they left (or timed out).
            if (parts.ElementAtOrDefault(1) != "mine") { opponentsTurn = true; continue; }
            // Confirm lit means the turn's choices are made (first in the draft: 1 pick; second: 2): never a choice more.
            if (targets.Any(t => t.Kind == "live-confirm" && t.NotClickable is null))
            {
                await Click("live-confirm", null, (_, _) => true, "the turn confirmed", ct);
                opponentsTurn = false;
                continue;
            }
            switch (LiveArenaDraft.Kind(name))
            {
                case "leader":
                {
                    var squad = targets.Where(t => t.Kind == "live-slot" && t.Note == "mine" && t.Id is > 0).Select(t => t.Id!.Value).ToList();
                    // The primary leader, else the secondary (Ehsan 2026-11-10: "secondary leader is not Pelops but the bot keeps selecting him": with the
                    // primary banned only the primary was asked for, and the strongest left, Pelops, came next), else the strongest.
                    var order = leaders.Count == 0 ? new[] { s.PrimaryLeader, s.SecondaryLeader } : [s.SecondaryLeader, s.PrimaryLeader];
                    var want = LiveArenaDraft.Leader(order.FirstOrDefault(l => l is { } x && squad.Contains(x) && !leaders.Contains(x)), squad, leaders, data.Champions);
                    if (want is { } id)
                    {
                        await Click("live-slot", t => t.Id == id && t.Note == "mine", (_, _) => true, $"leader {Who(id)}", ct);
                        leaders.Add(id);
                        log($"autoplay: Live Arena leader {leaders.Count}: {Who(id)}");
                    }
                    break;
                }
                case "ban":
                {
                    var enemy = targets.Where(t => t.Kind == "live-slot" && t.Note == "enemy" && t.NotClickable is null && t.Id is not null)
                        .Select(t => (Slot: t.Id!.Value, Name: t.Name.Split(": ", 2).ElementAtOrDefault(1))).ToList();
                    if (LiveArenaDraft.Ban(s.BanList, enemy) is { } slot)
                    {
                        await Click("live-slot", t => t.Id == slot && t.Note == "enemy", (_, _) => true, "the slot to ban", ct);
                        log($"autoplay: Live Arena: banned slot {slot} ({enemy.First(e => e.Slot == slot).Name}) of {string.Join(", ", enemy.Select(e => e.Name))}");
                    }
                    break;
                }
                default:
                {
                    var offered = (play.Picks ?? []).Where(p => p.State is null or 0 && p.Pick is { NotClickable: null }).Select(p => p.HeroId).ToList();
                    if (LiveArenaDraft.Pick(s, offered, data.Champions) is { } id)
                    {
                        await Click("team-pick", t => t.Id == id, (_, _) => true, $"{Who(id)} picked", ct);
                        log($"autoplay: Live Arena pick: {Who(id)}");
                    }
                    break;
                }
            }
        }
        var result = await WaitBattle(ct, LiveResultView);
        var (_, _, last) = await Read(ct);
        var type = (result ?? last).Result?.ResultType;
        var outcome = LiveArenaResult.Resolve(type, fought, opponentsTurn, out var note);
        if (note is not null) log($"autoplay: Live Arena: {note}");
        await LeaveResult(ct, LiveResultView);
        return new BattleOutcome(outcome, $"{(DateTime.UtcNow - started).TotalSeconds:0} s" + (note is null ? "" : "; " + note));
    }
}
