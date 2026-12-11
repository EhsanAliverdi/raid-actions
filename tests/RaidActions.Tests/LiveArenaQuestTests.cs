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
}
