using RaidActions.Autoplay;
using RaidActions.Game.Memory;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>
/// Faction Wars gear mode GameAutoEquip (Ehsan 2026-12-02: "use the Autogear button ... one click for gear and one for accessories ... after we are done with that champion
/// we will return it to the previous stage"). For each crypt team member that needs gear: its pieces are remembered (team-prep entries, Merge keeps the first snapshot), the
/// champion screen opens on it, the picker opens from the Weapon slot (the gear list) and the game's Auto-Equip is pressed, then from the Ring slot (the accessories list) and
/// pressed again; the game's confirmation, when it asks, is answered only when it is the swap confirmation of Auto-Equip itself (no gems, no silver: any other box is declined).
/// The account is read again after each champion: every champion whose pieces changed (also the ones Auto-Equip took pieces from) gets an entry with what it wore before, so
/// <see cref="RestoreAutoEquipAsync"/> puts them all back after the crypt. Anything not understood leaves that champion to the bot's own gearing (logged with what was seen).
/// </summary>
public sealed partial class LivePlayGame
{
    /// <summary>Set when Auto-Equip took gear it must not (a locked champion or piece): no more Auto-Equip that day, the bot gears (logged).</summary>
    private DateOnly _autoEquipOffOn;

    /// <summary>
    /// The crypt team geared by the game's Auto-Equip. Null: not applicable (the faction's picker does not ask the bot to gear): the caller gears as usual. Otherwise the
    /// text for the log; champions Auto-Equip could not be used on are geared by the bot's own flow (limited to them).
    /// </summary>
    private async Task<string?> AutoEquipTeamAsync(CryptPlan crypt, TeamChoice? choice, bool dryRun, CancellationToken ct)
    {
        if (choice is not { Mode: TeamMode.BotChooses, GearUp: true }) return null;
        var team = crypt.Team;
        if (team.Count == 0) return null;
        var tag = $"Faction Wars: {crypt.Name}";
        var fight = AutoEquipPlan.FightTag(crypt.Name);
        var settings = AutoplaySettings.Load(ExtractorOutput).FactionWars;
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        if (_autoEquipOffOn == today) { log($"autoplay: {tag}: Auto-Equip is off today (it took locked gear earlier): the bot gears"); return null; }
        var (data, _, _, locks) = await Account(ct);
        var members = AutoEquipPlan.Members(team, data, locks, settings.GearLowRarity);
        var skipped = team.Except(members).ToList();
        // Everything the team wears now is remembered first (also the members Auto-Equip is not pressed for), then the vaults are emptied of them.
        var snapshot = TeamPrep.Snapshot(data, team, fight, "faction-wars", now);
        if (!dryRun) TeamPrep.Save(ExtractorOutput, TeamPrep.Merge(TeamPrep.Load(ExtractorOutput), snapshot, [.. team], now));
        log($"autoplay: STEP Auto-Equip for {tag}: {string.Join(", ", members.Select(Who))}" + (skipped.Count > 0 ? $" (left as they are: {string.Join(", ", skipped.Select(Who))})" : "")
            + (dryRun ? " (dry run: nothing pressed)" : ""));
        if (dryRun) return $"Auto-Equip would be pressed for {members.Count} champion(s)";
        var vaulted = snapshot.Where(e => members.Contains(e.Id) && e.Place != ChampionPlace.List).Select(e => e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        if (vaulted.Count > 0) await RunCommand(["vault-withdraw", .. vaulted], ct);
        var fallback = new List<int>();
        var pressed = new List<string>();
        foreach (var id in members)
        {
            if (_autoEquipOffOn == today) { fallback.Add(id); continue; }
            var (before, _, _, _) = await Account(ct);
            var wearBefore = AutoEquipPlan.Wear(before);
            List<string> done = [];
            string? why = null;
            try { (done, why) = await PressAutoEquipAsync(id, before, ct); }
            finally
            {
                // The entries are written whatever happened (a stop half way too): what changed must always be restorable.
                try
                {
                    var (after, _, _, _) = await Account(CancellationToken.None);
                    var wearAfter = AutoEquipPlan.Wear(after);
                    var changed = AutoEquipPlan.Changed(wearBefore, wearAfter);
                    if (changed.Count > 0)
                    {
                        TeamPrep.Save(ExtractorOutput, TeamPrep.Merge(TeamPrep.Load(ExtractorOutput), AutoEquipPlan.Entries(before, changed, fight, DateTime.UtcNow), [.. team], DateTime.UtcNow));
                        var others = changed.Where(c => c != id).ToList();
                        log($"autoplay: Auto-Equip on {Who(id)}: gear changed on {changed.Count} champion(s)" + (others.Count > 0 ? $", pieces also taken from {string.Join(", ", others.Select(Who))}" : "") + "; before-state recorded");
                        var real = Prepare.LocksFor(after, LockStore.Load(ExtractorOutput));
                        if (AutoEquipPlan.LockViolations(changed, real, wearBefore, wearAfter) is { Count: > 0 } bad)
                        {
                            _autoEquipOffOn = today;
                            log($"autoplay: WARNING Auto-Equip changed locked gear of {string.Join(", ", bad.Select(Who))}: Auto-Equip is off for the rest of today; the crypt's restore puts back what it can (the bot never touches a locked champion: put its pieces back by hand if the log says it was left)");
                        }
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { log($"autoplay: Auto-Equip on {Who(id)}: the account could not be compared afterwards: {e.Message}"); }
            }
            if (why is not null) { fallback.Add(id); log($"autoplay: Auto-Equip not used on {Who(id)}: {why}. The bot gears it."); }
            else pressed.Add($"{Who(id)} ({string.Join(" + ", done)})");
        }
        await HomeAsync(Action("after Auto-Equip"), ct);
        var text = $"Auto-Equip: {(pressed.Count == 0 ? "none pressed" : string.Join(", ", pressed))}";
        if (fallback.Count > 0)
        {
            // The bot's own gearing, only for the champions Auto-Equip could not serve (its snapshot keeps the first before-state).
            text += "; bot gearing for " + string.Join(", ", fallback.Select(Who)) + ": " +
                await PrepareTeam($"{tag} (bot, after Auto-Equip)", "faction-wars", "factionwars", Math.Max(5, fallback.Count), choice, dryRun, ct, team: fallback, faction: crypt.Faction);
        }
        return text;
    }

    /// <summary>
    /// Auto-Equip on the open champion: the gear list then the accessories list, each pressed once. Returns the tabs pressed and, when nothing could be pressed at all, why.
    /// Nothing is guessed: no button, a tab that cannot be told, or a confirmation that is not understood is a reason and a screen dump in the log.
    /// </summary>
    private async Task<(List<string> Done, string? Why)> PressAutoEquipAsync(int id, SavedExport data, CancellationToken ct)
    {
        var done = new List<string>();
        var slotOf = data.Artifacts.ToDictionary(a => a.Id, a => a.Slot);
        string? last = null;
        await _nav.ShowChampion(id, ct);
        foreach (var (tab, slot) in new[] { ("artifacts", "Weapon"), ("accessories", "Ring") })
        {
            var (s, targets, _) = await Read(ct);
            if (Top(s) != UiState.ChampionScreenView || s.ChampionScreen?.Champion != id) { last = $"the champion screen shows #{s.ChampionScreen?.Champion} ({Top(s)})"; break; }
            // The gear panel's first tab holds the slots (the picker opens from them).
            if (s.ChampionScreen.DetailsTab != 0 && targets.Any(t => t.Kind == "gear-tab" && t.Id == 1 && t.NotClickable is null))
                await Click("gear-tab", t => t.Id == 1, (s2, _) => s2.ChampionScreen?.DetailsTab == 0, "the gear tab is on", ct, view: UiState.ChampionScreenView);
            // The picker of this tab: the Weapon slot lists the gear, the Ring slot the accessories.
            if (!(await Read(ct)).Targets.Any(t => t.Kind == "auto-equip"))
                await Click("gear-slot", t => t.Slot == slot, (_, scan) => scan().Targets.Any(t => t.Kind == "auto-equip"), $"the {tab} picker opens", ct, view: UiState.ChampionScreenView, within: TimeSpan.FromSeconds(10));
            await Pause(700, ct);
            var (_, now, _) = await Read(ct);
            var button = now.FirstOrDefault(t => t.Kind == "auto-equip");
            if (button is null) { last = $"no Auto-Equip button on the {tab} picker. Screen dump: {DumpScreen($"auto-equip {tab}")}"; continue; }
            var listed = now.Where(t => t.Kind == "inventory-item" && t.Active && t.Id is not null && slotOf.ContainsKey(t.Id.Value)).Select(t => slotOf[t.Id!.Value]).ToList();
            var seen = AutoEquipPlan.TabOf(button.Note, listed);
            if (seen != tab) { last = $"the picker's tab cannot be told ({seen ?? "unknown"}, wanted {tab}; listed {listed.Count} piece(s)). Screen dump: {DumpScreen($"auto-equip tab {tab}")}"; continue; }
            await Click("auto-equip", null, (_, _) => true, $"Auto-Equip pressed on the {tab} tab", ct, view: UiState.ChampionScreenView);
            var answer = await AnswerAutoEquipAsync(tab, ct);
            if (answer is not null) { last = answer; continue; }
            done.Add(tab);
            last = null;
        }
        return (done, done.Count == 0 ? last ?? "nothing pressed" : null);
    }

    /// <summary>
    /// What the game shows after Auto-Equip: nothing (the champion screen stays), the swap confirmation of Auto-Equip itself (its one Continue is pressed), or a box it does
    /// not know (declined: never anything that costs gems or silver). Null: done; else why it was not.
    /// </summary>
    private async Task<string?> AnswerAutoEquipAsync(string tab, CancellationToken ct)
    {
        for (var i = 0; i < 6; i++)
        {
            var s = await Settled(ct);
            var top = Top(s);
            if (top == UiState.ChampionScreenView || top is null) return null;
            if (top == PlayTargets.AutoEquipConfirmView)
            {
                var (_, targets, _) = await Read(ct);
                if (targets.Any(t => t.Kind == "auto-equip-continue" && t.NotClickable is null))
                {
                    log($"autoplay: Auto-Equip ({tab}) asks to confirm a swap: Continue");
                    await Click("auto-equip-continue", null, (s2, _) => Top(s2) != PlayTargets.AutoEquipConfirmView, "the swap confirmation closes", ct, view: PlayTargets.AutoEquipConfirmView);
                    continue;
                }
                var dump = DumpScreen("auto-equip confirmation not understood");
                try { await Back(top, ct); } catch (PlayStopException) { }
                return $"the swap confirmation has no Continue the bot knows: closed. Screen dump: {dump}";
            }
            if (top == UiState.MessageBoxView)
            {
                // Only a box the table calls Yes (never an unknown one: this is where a purchase or a slot expansion could be offered).
                if (MessageBoxTable.Classify(s.MessageBox?.Title, s.MessageBox?.Message) is { Class: BoxClass.Yes })
                {
                    await PressYes("Auto-Equip's box answered", ct);
                    continue;
                }
                var text = $"{s.MessageBox?.Title}: {s.MessageBox?.Message}";
                try { await Back(top, ct); } catch (PlayStopException) { }
                return $"a message box was declined ({text})";
            }
            // Another view over the champion screen: closed with its own way back, then looked at again.
            var dump2 = DumpScreen($"auto-equip: {top}");
            try { await Back(top, ct); } catch (PlayStopException e) { return $"{top} over the champion screen could not be closed ({e.Message}). Screen dump: {dump2}"; }
        }
        return "the screen did not settle after Auto-Equip";
    }

    /// <summary>After the crypt: every champion this crypt's Auto-Equip changed goes back to what it wore (null: nothing was recorded for the crypt).</summary>
    public async Task<string?> RestoreAutoEquipAsync(CryptPlan crypt, bool dryRun, CancellationToken ct)
    {
        var fight = AutoEquipPlan.FightTag(crypt.Name);
        if (!TeamPrep.Load(ExtractorOutput).Any(e => e.Fight == fight)) return null;
        log($"autoplay: STEP putting back the champions Auto-Equip changed for {crypt.Name}");
        var text = await PutBackEntriesAsync(e => e.Fight == fight, dryRun, ct);
        return text.Length == 0 ? null : $"Auto-Equip undone: {text}";
    }
}
