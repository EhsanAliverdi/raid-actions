using RaidActions.Execution;
using RaidActions.Game.Dry;
using RaidActions.Game.Memory;
using RaidExtractor;

namespace RaidActions.App.Input;

/// <summary>
/// Taking a champion's gear off (the unequip command only): on the champion screen, each worn slot is clicked, which opens the worn
/// piece's popup; its Manage (<c>RemoveButton_h</c>) opens the manage-gear dialog, whose Remove (<c>Unequip_h</c>) is pressed once (a
/// real run only; a dry run shows it and closes the dialog); the dialog's Sell is never a target. After each piece the account must show it in the inventory and nothing else of the champion changed.
/// </summary>
public sealed partial class NavigatingDriver
{
    private const string ManageGearView = "RemoveArtifactOverlay";

    /// <summary>Takes every piece champion #<paramref name="championId"/> wears back to the inventory (dry run: shows each Remove,
    /// presses none). Returns the pieces taken off (dry run: the ones that would be).</summary>
    public async Task<List<(string Slot, int ArtifactId)>> Unequip(UiAction a, int championId, bool real, CancellationToken ct)
    {
        if (!unequip) throw new StopException("Refused: this driver is not the unequip command's.");
        var account = await game.Account.ReadAsync(ct);
        var c = account.Champions.FirstOrDefault(x => x.Id == championId) ?? throw new StopException($"Champion #{championId} is not on the account.");
        if (c.InVault || c.InBathhouse) throw new StopException($"{c.Name} (#{championId}) is in a vault: take it out first.");
        var worn = Display.Slots.Where(s => c.Artifacts.ContainsKey(s)).Select(s => (Slot: s, ArtifactId: c.Artifacts[s])).ToList();
        log($"unequip: {c.Name} (#{championId}) wears {(worn.Count == 0 ? "nothing" : string.Join(", ", worn.Select(w => $"{UiTargets.DisplayName(w.Slot)} #{w.ArtifactId}")))}");
        if (worn.Count == 0) return [];

        await NoBattle(ct);
        FitWindow();
        await ShowChampion(a, championId, c.Name ?? $"#{championId}", ct);
        var done = new List<(string, int)>();
        // Bot round 10: the champion screen's own gear slots (memory) judge each piece; the account is read once, after the last piece. Null: the slots cannot be read
        // (older offsets): the account is read after every piece as before.
        Dictionary<string, int>? cur = null;
        var screenChecked = 0;
        var counted = 0;
        foreach (var (slot, artifactId) in worn)
        {
            var what = $"{UiTargets.DisplayName(slot)} #{artifactId}";
            while (counted < done.Count) { GearGate.PieceDone(); counted++; }
            await GearGate.CheckpointAsync($"taking off {what}", ct);
            var r = await ClosePiecePanels(a, ct, picker: false) ?? await Read(ct);
            var s = r.State;
            if (s.ChampionScreen?.Champion != championId) throw new StopException($"Expected {c.Name} (#{championId}); the screen shows #{s.ChampionScreen?.Champion}.");
            if (s.ChampionScreen.DetailsTab != 0)
            {
                await Click(a, "gear-tab", 1, null, (s2, _) => s2.ChampionScreen?.DetailsTab == 0, "the gear tab is on", ct, read: r);
                r = await Read(ct);
                s = r.State;
            }
            // The slots as the screen shows them now: the piece the account said must be in this slot (a free cross-check), the others are what the check compares with.
            if (done.Count == 0) cur = GearScreenCheck.Snapshot(s.ChampionScreen, worn.Select(w => w.Slot));
            if (cur is not null)
            {
                if (s.ChampionScreen.SlotPiece(slot) is { } shown && shown != artifactId)
                    throw new StopException($"Before taking off {what}: the champion screen's {UiTargets.DisplayName(slot)} slot shows #{shown}.");
                if (GearScreenCheck.Compare(s.ChampionScreen, championId, cur, new Dictionary<string, int>()) != SlotCheck.Match)
                    throw new StopException($"Before taking off {what}: the champion screen's slots are not as they were ({SlotsText(s.ChampionScreen.Slots)}; expected {SlotsText(cur)}).");
            }
            // The worn slot: the game opens the worn piece's popup (Upgrade, Manage) next to the picker. The popup's targets are taken from the check that saw it.
            IReadOnlyList<UiTarget>? popupTargets = null;
            UiState? popupState = null;
            await Click(a, "gear-slot", null, slot, (s2, t) =>
            {
                if (WornRemove(t) is null) return false;
                (popupState, popupTargets) = (s2, t.ToList());
                return true;
            }, $"the worn {UiTargets.DisplayName(slot)}'s popup opens", ct, read: r);
            if (popupState is null || popupTargets is null || WornRemove(popupTargets) is null) throw new StopException($"{what}: the worn piece's Manage is not there.");
            // Manage (RemoveButton_h) only opens the manage-gear dialog: pressed in a dry run too. The dialog's Remove (Unequip_h) is
            // what takes the piece off; its Sell (Sell_h) is never a target.
            _once = "popup-remove";
            UiState? dialogState = null;
            IReadOnlyList<UiTarget>? dialogTargets = null;
            await Click(a, "popup-remove", null, null, (s2, t) =>
            {
                if (s2.Top?.Name != ManageGearView || UiTargets.Resolve(t, "manage-remove").Target is null) return false;
                (dialogState, dialogTargets) = (s2, t.ToList());
                return true;
            }, "the manage-gear dialog opens", ct,
                before: s1 => s1.ChampionScreen?.Champion == championId ? null : $"The screen changed to champion #{s1.ChampionScreen?.Champion}.", read: (popupState, popupTargets));
            var (unequipButton, why) = UiTargets.Resolve(dialogTargets ?? [], "manage-remove");
            if (dialogState is null || unequipButton is null || unequipButton.View != ManageGearView) throw new StopException($"{what}: the manage-gear dialog's Remove is not there ({why}).");
            if (!real)
            {
                var png = Shot(a, $"unequip: WOULD CLICK Remove ({what} off {c.Name}) at {unequipButton.Rect} (dry run: NOT pressed)", unequipButton.Rect!.Value);
                Clicks.Add((0, $"manage gear: Remove {what} (not pressed)", unequipButton.Rect!.Value, false, png ?? "-"));
                await Click(a, "manage-close", null, null, (s2, _) => s2.Top?.Name != ManageGearView, "the manage-gear dialog closes", ct, view: ManageGearView);
                log($"unequip: {what}: Remove shown, not pressed");
                done.Add((slot, artifactId));
                continue;
            }
            _once = "manage-remove";
            await Click(a, "manage-remove", null, null, (s2, _) => s2.Top?.Name != ManageGearView, "the manage-gear dialog closes", ct, view: ManageGearView,
                read: (dialogState, dialogTargets!.ToList()));
            // Bot round 9: the screen ready (UI block down, two reads alike) instead of a full second of stillness; a popup that comes up late is seen by the next click's own check.
            var after = await Ready(ct, floorMs: 250);
            if (Screen.Covering(after) is { } popup) throw new StopException($"After Remove ({what}): unexpected popup {popup}.");

            // Bot round 10: the champion screen's slots (the game's own data, no account read): this slot empty, the others as they were. Not updated yet: looked at again for
            // up to 4 s; anything else changed: stop at once; the slots unreadable or still old after 4 s: the account decides, as before.
            if (cur is not null)
            {
                var changes = new Dictionary<string, int> { [slot] = 0 };
                var until = DateTime.Now + SlotWait;
                SlotCheck verdict;
                while (true)
                {
                    var st = await ReadState(ct);
                    if (Screen.Covering(st) is { } p2) throw new StopException($"After Remove ({what}): unexpected popup {p2}.");
                    verdict = GearScreenCheck.Compare(st.ChampionScreen, championId, cur, changes);
                    if (verdict == SlotCheck.Mismatch)
                        throw new StopException($"After Remove ({what}) the champion screen shows {SlotsText(st.ChampionScreen?.Slots)} on #{st.ChampionScreen?.Champion}; expected {SlotsText(Apply(cur, changes))} on #{championId}.");
                    if (verdict != SlotCheck.Pending || DateTime.Now > until) break;
                    await Task.Delay(100, ct);
                }
                if (verdict == SlotCheck.Match)
                {
                    cur[slot] = 0;
                    screenChecked++;
                    done.Add((slot, artifactId));
                    log($"unequip: {what} taken off {c.Name}: the champion screen's slot is empty and the others are as they were");
                    continue;
                }
                log($"unequip: {what}: the champion screen's slots do not settle ({verdict}); asking the account");
                cur = null; // from here the account judges every piece
            }

            // The account: this piece in the inventory, the champion's other pieces where they were.
            await CheckAccountAfterRemove(championId, c.Name, what, artifactId, worn, done, ct);
            done.Add((slot, artifactId));
            log($"unequip: {what} taken off {c.Name}: the account shows it in the inventory");
        }
        await ClosePiecePanels(a, ct);
        // Bot round 10: the one account read for this champion (pieces judged on the screen): every piece taken off is in the inventory, the champion wears nothing of the plan.
        if (real && screenChecked > 0)
        {
            var fresh = await game.Account.ReadAsync(ct);
            foreach (var (slot, artifactId) in done)
            {
                var piece = fresh.Artifacts.FirstOrDefault(x => x.Id == artifactId) ?? throw new StopException($"{UiTargets.DisplayName(slot)} #{artifactId} is no longer on the account (sold?). Stopped.");
                if (piece.OwnerHeroId is { } owner && owner != 0) throw new StopException($"At the end, {UiTargets.DisplayName(slot)} #{artifactId} is still worn by #{owner}.");
            }
            var left = fresh.Champions.First(x => x.Id == championId).Artifacts;
            if (left.Count > 0) throw new StopException($"At the end {c.Name} still wears {string.Join(", ", left.Select(kv => $"{kv.Key} #{kv.Value}"))}.");
            log($"unequip: {c.Name}: {done.Count} piece(s) off, checked on the screen after each and in the account once at the end");
        }
        return done;
    }

    /// <summary>How long the champion screen's slots may take to show a piece taken off (bot round 10).</summary>
    private static readonly TimeSpan SlotWait = TimeSpan.FromSeconds(4);

    private static Dictionary<string, int> Apply(IReadOnlyDictionary<string, int> slots, IReadOnlyDictionary<string, int> changes)
    {
        var copy = new Dictionary<string, int>(slots);
        foreach (var (k, v) in changes) copy[k] = v;
        return copy;
    }

    private static string SlotsText(IReadOnlyDictionary<string, int>? slots) =>
        slots is null ? "no slots" : string.Join(", ", slots.OrderBy(kv => kv.Key, StringComparer.Ordinal).Where(kv => kv.Value != 0).Select(kv => $"{kv.Key} #{kv.Value}").DefaultIfEmpty("all empty"));

    /// <summary>The account after one Remove (the slow check; used when the champion screen's slots cannot judge): the piece is in the inventory, the champion's other pieces are where they were.</summary>
    private async Task CheckAccountAfterRemove(int championId, string? name, string what, int artifactId, List<(string Slot, int ArtifactId)> worn, List<(string, int)> done, CancellationToken ct)
    {
        var fresh = await game.Account.ReadAsync(ct);
        var piece = fresh.Artifacts.FirstOrDefault(x => x.Id == artifactId) ?? throw new StopException($"{what} is no longer on the account (sold?). Stopped.");
        if (piece.OwnerHeroId is { } owner && owner != 0) throw new StopException($"After Remove, {what} is still worn by #{owner}.");
        var now = fresh.Champions.First(x => x.Id == championId).Artifacts;
        var expected = worn.Where(w => w.ArtifactId != artifactId && !done.Any(d => d.Item2 == w.ArtifactId)).ToDictionary(w => w.Slot, w => w.ArtifactId);
        if (now.Count != expected.Count || now.Any(kv => !expected.TryGetValue(kv.Key, out var id) || id != kv.Value))
            throw new StopException($"After Remove ({what}) {name} wears {string.Join(", ", now.Select(kv => $"{kv.Key} #{kv.Value}"))}; expected {string.Join(", ", expected.Select(kv => $"{kv.Key} #{kv.Value}"))}.");
    }

    /// <summary>The worn piece's popup Manage, when exactly one is clickable (in EquipedItemWindow); null otherwise.</summary>
    private static UiTarget? WornRemove(IReadOnlyList<UiTarget> t)
    {
        var found = t.Where(x => x.Kind == "popup-remove" && x.NotClickable is null).ToList();
        return found.Count == 1 && found[0].Path.Contains("/EquipedItemWindow/", StringComparison.Ordinal) ? found[0] : null;
    }

    /// <summary>The champion screen showing champion #id: home and Champions when another screen is open, then its tile.</summary>
    private async Task ShowChampion(UiAction a, int id, string name, CancellationToken ct)
    {
        var s = await Settled(ct);
        if (!(s.ChampionScreenOpen && s.Top?.Name == UiState.ChampionScreenView))
        {
            await GoHome(a, ct);
            await OpenChampions(a, ct);
            s = await ReadState(ct);
        }
        if (s.ChampionScreen?.Champion == id) return;
        await ClosePiecePanels(a, ct);
        await Scrolled(a, "champion-tile", id, "scroll-champions", ct);
        await Click(a, "champion-tile", id, null, (s2, _) => s2.ChampionScreen?.Champion == id, $"{name} is shown", ct);
    }
}
