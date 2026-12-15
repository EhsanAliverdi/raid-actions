using System.Text.RegularExpressions;
using RaidActions.Execution;
using RaidActions.Game.Dry;
using RaidActions.Game.Memory;
using RaidActions.Game.Window;
using RaidActions.Plans;

namespace RaidActions.App.Input;

/// <summary>
/// The dry run that navigates by itself: it opens screens, picks the champion, the gear tab and slot, scrolls lists, selects the
/// piece and closes popups, all with clicks from memory targets, and shows the Equip click it would make as an overlay without
/// pressing it. Every click is on the allow-list, resolved fresh from memory with an id check right before it, sent only to Raid's
/// window, and followed by a read that must show the expected change; anything unexpected stops the run. No click during a battle.
/// </summary>
/// <param name="equipSteps">Steps whose Equip may be clicked (a real run, after the go-ahead): each step's Equip once, then locked
/// again. Empty: Equip is never clicked (dry run).</param>
/// <param name="sell">The sell command's driver: its sell-mode clicks are allowed too (<see cref="SellOnlyClicks"/>); swap runs never have them.</param>
/// <param name="upgrade">The upgrade command's driver: the popup's Upgrade and the upgrade screen's one-level Upgrade are allowed too
/// (<see cref="UpgradeOnlyClicks"/>); swap and sell runs never have them.</param>
public sealed partial class NavigatingDriver(LiveGame game, UnityUi ui, Plan? plan, string folder, WindowPolicy policy, Action<string> log,
    IReadOnlySet<int>? equipSteps = null, bool sell = false, bool upgrade = false, bool vault = false, bool unequip = false, bool deposit = false) : IGameDriver, IStepPicker, IScreenVerifiedDriver
{
    /// <summary>Bot round 10: the steps whose Equip (and confirmation) the champion screen's gear slots showed done; the runner reads the account once per champion.</summary>
    private readonly HashSet<int> _screenVerified = [];

    public bool ScreenVerified(int step) => _screenVerified.Contains(step);

    /// <summary>The kinds this driver may click: <see cref="AllowedClicks"/>, plus the sell-mode clicks for the sell command.</summary>
    private bool IsAllowed(string kind) => AllowedClicks.Contains(kind) || sell && SellOnlyClicks.Contains(kind) || upgrade && UpgradeOnlyClicks.Contains(kind)
        || vault && VaultOnlyClicks.Contains(kind) || deposit && DepositOnlyClicks.Contains(kind);

    private readonly HashSet<int> _equipUnlocked = equipSteps is null ? [] : [.. equipSteps];
    private int _equipUsed;
    /// <summary>The read in which <see cref="Scrolled"/> found its target without scrolling (when, what, the read).</summary>
    private (DateTime Time, string Kind, int? Id, UiState State, IReadOnlyList<UiTarget> Targets)? _found;

    /// <summary>The only kinds this driver may click. Equip, Remove, Sell, PowerUp, Auto-Equip and everything else are refused.</summary>
    public static readonly IReadOnlySet<string> AllowedClicks = new HashSet<string>
    {
        "open-champions", "screen-close", "champion-tile", "gear-tab", "gear-slot", "inventory-item", "battle-resume", "battle-auto",
        "picker-close", "popup-close-selected", "popup-close-worn", "manage-close", "dialog-close", "swap-cancel", "back",
        // The game's equip warning (ascension/faction/grade, 2026-11-21): only its close/cancel, never a confirm; the piece is skipped.
        "equip-warning-close",
        // The picker's filter (2026-11-09): its button, Free and Equipped (pieces other champions wear are listed only with Equipped on), the kinds.
        "picker-filter", "picker-filter-free", "picker-filter-equipped", "picker-filter-kind",
    };

    /// <summary>Taps of the champion screen's gear flow that may be sent again when the screen shows no sign of them (see <see cref="Click"/>).</summary>
    private static readonly IReadOnlySet<string> RepeatKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "inventory-item", "picker-filter-kind", "picker-filter", "picker-filter-free", "picker-filter-equipped", "gear-slot", "gear-tab", "champion-tile",
        "popup-upgrade", "popup-upgrade-worn", "open-champions", "vaults-open", "sell-mode",
        // The gear popup's Manage and the removal dialog's Remove (2026-11-25 live: a tap sent while the dialog slid in was lost; sent again only while the dialog is still on top).
        "popup-remove", "manage-remove",
        // Team screens (2026-11-25 09:42, Cursed City: one tap on a slot was lost and stopped the level; the check of the slot makes a repeat safe).
        "team-slot", "team-list",
    };

    /// <summary>The ways back go home may take, innermost first: in the top view, the first of these kinds found is clicked.</summary>
    public static readonly IReadOnlyList<string> BackKinds =
        ["equip-warning-close", "swap-cancel", "popup-close-selected", "popup-close-worn", "picker-close", "manage-close", "dialog-close", "back", "screen-close"];

    /// <summary>The one click outside the allow-list that the next <see cref="Click"/> may make (swap-continue, inside a step's Equip).</summary>
    private string? _once;

    private static readonly TimeSpan BattleWait = TimeSpan.FromMinutes(30);
    private readonly Random _random = new();
    private int _shot;

    public string Name => _equipUnlocked.Count == 0 ? "navigate (dry run: Equip never pressed)" : $"navigate (Equip unlocked once for step {string.Join(", ", _equipUnlocked)})";
    public bool SendsInput => true;

    /// <summary>Steps whose Equip is still unlocked (each is locked again the moment its one click is sent).</summary>
    public IReadOnlyCollection<int> EquipStillUnlocked => _equipUnlocked;

    /// <summary>Every click sent, and every click only shown (Equip): step, what, rectangle, sent or not, overlay.</summary>
    public List<(int Step, string What, ClientRect Rect, bool Sent, string Overlay)> Clicks { get; } = [];

    /// <summary>Bot round 26: the gear piece being placed (one per plan step); its phases are logged after Equip.</summary>
    private PieceTimer? _timer;

    /// <summary>The wheel's distance per notch in the picker, learned from the list itself (starts at the value every log shows).</summary>
    private float _pickerPerNotch = PickerScroll.DefaultPerNotch;

    public async Task<DriverResult> PerformAsync(UiAction a, CancellationToken ct)
    {
        var timed = a.Step > 0 && a.Kind is ActionKind.OpenChampion or ActionKind.OpenSlot or ActionKind.FindPiece or ActionKind.SelectPiece or ActionKind.VerifySelection or ActionKind.Equip;
        if (timed && _timer?.Step != a.Step)
        {
            var st = plan?.Steps.SingleOrDefault(x => x.Number == a.Step);
            _timer = new PieceTimer(a.Step) { ArtifactId = st?.ArtifactId, Slot = st?.Slot };
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (a.Kind is ActionKind.OpenChampion or ActionKind.OpenSlot) await GearGate.CheckpointAsync(string.IsNullOrEmpty(a.Text) ? $"step {a.Step}" : a.Text, ct);
            var res = await Do(a, ct);
            if (a.Kind == ActionKind.Equip) GearGate.PieceDone();
            return res;
        }
        catch (StopException e) { return DriverResult.Failure(e.Message); }
        finally
        {
            if (timed && _timer is { } t && t.Step == a.Step)
            {
                var phase = a.Kind switch
                {
                    ActionKind.OpenChampion => "champion", ActionKind.OpenSlot => "slot", ActionKind.FindPiece => "find",
                    ActionKind.Equip => "equip", _ => "select",
                };
                // The filter's own time is taken out of the find step that holds it.
                t.Add(phase, Math.Max(0, clock.ElapsedMilliseconds - (phase == "find" ? t.Ms("filter") : 0)));
                if (a.Kind == ActionKind.Equip) { log(t.Summary()); _timer = null; }
            }
        }
    }

    private async Task<DriverResult> Do(UiAction a, CancellationToken ct)
    {
        var step = a.Step > 0 ? plan!.Steps.Single(s => s.Number == a.Step) : null;
        if (step is not null && a.Kind is ActionKind.OpenChampion or ActionKind.OpenSlot or ActionKind.FindPiece or ActionKind.SelectPiece or ActionKind.VerifySelection)
        {
            var s = await ReadState(ct);
            if (SwapOpenFor(s, step))
                return DriverResult.Success($"the swap confirmation for #{step.ArtifactId} onto {step.ToName} is already open: no click (Equip handles it)");
        }
        switch (a.Kind)
        {
            case ActionKind.CheckGameIdle:
                // A battle that is over but still shows its result screen is left by its way back (2026-11-11: a gear run started from Auto Play
                // waited 30 minutes on a result screen nobody would close, then failed).
                await NoBattle(ct, resultScreenOk: true);
                if ((await ReadState(ct)).InBattle)
                {
                    var left = await GoHome(a, ct);
                    log($"the battle's result screen was open: back to the village ({string.Join(" → ", left)})");
                }
                FitWindow();
                return DriverResult.Success("no battle, window usable for clicks");
            case ActionKind.FocusGame:
                return DriverResult.Success("the game is brought to the front only when a click needs it");
            case ActionKind.OpenChampion:
            {
                // Already on this champion (the next piece of the same champion): one read, no wait, no click.
                var s0 = await ReadState(ct);
                if (s0.ChampionScreenOpen && s0.Top?.Name == UiState.ChampionScreenView && s0.ChampionScreen?.Champion == a.ChampionId && Screen.Covering(s0) is null)
                    return DriverResult.Success($"{step!.ToName} (#{a.ChampionId}) is already shown: no click");
                // From whatever screen is open (popups, other screens): back to the village with back/close only, then Champions.
                // The champion screen already on top (another champion of the run): no wait for popups to queue up.
                var s = s0.ChampionScreenOpen && s0.Top?.Name == UiState.ChampionScreenView ? s0 : await Settled(ct);
                if (!(s.ChampionScreenOpen && s.Top?.Name == UiState.ChampionScreenView))
                {
                    await GoHome(a, ct);
                    await OpenChampions(a, ct);
                    (s, _) = await Read(ct);
                }
                if (s.ChampionScreen?.Champion == a.ChampionId) return DriverResult.Success($"{step!.ToName} (#{a.ChampionId}) is already shown: no click");
                // After a real Equip the worn piece's popup (and the picker) stay open over the champion list: close them first,
                // or the click lands on the popup instead of the champion's tile.
                await ClosePiecePanels(a, ct);
                await Scrolled(a, "champion-tile", a.ChampionId, "scroll-champions", ct);
                await Click(a, "champion-tile", a.ChampionId, null, (s2, _) => s2.ChampionScreen?.Champion == a.ChampionId, $"{step!.ToName} is shown", ct);
                return DriverResult.Success($"{step.ToName} (#{a.ChampionId}) shown");
            }
            case ActionKind.OpenSlot:
            {
                var s = await ReadState(ct);
                if (s.ChampionScreen?.Champion != a.ChampionId) throw new StopException($"Expected champion #{a.ChampionId}, the screen shows #{s.ChampionScreen?.Champion}.");
                if (s.ChampionScreen.InventoryArtifactId is not null)
                    await CloseSelectedPopup(a, ct);
                // The worn piece's popup (left by a real Equip) is closed before anything else, also when no slot click follows.
                var r0 = await ClosePiecePanels(a, ct, picker: false) ?? await Read(ct);
                s = r0.State;
                // The picker lists every piece of its tab (all six gear slots, grouped by set), whichever slot opened it: when it is open
                // and holds the step's piece, no slot click (Equip puts a piece in its own slot; selection and owner are checked after).
                if (r0.Targets.Any(x => x.Kind == "inventory-item" && x.Active) && r0.Targets.Any(x => x.Kind == "inventory-item" && x.Id == a.ArtifactId))
                    return DriverResult.Success($"the picker is open and lists #{a.ArtifactId}: no slot click");
                // Bot round 39: the filter was set with every kind for this champion and the game's own list holds the piece (it is off screen: the list is virtualized).
                if (_allKindsChampion == a.ChampionId && a.ArtifactId is { } wanted && r0.Targets.Any(x => x.Kind == "inventory-item" && x.Active)
                    && game.ReadPickerOrder() is { } listed && listed.Groups.Any(g => !g.Folded && g.Ids.Contains(wanted)))
                    return DriverResult.Success($"the picker is open with every kind and its list holds #{a.ArtifactId}: no slot click");
                if (s.ChampionScreen?.DetailsTab != 0)
                {
                    await Click(a, "gear-tab", 1, null, (s2, _) => s2.ChampionScreen?.DetailsTab == 0, "the gear tab is on", ct, read: r0);
                    r0 = await Read(ct);
                }
                // The picker open: pieces listed, or its Filter button shown (a filter with Storage and Equipped both off lists nothing; the
                // filter step that follows ticks them, 2026-11-09).
                await Click(a, "gear-slot", null, a.Slot, (_, t) => t.Any(x => x.Kind == "inventory-item" && x.Active) || t.Any(x => x.Kind == "picker-filter" && x.Active),
                    "the picker opens", ct, read: r0);
                return DriverResult.Success($"{UiTargets.DisplayName(a.Slot!)} slot open");
            }
            case ActionKind.FindPiece:
            {
                await PickerFilter(a, ct);
                // Bot round 39: the list's order from the game's own data (after the filter, which changes the list); null: blind search as before.
                var order = a.ArtifactId is null ? null : game.ReadPickerOrder();
                if (order is null && a.ArtifactId is not null)
                    log($"step {a.Step}: picker list order not read ({RaidActions.Game.Memory.UiStateReader.PickerWhy ?? "no reason"}): scrolling without it");
                if (order is not null && a.ArtifactId is { } want)
                    log($"step {a.Step}: picker list order read: {order.Groups.Count} set group(s), {order.Count} piece(s), #{want} {(order.Groups.Any(g => g.Ids.Contains(want)) ? "listed" : "not in it")}");
                var t = await Scrolled(a, "inventory-item", a.ArtifactId, "scroll-picker", ct,
                    order is null || a.ArtifactId is not { } wantId ? null : (tg, cy) => PickerLayout.GapToTarget(order, wantId,
                        [.. tg.Where(x => x.Kind == "inventory-item" && x.Active && x.Rect is not null && x.Id is not null
                            && x.NotClickable is null or "not fully visible (outside its scroll viewport)")
                            .Select(x => new SeenPiece(x.Id!.Value, x.Rect!.Value.Center.X, x.Rect!.Value.Center.Y))], cy));
                var png = Shot(a, $"step {a.Step} FindPiece: {t.Name} in the picker at {t.Rect}", t.Rect!.Value);
                return DriverResult.Success($"{t.Name} in the picker at {t.Rect} → {png}");
            }
            case ActionKind.SelectPiece:
            {
                // FindPiece's read, when it found this piece on a still list a moment ago (no input since); else Click reads afresh.
                var found = _found is { } f && f.Kind == "inventory-item" && f.Id == a.ArtifactId && DateTime.Now - f.Time < TimeSpan.FromSeconds(1)
                    ? (f.State, f.Targets) : ((UiState, IReadOnlyList<UiTarget>)?)null;
                _found = null;
                await Click(a, "inventory-item", a.ArtifactId, null, (s, _) => s.ChampionScreen?.InventoryArtifactId == a.ArtifactId, $"artifact #{a.ArtifactId} is selected", ct, read: found);
            }
                return DriverResult.Success($"artifact #{a.ArtifactId} selected");
            case ActionKind.VerifySelection:
            {
                var s = await ReadState(ct);
                return s.ChampionScreen?.Champion == a.ChampionId && s.ChampionScreen.InventoryArtifactId == a.ArtifactId
                    ? DriverResult.Success($"memory: champion #{a.ChampionId} shown, artifact #{a.ArtifactId} selected")
                    : DriverResult.Failure($"memory: champion #{s.ChampionScreen?.Champion}, artifact #{s.ChampionScreen?.InventoryArtifactId}; expected #{a.ChampionId}, #{a.ArtifactId}.");
            }
            case ActionKind.Highlight:
            {
                var (s, targets) = await Read(ct);
                var (equip, problem) = UiTargets.Resolve(targets, "popup-equip");
                if (equip is null) throw new StopException("The popup's Equip button: " + problem);
                if (s.ChampionScreen?.InventoryArtifactId != a.ArtifactId) throw new StopException("The selection changed before the Equip highlight.");
                var png = Shot(a, $"step {a.Step}: WOULD CLICK Equip (dry run: NOT pressed) at {equip.Rect}", equip.Rect!.Value);
                Clicks.Add((a.Step, "popup: Equip (not pressed)", equip.Rect!.Value, false, png ?? "-"));
                await Click(a, "popup-close-selected", null, null, (s2, _) => s2.ChampionScreen?.InventoryArtifactId is null, "the piece's popup closes", ct);
                return DriverResult.Success($"would click Equip at {equip.Rect} (NOT pressed) → {png}; popup closed");
            }
            case ActionKind.Equip:
                return await Equip(a, step!, ct);
            case ActionKind.ConfirmRemoveFromDonor: // a real run only: actions that change gear are never in a dry run
            {
                // The game takes the piece off its champion inside Equip's own confirmation ("SWAP ARTIFACT: ... removed from Apothecary and
                // equipped on Reliquary Tender instead", 2026-11-09): nothing to click here, only the account checked.
                // Bot round 10: the Equip step already saw the piece in the champion's slot on the screen (it is on the target, so it left the donor); the account read
                // after the champion's last step covers the donor.
                if (_screenVerified.Contains(a.Step))
                    return DriverResult.Success($"#{a.ArtifactId} is on #{a.ChampionId} on the champion screen (the game took it off its old champion in Equip's confirmation); the account is read after this champion's last step");
                var fresh = await game.Account.ReadAsync(ct);
                var owner = fresh.Artifacts.FirstOrDefault(x => x.Id == a.ArtifactId)?.OwnerHeroId;
                return owner == a.ChampionId
                    ? DriverResult.Success($"#{a.ArtifactId} is off its old champion and on #{a.ChampionId} (the game took it off in Equip's confirmation)")
                    : DriverResult.Failure($"#{a.ArtifactId} is on #{owner?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "nobody"}, not #{a.ChampionId}.");
            }
            default:
                return DriverResult.Failure($"{a.Kind} is never done by the navigating driver.");
        }
    }

    /// <summary>
    /// The one Equip click a go-ahead unlocks for this step: memory must show the step's champion with the step's piece selected,
    /// the button must be the selected piece's panel's Equip, and the step's Equip must not have been used. It is locked again before
    /// the click is sent. Then live account reads until the piece is on the champion (or stop).
    /// </summary>
    private async Task<DriverResult> Equip(UiAction a, PlanStep step, CancellationToken ct)
    {
        if (!_equipUnlocked.Contains(a.Step)) return DriverResult.Failure($"Refused: Equip is not unlocked for step {a.Step}.");
        await NoBattle(ct);
        var (s, targets) = await Read(ct);
        if (SwapOpenFor(s, step))
        {
            _equipUnlocked.Remove(a.Step); // this step's Equip was clicked before; its confirmation counts as its one use
            log($"step {a.Step}: the swap confirmation is already open (Equip clicked earlier); Equip locked");
            return await ConfirmSwap(a, step, ct);
        }
        if (Screen.Covering(s) is { } cover) throw new StopException($"Unexpected popup {cover} over the champion screen.");
        if (s.ChampionScreen?.Champion != step.ToChampionId || s.ChampionScreen.InventoryArtifactId != step.ArtifactId)
            throw new StopException($"Before Equip: memory shows champion #{s.ChampionScreen?.Champion} and artifact #{s.ChampionScreen?.InventoryArtifactId}; expected #{step.ToChampionId} and #{step.ArtifactId}.");
        var (equip, problem) = UiTargets.Resolve(targets, "popup-equip");
        if (equip is null) throw new StopException("The popup's Equip button: " + problem);
        var beforeSlots = GearScreenCheck.Snapshot(s.ChampionScreen, [step.Slot]);
        if (!equip.Path.Contains("/SelectedItemWindow/", StringComparison.Ordinal))
            throw new StopException($"Refused: the Equip button is not on the selected piece's panel ({equip.Path}).");
        var (w, why) = GameWindow.Find();
        if (w is null) throw new StopException(why!);
        if (policy.Problem(w) is { } bad) throw new StopException(bad);

        var r = equip.Rect!.Value;
        var x = r.X + r.Width * (0.35f + 0.3f * (float)_random.NextDouble());
        var y = r.Y + r.Height * (0.35f + 0.3f * (float)_random.NextDouble());
        var png = Shot(a, $"step {a.Step}: CLICK Equip (#{step.ArtifactId} onto {step.ToName}) at {r}", r, always: true);
        await Task.Delay(_random.Next(150, 350), ct);
        ct.ThrowIfCancellationRequested();
        if (_equipUnlocked.Remove(a.Step)) _equipUsed++; // locked again before the click is sent, whatever happens next
        if (MouseInput.Click(w, x, y, _random) is { } notSent) throw new StopException($"Equip not clicked: {notSent}");
        Clicks.Add((a.Step, $"popup: Equip #{step.ArtifactId}", r, true, png ?? "-"));
        log($"step {a.Step}: clicked Equip for #{step.ArtifactId} at ({x:0},{y:0}); Equip locked again");

        // The click's effect: bot round 10: the champion screen's own slot (memory, no account read) when it can be read; else the account itself.
        var changes = new Dictionary<string, int> { [step.Slot] = step.ArtifactId };
        var until = DateTime.Now + TimeSpan.FromSeconds(25);
        while (DateTime.Now < until)
        {
            await Task.Delay(150, ct);
            var (after, _) = game.ReadUi();
            if (after?.Top?.Name is UiState.SwapView or UiState.UndressView) return await ConfirmSwap(a, step, ct);
            if (after is not null && Screen.Covering(after) == UiState.EquipWarningView) return await DismissEquipWarning(a, step, after, ct);
            if (after is not null && Screen.Covering(after) is { } popup) throw new StopException($"After Equip: unexpected popup {popup}.");
            if (beforeSlots is not null && after is not null)
            {
                var verdict = GearScreenCheck.Compare(after.ChampionScreen, step.ToChampionId, beforeSlots, changes);
                if (verdict == SlotCheck.Match)
                {
                    _screenVerified.Add(a.Step);
                    return DriverResult.Success($"Equip clicked; the champion screen shows #{step.ArtifactId} in {step.ToName}'s {UiTargets.DisplayName(step.Slot)} slot and the other slots as they were → {png}");
                }
                if (verdict == SlotCheck.Mismatch)
                    throw new StopException($"After Equip the champion screen shows {SlotsText(after.ChampionScreen?.Slots)} on #{after.ChampionScreen?.Champion}; expected {SlotsText(Apply(beforeSlots, changes))} on #{step.ToChampionId}.");
                if (verdict == SlotCheck.Pending) continue;
            }
            var fresh = await game.Account.ReadAsync(ct);
            var owner = fresh.Artifacts.FirstOrDefault(x => x.Id == step.ArtifactId)?.OwnerHeroId;
            if (owner == step.ToChampionId) return DriverResult.Success($"Equip clicked; the account shows #{step.ArtifactId} on {step.ToName} (#{step.ToChampionId}) → {png}");
        }
        throw new StopException($"After Equip: the account does not show #{step.ArtifactId} on {step.ToName} within 25 s.");
    }

    /// <summary>
    /// The game refused the piece for this champion (ArtifactEquipWarningOverlay: faction, grade or ascension): close the warning (never confirm
    /// anything), skip this piece and let the plan go on with the rest. The step still counts as done; it is logged.
    /// </summary>
    private async Task<DriverResult> DismissEquipWarning(UiAction a, PlanStep step, UiState seen, CancellationToken ct)
    {
        log($"step {a.Step}: the game refused #{step.ArtifactId} for {step.ToName} (ArtifactEquipWarningOverlay); closing the warning and skipping this piece");
        await Click(a, "equip-warning-close", null, null, (s2, _) => s2.Top?.Name != UiState.EquipWarningView, "the equip warning closes", ct);
        return DriverResult.SkippedStep($"SKIPPED: the game refused #{step.ArtifactId} on {step.ToName} (ArtifactEquipWarningOverlay); warning closed, not equipped");
    }

    public static bool AtVillage(UiState s) => s.Top?.Name is "Village" or "VillageHUD";

    /// <summary>
    /// Back to the village from whatever screen is open, with back/close elements only: the top view first, one click at a time, each
    /// read again after. A running battle is waited out (no input); its result screen is then left by its way back. Stops when the
    /// top view has no back/close element memory can identify, when one is ambiguous, or when a click does not change the screen.
    /// Returns the screens it left, in order.
    /// </summary>
    public async Task<List<string>> GoHome(UiAction a, CancellationToken ct, string? stopAt = null, IReadOnlySet<string>? stopViews = null)
    {
        var left = new List<string>();
        string? lastPath = null;
        var repeats = 0;
        for (var hop = 0; hop < 12; hop++)
        {
            await NoBattle(ct, resultScreenOk: true);
            var s = await Settled(ct, afterOwnClose: hop > 0);
            if (AtVillage(s)) return left;
            if (stopAt is not null && s.Top?.Name == stopAt) return left;
            // Bot round 34 (screen graph): any of the target's screens on top ends the way back (the arena map over a closed Tag Team dialog, a mode's map).
            if (stopViews is not null && s.Top?.Name is { } topName && stopViews.Contains(topName) && !AtVillage(s)) return left;
            var top = s.Top?.Name ?? throw new StopException("No view is on top.");
            var fresh = await Read(ct);
            var targets = fresh.Targets;
            var mine = targets.Where(t => t.View == top).ToList();
            // A message box right after an offer was closed ("leave the offer?", seen 2026-10-30: its X brings the offer back, a loop):
            // the button that confirms leaving, never one that names buying, a price or a number.
            if (top == UiState.MessageBoxView && left.LastOrDefault()?.Contains("Offer", StringComparison.Ordinal) == true)
            {
                log($"go home: message box after an offer: \"{s.MessageBox?.Title}\": \"{s.MessageBox?.Message}\"; buttons {string.Join(", ", mine.Where(t => t.Kind == "message-button").Select(t => $"\"{t.Note}\""))}");
                var leave = mine.Where(t => t.Kind == "message-button" && t.NotClickable is null && t.Note is { } text
                    && Regex.IsMatch(text, @"close|leave|yes|ok|exit|skip|later|no,? thanks|decline|cancel|confirm", RegexOptions.IgnoreCase)
                    && !Regex.IsMatch(text, @"buy|purchase|get|claim|pay|\d|gem|back to|return", RegexOptions.IgnoreCase)).ToList();
                if (leave.Count == 1)
                {
                    _once = "message-button";
                    await Click(a, "message-button", leave[0].Id, null, (s2, _) => s2.Top?.Name != UiState.MessageBoxView, "the message box closes", ct, view: top, read: fresh);
                    left.Add($"{top} via \"{leave[0].Note}\"");
                    continue;
                }
            }
            // The game's server-error box (no close; Continue and Support): its Continue, once per box.
            if (top == UiState.MessageBoxView && RaidActions.Autoplay.MessageBoxTable.ServerIssue(s.MessageBox?.Title, s.MessageBox?.Message)
                && mine.Where(t => t.Kind == "message-button" && t.NotClickable is null && string.Equals(t.Note?.Trim(), "Continue", StringComparison.OrdinalIgnoreCase)).ToList() is [var cont]
                && left.Count(x => x == "MessageBox via \"Continue\"") < 3)
            {
                log($"go home: the game's server-error box \"{s.MessageBox?.Title}\": \"{s.MessageBox?.Message}\": Continue");
                _once = "message-button";
                await Click(a, "message-button", cont.Id, null, (s2, _) => s2.Top?.Name != UiState.MessageBoxView, "the message box closes", ct, view: top, read: fresh);
                left.Add("MessageBox via \"Continue\"");
                continue;
            }
            var kind = BackKinds.FirstOrDefault(k => mine.Any(t => t.Kind == k && t.NotClickable is null && !t.Forbidden));
            // The gem bank (BankOverlay): too big to read, a posted Esc ignored (2026-11-26 18:06): one real Esc, nothing on it pressed.
            if (kind is null && top == "BankOverlay" && !left.Contains("BankOverlay via Esc"))
            {
                if (GameWindow.Find().Window is { } bw) MouseInput.SendRealEscape(bw);
                await Task.Delay(1200, ct);
                left.Add("BankOverlay via Esc");
                continue;
            }
            // A screen with nothing read on it (15 Dec 11:31, BlackLord: HeroesInfoOverlay after a gear slot tap, "its targets: none"; three areas failed on it
            // and the turn stopped): one real Esc, the game's own back, before giving up.
            if (kind is null && !mine.Any(t => t.NotClickable is null) && !left.Contains($"{top} via Esc"))
            {
                log($"go home: {top} shows nothing to press: one Esc");
                if (GameWindow.Find().Window is { } ew) MouseInput.SendRealEscape(ew);
                await Task.Delay(1500, ct);
                left.Add($"{top} via Esc");
                continue;
            }
            if (kind is null)
            {
                var seen = mine.Where(t => t.NotClickable is null).Select(t => t.Name).Distinct().Take(12);
                throw new StopException($"{top}: no back/close element identified in memory; nothing pressed (its targets: {string.Join(", ", seen.DefaultIfEmpty("none"))}).");
            }
            var (target, problem) = UiTargets.Resolve(mine, kind);
            if (target is null) throw new StopException($"{top}: {problem} Nothing pressed.");
            // An offers overlay showing several offers (DoubleOffersOverlay, 2026-11-13): each close shows the next one, so its close twice more. Any offer overlay
            // (10 Dec 07:38, AggressiveOfferOverlay: the first close was read 1 s after the click, still there; the second, 3 s later, closed it).
            // Any overlay likewise (11 Dec 04:43 and 05:14, CompensationInfoOverlay after the maintenance: the first close did not take, the second closed it;
            // the area counted an error each time).
            if (target.Path == lastPath && (!top.EndsWith("Overlay", StringComparison.Ordinal) || ++repeats > 2))
                throw new StopException($"{top}: {target.Name} was clicked and is still there; stopped.");
            if (target.Path != lastPath) repeats = 0;
            lastPath = target.Path;
            var where = top == UiState.ChampionScreenView && s.ChampionScreen?.Champion is { } c ? $"{top} (champion #{c})" : top;
            try
            {
                await Click(a, kind, null, null, (s2, t2) => s2.Top?.Name != top || !t2.Any(t => t.Path == target.Path && t.NotClickable is null),
                    $"{target.Name} takes the screen back", ct, view: top, read: fresh);
            }
            catch (StopException e) when (e.Message.Contains("outside the client area", StringComparison.Ordinal))
            {
                // Its close is off the window (the summoned champion's card, 2026-11-12): the game's back key (Esc), then checked.
                if (Game.Window.GameWindow.Find().Window is not { } w || MouseInput.SendEscape(w) is not null) throw;
                log($"{top}: its close is off the window: Esc sent");
                await Task.Delay(1200, ct);
                var (after, _) = await Read(ct);
                if (after.Top?.Name == top) throw;
                left.Add($"{where} via Esc");
                lastPath = null;
                continue;
            }
            left.Add($"{where} via {target.Name}");
        }
        throw new StopException($"Not at the village after 12 back/close clicks ({string.Join(" → ", left)}).");
    }

    /// <summary>Whether the selected piece's popup has a close button that may be clicked now.</summary>
    public static bool SelectedPopupCloseReady(IReadOnlyList<UiTarget> targets) =>
        targets.Any(x => x.Kind == "popup-close-selected" && x.NotClickable is null);

    /// <summary>
    /// Closes the selected piece's popup when it is open. The state can still name a selected piece while the popup is already closing (the step after an Equip,
    /// 2026-12-05 04:39 BlackLord: "popup-close-selected: not active" ended the gear run at step 7 OpenSlot): its close button is then absent or inactive, so
    /// one more read after a short wait, and a popup still not open is nothing to close (no click, no error).
    /// </summary>
    private async Task CloseSelectedPopup(UiAction a, CancellationToken ct)
    {
        var (s, t) = await Read(ct);
        if (!SelectedPopupCloseReady(t))
        {
            await Task.Delay(700, ct);
            (s, t) = await Read(ct);
            if (!SelectedPopupCloseReady(t))
            {
                log($"step {a.Step}: the piece's popup is not open (its close button is absent or not active): nothing to close");
                return;
            }
        }
        await Click(a, "popup-close-selected", null, null, (s2, _) => s2.ChampionScreen?.InventoryArtifactId is null, "the piece's popup closes", ct, read: (s, t));
    }

    /// <summary>
    /// Closes what a previous step left open on the champion screen: the selected piece's popup, the worn piece's popup (the game
    /// opens it after a real Equip) and, with <paramref name="picker"/>, the picker. Close buttons only; nothing open: no click, and
    /// the read it made is returned (still fresh: no input since); null after a click.
    /// </summary>
    private async Task<(UiState State, IReadOnlyList<UiTarget> Targets)?> ClosePiecePanels(UiAction a, CancellationToken ct, bool picker = true)
    {
        string[] kinds = picker ? ["popup-close-selected", "popup-close-worn", "picker-close"] : ["popup-close-selected", "popup-close-worn"];
        var (s, t) = await Read(ct);
        var (stale, clicked) = (false, false);
        foreach (var kind in kinds)
        {
            if (stale)
            {
                (s, t) = await Read(ct);
                stale = false;
            }
            var open = t.FirstOrDefault(x => x.Kind == kind && x.NotClickable is null);
            if (open is null) continue;
            await Click(a, kind, null, null, (_, t2) => !t2.Any(x => x.Kind == kind && x.NotClickable is null), $"{open.Name} closes", ct, read: (s, t));
            (stale, clicked) = (true, true);
            log($"step {a.Step}: closed {open.Name} before going on");
        }
        return clicked ? null : (s, t);
    }

    /// <summary>From the village: Champions, until the champion screen is open.</summary>
    /// <summary>A champion on the champion screen, from wherever the game is (back and close only).</summary>
    public async Task ShowChampion(int id, CancellationToken ct)
    {
        var a = new UiAction(ActionKind.OpenChampion, 0, "autoplay: open a champion", id);
        await GoHome(a, ct);
        await OpenChampions(a, ct);
        var (s, _) = await Read(ct);
        if (s.ChampionScreen?.Champion == id) return;
        await ClosePiecePanels(a, ct);
        await Scrolled(a, "champion-tile", id, "scroll-champions", ct);
        await Click(a, "champion-tile", id, null, (s2, _) => s2.ChampionScreen?.Champion == id, $"#{id} is shown", ct);
    }

    public async Task OpenChampions(UiAction a, CancellationToken ct)
    {
        var s = await Settled(ct);
        if (!AtVillage(s)) throw new StopException($"Expected the village; the screen shows {s.Top?.Name}.");
        await Click(a, "open-champions", null, null, (s2, _) => s2.ChampionScreenOpen && s2.Top?.Name == UiState.ChampionScreenView, "the champion screen opens", ct);
    }

    /// <summary>What go home would click now (read only).</summary>
    public async Task<string> WouldGoHome(CancellationToken ct)
    {
        var s = await Settled(ct);
        if (s.BattleRunning) return "a battle is running: go home waits for it to end";
        if (AtVillage(s)) return "at the village: nothing to close";
        var top = s.Top?.Name ?? "none";
        var (_, targets) = await Read(ct);
        var mine = targets.Where(t => t.View == top).ToList();
        var kind = BackKinds.FirstOrDefault(k => mine.Any(t => t.Kind == k && t.NotClickable is null && !t.Forbidden));
        if (kind is null) return $"{top}: no back/close element identified (targets: {string.Join(", ", mine.Select(t => $"{t.Name} [{t.NotClickable ?? "ok"}]").Distinct().Take(16).DefaultIfEmpty("none"))})";
        var (target, problem) = UiTargets.Resolve(mine, kind);
        return target is null ? $"{top}: {problem}" : $"{top}: would click {target.Name} at {target.Rect} ({target.Path})";
    }

    /// <summary>The piece the plan has <paramref name="step"/>'s champion wearing in its slot just before the step (null: empty).</summary>
    public static int? PlannedWorn(Plan plan, PlanStep step)
    {
        var state = new GearState(plan.Pieces.Select(p => (p.ArtifactId, p.Slot, p.Owner)));
        foreach (var earlier in plan.Steps.Where(x => x.Number < step.Number).OrderBy(x => x.Number)) state.Apply(earlier);
        var worn = state.WornIn(step.ToChampionId, step.Slot);
        return worn == step.ArtifactId ? null : worn;
    }

    private static bool SwapOpenFor(UiState s, PlanStep step) =>
        (s.Top?.Name == UiState.UndressView && step.FromChampionId is not null && s.ChampionScreen?.Champion == step.ToChampionId
            && s.ChampionScreen.InventoryArtifactId == step.ArtifactId) ||
        s.Top?.Name == UiState.SwapView && s.ChampionScreen?.Champion == step.ToChampionId
        && (s.Swap?.ArtifactToEquipId == step.ArtifactId || (step.FromChampionId is not null && s.Swap?.EquippedArtifactId == step.ArtifactId));

    /// <summary>
    /// Whether the swap confirmation's two ids are the step's. A piece from storage: worn = the piece the champion wears now, to equip = the
    /// step's piece. A piece another champion wears (2026-11-09, "SWAP ARTIFACT: The Boots will be removed from Apothecary and will be equipped
    /// on Reliquary Tender instead. The Artifact Reliquary Tender is equipped with will be moved to your Artifact Storage"): the game holds
    /// them the other way round, worn = the step's piece, to equip = the champion's own piece (none when its slot is empty).
    /// </summary>
    public static bool SwapIdsMatch(int? equipped, int? toEquip, int artifactId, int? worn, bool fromChampion) =>
        (equipped == worn && toEquip == artifactId)
        || (fromChampion && equipped == artifactId && (toEquip == worn || (worn is null && toEquip is null or 0)));

    /// <summary>
    /// Why the swap confirmation's text may not be confirmed: unreadable, or it mentions a cost or a currency (any number counts,
    /// rich-text tags aside). Null when it may.
    /// </summary>
    public static string? SwapTextProblem(string? title, string? warning)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(warning)) return "its title or warning could not be read from memory";
        var text = Regex.Replace($"{title} {warning}", "<[^>]*>", " ");
        var cost = Regex.Match(text, @"\d|silver|gold|gem|rub(y|ies)|coin|crystal|energy|currenc|cost|price|pay|spend|fee\b|charge|purchase|buy",
            RegexOptions.IgnoreCase);
        return cost.Success ? $"its text mentions \"{cost.Value}\"" : null;
    }

    /// <summary>
    /// The confirmation the game shows when Equip replaces a worn piece, a planned part of the step's Equip: Continue only when memory
    /// shows exactly the step's champion, the planned worn piece and the step's piece, and the text names no cost or currency.
    /// Wrong ids: Cancel, then stop. A cost (or unreadable text): stop with the dialog left open, nothing pressed.
    /// </summary>
    private async Task<DriverResult> ConfirmSwap(UiAction a, PlanStep step, CancellationToken ct)
    {
        await NoBattle(ct);
        var (s, _) = await Read(ct);
        if (s.Top?.Name == UiState.UndressView) return await ConfirmUndress(a, step, s, ct);
        if (s.Top?.Name != UiState.SwapView || s.Swap is not { } d) throw new StopException($"Expected the swap confirmation; the screen shows {s.Top?.Name}.");
        var worn = PlannedWorn(plan!, step);
        var shown = $"champion #{s.ChampionScreen?.Champion}, worn #{d.EquippedArtifactId}, to equip #{d.ArtifactToEquipId}";
        log($"step {a.Step}: swap confirmation: {shown}; title \"{d.Title}\"; text \"{d.Warning}\"");
        var fromChampion = step.FromChampionId is not null;
        if ((worn is null && !fromChampion) || s.ChampionScreen?.Champion != step.ToChampionId
            || !SwapIdsMatch(d.EquippedArtifactId, d.ArtifactToEquipId, step.ArtifactId, worn, fromChampion))
        {
            await Click(a, "swap-cancel", null, null, (s2, _) => s2.Top?.Name != UiState.SwapView, "the swap confirmation closes", ct);
            throw new StopException($"The swap confirmation shows {shown}; planned: champion #{step.ToChampionId}, worn #{(worn is null ? "none" : worn)}, to equip #{step.ArtifactId}. Pressed Cancel.");
        }
        if (SwapTextProblem(d.Title, d.Warning) is { } why)
            throw new StopException($"The swap confirmation is left open, nothing pressed: {why}. Title \"{d.Title}\", text \"{d.Warning}\".");

        _once = "swap-continue";
        await Click(a, "swap-continue", null, null, (s2, _) => s2.Top?.Name != UiState.SwapView, "the swap confirmation closes", ct,
            before: s2 => s2.Swap is { } d2 && SwapIdsMatch(d2.EquippedArtifactId, d2.ArtifactToEquipId, step.ArtifactId, worn, fromChampion) && s2.ChampionScreen?.Champion == step.ToChampionId
                ? null : "the swap confirmation changed before Continue");
        log($"step {a.Step}: confirmed the swap (#{worn} off, #{step.ArtifactId} on {step.ToName})");

        var until = DateTime.Now + TimeSpan.FromSeconds(25);
        var firstLook = true;
        var beforeSlots = GearScreenCheck.Snapshot(s.ChampionScreen, [step.Slot]);
        var changes = new Dictionary<string, int> { [step.Slot] = step.ArtifactId };
        while (DateTime.Now < until)
        {
            await Task.Delay(beforeSlots is not null || firstLook ? 150 : 700, ct); // bot round 9: was 1500 ms before every account read (which takes 2 s itself)
            firstLook = false;
            var (after, _) = game.ReadUi();
            if (after is not null && Screen.Covering(after) is { } popup) throw new StopException($"After Continue: unexpected popup {popup}.");
            // Bot round 10: the champion screen's slot shows the new piece (the old one left with it: same slot); no account read per piece.
            if (beforeSlots is not null && after is not null)
            {
                var verdict = GearScreenCheck.Compare(after.ChampionScreen, step.ToChampionId, beforeSlots, changes);
                if (verdict == SlotCheck.Match)
                {
                    _screenVerified.Add(a.Step);
                    return DriverResult.Success($"Equip and its swap confirmation done; the champion screen shows #{step.ArtifactId} in {step.ToName}'s {UiTargets.DisplayName(step.Slot)} slot (#{worn} came off) and the other slots as they were");
                }
                if (verdict == SlotCheck.Mismatch)
                    throw new StopException($"After Continue the champion screen shows {SlotsText(after.ChampionScreen?.Slots)} on #{after.ChampionScreen?.Champion}; expected {SlotsText(Apply(beforeSlots, changes))} on #{step.ToChampionId}.");
                if (verdict == SlotCheck.Pending) continue;
            }
            var fresh = await game.Account.ReadAsync(ct);
            var owner = fresh.Artifacts.FirstOrDefault(x => x.Id == step.ArtifactId)?.OwnerHeroId;
            var wornOwner = fresh.Artifacts.FirstOrDefault(x => x.Id == worn)?.OwnerHeroId;
            if (owner == step.ToChampionId && wornOwner is null)
                return DriverResult.Success($"Equip and its swap confirmation done; the account shows #{step.ArtifactId} on {step.ToName} (#{step.ToChampionId}) and #{worn} in the inventory");
        }
        throw new StopException($"After Continue: the account does not show #{step.ArtifactId} on {step.ToName} and #{worn} in the inventory within 25 s.");
    }

    /// <summary>
    /// The swap confirmation when the champion's slot is empty (UndressArtifactOverlay, 2026-11-09: "SWAP ARTIFACT: The Weapon will be removed
    /// from Pelops the Victor and will be equipped on Giscard the Sigiled instead. Continue?"): only for a step whose piece another champion
    /// wears, with memory showing the step's champion and its piece selected; Continue, then the account must show the piece on the champion.
    /// Anything else: Cancel, then stop.
    /// </summary>
    private async Task<DriverResult> ConfirmUndress(UiAction a, PlanStep step, UiState s, CancellationToken ct)
    {
        var shown = $"champion #{s.ChampionScreen?.Champion}, selected #{s.ChampionScreen?.InventoryArtifactId}";
        log($"step {a.Step}: swap confirmation (empty slot): {shown}");
        if (step.FromChampionId is null || s.ChampionScreen?.Champion != step.ToChampionId || s.ChampionScreen.InventoryArtifactId != step.ArtifactId)
        {
            await Click(a, "swap-cancel", null, null, (s2, _) => s2.Top?.Name != UiState.UndressView, "the confirmation closes", ct);
            throw new StopException($"The swap confirmation (empty slot) shows {shown}; planned: champion #{step.ToChampionId}, #{step.ArtifactId} from #{step.FromChampionId}. Pressed Cancel.");
        }
        _once = "undress-continue";
        await Click(a, "undress-continue", null, null, (s2, _) => s2.Top?.Name != UiState.UndressView, "the confirmation closes", ct,
            before: s2 => s2.ChampionScreen?.Champion == step.ToChampionId && s2.ChampionScreen.InventoryArtifactId == step.ArtifactId ? null : "the selection changed before Continue");
        log($"step {a.Step}: confirmed (#{step.ArtifactId} off #{step.FromChampionId}, on {step.ToName})");
        var until = DateTime.Now + TimeSpan.FromSeconds(25);
        var firstLook2 = true;
        var beforeSlots = GearScreenCheck.Snapshot(s.ChampionScreen, [step.Slot]);
        var changes = new Dictionary<string, int> { [step.Slot] = step.ArtifactId };
        while (DateTime.Now < until)
        {
            await Task.Delay(beforeSlots is not null || firstLook2 ? 150 : 700, ct);
            firstLook2 = false;
            if (beforeSlots is not null && game.ReadUi().State is { } after2)
            {
                if (Screen.Covering(after2) is { } popup2) throw new StopException($"After Continue: unexpected popup {popup2}.");
                var verdict = GearScreenCheck.Compare(after2.ChampionScreen, step.ToChampionId, beforeSlots, changes);
                if (verdict == SlotCheck.Match)
                {
                    _screenVerified.Add(a.Step);
                    return DriverResult.Success($"Equip and its confirmation done; the champion screen shows #{step.ArtifactId} in {step.ToName}'s {UiTargets.DisplayName(step.Slot)} slot and the other slots as they were");
                }
                if (verdict == SlotCheck.Mismatch)
                    throw new StopException($"After Continue the champion screen shows {SlotsText(after2.ChampionScreen?.Slots)} on #{after2.ChampionScreen?.Champion}; expected {SlotsText(Apply(beforeSlots, changes))} on #{step.ToChampionId}.");
                if (verdict == SlotCheck.Pending) continue;
            }
            var fresh = await game.Account.ReadAsync(ct);
            if (fresh.Artifacts.FirstOrDefault(x => x.Id == step.ArtifactId)?.OwnerHeroId == step.ToChampionId)
                return DriverResult.Success($"Equip and its confirmation done; the account shows #{step.ArtifactId} on {step.ToName} (#{step.ToChampionId})");
        }
        throw new StopException($"After Continue: the account does not show #{step.ArtifactId} on {step.ToName} within 25 s.");
    }

    /// <summary>
    /// One click: allowed kind, no battle, nothing covering the champion screen, the target resolved fresh with its id, the standard
    /// window, then the click, then reads until <paramref name="expect"/> holds (or stop). <paramref name="read"/>: the caller's read,
    /// made just before with no input since (a walk of the champion screen's tree costs about 0.6 s); else a fresh one.
    /// </summary>
    private async Task Click(UiAction a, string kind, int? id, string? slot, Func<UiState, IReadOnlyList<UiTarget>, bool> expect, string expected, CancellationToken ct,
        Func<UiState, string?>? before = null, string? view = null, (UiState State, IReadOnlyList<UiTarget> Targets)? read = null)
    {
        var once = _once == kind;
        _once = null;
        if (!IsAllowed(kind) && !once) throw new StopException($"Refused: {kind} is not an allowed click.");
        // The pause menu's Resume is clicked from inside the battle wait itself: waiting for "no battle" first would find the same pause menu and click
        // Resume again, without end (2026-12-04 14:53 BlackLord: stack overflow after a Tag Arena battle stayed paused).
        if (kind is not ("battle-resume" or "battle-auto")) await NoBattle(ct, resultScreenOk: view is not null && UiState.IsBattleResultView(view));
        // The window first: rectangles are read at the size the click is sent at.
        var (w, why) = GameWindow.Find();
        if (w is null) throw new StopException(why!);
        if (policy.Problem(w) is not null)
        {
            FitWindow();
            await Task.Delay(800, ct);
            read = null; // rectangles read before the resize are wrong now
        }
        var (s, targets) = read is { } r0 ? (r0.State, r0.Targets) : await Read(ct);
        // BlockUi on (the game's BlockingView takes every tap while it is up): waited for, at most 6 s, then the screen is read again (2026-11-25: picker
        // taps lost the same way as the village's, which ended gear runs with "expected ... ticked").
        if (s.UiBlocked)
        {
            var (_, waited) = await ClickGate.WaitUnblockedAsync(s, async () => (await ReadState(ct)), ms => Task.Delay(ms, ct));
            if (waited > 3) log($"step {a.Step}: the game's UI was blocked for {waited * ClickGate.PollMs} ms before {kind}");
            (s, targets) = await Read(ct);
        }
        if (view is not null)
        {
            if (s.Top?.Name != view) throw new StopException($"Expected {view} on top; the screen shows {s.Top?.Name}.");
            targets = targets.Where(t => t.View == view).ToList();
        }
        if (Screen.Covering(s) is { } cover && kind is not ("manage-close" or "manage-remove" or "vault-gear-remove" or "dialog-close" or "equip-warning-close" or "swap-cancel" or "swap-continue" or "undress-continue" or "back" or "message-button" or "powerup-level" or "powerup-cancel" or "powerup-instant" or "powerup-dropdown" or "powerup-gradation-item" or "powerup-instant-continue")) throw new StopException($"Unexpected popup {cover} over the champion screen.");
        if (before?.Invoke(s) is { } changed) throw new StopException(changed);
        var (t, problem) = UiTargets.Resolve(targets, kind, id, slot);
        if (t is null) throw new StopException($"{kind}: {problem}");
        if (id is not null && t.Id != id) throw new StopException($"{kind}: id {t.Id}, expected {id}.");
        if (t.Forbidden || !(IsAllowed(t.Kind) || once && t.Kind == kind)) throw new StopException($"Refused: {t.Name} may not be clicked.");
        if (kind is "swap-cancel" or "swap-continue" && t.View != UiState.SwapView) throw new StopException($"Refused: {t.Path} is not on the swap confirmation.");
        if (kind == "equip-warning-close" && (t.View != UiState.EquipWarningView || s.Top?.Name != UiState.EquipWarningView)) throw new StopException($"Refused: {t.Path} is not on the equip warning on top.");
        if (kind == "message-button" && (t.View is not (UiState.MessageBoxView or "AlwaysVisibleMessageBox") || s.Top?.Name != t.View)) throw new StopException($"Refused: {t.Path} is not on the message box on top.");
        // An offer's close: only its own close element (BTN_Close1), on the popup that is on top; nothing else on an offer.
        if (kind == "dialog-close" && (t.View != s.Top?.Name || !t.Path.EndsWith("/BTN_Close1", StringComparison.Ordinal)))
            throw new StopException($"Refused: the close found ({t.Path} in {t.View}) is not the close of the popup on top ({s.Top?.Name}).");
        // A back/close click the game ignored (a popup still opening, e.g. a combo offer, or a click lost while the window came to the
        // front) is sent again, up to twice, after a longer wait each time; every other click is sent once.
        // The picker's and the gear panel's taps are sent again too (2026-11-25: a lost tap on a filter box or a piece stopped a gear run with exit 2, six
        // times in three days): after a longer wait each time, and only when the screen still does not show what the tap was for.
        var attempts = BackKinds.Contains(kind) || RepeatKinds.Contains(kind) ? 3 : 1;
        for (var attempt = 1; ; attempt++)
        {
            (w, why) = GameWindow.Find();
            if (w is null) throw new StopException(why!);
            if (policy.Problem(w) is { } bad) throw new StopException($"The window changed before the click: {bad}");
            if (t.ClientWidth is { } cw && (cw != w.Client.Width || t.ClientHeight != w.Client.Height))
                throw new StopException($"The window changed size ({t.ClientWidth}x{t.ClientHeight} → {w.Client.Width}x{w.Client.Height}) before the click.");

            var r = t.Rect!.Value;
            var x = r.X + r.Width * (0.35f + 0.3f * (float)_random.NextDouble());
            var y = r.Y + r.Height * (0.35f + 0.3f * (float)_random.NextDouble());
            var png = Shot(a, $"step {a.Step}: CLICK {t.Name} at {r}", r);
            await Task.Delay(_random.Next(30, 80), ct); // bot round 20: was 60-150 ms (the cursor move waits 40 ms more)
            ct.ThrowIfCancellationRequested();
            // A back/close the game ignored twice gets a real Esc on the last try (12 Dec 06:33, Eli1990: a champion's info overlay kept
            // its HideButton through 9 clicks and the game was restarted; the game's own Esc closes the overlay on top).
            if (attempt == attempts && attempts > 1 && BackKinds.Contains(kind))
            {
                if (MouseInput.SendRealEscape(w) is { } escNotSent) throw new StopException($"Esc not sent ({t.Name}): {escNotSent}");
                Clicks.Add((a.Step, t.Name + " (Esc)", r, true, png ?? "-"));
                log($"step {a.Step}: {t.Name} ignored {attempt - 1} clicks: a real Esc sent (attempt {attempt} of {attempts})");
            }
            else
            {
                if (MouseInput.Click(w, x, y, _random) is { } notSent) throw new StopException($"Not clicked ({t.Name}): {notSent}");
                Clicks.Add((a.Step, t.Name, r, true, png ?? "-"));
                log($"step {a.Step}: clicked {t.Name} at ({x:0},{y:0})" + (attempt > 1 ? $" (attempt {attempt} of {attempts})" : ""));
            }

            var until = DateTime.Now + TimeSpan.FromSeconds(6);
            while (DateTime.Now < until)
            {
                await Task.Delay(60, ct); // bot round 20: was 100 ms
                var s2 = await ReadState(ct);
                // The targets (a walk of the whole UI tree) only when the check looks at them.
                if (expect(s2, new LazyTargets(() => Screen.Targets(game, ui, s2)))) return;
            }
            var (sEnd, tEnd) = await Read(ct);
            var shows = $"the screen shows {sEnd.Top?.Name}, champion #{sEnd.ChampionScreen?.Champion}, artifact #{sEnd.ChampionScreen?.InventoryArtifactId}"
                + (sEnd.MessageBox is { } mb && (mb.Title ?? mb.Message) is not null ? $" (\"{mb.Title}\": \"{mb.Message}\")" : "");
            if (attempt >= attempts)
                throw new StopException($"After clicking {t.Name}{(attempts > 1 ? $" {attempts} times" : "")}, expected {expected}; {shows}." +
                    (attempts > 1 ? " The game may be stuck: run restart-game, then go-home." : ""));
            // The same element again, read afresh (it may have moved while the popup opened); anything else on top: stop.
            await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            (sEnd, tEnd) = await Read(ct);
            // Late, not lost (a toggle sent twice would undo itself): what the tap was for is checked once more before it is sent again.
            if (expect(sEnd, tEnd)) return;
            if (view is not null && sEnd.Top?.Name != view) throw new StopException($"After clicking {t.Name}: expected {view} on top; {shows}.");
            var again = UiTargets.Resolve(view is null ? tEnd : tEnd.Where(x2 => x2.View == view).ToList(), kind, id, slot);
            if (again.Target is not { } t3 || t3.Path != t.Path) throw new StopException($"After clicking {t.Name}, expected {expected}; {shows}.");
            log($"step {a.Step}: {t.Name} is still there; clicking it again (any held mouse button or key let go first)");
            MouseInput.ReleaseStuck();
            t = t3;
        }
    }

    /// <summary>Scrolls a list with the wheel until the target with <paramref name="id"/> may be clicked.</summary>
    /// <summary>The picker's kind boxes, in the game's order (the six gear slots; accessories have their own tab and no kind box here).</summary>
    private static readonly string[] FilterKinds = ["Weapon", "Helmet", "Shield", "Gloves", "Chest", "Boots"];

    /// <summary>The slot the picker's filter was last set for (its panel keeps its boxes between slots); null: not set in this run.</summary>
    private string? _filteredFor;

    /// <summary>Bot round 39: the champion whose picker filter was set with every kind ticked (the picker then lists all six slots: no slot click for the next piece).</summary>
    private int? _allKindsChampion;

    /// <summary>
    /// The picker's filter before a piece is looked for (Ehsan 2026-11-09): Storage and Equipped on (a piece another champion wears is listed only
    /// with Equipped), and only the step's kind ticked (a short list: less scrolling). The panel opens with the picker's Filter button, each box
    /// is clicked until memory shows it as wanted, and the panel closes again. Already set for this slot: nothing clicked.
    /// </summary>
    private async Task PickerFilter(UiAction a, CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { await PickerFilterCore(a, ct); }
        finally { if (_timer is { } t && t.Step == a.Step && clock.ElapsedMilliseconds > 0) t.Add("filter", clock.ElapsedMilliseconds); }
    }

    private async Task PickerFilterCore(UiAction a, CancellationToken ct)
    {
        if (a.Slot is null) return; // no "already set" shortcut: the game turns Equipped off whenever the panel or the picker closes
        // Bot round 39: with several pieces on this champion and the list order readable, every kind is ticked (set once, the list stays one long list that is
        // scrolled to by its order) instead of one kind per piece (filter 7 s a piece).
        var allKinds = PickerFilterRule.AllKinds(plan?.Steps.Count(s => s.ToChampionId == a.ChampionId) ?? 0,
            Array.IndexOf(FilterKinds, a.Slot) >= 0 && game.ReadPickerOrder() is not null);
        bool Open(IReadOnlyList<UiTarget> t) => t.Any(x => x.Kind == "picker-filter-equipped" && x.Active);
        // The piece already listed (even off screen): no filter, only scrolling (Ehsan 2026-11-09: "the bot should be smart when to use the
        // filter"; it costs a few clicks and is needed only for a piece the list does not hold, such as one another champion wears).
        // Ehsan 2026-11-09: "is the gear in storage or equipped? If equipped: click Filter, select the gear type and make sure Equipped is
        // checked. If in storage: select the gear and equip." Decided by the plan (the step's donor), not by what the list shows a moment
        // after the slot opened (2026-11-09: a copy left from the step before said "listed", then the list refreshed without it).
        if (a.FromChampionId is null)
        {
            await Ready(ct, floorMs: 250); // the list settles after the slot opened (bot round 9: the UI block down and the screen still, not a fixed 500 ms)
            var (_, first) = await Read(ct);
            if (first.Any(x => x.Kind == "inventory-item" && x.Id == a.ArtifactId && x.Active && x.NotClickable is null or "not fully visible (outside its scroll viewport)"))
            {
                log($"step {a.Step}: #{a.ArtifactId} is in storage and listed: no filter");
                return;
            }
            log($"step {a.Step}: #{a.ArtifactId} is in storage but not listed: setting the filter");
        }
        else log($"step {a.Step}: #{a.ArtifactId} is worn by champion #{a.FromChampionId}: Filter, its type and Equipped");
        // The worn piece's popup (the game opens it with the slot) greys the filter panel out: closed first, the picker stays (2026-11-09).
        await ClosePiecePanels(a, ct, picker: false);
        var (_, targets) = await Read(ct);
        // Bot round 39: set once for the champion: the panel is still open with Storage, Equipped and every kind ticked (read, not assumed) and the piece listed.
        if (allKinds && PickerFilterRule.AlreadySet(
                true,   // the boxes are the proof: with Storage and Equipped on and every kind on, the piece is in the list (off screen or not)
                targets.Any(x => x.Kind == "picker-filter-free" && x.Active && x.Note == "on"),
                targets.Any(x => x.Kind == "picker-filter-equipped" && x.Active && x.Note == "on"),
                [.. targets.Where(x => x.Kind == "picker-filter-kind" && x.Active).Select(x => x.Note is null ? (bool?)null : x.Note == "on")], true))
        {
            log($"step {a.Step}: the picker filter is still set (Storage, Equipped, all kinds): no filter clicks");
            if (_timer is { } ts && ts.Step == a.Step) ts.FilterSet = true;
            _allKindsChampion = a.ChampionId;
            return;
        }
        if (!targets.Any(x => x.Kind == "picker-filter")) { log($"step {a.Step}: the picker shows no Filter button: searching without it"); return; }
        // Opened, tried once more when the click is lost (2026-11-09: once on the Accessories tab).
        for (var attempt = 1; !Open(targets); attempt++)
        {
            try { await Click(a, "picker-filter", null, null, (_, t) => Open(t), "the filter panel opens", ct); }
            catch (StopException) when (attempt == 1) { log($"step {a.Step}: the filter panel did not open: Filter clicked again"); }
            await Ready(ct, floorMs: 150);
            (_, targets) = await Read(ct);
            if (attempt >= 2 && !Open(targets)) throw new StopException("The picker's filter panel did not open after two clicks.");
        }
        await Ready(ct, floorMs: 450); // the panel slides in: a click before it settles is lost (the floor is the slide; was 900 ms fixed)
        (_, targets) = await Read(ct);
        // Storage (pieces nobody wears) and Equipped (pieces a champion wears) both ticked: every piece is listed (Ehsan 2026-11-09).
        foreach (var (kind, label) in new[] { ("picker-filter-free", "Storage"), ("picker-filter-equipped", "Equipped") })
        {
            var box = targets.FirstOrDefault(x => x.Kind == kind);
            if (box is null) throw new StopException($"The picker's filter shows no {label} box.");
            // Never a blind click: a box whose tick cannot be read stops the run (2026-11-09: a guessed read turned Storage off).
            if (box.Note is null) throw new StopException($"The picker's filter: the {label} box's tick cannot be read; nothing clicked.");
            if (box.Note != "on")
            {
                // Bot round 26: no read after the tick (the next box sits in the same still panel, and its own click reads afresh and checks the tick).
                await Click(a, kind, null, null, (_, t) => t.Any(x => x.Kind == kind && x.Note == "on"), $"{label} is ticked", ct);
                await Ready(ct, floorMs: 120);
            }
        }
        var want = Array.IndexOf(FilterKinds, a.Slot);
        // Bot round 43: the Equipped tick refreshes the list and the game opens the selected piece's popup again, over the kind boxes' first row: closed before any kind is clicked.
        targets = [.. await CloseCoverOverFilter(a, targets, ct)];
        var kinds = targets.Where(x => x.Kind == "picker-filter-kind" && x.Id is not null).ToList();
        if (want >= 0 && kinds.Count == FilterKinds.Length && kinds.Any(k => k.Note is null))
            log($"step {a.Step}: the kind boxes' ticks cannot be read: kinds left as they are");
        else if (want >= 0 && kinds.Count == FilterKinds.Length)
            foreach (var k in kinds)
            {
                var on = allKinds || k.Id == want;
                if ((k.Note == "on") == on) continue;
                var id = k.Id;
                targets = [.. await CloseCoverOverFilter(a, null, ct)];   // a kind's tick refreshes the list too: the popup can come back
                if (!targets.Any(x => x.Kind == "picker-filter-kind" && x.Id == id)) throw new StopException($"The picker's filter lost its kind {id} box after a popup was closed.");
                await Click(a, "picker-filter-kind", id, null, (_, t) => t.Any(x => x.Kind == "picker-filter-kind" && x.Id == id && (x.Note == "on") == on),
                    $"kind {id} {(on ? "ticked" : "unticked")}", ct);
            }
        else if (want >= 0) log($"step {a.Step}: the filter shows {kinds.Count} kind box(es), not {FilterKinds.Length}: kinds left as they are");
        // Bot round 26: no read for the log line any more (0.6 s a piece): every tick above was checked by its own click.
        log($"step {a.Step}: picker filter set: {(allKinds ? "all kinds" : want >= 0 ? $"kind {want} ({a.Slot})" : "kinds as they were")}, Storage on, Equipped on");
        if (_timer is { } tf && tf.Step == a.Step) tf.FilterSet = true;
        // The panel stays open: closing it turns Equipped off again (2026-11-09: the worn boots #1026 were listed with the panel open and gone
        // once it closed). It sits left of the list, which stays visible and scrollable beside it.
        await Ready(ct, floorMs: 200);
        _filteredFor = a.Slot;
        _allKindsChampion = allKinds ? a.ChampionId : null;
    }

    /// <summary>The picker's filter panel, read fresh (or from <paramref name="read"/>); a piece popup over it is closed first and the panel read again. Returns the targets to use.</summary>
    private async Task<IReadOnlyList<UiTarget>> CloseCoverOverFilter(UiAction a, IReadOnlyList<UiTarget>? read, CancellationToken ct)
    {
        var targets = read ?? (await Read(ct)).Item2;
        for (var i = 0; i < 2 && PickerFilterRule.PopupCoversKinds(targets.Select(x => (x.Kind, x.NotClickable is null))); i++)
        {
            log($"step {a.Step}: a piece popup is over the filter's kind boxes: closing it first");
            targets = (await ClosePiecePanels(a, ct, picker: false) ?? await Read(ct)).Targets;
            if (PickerFilterRule.PopupCoversKinds(targets.Select(x => (x.Kind, x.NotClickable is null)))) targets = (await Read(ct)).Item2;
        }
        return targets;
    }

    private async Task<UiTarget> Scrolled(UiAction a, string kind, int? id, string areaKind, CancellationToken ct, Func<IReadOnlyList<UiTarget>, float, float?>? estimate = null)
    {
        var down = true;
        string? lastSeen = null;
        // Pixels one wheel notch moves the list, measured from the target's own rectangle between turns (null until measured).
        var picker = areaKind == "scroll-picker";
        float? perNotch = picker ? _pickerPerNotch : null;   // bot round 26: the picker's notch is known from the first turn
        float? lastY = null;
        var lastNotches = 0;
        var net = 0;        // notches the list has really moved since this search began (down positive), to jump back over them at an end
        var lastMove = 0;   // the signed notches of the turn just made
        var same = 0;
        var useFar = false;
        var estTurns = 0;   // bot round 39: turns made from the game's list order (a few, then the blind search takes over)
        for (var i = 0; i < 80; i++)
        {
            var (s, targets) = await Read(ct);
            if (picker && _timer is { } rt) rt.Read();
            if (Screen.Covering(s) is { } cover) throw new StopException($"Unexpected popup {cover} over the champion screen.");
            var (t, whyNot) = UiTargets.Resolve(targets, kind, id);
            // Found without scrolling: the list is still, so the click that follows may use this read (see SelectPiece).
            _found = t is not null && i == 0 ? (DateTime.Now, kind, id, s, targets) : null;
            if (t is not null) return t;
            var (area, problem) = UiTargets.Resolve(targets, areaKind);
            if (area is null) throw new StopException($"{areaKind}: {problem}");
            var ar = area.Rect!.Value;
            // Direction: towards the target when the list holds it (above or below the viewport); else down, then up at the end.
            // A piece can be listed twice (2026-11-09: the picker showed #3663 at the top of the list and again in its set's group, the top one
            // never clickable): the copy nearest the viewport, and the other one once the list stops moving short of the first.
            // Only copies in the list shown (clickable, or outside the viewport): the game keeps other, hidden lists with old copies.
            var copies = targets.Where(x => x.Kind == kind && x.Id == id && x.Active && x.Rect is not null
                    && x.NotClickable is null or "not fully visible (outside its scroll viewport)")
                .OrderBy(x => Math.Abs(x.Rect!.Value.Center.Y - ar.Center.Y)).ToList();
            var known = copies.Count == 0 ? null : useFar && copies.Count > 1 ? copies[^1] : copies[0];
            if (known is not null && lastY is { } prevY && lastNotches > 0 && Math.Abs(known.Rect!.Value.Y - prevY) <= 1 && copies.Count > 1 && !useFar)
            {
                useFar = true;
                known = copies[^1];
                log($"step {a.Step}: {kind} {id} is listed twice and the list stopped short of one copy: heading for the other");
            }
            // By the centres (2026-10-30: by the top edges a tile inside the view flipped the direction every turn, 80 turns of 2 notches).
            if (known is not null) down = known.Rect!.Value.Center.Y > ar.Center.Y;
            if (known is not null && known.Rect!.Value.Y >= ar.Y && known.Rect!.Value.Bottom <= ar.Bottom && i >= 3)
                throw new StopException($"{kind} {id} is in view but cannot be clicked: {whyNot}");
            // Big turns while the target is more than a viewport away, small ones near it (or when its place is unknown). Once one
            // turn has shown how far a notch moves the list, the turn brings the target to the middle of the viewport in one go.
            var gap = known is null ? 0 : Math.Abs(known.Rect!.Value.Center.Y - ar.Center.Y);
            if (known is not null && lastY is { } y0 && lastNotches > 0 && Math.Abs(known.Rect!.Value.Y - y0) is var moved and > 1)
            {
                perNotch = moved / lastNotches;
                if (picker && PickerScroll.PlausiblePerNotch(perNotch.Value)) _pickerPerNotch = perNotch.Value;
            }
            lastY = known?.Rect!.Value.Y;
            var away = gap / Math.Max(1, ar.Height);
            var blind = picker ? PickerScroll.BlindNotches(ar.Height, perNotch ?? PickerScroll.DefaultPerNotch) : 6;
            var notches = perNotch is { } ppn && known is not null ? PickerScroll.KnownNotches(gap, ppn)
                : known is null ? blind : away > 4 ? 15 : away > 2 ? 8 : away > 1 ? 4 : 2;   // not built: big steps (2 notches showed nothing new and turned it round every turn, 2026-10-30)
            // Bot round 39: the target is off screen but the game's list order says where: one turn there (it is read again after, so a wrong guess costs a turn only).
            float? est = null;
            if (known is null && estimate is not null && estTurns < 5 && estimate(targets, ar.Center.Y) is { } eg && Math.Abs(eg) > 2f) est = eg;
            if (est is { } e0)
            {
                down = e0 > 0;
                notches = PickerScroll.KnownNotches(Math.Abs(e0), perNotch ?? PickerScroll.DefaultPerNotch);
                estTurns++;
            }
            var seen = string.Join(",", targets.Where(x => x.Kind == kind && x.FullyVisible).Select(x => x.Id));
            // Nothing moved twice running: an end of the list, so turn around.
            same = known is null && est is null && seen == lastSeen ? same + 1 : 0;
            if (i > 0 && seen != lastSeen) net += lastMove;
            var turnedAround = false;
            if (same >= 2) { down = !down; same = 0; turnedAround = true; }
            // No tile in view at all: the list is scrolled past its end (2026-12-07 on Smasher: after 15 champions left the list it kept its
            // old place, showed empty rows only, and the search turned round every two turns between them). Up until tiles show.
            if (known is null && est is null && seen.Length == 0) { down = false; same = 0; turnedAround = false; }
            lastSeen = seen;
            // At an end of the list: one jump back over what was seen, not a retrace a viewport at a time (bot round 26).
            if (turnedAround && known is null && picker && PickerScroll.JumpBackNotches(net, down, blind) is > 0 and var jump)
            {
                notches = jump;
                log($"step {a.Step}: end of the list after {Math.Abs(net)} notches: jumping back {jump}");
            }
            lastNotches = notches;
            var (w, why) = GameWindow.Find();
            if (w is null) throw new StopException(why!);
            await NoBattle(ct);
            var (cx, cy) = ar.Center;
            // The picker takes fast notches (8 ms apart, as the sell command's turns); other lists keep the default.
            if (MouseInput.Wheel(w, cx, cy, down ? -notches : notches, gapMs: areaKind == "scroll-picker" ? 8 : 35) is { } notSent) throw new StopException($"Not scrolled: {notSent}");
            lastMove = down ? notches : -notches;
            if (picker && _timer is { } tt) tt.Turn(notches);
            log($"step {a.Step}: scrolled {area.Name} {(down ? "down" : "up")} {notches} notch{(notches == 1 ? "" : "es")}{(perNotch is { } pn ? $" ({pn:0.#} px each)" : "")}{(est is { } ge ? $" by the list order ({ge:0} px away)" : "")}");
            // Blind turns only look for rows not seen before, so they need no wait for the list to settle (bot round 26: was 300 ms).
            await Task.Delay(picker && known is null && est is null ? 150 : picker && est is not null ? 200 : 300, ct);
        }
        throw new StopException($"{kind} {id} not found after scrolling the list.");
    }

    /// <summary>Reads until the top view has stayed the same for 1 s (popups that queue up have appeared), at most 10 s.</summary>
    private async Task<UiState> Settled(CancellationToken ct, bool afterOwnClose = false)
    {
        var s = await ReadState(ct);
        var since = DateTime.Now;
        var until = DateTime.Now + TimeSpan.FromSeconds(10);
        while (DateTime.Now < until)
        {
            await Task.Delay(HomeTiming.SettlePollMs, ct);
            var s2 = await ReadState(ct);
            if (s2.Top?.Name != s.Top?.Name || s2.ChampionScreenOpen != s.ChampionScreenOpen || s2.UiBlocked) since = DateTime.Now; // a loading layer up (BlockUi) is not a screen at rest
            s = s2;
            if (DateTime.Now - since >= TimeSpan.FromMilliseconds(HomeTiming.StableMs(AtVillage(s), afterOwnClose))) break;
        }
        return s;
    }

    /// <summary>
    /// Bot round 9: the screen is ready for the next tap: the game's UI block counter at 0 (the transparent loading layer is gone) and the screen the same on
    /// two reads <see cref="Readiness.GapMs"/> apart, but not before <paramref name="floorMs"/> (only where the game moves its targets, a panel sliding in).
    /// At most <paramref name="maxMs"/>, then the caller goes on as it did (a long loading screen is waited for by the click's own gate).
    /// </summary>
    private async Task<UiState> Ready(CancellationToken ct, int floorMs = 0, int maxMs = 6000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (s, ok, looks) = await Readiness.WaitAsync(() => ReadState(ct), ms => Task.Delay(ms, ct), () => clock.ElapsedMilliseconds, floorMs, maxMs);
        if (!ok) log($"the screen was not at rest after {clock.ElapsedMilliseconds} ms ({looks} looks); going on");
        return s;
    }

    /// <summary>Waits (no input) while a battle or its result screen is open.</summary>
    /// <param name="resultScreenOk">A battle's result screen (the battle is over) does not count: go home leaves it by its way back.</param>
    private async Task NoBattle(CancellationToken ct, bool resultScreenOk = false)
    {
        var until = DateTime.Now + BattleWait;
        var said = false;
        var autoAt = DateTime.Now + TimeSpan.FromSeconds(6);
        while (true)
        {
            await GearGate.CheckpointAsync("the battle wait", ct);
            var (s, why) = game.ReadUi();
            // A read can fail while the game swaps screens: retried for a few seconds before it stops the run.
            for (var retry = 0; s is null && retry < 10; retry++)
            {
                await Task.Delay(300, ct);
                (s, why) = game.ReadUi();
            }
            if (s is null) throw new StopException("UI state unavailable: " + why);
            // A finished battle's result screen on top (2026-11-12 15:42: a gear clean-up sale waited behind a Campaign defeat screen): left by its way
            // back, then the wait goes on (the battle itself is never touched).
            if (!resultScreenOk && !s.BattleRunning && s.Top?.Name is { } top && top.StartsWith("BattleFinish", StringComparison.Ordinal))
            {
                log($"{top}: the battle is over: leaving its result screen");
                await GoHome(new UiAction(ActionKind.OpenChampion, 0, "leave the result screen"), ct);
                continue;
            }
            // The game's "logged into from another device" box over the battle: nothing will end; the turn ends (Re-log in is never pressed).
            if (s.Top?.Name == UiState.MessageBoxView && $"{s.MessageBox?.Title} {s.MessageBox?.Message}" is var box
                && (box.Contains("another device", StringComparison.OrdinalIgnoreCase) || box.Contains("AnotherUserSession", StringComparison.OrdinalIgnoreCase)))
                throw new StopException("the account is open on another device; waiting (Re-log in is never pressed: it would log you out there)");
            // Pressing Retry on the connection error box over a battle (see RetryConnection): the box is on top, the battle waits behind it.
            if (_retryingConnection && s.Top?.Name is UiState.MessageBoxView or "AlwaysVisibleMessageBox") return;
            // Any other wait behind the connection error box (2026-11-28 08:31 BlackLord: an arena turn sat in this wait; the host's Retry comes only after
            // the turn): the turn ends now, so the host presses Retry within a minute instead of 30 minutes.
            if (s.Top?.Name is UiState.MessageBoxView or "AlwaysVisibleMessageBox"
                && RaidActions.Autoplay.MessageBoxTable.Classify(s.MessageBox?.Title, s.MessageBox?.Message)?.Key == "finish-battle/error-manager/connect-error")
                throw new StopException("the game cannot reach its server (connection error over the battle): Retry is the host's");
            // A battle left paused (2026-12-03 07:51, 165078741: the bot restarted behind the pause menu and waited for a battle that never moves): Resume.
            if (s.Top?.Name == "BattlePauseDialog")
            {
                try { await Click(new UiAction(ActionKind.OpenChampion, 0, "resume the paused battle"), "battle-resume", null, null, (s2, _) => s2.Top?.Name != "BattlePauseDialog", "the battle resumes", ct); log("The battle was paused (pause menu open): resumed."); }
                catch (StopException e) { log($"The paused battle did not resume ({e.Message})."); }
                await Task.Delay(2000, ct);
                continue;
            }
            var running = resultScreenOk ? s.BattleRunning : s.InBattle;
            if (!running && !s.UiBlocked) return;
            // A battle with Auto off waits for a move that never comes (13 Dec 14:05, 165514614: the bot restarted during a Tag Team battle, the next
            // round began with Auto off and the wait sat there): Auto on, as the bot's own battles do.
            if (s.BattleRunning && s.Top?.Name == PlayTargets.BattleHudView && !s.UiBlocked && DateTime.Now >= autoAt)
            {
                autoAt = DateTime.Now + TimeSpan.FromSeconds(10);
                var (_, targets) = await Read(ct);
                if (targets.FirstOrDefault(t => t.Kind == "battle-auto") is { Note: { } note } && note.StartsWith("auto off", StringComparison.Ordinal))
                {
                    try { await Click(new UiAction(ActionKind.OpenChampion, 0, "switch the battle's Auto on"), "battle-auto", null, null, (_, t2) => t2.FirstOrDefault(t => t.Kind == "battle-auto")?.Note?.StartsWith("auto on", StringComparison.Ordinal) == true, "auto is on", ct); log("The battle had Auto off: switched on."); }
                    catch (StopException e) { log($"The battle's Auto did not switch on ({e.Message})."); }
                    continue;
                }
            }
            if (DateTime.Now > until) throw new StopException("A battle (or its result screen) stayed open for 30 minutes.");
            if (!said && s.InBattle) log("A battle (or its result screen) is open: waiting for it to end, no input.");
            said = true;
            await Task.Delay(2000, ct);
        }
    }

    private WindowPlacement? _before;

    /// <summary>
    /// When the window is minimized or below the minimum: restores it to the minimum size (the smallest that keeps click targets
    /// big enough), remembering where it was. Any other size is used as it is.
    /// </summary>
    private const int FullWidth = 1298, FullHeight = 732;

    /// <summary>The client is the minimum (a few pixels over: the game may snap) and the window sits at the work area's bottom-right.</summary>
    private bool AtMinimum(GameWindowInfo w)
    {
        if (w.Client.Width > policy.MinWidth + 8 || w.Client.Height > policy.MinHeight + 8) return false;
        var plan = WindowFit.Plan(w, w.Client.Width, w.Client.Height);
        return Math.Abs(w.Window.X - plan.Window.X) <= 2 && Math.Abs(w.Window.Y - plan.Window.Y) <= 2;
    }

    public void FitWindow()
    {
        var (w, why) = GameWindow.Find();
        if (w is null) throw new StopException(why!);
        // Always the smallest size the bot can run on, at the work area's bottom-right (Ehsan 2026-11-20: "when the bot runs we don't need a big screen;
        // banner top-left, game bottom-right, both visible"): a game launched or switched at 1280x720 is set to the minimum client again.
        if (policy.Problem(w) is null && AtMinimum(w)) return;
        _before ??= WindowFit.Save(w);
        var from = w.Minimized ? "minimized" : $"{w.Client.Width}x{w.Client.Height}";
        // A minimized window is still restoring (and changing DPI) when the first size is applied: measured again and sized again.
        for (var attempt = 1; ; attempt++)
        {
            var fit = WindowFit.Plan(w, policy.MinWidth, policy.MinHeight);
            var (after, problem) = WindowFit.Apply(w, fit);
            if (after is null) throw new StopException("window fit: " + problem);
            var still = policy.Problem(after);
            if (still is null && (AtMinimum(after) || attempt == 3))
            {
                log($"window fit: {from} → {after.Client.Width}x{after.Client.Height} (the minimum, bottom-right){(attempt > 1 ? $", attempt {attempt}" : "")}");
                return;
            }
            if (attempt == 3) throw new StopException("window fit: " + still);
            Thread.Sleep(500);
            (w, why) = GameWindow.Find();
            if (w is null) throw new StopException(why!);
        }
    }

    /// <summary>
    /// After the run: the window is left at the size this driver gave it (Ehsan, 2026-10-28: no putting back, so the next run needs
    /// no resize). Only says what changed; null when nothing was resized.
    /// </summary>
    public string? RestoreWindow()
    {
        if (_before is null) return null;
        var before = _before;
        _before = null;
        return $"window left at the minimum size (it was {before.Normal.Width}x{before.Normal.Height}{(before.Minimized ? ", minimized" : "")})";
    }

    private async Task<(UiState State, List<UiTarget> Targets)> Read(CancellationToken ct)
    {
        string? problem = null;
        for (var i = 0; i < 15; i++)
        {
            ct.ThrowIfCancellationRequested();
            (var s, problem) = game.ReadUi();
            if (s is not null) return (s, Screen.Targets(game, ui, s));
            await Task.Delay(300, ct);
        }
        throw new StopException("The UI state could not be read." + (problem is null ? "" : " (" + problem + ")"));
    }

    /// <summary>An overlay picture of the click. In a real run only the Equip clicks (<paramref name="always"/>): a capture per navigation
    /// click costs time; dry runs keep every one.</summary>
    private string? Shot(UiAction a, string caption, ClientRect r, bool always = false) =>
        !always && _equipUnlocked.Count + _equipUsed > 0 ? null
        : Screen.Overlay(folder, $"{++_shot:00}-step{a.Step}-{a.Kind}.png", caption, r, WindowPolicy.CaptureProblem);

    /// <summary>The UI state alone (no target walk), for checks that need no rectangles.</summary>
    private async Task<UiState> ReadState(CancellationToken ct)
    {
        string? problem = null;
        for (var i = 0; i < 15; i++)
        {
            ct.ThrowIfCancellationRequested();
            (var s, problem) = game.ReadUi();
            if (s is not null) return s;
            await Task.Delay(300, ct);
        }
        throw new StopException("The UI state could not be read." + (problem is null ? "" : " (" + problem + ")"));
    }

    /// <summary>
    /// Which of the steps (same champion, each from the inventory) to do next: the one whose piece the open picker shows fully,
    /// else the one nearest the middle of the picker; the first when the picker is not open or shows none of them. Reads only.
    /// </summary>
    public async Task<int> PickAsync(IReadOnlyList<int> steps, CancellationToken ct)
    {
        if (plan is null || steps.Count == 0) return steps.FirstOrDefault();
        var (s, t) = await Read(ct);
        var first = plan.Steps.Single(x => x.Number == steps[0]);
        if (s.ChampionScreen?.Champion != first.ToChampionId || Screen.Covering(s) is not null) return steps[0];
        var items = t.Where(x => x.Kind == "inventory-item" && x.Active && x.Rect is not null).ToList();
        if (items.Count == 0) return steps[0];
        var area = t.FirstOrDefault(x => x.Kind == "scroll-picker" && x.Rect is not null);
        var cy = area?.Rect!.Value.Center.Y ?? items.Average(x => x.Rect!.Value.Center.Y);
        var best = steps.Select(n => (N: n, Item: items.FirstOrDefault(x => x.Id == plan.Steps.Single(p => p.Number == n).ArtifactId)))
            .Where(x => x.Item is not null)
            .OrderBy(x => x.Item!.FullyVisible ? 0 : 1).ThenBy(x => Math.Abs(x.Item!.Rect!.Value.Center.Y - cy))
            .Select(x => (int?)x.N).FirstOrDefault();
        return best ?? steps[0];
    }

    public string? SaveScreenshot(string folder, string name)
    {
        var (w, _) = GameWindow.Find();
        if (w is null) return null;
        var (cap, _) = WindowCapture.Take(w);
        if (cap is null) return null;
        using (cap)
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name + ".png");
            cap.Image.SaveImage(file);
            return file;
        }
    }

    public sealed class StopException(string message) : Exception(message);
}

/// <summary>A target list walked from the UI tree only when first used.</summary>
internal sealed class LazyTargets(Func<List<UiTarget>> make) : IReadOnlyList<UiTarget>
{
    private List<UiTarget>? _list;
    private List<UiTarget> List => _list ??= make();
    public UiTarget this[int index] => List[index];
    public int Count => List.Count;
    public IEnumerator<UiTarget> GetEnumerator() => List.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
