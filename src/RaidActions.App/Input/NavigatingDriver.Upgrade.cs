using RaidActions.Autoplay;
using RaidActions.Execution;
using RaidActions.Game.Dry;
using RaidActions.Game.Memory;
using RaidExtractor;

namespace RaidActions.App.Input;

/// <summary>
/// Upgrading one piece (the upgrade command only): the champion screen, the piece's picker list, the piece found by its id and selected,
/// its popup's Upgrade (the upgrade screen), then the screen's "upgrade to level" (the game retries failed attempts by itself until the
/// level goes up), one level per click, watched by live reads of the account. Never past the target (Cancel the moment it is reached
/// if the game's level dropdown is set higher); stops before an attempt it cannot pay for. The upgrade screen's Sell, its one-attempt
/// Upgrade and the level dropdown are never clicked. A dry run opens the screen, shows the click it would make
/// and closes it: nothing is upgraded.
/// </summary>
public sealed partial class NavigatingDriver
{
    /// <summary>The clicks only the upgrade command adds: the selected piece's popup Upgrade, the upgrade screen's "upgrade to level" and its Cancel.</summary>
    public static readonly IReadOnlySet<string> UpgradeOnlyClicks = new HashSet<string> { "popup-upgrade", "popup-upgrade-worn", "powerup-level", "powerup-cancel", "powerup-instant", "powerup-dropdown", "powerup-gradation-item", "powerup-instant-continue" };

    /// <summary>The piece being upgraded so far (level, attempts, silver), for the run's summary when it stops partway; null between pieces.</summary>
    public UpgradeResult? Current { get; private set; }

    /// <summary>How a piece's upgrade ended: done (at target), out of silver, piece gone, changed, or a dry run.</summary>
    public sealed record UpgradeResult(int Id, int From, int To, int Target, int Attempts, long SilverSpent, string Outcome)
    {
        public bool Done => Outcome == "done";
    }

    /// <summary>
    /// Upgrades #<paramref name="id"/> (a <paramref name="slot"/> piece) to +<paramref name="target"/>. <paramref name="priceOf"/> gives the
    /// silver of one attempt at a level (null: unknown). Throws <see cref="StopException"/> on anything unexpected; a piece that is gone
    /// or out of silver ends with its outcome instead, so the run can say what was done.
    /// </summary>
    public async Task<UpgradeResult> UpgradePiece(int id, string slot, int target, bool real, Func<ArtifactOut, long?> priceOf, int index, int total,
        CancellationToken ct, int? accountLevel = null)
    {
        if (!upgrade) throw new StopException("Refused: this driver is not the upgrade command's.");
        var a = new UiAction(ActionKind.FindPiece, 0, $"upgrade #{id}", Slot: slot);
        var account = await game.Account.ReadAsync(ct);
        var piece = account.Artifacts.FirstOrDefault(x => x.Id == id);
        if (piece is null) return new UpgradeResult(id, 0, 0, target, 0, 0, "piece not found in the account");
        var from = piece.Level;
        if (from >= target) return new UpgradeResult(id, from, from, target, 0, 0, "already at its target");
        var silverStart = account.Account.Resources.GetValueOrDefault("Silver");
        if (priceOf(piece) is { } first && silverStart < first)
            return new UpgradeResult(id, from, from, target, 0, 0, $"out of silver ({silverStart:N0}, one attempt costs {first:N0})");

        await GearGate.CheckpointAsync("the next step", ct);
        await NoBattle(ct);
        FitWindow();
        if (piece.OwnerHeroId is { } owner && account.Champions.FirstOrDefault(c => c.Id == owner) is { } wearer)
        {
            // A worn piece: its champion's screen, its slot (the worn piece's popup), that popup's Upgrade.
            await ShowChampion(a, owner, wearer.Name ?? $"#{owner}", ct);
            await ClosePiecePanels(a, ct, picker: true);
            var (s0, _) = await Read(ct);
            if (s0.ChampionScreen?.DetailsTab != 0)
                await Click(a, "gear-tab", 1, null, (s1, _) => s1.ChampionScreen?.DetailsTab == 0, "the gear tab is on", ct);
            await Click(a, "gear-slot", null, slot, (_, t) => t.Any(x => x.Kind == "popup-upgrade-worn" && x.NotClickable is null), $"the worn {UiTargets.DisplayName(slot)}'s popup opens", ct);
            await Click(a, "popup-upgrade-worn", null, null, (s, _) => s.Top?.Name == UiState.PowerUpView, "the upgrade screen opens", ct,
                before: s => s.ChampionScreen?.Champion == owner ? null : $"the screen changed to champion #{s.ChampionScreen?.Champion}");
        }
        else
        {
            // The piece's list (any champion: the picker shows every piece of the slot, worn ones too), the piece found and selected.
            await OpenPicker(a, PickerSlot(slot), ct);
            UiTarget item;
            try { item = await Scrolled(a, "inventory-item", id, "scroll-picker", ct); }
            catch (StopException e) { return new UpgradeResult(id, from, from, target, 0, 0, "not found in the game's list: " + e.Message); }
            await Click(a, "inventory-item", id, null, (s, _) => s.ChampionScreen?.InventoryArtifactId == id, $"#{id} is selected", ct);
            await Click(a, "popup-upgrade", null, null, (s, _) => s.Top?.Name == UiState.PowerUpView, "the upgrade screen opens", ct,
                before: s => s.ChampionScreen?.InventoryArtifactId == id ? null : $"the selection changed before Upgrade (#{s.ChampionScreen?.InventoryArtifactId})");
        }
        await Settled(ct);

        // Instant upgrade (Ehsan 2026-12-02): where the account level opens it, the box is on and the dropdown set to the highest level the account may use that
        // does not pass the target, one press goes there. Anything not found or not readable: the level-by-level path below, unchanged.
        if (real && UpgradeGates.InstantOpen(accountLevel))
            try { await InstantStage(a, id, target, accountLevel!.Value, priceOf, ct); }
            catch (StopException e) when (!e.Message.StartsWith("Refused", StringComparison.Ordinal)) { log($"#{id}: instant upgrade stopped ({e.Message}); going on one level at a time"); }

        var attempts = 0;
        var level = from;
        var silver = silverStart;
        var outcome = "done";
        Current = new UpgradeResult(id, from, from, target, 0, 0, "stopped");
        void Note(string o) => Current = new UpgradeResult(id, from, level, target, attempts, (long)Math.Max(0, silverStart - silver), o);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            account = await game.Account.ReadAsync(ct);
            piece = account.Artifacts.FirstOrDefault(x => x.Id == id);
            if (piece is null) throw new StopException($"#{id} is gone from the account while its upgrade screen is open.");
            level = piece.Level;
            silver = account.Account.Resources.GetValueOrDefault("Silver");
            Note("stopped");
            if (level >= target) break;
            if (priceOf(piece) is { } price && silver < price) { outcome = $"out of silver at +{level} ({silver:N0}, the next attempt costs {price:N0})"; break; }
            var (s, targets) = await Read(ct);
            if (s.Top?.Name != UiState.PowerUpView) throw new StopException($"Expected the upgrade screen on top; the screen shows {s.Top?.Name}.");
            var mine = targets.Where(t => t.View == UiState.PowerUpView).ToList();
            var (button, problem) = UiTargets.Resolve(mine, "powerup-level");
            if (button is null) { outcome = $"the Upgrade button is not available at +{level} ({problem})"; break; }
            if (!real)
            {
                Shot(a, $"upgrade #{id}: WOULD CLICK Upgrade (to level) at {button.Rect} (dry run: NOT pressed)", button.Rect!.Value);
                Clicks.Add((0, $"upgrade screen: Upgrade (to level) #{id} (not pressed)", button.Rect!.Value, false, "-"));
                outcome = "dry run";
                break;
            }
            log($"upgrade #{id} ({UiTargets.DisplayName(slot)}): +{level} → +{level + 1} ({index} of {total})");
            var levelBefore = level;
            await Click(a, "powerup-level", null, null, (_, _) => true, "the upgrade starts", ct, view: UiState.PowerUpView);
            // The game now tries until the level goes up (failed attempts only cost silver). Watched from the account: each silver
            // change is an attempt; the target reached while it still runs (its dropdown set above one level): Cancel at once.
            var lastChange = DateTime.Now;
            var lastSilver = silver;
            var taps = 1;
            while (true)
            {
                await Task.Delay(350, ct);
                var (after, afterTargets) = await Read(ct);
                if (after.Top?.Name == PlayTargets.InstantConfirmView)
                {
                    await Click(a, "powerup-instant-continue", null, null, (_, _) => true, "the instant upgrade is confirmed", ct, view: PlayTargets.InstantConfirmView);
                    lastChange = DateTime.Now;
                    continue;
                }
                if (after.Top?.Name != UiState.PowerUpView && Screen.Covering(after) is { } popup)
                    throw new StopException($"While upgrading: {popup} opened (not enough silver, or an offer). Stopped at +{level}.");
                var now = await game.Account.ReadAsync(ct);
                var p = now.Artifacts.FirstOrDefault(x => x.Id == id);
                var sv = now.Account.Resources.GetValueOrDefault("Silver");
                if (sv != lastSilver)
                {
                    attempts++;
                    lastSilver = sv;
                    lastChange = DateTime.Now;
                    if (p is not null && p.Level == level) log($"#{id}: attempt failed, still +{p.Level} (silver {sv:N0})");
                }
                silver = (long)sv;
                var running = afterTargets.Any(t => t.Kind == "powerup-cancel" && t.NotClickable is null) == true;
                if (p is not null && p.Level != level)
                {
                    level = p.Level;
                    lastChange = DateTime.Now;
                    log($"#{id}: +{level} (silver {sv:N0})");
                }
                Note("stopped");
                if (level >= target && running)
                {
                    // The Cancel button lingers a moment after a one-level upgrade ends: look again before pressing it.
                    await Task.Delay(600, ct);
                    var (_, again) = await Read(ct);
                    if (again.Any(t => t.Kind == "powerup-cancel" && t.NotClickable is null))
                    {
                        try
                        {
                            await Click(a, "powerup-cancel", null, null, (_, _) => true, "the upgrade stops", ct, view: UiState.PowerUpView);
                            log($"#{id}: target +{target} reached while the game kept going: Cancel pressed");
                        }
                        catch (StopException)
                        {
                            // It ended by itself just before the click: fine. Still running: stop the run.
                            if ((await Read(ct)).Targets.Any(t => t.Kind == "powerup-cancel" && t.NotClickable is null)) throw;
                        }
                        await Task.Delay(1500, ct);
                    }
                    continue;
                }
                if (level > levelBefore && !running) break;
                var quiet = (DateTime.Now - lastChange).TotalSeconds;
                // The game ignores the button while the last attempt's animation runs (ArtifactUpgrade.Start returns when its progress bar IsBusy): the tap is
                // sent again (2026-11-23 and 24: "neither the level nor the silver changed within 20 s" on +4 and +0; the retry then took the level).
                if (UpgradeWatch.TapAgain(quiet, taps, false) && !running)
                {
                    var (again, againTargets) = await Read(ct);
                    if (again.Top?.Name == UiState.PowerUpView && UiTargets.Resolve(againTargets.Where(t => t.View == UiState.PowerUpView).ToList(), "powerup-level").Target is not null)
                    {
                        taps++;
                        log($"#{id}: the Upgrade tap did nothing for {quiet:0} s (the game was busy): tap {taps} of {UpgradeWatch.MaxTaps}");
                        await Click(a, "powerup-level", null, null, (_, _) => true, "the upgrade starts", ct, view: UiState.PowerUpView);
                        lastChange = DateTime.Now;
                        continue;
                    }
                }
                if (UpgradeWatch.GiveUp(quiet, taps))
                    throw new StopException($"After Upgrade: neither the level of #{id} nor the silver changed after {taps} taps. Stopped at +{level}.");
                if (taps == 1 && quiet > 20)
                    throw new StopException($"After Upgrade: neither the level of #{id} nor the silver changed within 20 s. Stopped at +{level}.");
            }
            if (level > target) log($"WARNING: #{id} went past its target: +{level} (target +{target}).");
        }

        // Back from the upgrade screen and the popup.
        await Click(a, "back", null, null, (s, _) => s.Top?.Name != UiState.PowerUpView, "the upgrade screen closes", ct, view: UiState.PowerUpView);
        var (s2, _) = await Read(ct);
        if (s2.ChampionScreen?.InventoryArtifactId is not null)
            await Click(a, "popup-close-selected", null, null, (s3, _) => s3.ChampionScreen?.InventoryArtifactId is null, "the piece's popup closes", ct);
        if (outcome == "done") log($"#{id}: done at +{level}");
        Current = null;
        return new UpgradeResult(id, from, level, target, attempts, (long)Math.Max(0, silverStart - silver), outcome);
    }

    private static (int? Gradation, bool Found) GradationOf(IReadOnlyList<UiTarget> targets)
    {
        var (d, _) = UiTargets.Resolve(targets.Where(t => t.View == UiState.PowerUpView).ToList(), "powerup-dropdown");
        if (d?.Note is { } n && n.StartsWith("gradation ", StringComparison.Ordinal) && int.TryParse(n.AsSpan(10), out var v)) return (v, true);
        return (null, d is not null);
    }

    /// <summary>
    /// The game's own "upgrade to" in one go: instant box on, dropdown at the option (+16 / +12 / +8 / +4) the gates and the target allow, one press of
    /// "upgrade to level"; the level is read back, and the press is repeated only when the game stopped early. Ends with the dropdown on "next level" when
    /// the target is not reached, so the one-level path works. Never presses unless the dropdown's setting was read back as the one meant.
    /// </summary>
    private async Task InstantStage(UiAction a, int id, int target, int accountLevel, Func<ArtifactOut, long?> priceOf, CancellationToken ct)
    {
        var instantChecked = false;
        for (var round = 0; round < 6; round++)
        {
            ct.ThrowIfCancellationRequested();
            var account = await game.Account.ReadAsync(ct);
            var piece = account.Artifacts.FirstOrDefault(x => x.Id == id);
            if (piece is null || piece.Level >= target) break;
            if (UpgradeGates.Pick(accountLevel, piece.Level, target) is not { } plan) break;
            var silver = (long)account.Account.Resources.GetValueOrDefault("Silver");
            if (!UpgradeGates.CanAfford(silver, 0, piece.Level, plan.Limit, l => priceOf(piece with { Level = l })))
            {
                log($"#{id}: instant upgrade to +{plan.Limit} not started: the silver ({silver:N0}) does not cover every level from +{piece.Level}");
                break;
            }
            var (s, targets) = await Read(ct);
            if (s.Top?.Name != UiState.PowerUpView) throw new StopException($"Expected the upgrade screen on top; the screen shows {s.Top?.Name}.");
            var mine = targets.Where(t => t.View == UiState.PowerUpView).ToList();
            if (!instantChecked)
            {
                var (box, why) = UiTargets.Resolve(mine, "powerup-instant");
                if (box is null) { log($"#{id}: instant upgrade box not usable ({why}); seen: {string.Join(", ", mine.Select(t => t.Kind).Distinct())}"); return; }
                if (box.Note == "off")
                {
                    await Click(a, "powerup-instant", null, null, (_, t) => t.Any(x => x.Kind == "powerup-instant" && x.Note == "on"), "the instant upgrade box is on", ct, view: UiState.PowerUpView);
                    log($"#{id}: instant upgrade (no animation) switched on");
                }
                else if (box.Note != "on") { log($"#{id}: instant upgrade box state is {box.Note}; not used"); return; }
                instantChecked = true;
            }
            if (!await SetGradation(a, id, plan.Index, ct)) return;
            var levelBefore = piece.Level;
            log($"#{id}: instant upgrade +{levelBefore} to +{plan.Limit} (target +{target}): one press");
            await Click(a, "powerup-level", null, null, (_, _) => true, "the instant upgrade starts", ct, view: UiState.PowerUpView);
            var level = levelBefore;
            var lastChange = DateTime.Now;
            while (true)
            {
                await Task.Delay(500, ct);
                var (after, _) = await Read(ct);
                if (after.Top?.Name == PlayTargets.InstantConfirmView)
                {
                    await Click(a, "powerup-instant-continue", null, null, (_, _) => true, "the instant upgrade is confirmed", ct, view: PlayTargets.InstantConfirmView);
                    lastChange = DateTime.Now;
                    continue;
                }
                if (after.Top?.Name != UiState.PowerUpView && Screen.Covering(after) is { } popup)
                    throw new StopException($"While upgrading: {popup} opened (not enough silver, or an offer).");
                var p = (await game.Account.ReadAsync(ct)).Artifacts.FirstOrDefault(x => x.Id == id);
                if (p is null) throw new StopException($"#{id} is gone from the account while its upgrade screen is open.");
                if (p.Level != level) { level = p.Level; lastChange = DateTime.Now; log($"#{id}: +{level}"); }
                if (level >= plan.Limit) break;
                var quiet = (DateTime.Now - lastChange).TotalSeconds;
                if (level > levelBefore && quiet > 3) break;
                if (quiet > 25) { log($"#{id}: the instant upgrade changed nothing in 25 s; going on one level at a time"); return; }
            }
            if (level <= levelBefore) return;   // nothing gained: not repeated blindly
        }
        // Not at the target: the dropdown back to "next level" so the one-level path presses one level at a time.
        var cur = GradationOf((await Read(ct)).Targets).Gradation;
        if (cur is { } c && c != UpgradeGates.Next) await SetGradation(a, id, UpgradeGates.Next, ct);
    }

    /// <summary>Sets the "upgrade to" dropdown to an option and reads it back; false (nothing pressed after) when it cannot be read or does not take.</summary>
    private async Task<bool> SetGradation(UiAction a, int id, int index, CancellationToken ct)
    {
        var (current, found) = GradationOf((await Read(ct)).Targets);
        if (!found || current is null) { log($"#{id}: the upgrade-to dropdown could not be read; instant upgrade not used"); return false; }
        if (current == index) return true;
        await Click(a, "powerup-dropdown", null, null, (_, t) => t.Any(x => x.Kind == "powerup-gradation-item"), "the dropdown opens", ct, view: UiState.PowerUpView);
        var (_, items) = await Read(ct);
        if (UiTargets.Resolve(items, "powerup-gradation-item", index).Target is null)
        {
            log($"#{id}: dropdown item {index} not available (seen: {string.Join(", ", items.Where(t => t.Kind == "powerup-gradation-item").Select(t => $"{t.Id}:{t.Note}"))}); instant upgrade not used");
            if (items.Any(t => t.Kind == "powerup-gradation-item")) await Click(a, "powerup-dropdown", null, null, (_, _) => true, "the dropdown closes", ct, view: UiState.PowerUpView);
            return false;
        }
        await Click(a, "powerup-gradation-item", index, null, (_, _) => true, "the dropdown item is picked", ct);
        await Task.Delay(600, ct);
        var (now, _) = GradationOf((await Read(ct)).Targets);
        if (now != index) { log($"#{id}: the dropdown reads {now}, not {index}; instant upgrade not used"); return false; }
        return true;
    }
}
