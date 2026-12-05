using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.App.Play;

/// <summary>
/// The one team preparation of every area (raid-extractor plan/team-prep.md, Core <see cref="TeamPrep"/>; Ehsan 2026-11-13: "a common Prepare team module
/// shared between all areas"): the team the page's picker says; with "gear up", before the fight and off its screens, the team's places and pieces noted,
/// the champions out of the vaults and geared (once a day per team, the locks always win, the noted pieces kept off other teams); with "put back", an hour
/// after the team's last use (Faction Wars: after its day) each champion gets its own pieces back and returns where it was.
/// </summary>
public sealed partial class LivePlayGame
{
    private readonly HashSet<string> _gearedToday = [];

    /// <summary>Prepares the bot's team for <paramref name="tag"/> when its choice asks for it; nothing otherwise.</summary>
    /// <param name="team">The team already chosen (Faction Wars' crypt team); null: the bot's pick for <paramref name="contentArea"/>.</param>
    private async Task<string> PrepareTeam(string tag, string area, string? contentArea, int size, TeamChoice? choice, bool dryRun, CancellationToken ct,
        IReadOnlyList<int>? team = null, string? faction = null, Func<SavedExport, GearTarget>? targetFor = null)
    {
        if (choice is not { Mode: TeamMode.BotChooses, GearUp: true }) return "";
        var (data, gd, ratings, locks) = await Account(ct);
        team ??= BotTeams.Pick(data, gd, extractorRoot, contentArea, size, faction);
        if (team.Count == 0) return "";
        var now = DateTime.UtcNow;
        // Every use keeps a prepared team out a while longer.
        if (choice.PutBack && !dryRun) TeamPrep.Save(ExtractorOutput, TeamPrep.Merge(TeamPrep.Load(ExtractorOutput), [], [.. team], now));
        if (!_gearedToday.Add($"{now:yyyyMMdd}|{tag}")) return "";
        var fight = $"Auto Play: {tag}";
        var snapshot = TeamPrep.Snapshot(data, team, fight, area, now);
        log($"autoplay: STEP preparing the bot's team for {tag}: {string.Join(", ", snapshot.Select(e => $"{Who(e.Id)} ({e.Place}, {e.Before.Count} pieces)"))}");
        string[] dry = dryRun ? ["--dry-run"] : [];
        var geared = team;
        var vaulted = new List<string>();
        var picked = new List<PrepareMember>();
        try
        {
        vaulted = snapshot.Where(e => e.Place != ChampionPlace.List).Select(e => e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        if (vaulted.Count > 0)
        {
            await RunCommand(["vault-withdraw", .. vaulted, .. dry], ct);
            (data, gd, ratings, locks) = await Account(ct);
        }
        // Faction Wars: Common and Uncommon members are not geared unless the setting says so (Ehsan 2026-11-18).
        if (area == "faction-wars" && !AutoplaySettings.Load(ExtractorOutput).FactionWars.GearLowRarity)
        {
            var rarity = data.Champions.ToDictionary(c => c.Id, c => c.Rarity);
            geared = [.. team.Where(id => rarity.GetValueOrDefault(id) is not ("Common" or "Uncommon"))];
            if (geared.Count < team.Count)
                log($"autoplay: {tag}: not geared (Common/Uncommon): {string.Join(", ", team.Except(geared).Select(Who))}");
        }
        // The optimiser (plan/gear-optimiser.md): the area policy and mode, the simulated variant choice for a known stage, the failure loop once a day when battles keep failing.
        var gearChoice = await Task.Run(() => MakeGearUp(data, gd, ratings, locks, geared, fight, tag, targetFor?.Invoke(data) ?? new GearTarget(area, Boss: contentArea), ct), ct);
        log("autoplay: " + gearChoice.Line);
        var made = gearChoice.Plan;
        picked = made.Members.Where(m => m.Changes).ToList();
        if (picked.Count > 0)
        {
            var (commands, _, problem) = Prepare.BotCommands(data, gd, fight, picked, ExtractorOutput, dryRun);
            if (commands is null) log($"autoplay: {tag}: no gear moved ({problem ?? "nothing better in the inventory"})");
            foreach (var args in commands ?? []) await RunCommand(args, ct);
        }
        }
        catch (RaidActions.Autoplay.AreaInterruptedException) when (choice.PutBack && !dryRun)
        {
            // Bot round 40: stopped between pieces (Stop / Next account): what was lent is recorded all the same, so the put-back happens later.
            TeamPrep.Save(ExtractorOutput, TeamPrep.Merge(TeamPrep.Load(ExtractorOutput), snapshot, [.. team], now));
            _gearedToday.Remove($"{now:yyyyMMdd}|{tag}");   // tried again at the next turn
            log($"autoplay: {tag}: gear move interrupted; the put-back of {snapshot.Count} champion(s) is recorded");
            throw;
        }
        if (choice.PutBack && !dryRun) TeamPrep.Save(ExtractorOutput, TeamPrep.Merge(TeamPrep.Load(ExtractorOutput), snapshot, [.. team], now));
        var upgraded = await UpgradeWornAsync([.. geared], tag, area, dryRun, ct);
        // The champion upgrade (Auto Upgrade page, plan/auto-upgrade.md): where this area's "champions" switch is on, the team is levelled with XP brews (up to the
        // level, or the rank limit). Faction Wars levels its crypt team itself (FactionWars: PushTeamAsync before and at the battle).
        if (area != "faction-wars")
            try
            {
                if (await PushTeamAsync([.. team], dryRun, ct, area) is { Length: > 0 } levelled) upgraded += (upgraded.Length > 0 ? "; " : "") + "levelled: " + levelled;
            }
            catch (RaidActions.Autoplay.PlayStopException e) { log($"autoplay: {tag}: champion upgrade stopped: {e.Message}"); }
        await HomeAsync(Action("after preparing the team"), ct);
        var pieces = picked.Sum(m => m.Moves.Count);
        return $"{pieces} piece(s) for {picked.Count} champion(s), {vaulted.Count} out of a vault" + (choice.PutBack ? "; put back after" : "") + (upgraded.Length > 0 ? $"; {upgraded}" : "") + (dryRun ? " (dry run)" : "");
    }

    /// <summary>Your locks (and the Clan Boss team) plus the pieces of champions the bot has out: those stay off other teams until they are put back.</summary>
    private Locks WithPrepared(Locks locks, SavedExport data)
    {
        var reserved = TeamPrep.Reserved(TeamPrep.Load(ExtractorOutput));
        if (reserved.Count == 0 || locks.Set is not { } set) return locks;
        return new Locks(set with { Name = $"{set.Name} + pieces of champions out", ProtectedArtifacts = [.. set.Artifacts, .. reserved] }, data);
    }

    public IReadOnlyList<int> PutBackDue(TimeSpan after) => [.. TeamPrep.Load(ExtractorOutput).Where(e => TeamPrep.Due(e, DateTime.UtcNow, after)).Select(e => e.Id)];

    /// <summary>The champions whose team the bot is done with: their own pieces back, then each to where it was. The locks always win.</summary>
    public Task<string> PutBackAsync(TimeSpan after, bool dryRun, CancellationToken ct) =>
        PutBackEntriesAsync(e => TeamPrep.Due(e, DateTime.UtcNow, after), dryRun, ct);

    /// <summary>The prepared champions <paramref name="pick"/> chooses, put back together (a piece worn by another champion of the same batch does not block its owner: Auto-Equip took it from there).</summary>
    private async Task<string> PutBackEntriesAsync(Func<PrepEntry, bool> pick, bool dryRun, CancellationToken ct)
    {
        var due = TeamPrep.Load(ExtractorOutput).Where(pick).ToList();
        if (due.Count == 0) return "";
        var (data, gd, _, _) = await Account(ct);
        var locks = Prepare.LocksFor(data, LockStore.Load(ExtractorOutput));            // your locks only: the noted pieces are the ones going back
        var batch = due.Select(e => e.Id).ToHashSet();
        var steps = due.Select(e => (Entry: e, Step: TeamPrep.Restore(e, data, locks, batch))).ToList();
        foreach (var (e, step) in steps.Where(s => s.Step.Skip is not null))
            log($"autoplay: {Who(e.Id)} is left as it is ({step.Skip})");
        // A champion in a vault now (2026-11-17, killer8465: Incubus) cannot have its gear changed: it waits (kept on the list) and the others go on.
        var inVault = steps.Where(s => s.Step.Skip is null && s.Step.GearChanged
            && data.Champions.FirstOrDefault(c => c.Id == s.Entry.Id) is { } c && (c.InVault || c.InBathhouse)).Select(s => s.Entry.Id).ToHashSet();
        foreach (var id in inVault) log($"autoplay: {Who(id)} is in a vault: its gear is put back after it comes out");
        var go = steps.Where(s => s.Step.Skip is null && !inVault.Contains(s.Entry.Id)).ToList();
        string[] dry = dryRun ? ["--dry-run"] : [];
        static string N(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // 1. The gear: what the bot put on comes off, the champion's own pieces go back on.
        var regear = go.Where(s => s.Step.GearChanged).ToList();
        if (regear.Count > 0)
        {
            log($"autoplay: STEP putting their own gear back on: {string.Join(", ", regear.Select(s => Who(s.Entry.Id)))}");
            await RunCommand(["unequip", .. regear.Select(s => N(s.Entry.Id)), .. dry], ct);
            var withPieces = regear.Where(s => s.Step.Reequip.Count > 0).ToList();
            if (withPieces.Count > 0 && !dryRun)
            {
                (data, gd, _, _) = await Account(ct);
                var byId = data.Artifacts.ToDictionary(a => a.Id);
                var members = withPieces.Select(s => new PrepareMember(s.Entry.Id, Who(s.Entry.Id), "Restore", "its own gear back", false, null,
                    [.. s.Step.Reequip.Where(byId.ContainsKey).Select(id => new PieceMove($"{byId[id].Set} {byId[id].Slot}", null, id, byId[id].Slot))], [], [])).ToList();
                var (commands, _, problem) = Prepare.BotCommands(data, gd, "Auto Play: put back", members, ExtractorOutput, dryRun);
                if (commands is null) log($"autoplay: their own pieces were not put back on: {problem}");
                foreach (var args in commands ?? []) await RunCommand(args, ct);
            }
        }

        // 2. The place: back into the vault it came from (a vault champion that wore gear goes to the master vault with it: not built yet, see below).
        var reserve = go.Where(s => s.Entry.Place == ChampionPlace.Reserve).Select(s => s.Entry.Id).ToList();
        var master = go.Where(s => s.Entry.Place == ChampionPlace.Master && s.Entry.Before.Count == 0).Select(s => s.Entry.Id).ToList();
        var geared = go.Where(s => s.Entry.Place == ChampionPlace.Master && s.Entry.Before.Count > 0).ToList();
        if (reserve.Count > 0) await StripGear(reserve, "reserve", dryRun, ct);
        if (master.Count > 0) await StripGear(master, "master", dryRun, ct);
        foreach (var (e, _) in geared)
            log($"autoplay: {Who(e.Id)} has its own gear back and stays in the champion list: moving a geared champion into the master vault is not built yet (the vault screen must be explored first)");

        if (!dryRun)
        {
            var done = steps.Select(s => s.Entry.Id).Where(id => !inVault.Contains(id)).ToHashSet();
            TeamPrep.Save(ExtractorOutput, [.. TeamPrep.Load(ExtractorOutput).Where(e => !done.Contains(e.Id))]);
        }
        await HomeAsync(Action("after putting back"), ct);
        return $"{go.Count} champion(s) put back ({regear.Count} with their own gear, {reserve.Count + master.Count} into their vault)"
            + (steps.Count > go.Count ? $", {steps.Count - go.Count} left as they are" : "") + (dryRun ? " (dry run)" : "");
    }
}
