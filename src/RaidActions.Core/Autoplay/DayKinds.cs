namespace RaidActions.Autoplay;

/// <summary>
/// The owner's four kinds of things the bot does (bot round 28, 26 Nov: "the bot is showing stuff wrong for what is done and what is not done"):
/// <list type="bullet">
/// <item><b>Endless</b>: tokens and keys that generate by time (Classic Arena, Tag Team Arena, Clan Boss), energy, rewards to collect. Never done and never to do: a short status
/// (what can be spent now, when the next comes, "keeping up", or "unable: ...").</item>
/// <item><b>Limited</b>: an allowance that comes once a day or week and is used up (Faction Wars crypts, Iron Twins, Live Arena, Doom Tower, Cursed City, Hydra, Chimera):
/// done when the allowance is used, to do with what is left, unable with the reason (off in settings, account level, locked, held).</item>
/// <item><b>Daily chores</b> (owner, later on 26 Nov: "tasks the bot does each day, like gear clean-up, should have their own level of visibility"): the bot's own
/// once-a-day jobs (gear clean-up, gear upgrades, market shards, clan check-in, inbox items in their last day, playtime gifts, red-dot claims, the account read): done
/// (when, and what it did: "sold 4 pieces"), not done yet (the next time), or unable (why).</item>
/// <item><b>Missions</b>: the village's current missions (progress).</item>
/// <item><b>Quests</b>: Daily, Weekly, Monthly and Advanced, each quest done / to do / unable, and the tab's reward.</item>
/// </list>
/// Pure: the engine stamps each day item (<see cref="Stamp"/>) before it goes into the record.
/// </summary>
public static class DayKinds
{
    public const string Endless = "Endless", Limited = "Limited", Chores = "Chores", Missions = "Missions", Quests = "Quests";

    /// <summary>An Endless item's status starts with this when the bot cannot play the area now (the reason follows).</summary>
    public const string UnablePrefix = "unable: ";

    /// <summary>
    /// What each Limited area gets and when (the allowances of the game as far as the bot knows them; the account's own key counts are read live, so these are for the words,
    /// not for the arithmetic). Faction Wars: 12 keys per open crypt at the UTC reset, +6 from the daily Tag Team quest (history snapshots, round 25; the keys neither
    /// regenerate nor carry over). Live Arena: 5 tokens a day and 5 more once the first 5 are used (owner, 26 Nov). Hydra and Chimera: keys for the week's Clash.
    /// Doom Tower and Cursed City: keys that come back on the game's own schedule. Iron Twins: Fortress keys.
    /// </summary>
    public static string Allowance(string areaId) => areaId switch
    {
        "faction-wars" => "12 keys per open crypt a day (+6 for the Tag Team quest)",
        "live-arena" => "5 tokens a day, 5 more after the first 5",
        "hydra" => "keys for the week's Clash",
        "chimera" => "keys for the week's Clash",
        "doom-tower" => "keys on the game's schedule",
        "cursed-city" => "keys on the game's schedule",
        "iron-twins" => "Fortress keys",
        _ => "",
    };

    /// <summary>The Live Arena's daily tokens: 5, and 5 more after the first 5 are used.</summary>
    public const int LiveArenaPerDay = 10;

    /// <summary>The kind of an area's items (by the area's id).</summary>
    public static string AreaKind(string areaId) => areaId switch
    {
        "classic-arena" or "tag-arena" or "clan-boss" or "energy" => Endless,
        "chores" or "free-rewards" or "account" => Chores,
        _ => Limited,
    };

    /// <summary>The kind of one item: Iron Twins (an Energy row that spends Fortress keys) is Limited, a refill of the inbox is a collection (Endless), else the area decides.</summary>
    public static string KindOf(DayItem i)
    {
        if (i.Group == "Inbox") return Chores;
        if (i.Id.StartsWith("energy:iron", StringComparison.Ordinal)) return Limited;
        var area = i.Id.Split(':')[0];
        return area == "refill" ? Chores : AreaKind(area);
    }

    /// <summary>A reason that says the area is locked (the game's lock overlay, a level, "not open yet"), with the account's level when it is known.</summary>
    public static string LockedWords(string? reason, int level)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "locked";
        var r = reason.Trim();
        var locked = r.Contains("locked", StringComparison.OrdinalIgnoreCase) || r.Contains("not open yet", StringComparison.OrdinalIgnoreCase) || r.Contains("reach level", StringComparison.OrdinalIgnoreCase);
        return locked && level > 0 && !r.Contains("level", StringComparison.OrdinalIgnoreCase) ? $"{r} (account level {level})" : r;
    }

    /// <summary>
    /// The item as the day record keeps it: its kind, and for an Endless item a short status. A Limited item keeps its state and counts (the areas report them in the game's units)
    /// with the reason in words; the Live Arena's counts come from its tokens (5 + 5 a day).
    /// </summary>
    public static DayItem Stamp(DayItem i, IActivity a, PlayContext ctx)
    {
        var kind = KindOf(i);
        if (kind == Limited) return StampLimited(i, a, ctx);
        if (kind == Chores) return i with { Kind = Chores, Status = i.Status ?? ChoreStatus(i) };
        return i with { Kind = Endless, Status = EndlessStatus(i, a, ctx), NextUtc = NextOf(i, ctx) };
    }

    private static DayItem StampLimited(DayItem i, IActivity a, PlayContext ctx)
    {
        if (i.Id == "live-arena" && ctx.Resource("LiveArenaToken") is { } tokens)
        {
            var have = (int)Math.Floor(tokens);
            if (i.Done >= LiveArenaPerDay) return i with { Kind = Limited, State = DayState.Done, Left = 0, Reason = $"all {LiveArenaPerDay} tokens of the day used" };
            if (have > 0) return i with { Kind = Limited, State = DayState.Todo, Left = have, Reason = null };
            return i with
            {
                Kind = Limited, State = i.Done > 0 ? DayState.Done : DayState.Cannot, Left = 0,
                Reason = i.Done > 0 ? "no token left (5 a day, 5 more after the first 5)" : "no token now (5 a day, 5 more after the first 5)",
            };
        }
        var reason = i.State == DayState.Cannot && !string.IsNullOrWhiteSpace(i.Reason) ? LockedWords(i.Reason, ctx.Day.Level) : i.Reason;
        return i with { Kind = Limited, Reason = reason };
    }

    /// <summary>A daily chore's status when its area gave none: what it did, "not done yet", or why it cannot.</summary>
    private static string ChoreStatus(DayItem i) => i.State switch
    {
        DayState.Done => i.Done > 0 ? $"done ({i.Done})" : "done",
        DayState.Cannot => UnablePrefix + (string.IsNullOrWhiteSpace(i.Reason) ? "nothing can be done now" : i.Reason),
        _ => "not done yet",
    };

    private static string EndlessStatus(DayItem i, IActivity a, PlayContext ctx)
    {
        var area = i.Id.Split(':')[0];
        // Held for hours (locked, no team, repeated errors): the area cannot play now.
        if (ctx.Held(a.Id) is { } held && held.Until - ctx.Utc >= AutoplayEngine.LongHold) return UnablePrefix + LockedWords(held.Why, ctx.Day.Level);
        switch (area)
        {
            case "classic-arena" or "tag-arena":
            {
                var unit = area == "tag-arena" ? "Tag Team tokens" : "tokens";
                string? why = null;
                try { why = a.Decide(ctx).Why; } catch (Exception e) when (e is not OperationCanceledException) { }
                if (i.Left > 0) return $"{i.Left} {(i.Left == 1 ? unit.TrimEnd('s') : unit)} to spend";
                if (why is not null && why.Contains("nobody", StringComparison.OrdinalIgnoreCase)) return UnablePrefix + "no opponent under the power limit";
                if (i.Reason == "the daily limit") return "keeping up (the daily limit is used)";
                return i.Left < 0 ? "keeping up" : "keeping up (no token now)";
            }
            case "clan-boss":
                return i.Left > 0 ? $"{i.Left} {(i.Left == 1 ? "key" : "keys")} to spend" : i.Left < 0 ? "keeping up" : "keeping up (no key now)";
            case "energy":
                return i.State == DayState.Cannot ? UnablePrefix + (i.Reason ?? "not open today") : i.Done > 0 ? $"keeping up ({i.Done} {(i.Done == 1 ? "run" : "runs")} today)" : "keeping up";
            default:
                return "keeping up";
        }
    }

    private static DateTime? NextOf(DayItem i, PlayContext ctx)
    {
        if (i.Id == "classic-arena" && ctx.Clocks["Token"].Out() is { NextUtc: { } nt } && nt > ctx.Utc) return nt;
        return null;
    }

    /// <summary>
    /// The items of an area that is switched off in the settings: Limited ones say "unable: switched off in settings" (an Endless one the same), so the list shows why nothing is
    /// planned there.
    /// </summary>
    public static DayItem Off(IActivity a, DateTime utc) =>
        new(a.Id + ":off", "Areas", AutoplayEngine.Say(a.Name), DayState.Cannot, 0, 0, "switched off in settings", utc, AreaKind(a.Id),
            AreaKind(a.Id) is Endless or Chores ? UnablePrefix + "switched off in settings" : null);
}
