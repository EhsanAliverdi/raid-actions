using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 30: the energy order (quest rows, key rows, the owner's rows, food, surplus) and the plan of the day for the app.</summary>
public class BotRound30Tests
{
    private static EnergyTarget Row(string id, string region = "DragonsLair", bool food = false, int? stage = 5, string area = "Dungeon")
        => new() { Id = id, Area = area, Region = region, Difficulty = "Normal", Stage = stage, Food = food };

    private static EnergyWorld World(Dictionary<string, int>? runs = null, double energy = 100, double keys = 6, IReadOnlySet<string>? closed = null) => new(
        new Dictionary<string, double> { ["Energy"] = energy, [EnergyPlanner.FortressKey] = keys }, [], [], runs ?? [], null, 2, 0, true, null, null, closed);

    private static QuestNeed ForceKeepMission() => new(QuestNeedKind.DungeonBoss, 1, "Clear Stage 3 of the Force Keep", "Mission", true, "ForceKeep", 3);

    [Fact]
    public void Groups_follow_the_owners_rule()
    {
        Assert.Equal(EnergyGroup.Quest, EnergyPlanOrder.GroupOf(Row("quest-dungeon-ForceKeep", "ForceKeep")));
        Assert.Equal(EnergyGroup.Keys, EnergyPlanOrder.GroupOf(Row("iron", EnergyPlaces.AnyIronTwins)));
        Assert.Equal(EnergyGroup.List, EnergyPlanOrder.GroupOf(Row("lair")));
        Assert.Equal(EnergyGroup.Food, EnergyPlanOrder.GroupOf(Row("farm", food: true)));
        Assert.Equal(EnergyGroup.Surplus, EnergyPlanOrder.GroupOf(Row("farm-surplus", food: true)));
        Assert.True(EnergyPlanOrder.Rank(Row("quest-x")) < EnergyPlanOrder.Rank(Row("iron", EnergyPlaces.AnyIronTwins)));
        Assert.True(EnergyPlanOrder.Rank(Row("lair")) < EnergyPlanOrder.Rank(Row("farm", food: true)));
    }

    [Fact]
    public void The_planner_plays_a_quest_row_before_the_key_row_before_the_list_and_the_food_last()
    {
        var targets = new List<EnergyTarget>
        {
            Row("farm", food: true), Row("lair"), Row("iron", "VoidDoubleAscendDungeon"), Row("quest-dungeon-ForceKeep", "ForceKeep"), Row("farm-surplus", food: true),
        };
        var plan = EnergyPlanner.Plan(new EnergyPlaySettings { Enabled = true, Targets = targets }, World(), EnergyPlanOrder.Rank);
        Assert.Equal(["quest-dungeon-ForceKeep", "iron", "lair", "farm", "farm-surplus"], plan.Rows.Select(r => r.Target.Id).ToArray());
        Assert.Equal("quest-dungeon-ForceKeep", plan.Run!.Target.Id);
    }

    [Fact]
    public void Without_a_rank_the_old_order_stands()
    {
        var targets = new List<EnergyTarget> { Row("lair"), Row("iron", "VoidDoubleAscendDungeon"), Row("quest-x", "ForceKeep") };
        var plan = EnergyPlanner.Plan(new EnergyPlaySettings { Enabled = true, Targets = targets }, World());
        Assert.Equal("iron", plan.Rows[0].Target.Id);
    }

    [Fact]
    public void A_reason_names_the_quest_and_that_the_place_is_open()
    {
        var closed = new HashSet<string>();
        var reason = EnergyPlanOrder.Reason(Row("quest-dungeon-ForceKeep", "ForceKeep"), [ForceKeepMission()], new DateTime(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc), closed);
        Assert.Contains("mission", reason);
        Assert.Contains("Clear Stage 3 of the Force Keep", reason);
        Assert.Contains("Force Keep is open today", reason);
    }

    [Fact]
    public void An_iron_twins_row_names_the_fortress_of_the_day()
    {
        // 26 Nov 2026 is a Thursday: Spirit is open; the others are shut by the game's table.
        var utc = new DateTime(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);
        var reason = EnergyPlanOrder.Reason(Row("iron", EnergyPlaces.AnyIronTwins), [], utc, DungeonOpenDays.ClosedOn(utc));
        Assert.Contains("Iron Twins (Spirit)", reason);
        Assert.DoesNotContain("Iron Twins (Void)", reason);
    }

    private static EnergyToday Build(IReadOnlyList<EnergyRowState> rows, string? current = null, Dictionary<string, int>? runs = null,
        Dictionary<string, (double, string)>? spent = null, IReadOnlyList<(string, string, string)>? skipped = null, Dictionary<string, string>? labels = null) =>
        EnergyTodayBuilder.Build(new EnergyTodayInput(new DateTime(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc), rows, current, runs ?? [], spent ?? [], labels ?? [], skipped ?? [], [], new HashSet<string>()));

    [Fact]
    public void The_day_plan_puts_live_rows_first_then_skipped_then_done_and_marks_the_row_in_progress()
    {
        var rows = new List<EnergyRowState>
        {
            new(Row("a"), 5, "Energy", 20, 3, "done today (3 of 3)"),
            new(Row("b"), 5, "Energy", 20, 0, "next"),
            new(Row("c", "ForceKeep"), null, "Energy", null, 0, "every one is closed today"),
            new(Row("d"), 5, "Energy", 20, 0, "after the rows above"),
            new(Row("off"), 5, "Energy", null, 0, "off"),
        };
        var plan = Build(rows, current: "b", runs: new() { ["a"] = 3 }, spent: new() { ["a"] = (60, "Energy") });
        Assert.Equal(["b", "d", "c", "a"], plan.Rows.Select(r => r.Id).ToArray());
        Assert.Equal(["in progress", "later", "skipped", "done"], plan.Rows.Select(r => r.State).ToArray());
        Assert.Equal((3, 60d), (plan.Rows[3].Runs, plan.Rows[3].Spent));
        Assert.Contains("closed", plan.Rows[2].Why);
        Assert.Equal("2026-11-26", plan.Date);
    }

    [Fact]
    public void A_quest_row_that_played_and_left_the_plan_is_done_with_its_runs()
    {
        var plan = Build([new(Row("b"), 5, "Energy", 20, 0, "next")], runs: new() { ["quest-dungeon-any"] = 2 }, spent: new() { ["quest-dungeon-any"] = (16, "Energy") },
            labels: new() { ["quest-dungeon-any"] = "Dragon's Lair Normal stage 1" });
        var done = plan.Rows.Last();
        Assert.Equal(("quest-dungeon-any", "done", 2, 16d, "quest"), (done.Id, done.State, done.Runs, done.Spent, done.Group));
        Assert.Equal("Dragon's Lair Normal stage 1", done.Label);
    }

    [Fact]
    public void A_quest_row_set_aside_is_listed_as_skipped_with_why()
    {
        var plan = Build([new(Row("b"), 5, "Energy", 20, 0, "next")], skipped: [("quest-dungeon-ForceKeep", "Force Keep Normal stage 3", "Force Keep is closed today")]);
        var s = plan.Rows.Single(r => r.State == "skipped");
        Assert.Equal("Force Keep is closed today", s.Why);
    }

    [Fact]
    public void A_waiting_row_is_waiting_not_skipped()
    {
        var plan = Build([new(Row("b"), 5, "Energy", 20, 0, "waiting for Energy: 5 of 20")]);
        Assert.Equal("waiting", plan.Rows[0].State);
    }

    [Fact]
    public void The_plan_file_round_trips()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot30-" + Guid.NewGuid().ToString("N"));
        try
        {
            var plan = Build([new(Row("b"), 5, "Energy", 20, 0, "next")]);
            plan.Save(dir);
            var back = EnergyToday.Load(dir)!;
            Assert.Equal("2026-11-26", back.Date);
            Assert.Equal("b", back.Rows[0].Id);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static readonly DateTime Start = new(2026, 11, 26, 1, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_engine_writes_the_plan_with_a_finished_row_crossed_at_the_end_and_a_new_day_starts_clean()
    {
        var host = new RaidActions.Autoplay.Fake.FakeHost(Start)
        {
            Settings = new AutoplaySettings
            {
                Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 },
                Energy = new EnergyPlaySettings { Enabled = true, Targets = [new EnergyTarget { Id = "lair", Stage = 2, RunsPerDay = 2 }, new EnergyTarget { Id = "other", Region = "IceGolemCave", Stage = 2 }] },
            },
        };
        host.OnDelay = h => { if (h.UtcNow - Start >= TimeSpan.FromHours(2)) h.Stop = true; };
        var game = new RaidActions.Autoplay.Fake.FakeEnergyGame(() => host.UtcNow) { Energy = 300 };
        var engine = new AutoplayEngine([new EnergyActivity(game)], new RaidActions.Autoplay.Fake.FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        var plan = host.EnergyTodayPlan!;
        Assert.Equal("2026-11-26", plan.Date);
        var lair = plan.Rows.Single(r => r.Id == "lair");
        Assert.Equal(("done", 2), (lair.State, lair.Runs));
        Assert.True(lair.Spent > 0);
        Assert.Equal("lair", plan.Rows[^1].Id);
        Assert.Equal("other", plan.Rows[0].Id);
    }
}
