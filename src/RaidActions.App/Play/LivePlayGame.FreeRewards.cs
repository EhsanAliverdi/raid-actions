using RaidExtractor.Autoplay;
using RaidActions.Autoplay;
using RaidActions.Game.Memory;

namespace RaidActions.App.Play;

/// <summary>
/// Free rewards on the live game (raid-extractor plan/free-rewards.md): the village's playtime gifts (HourlyGifts button → the gifts
/// overlay → each gift ready to collect clicked). Built from the dump on 2026-10-31.
/// </summary>
public sealed partial class LivePlayGame : IFreeRewardsGame
{
    public async Task<int> CollectPlaytimeGiftsAsync(bool dryRun, CancellationToken ct)
    {
        _nav.FitWindow();
        var s = await Settled(ct);
        if (!Input.NavigatingDriver.AtVillage(s)) await HomeAsync(Action("to the village"), ct);
        var (_, targets, _) = await Read(ct);
        if (!targets.Any(t => t.Kind == "village-gifts" && t.NotClickable is null))
            throw new PlayStopException($"The village's playtime gifts button is not recognised. Screen dump: {DumpScreen("village gifts")}");
        // The button's own state (2026-11-24, Ehsan: "fix playtime gifts too"): a countdown means no gift is ready, so the gifts are not opened.
        // When the state cannot be read the gifts are opened as before.
        NextGiftIn = null;
        if (targets.FirstOrDefault(t => t.Kind == "gifts-status") is { } status)
        {
            // Bot round 41: id 1 = a gift is ready (the button's red dot), 0 = none, 2 = not known (opened to look).
            if (status.Id == 0)
            {
                NextGiftIn = GiftTimer.Parse(status.Note);
                log($"autoplay: playtime gifts: none ready ({status.Note}): not opened");
                return 0;
            }
            log(status.Id == 1 ? "autoplay: playtime gifts: one is ready" : $"autoplay: playtime gifts: ready state not read ({status.Note}): opening the gifts to look");
        }
        else log("autoplay: playtime gifts: the button's state was not read: opening the gifts to look");
        await Click("village-gifts", null, (_, scan) => scan().Targets.Any(t => t.Kind == "gift-prize"), "the playtime gifts open", ct, within: TimeSpan.FromSeconds(8));
        await Pause(800, ct);
        var got = 0;
        for (var i = 0; i < 12; i++)
        {
            var (s2, now, _) = await Read(ct);
            var ready = now.FirstOrDefault(t => t.Kind == "gift-prize" && t.Note == "state 1" && t.NotClickable is null);
            if (ready is null) break;
            if (dryRun)
            {
                if (ready.Rect is { } r) Shot($"autoplay: WOULD CLICK {ready.Name} (dry run: NOT pressed)", r, always: true);
                break;
            }
            var top = Top(s2);
            await Click("gift-prize", t => t.Path == ready.Path, (s3, scan) => Top(s3) != top || scan().Targets.Any(t => t.Path == ready.Path && t.Note != "state 1"),
                $"{ready.Name} collected", ct, within: TimeSpan.FromSeconds(8));
            got++;
            log($"autoplay: collected {ready.Name}");
            await Pause(1200, ct);
            // A reward window over the gifts (the prize shown): closed by its own close.
            var after = await Settled(ct);
            if (Top(after) is { } t3 && t3 != top) await Back(t3, ct);
        }
        await HomeAsync(Action("from the playtime gifts"), ct);
        // The timer to the next gift, read on the village after the collect: the next check is at its end (bot round 41).
        if (!dryRun && (await Read(ct)).Targets.FirstOrDefault(t => t.Kind == "gifts-status") is { Id: 0 } left) NextGiftIn = GiftTimer.Parse(left.Note);
        return got;
    }

    /// <summary>The time to the next playtime gift as the village's button showed it at the last check (null: not read or a gift is ready).</summary>
    public TimeSpan? NextGiftIn { get; private set; }

    public async Task<bool> QuestDotAsync(CancellationToken ct)
    {
        _nav.FitWindow();
        var s = await Settled(ct);
        if (!Input.NavigatingDriver.AtVillage(s)) await HomeAsync(Action("to the village"), ct);
        var dots = (await Read(ct)).Play.RedDots ?? [];
        var on = dots.Any(d => d.Button is "QuestButton" or "RecommendedQuestButton_h" || d.Path.Contains("/QuestButton/", StringComparison.Ordinal)
            || d.Path.Contains("/RecommendedQuestButton_h/", StringComparison.Ordinal));
        log($"autoplay: red dot on Quests or Missions: {(on ? "yes" : "no")}");
        return on;
    }

    /// <summary>
    /// A group's top reward (bot round 9): a quests tab's chest (<c>quest-tab-reward</c>) or a challenge's prize (<c>challenge-prize</c>), taken once when the game's own
    /// flags say it is ready (every quest done, reward not yet claimed); the reward box that follows is closed. Returns how many were claimed (0 or 1). When every
    /// quest of the screen is done and no reward element is found, the screen is dumped once so the names can be looked at.
    /// </summary>
    private async Task<int> ClaimGroupReward(string kind, string what, IReadOnlyList<QuestRead> quests, bool dryRun, CancellationToken ct)
    {
        var (s, now, _) = await Read(ct);
        var reward = now.FirstOrDefault(t => t.Kind == kind && t.Note == "ready" && t.NotClickable is null);
        if (reward is null)
        {
            var seen = now.Where(t => t.Kind == kind).Select(t => $"{t.Note}{(t.NotClickable is { } why ? $" ({why})" : "")}").ToList();
            if (seen.Count == 0 && quests.Count > 0 && quests.All(q => q.Completed) && !_rewardDumped.Contains(kind))
            {
                _rewardDumped.Add(kind);
                log($"autoplay: {what}: every quest is done but no reward element was found. Screen dump: {DumpScreen(what)}");
            }
            else if (seen.Count > 0 && seen.All(x => x.StartsWith("unknown", StringComparison.Ordinal))) log($"autoplay: {what}: the game's flags could not be read; nothing pressed");
            return 0;
        }
        if (dryRun)
        {
            if (reward.Rect is { } r) Shot($"autoplay: WOULD CLICK {what} (dry run: NOT pressed)", r, always: true);
            return 0;
        }
        var top = Top(s);
        try { await Click(kind, t => t.Path == reward.Path, (s3, scan) => Top(s3) != top || !scan().Targets.Any(t => t.Kind == kind && t.Note == "ready"), $"{what} claimed", ct, within: TimeSpan.FromSeconds(6)); }
        catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { }
        log($"autoplay: claimed {what}");
        for (var i = 0; i < 3; i++)
        {
            var s4 = await ReadyAsync(ct, floorMs: 400);
            if (Top(s4) is not { } t4 || t4 == top) break;
            await Back(t4, ct);
        }
        return 1;
    }

    private readonly HashSet<string> _rewardDumped = [];

    /// <summary>The screen ready for the next tap (the UI block counter at 0, two reads alike); at most <paramref name="maxMs"/>.</summary>
    private async Task<UiState> ReadyAsync(CancellationToken ct, int floorMs = 0, int maxMs = 6000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (s, _, _) = await Readiness.WaitAsync(() => ReadState(ct), ms => Task.Delay(ms, ct), () => clock.ElapsedMilliseconds, floorMs, maxMs);
        return s;
    }

    private static readonly string[] QuestTabNames = ["Daily", "Weekly", "Monthly", "Advanced"];

    public async Task<QuestPass> QuestPassAsync(bool claim, bool dryRun, CancellationToken ct, bool claimMissions = true)
    {
        var read = new Dictionary<(string, int, string), QuestRead>();
        _nav.FitWindow();
        var s = await Settled(ct);
        if (!Input.NavigatingDriver.AtVillage(s)) await HomeAsync(Action("to the village"), ct);
        var (_, targets, _) = await Read(ct);
        if (!targets.Any(t => t.Kind == "village-quests" && t.NotClickable is null))
            throw new PlayStopException($"The village's Quests button is not recognised. Screen dump: {DumpScreen("village quests")}");
        await Click("village-quests", null, (_, scan) => scan().Targets.Any(t => t.Kind == "quest-tab"), "the quests open", ct, within: TimeSpan.FromSeconds(8));
        await Pause(800, ct);
        var claimed = 0;
        var tabRewards = new Dictionary<string, string>();
        var tabs = (await Read(ct)).Item2.Where(t => t.Kind == "quest-tab").Select(t => t.Id ?? -1).Where(k => k >= 0).Distinct().Order().ToList();
        foreach (var k in tabs)
        {
            var (_, now, _) = await Read(ct);
            var tab = now.FirstOrDefault(t => t.Kind == "quest-tab" && t.Id == k);
            if (tab is null || tab.NotClickable is not null) continue;
            if (tab.Note != "on")
            {
                // A tab not unlocked yet (a new account's Advanced tab, 2026-11-03) does not open: left out.
                try { await Click("quest-tab", t => t.Id == k, (_, scan) => scan().Targets.Any(t => t.Kind == "quest-tab" && t.Id == k && t.Note == "on"), $"quest tab {k}", ct); }
                catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal))
                {
                    log($"autoplay: quest tab {k} does not open (locked?): left out");
                    continue;
                }
                await Pause(800, ct);
            }
            var (s2, after, play) = await Read(ct);
            foreach (var q in play.Quests ?? []) read[(q.Tab, q.Id, q.Text)] = q;
            // The tab's own reward (the chest): claimed, ready or not ready, as the game's tab context says (bot round 28: the banner's Quests group).
            if (after.FirstOrDefault(t => t.Kind == "quest-tab-reward")?.Note is { } rewardNote && k >= 0 && k < QuestTabNames.Length) tabRewards[QuestTabNames[k]] = rewardNote;
            if (!claim) continue;
            var claimAll = after.FirstOrDefault(t => t.Kind == "quest-claim-all" && t.Note == "available" && t.NotClickable is null);
            var claimable = (play.Quests ?? []).Count(q => q.Claimable);
            var seen = after.Where(t => t.Kind == "quest-claim-all").Select(t => $"{t.Note}{(t.NotClickable is { } why ? $" ({why})" : "")}").ToList();
            if (claimAll is null && (claimable > 0 || (play.Quests ?? []).Any(q => q.Completed)))
                log($"autoplay: quest tab {k}: {claimable} claimable, {(play.Quests ?? []).Count(q => q.Completed)} completed, Claim all: {(seen.Count == 0 ? "not found" : string.Join(", ", seen))}. Screen dump: {DumpScreen($"quest tab {k}")}");
            if (claimAll is null) { claimed += await ClaimGroupReward("quest-tab-reward", $"quest tab {k}'s reward", play.Quests ?? [], dryRun, ct); continue; }
            if (dryRun)
            {
                if (claimAll.Rect is { } r) Shot($"autoplay: WOULD CLICK Claim all on quest tab {k} (dry run: NOT pressed)", r, always: true);
                claimed += await ClaimGroupReward("quest-tab-reward", $"quest tab {k}'s reward", play.Quests ?? [], dryRun, ct);
                continue;
            }
            var top = Top(s2);
            try { await Click("quest-claim-all", t => t.Path == claimAll.Path, (s3, scan) => Top(s3) != top || !scan().Targets.Any(t => t.Kind == "quest-claim-all" && t.Note == "available"),
                $"quest tab {k}'s rewards claimed", ct, within: TimeSpan.FromSeconds(6)); }
            // The button stays lit after a claim on some tabs: not an error.
            catch (PlayStopException e) when (e.Message.StartsWith("After clicking", StringComparison.Ordinal)) { }
            claimed++;
            log($"autoplay: claimed the rewards of quest tab {k}");
            await Pause(1500, ct);
            // The rewards shown over the quests: closed by their own close.
            for (var i = 0; i < 3; i++)
            {
                var s4 = await Settled(ct);
                if (Top(s4) is not { } t4 || t4 == top) break;
                await Back(t4, ct);
            }
            // Then the tab's own reward at the top (the chest of the daily / weekly / monthly quests): lit once every quest is done and claimed.
            claimed += await ClaimGroupReward("quest-tab-reward", $"quest tab {k}'s reward", (await Read(ct)).Play.Quests ?? [], dryRun, ct);
        }
        // A reward that was ready was claimed in the loop above (Claim all, then the tab's chest): the record says claimed.
        if (claim && !dryRun) foreach (var name in tabRewards.Where(r => r.Value == "ready").Select(r => r.Key).ToList()) tabRewards[name] = "claimed";
        await HomeAsync(Action("from the quests"), ct);
        // The village's Missions: read, and each completed one collected (a click on it) when claiming.
        try
        {
            var (_, vt, _) = await Read(ct);
            if (vt.Any(t => t.Kind == "village-missions" && t.NotClickable is null))
            {
                await Click("village-missions", null, (_, scan) => scan().Targets.Any(t => t.Kind == "mission-item"), "the missions open", ct, within: TimeSpan.FromSeconds(8));
                await Pause(800, ct);
                for (var i = 0; i < 8; i++)
                {
                    var (sm, mt, mp) = await Read(ct);
                    foreach (var q in mp.Quests ?? []) read[(q.Tab, q.Id, q.Text)] = q;
                    var done = mt.FirstOrDefault(t => t.Kind == "mission-item" && t.Note == "state 2" && t.NotClickable is null);
                    if (i == 0) log($"autoplay: missions: {string.Join("; ", mt.Where(t => t.Kind == "mission-item").Select(t => $"{t.Name} [{t.Note}] {t.NotClickable}"))}. Screen dump: {DumpScreen("missions")}");
                    if (!claim || !claimMissions || done is null) break;
                    if (dryRun)
                    {
                        if (done.Rect is { } r) Shot($"autoplay: WOULD CLICK {done.Name} (dry run: NOT pressed)", r, always: true);
                        break;
                    }
                    var topM = Top(sm);
                    await Click("mission-item", t => t.Id == done.Id, (s3, scan) => Top(s3) != topM || !scan().Targets.Any(t => t.Id == done.Id && t.Note == "state 2"),
                        $"{done.Name} collected", ct, within: TimeSpan.FromSeconds(8));
                    claimed++;
                    log($"autoplay: collected {done.Name}");
                    await Pause(1500, ct);
                    var s4 = await Settled(ct);
                    if (Top(s4) is { } t4 && t4 != topM) await Back(t4, ct);
                }
                await HomeAsync(Action("from the missions"), ct);
            }
        }
        catch (PlayStopException e) { log($"autoplay: missions not read: {e.Message}"); }
        log($"autoplay: quests read: {read.Count} ({string.Join("; ", read.Values.Select(q => $"{q.Tab} {q.Type}: {q.Text} {q.Progress}{(q.Completed ? " done" : "")}"))})");
        return new QuestPass(claimed, [.. read.Values], tabRewards);
    }
}
