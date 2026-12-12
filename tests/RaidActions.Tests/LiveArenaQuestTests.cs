using RaidActions.Autoplay.Fake;
using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>12 Dec, BlackLord65: the Live Arena Advanced quests were filed as arena quests; Classic Arena was played for them and Live Arena never.</summary>
public class LiveArenaQuestTests
{
    [Fact]
    public void Live_Arena_quests_belong_to_Live_Arena_not_Classic_Arena()
    {
        var live = new QuestNeed(QuestNeedKind.ArenaWin, 1, "Win 1 ranked Live Arena battle", "Advanced", true);
        var classic = new QuestNeed(QuestNeedKind.ArenaBattle, 5, "Fight in Classic Arena 5 times", "Daily", true);
        Assert.True(StepPlan.IsLiveArena(live));
        Assert.False(StepPlan.IsLiveArena(classic));
        Assert.Contains(StepPlan.LiveArenaQuest, StepPlan.QuestKinds(LiveArenaActivity.AreaId));
        Assert.DoesNotContain(StepPlan.LiveArenaQuest, StepPlan.QuestKinds(ClassicArenaActivity.AreaId));
    }

    [Fact]
    public void Inside_its_hours_an_open_Live_Arena_quest_makes_Live_Arena_urgent()
    {
        // 12 Dec 18:14 Sydney (07:14 UTC, window 06-10 UTC), BlackLord65: energy over its cap took every pick, the quest's window closed first.
        var host = new FakeHost(new DateTime(2026, 12, 12, 7, 14, 0, DateTimeKind.Utc)) { Settings = new AutoplaySettings { Enabled = true, Quests = new QuestSettings { Enabled = true } } };
        var ctx = new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add);
        var live = new LiveArenaActivity(null!);
        Assert.False(((IActivity)live).Urgent(ctx));
        ctx.QuestNeeds = [new QuestNeed(QuestNeedKind.ArenaWin, 1, "Win 1 ranked Live Arena battle", "Advanced", true)];
        Assert.True(((IActivity)live).Urgent(ctx));
        host.UtcNow = new DateTime(2026, 12, 12, 11, 0, 0, DateTimeKind.Utc);   // closed (10-12 UTC)
        Assert.False(((IActivity)live).Urgent(ctx));
    }
}

public class FactionWarsCvcTimeTests
{
    [Fact]
    public void While_Clan_vs_Clan_runs_Faction_Wars_waits_for_20_00_Sydney()
    {
        var on = new RaidActions.Autoplay.CvcStatus(RaidActions.Autoplay.CvcPhase.Started, DateTime.UtcNow);
        // 12 Dec 2026, Sydney UTC+11: 03:00 UTC = 14:00 Sydney (waits until 09:00 UTC); 10:00 UTC = 21:00 (plays); 23:00 UTC = 10:00 next day (plays).
        Assert.Equal(new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc), FactionWarsActivity.CvcWait(on, new DateTime(2026, 12, 12, 3, 0, 0, DateTimeKind.Utc)));
        Assert.Null(FactionWarsActivity.CvcWait(on, new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc)));
        Assert.Null(FactionWarsActivity.CvcWait(on, new DateTime(2026, 12, 12, 23, 0, 0, DateTimeKind.Utc)));
        Assert.Null(FactionWarsActivity.CvcWait(null, new DateTime(2026, 12, 12, 3, 0, 0, DateTimeKind.Utc)));
    }
}
