using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Food rank-ups (2026-12-07): grades 1-2 Fast Rank Up, grades 3-4 by hand; food rules, failure handling, summary lines.</summary>
public class FoodRankUpRunnerTests
{
    private static ChampionOut Hero(int id, int rank, int level, string rarity = "Common", bool locked = false) =>
        new(id, 100 + id, 100, $"Hero {id}", rarity, "BannerLords", "Force", "Attack", level, 0, rank, 0, 0, 0, null, locked, false, false, null,
            [], [], [], [], [], 0);

    private sealed class Screens(List<ChampionOut> roster) : IRankUpScreens
    {
        public List<string> Calls { get; } = [];
        public HashSet<int> Failing { get; } = [];
        public List<ChampionOut> Roster { get; } = roster;
        public Task<int> FastAsync(IReadOnlyList<RankUpPlan> plans, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct)
        {
            Calls.Add("fast " + string.Join(",", plans.Select(p => p.HeroId)));
            foreach (var p in plans) Up(p);
            return Task.FromResult(plans.Count);
        }
        public Task<bool> ManualAsync(RankUpPlan plan, bool dryRun, CancellationToken ct)
        {
            Calls.Add("manual " + plan.HeroId);
            if (Failing.Contains(plan.HeroId)) throw new PlayStopException("the Tavern did not open");
            if (dryRun) return Task.FromResult(false);
            Up(plan);
            return Task.FromResult(true);
        }
        private void Up(RankUpPlan p)
        {
            Roster.RemoveAll(c => p.FoodIds.Contains(c.Id));
            var i = Roster.FindIndex(c => c.Id == p.HeroId);
            Roster[i] = Roster[i] with { Rank = Roster[i].Rank + 1, Level = 1 };
        }
        public Task<IReadOnlyList<ChampionOut>> ChampionsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ChampionOut>>([.. Roster]);
        public Task FinishAsync(CancellationToken ct) { Calls.Add("finish"); return Task.CompletedTask; }
    }

    private static IReadOnlySet<int> Pool(Screens s) => s.Roster.Select(c => c.Id).ToHashSet();

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void Grades_3_and_4_are_manual_1_and_2_fast(int grade, bool manual) => Assert.Equal(manual, FoodRankUpRunner.IsManual(grade));

    [Fact]
    public async Task Routes_each_grade_to_its_path_and_never_fast_for_3_and_4()
    {
        var s = new Screens([Hero(1, 1, 10), Hero(2, 1, 1), Hero(3, 3, 30), Hero(4, 3, 1), Hero(5, 3, 1), Hero(6, 3, 1), Hero(7, 4, 40), Hero(8, 4, 1), Hero(9, 4, 1), Hero(10, 4, 1), Hero(11, 4, 1)]);
        var log = new List<string>();
        var done = await FoodRankUpRunner.RunAsync(s, [new(1, 1, [2]), new(3, 3, [4, 5, 6]), new(7, 4, [8, 9, 10, 11])], Pool(s), false, log.Add, default);
        Assert.Equal(3, done);
        Assert.Equal(["fast 1", "manual 3", "manual 7", "finish"], s.Calls);
        Assert.Equal(4, s.Roster.First(c => c.Id == 3).Rank);
        Assert.Contains(log, l => l.Contains("grade 3 (manual): at max before 1, ranked 1, left 0"));
        Assert.Contains(log, l => l.Contains("grade 1 (Fast Rank Up): at max before 1, ranked 1, left 0"));
    }

    [Fact]
    public void Food_rules_refuse_rare_locked_levelled_and_other_rank()
    {
        var roster = new List<ChampionOut> { Hero(3, 3, 30), Hero(4, 3, 1), Hero(5, 3, 1, "Rare"), Hero(6, 3, 1, locked: true), Hero(7, 3, 5), Hero(8, 2, 1), Hero(9, 3, 1, "Uncommon"), Hero(10, 3, 20) };
        var pool = roster.Select(c => c.Id).ToHashSet();
        Assert.Null(FoodRankUpRunner.Refuse(new(3, 3, [4, 9]), roster, pool));
        Assert.Contains("Rare", FoodRankUpRunner.Refuse(new(3, 3, [4, 5]), roster, pool));
        Assert.Contains("locked", FoodRankUpRunner.Refuse(new(3, 3, [6]), roster, pool));
        Assert.Contains("level 5", FoodRankUpRunner.Refuse(new(3, 3, [7]), roster, pool));
        Assert.Contains("rank 2", FoodRankUpRunner.Refuse(new(3, 3, [8]), roster, pool));
        Assert.Contains("not in the food pool", FoodRankUpRunner.Refuse(new(3, 3, [4]), roster, pool.Where(i => i != 4).ToHashSet()));
        Assert.Contains("maximum", FoodRankUpRunner.Refuse(new(10, 3, [4]), roster, pool));
        Assert.Contains("own food", FoodRankUpRunner.Refuse(new(3, 3, [3]), roster, pool));
        Assert.Contains("no food", FoodRankUpRunner.Refuse(new(3, 3, []), roster, pool));
        Assert.Contains("not food", FoodRankUpRunner.Refuse(new(3, 3, [4]), roster, pool.Where(i => i != 3).ToHashSet()));
    }

    [Fact]
    public async Task A_refused_entry_is_left_without_touching_the_game_and_the_pass_goes_on()
    {
        var s = new Screens([Hero(3, 3, 30), Hero(4, 3, 1, "Rare"), Hero(13, 3, 30), Hero(14, 3, 1), Hero(15, 3, 1)]);
        var log = new List<string>();
        var done = await FoodRankUpRunner.RunAsync(s, [new(3, 3, [4]), new(13, 3, [14, 15])], Pool(s), false, log.Add, default);
        Assert.Equal(1, done);
        Assert.Equal(["manual 13", "finish"], s.Calls);
        Assert.Contains(log, l => l.Contains("at max before 2, ranked 1, left 1") && l.Contains("Rare"));
    }

    [Fact]
    public async Task A_failed_entry_is_logged_and_the_next_one_is_tried_and_a_success_resets_the_count()
    {
        var s = new Screens([Hero(3, 3, 30), Hero(4, 3, 1), Hero(13, 3, 30), Hero(14, 3, 1), Hero(23, 3, 30), Hero(24, 3, 1), Hero(33, 3, 30), Hero(34, 3, 1), Hero(43, 3, 30), Hero(44, 3, 1)]);
        s.Failing.Add(3); s.Failing.Add(13); s.Failing.Add(33);
        var log = new List<string>();
        var done = await FoodRankUpRunner.RunAsync(s, [new(3, 3, [4]), new(13, 3, [14]), new(23, 3, [24]), new(33, 3, [34]), new(43, 3, [44])], Pool(s), false, log.Add, default);
        Assert.Equal(2, done);   // fail, fail, ok (reset), fail, ok: never 3 in a row
        Assert.Contains(log, l => l.Contains("grade 3 (manual): at max before 5, ranked 2, left 3") && l.Contains("failed"));
    }

    [Fact]
    public async Task Three_failures_in_a_row_stop_the_pass_and_the_activity_pause_is_30_minutes()
    {
        var s = new Screens([.. Enumerable.Range(1, 5).SelectMany(i => new[] { Hero(i * 10, 3, 30), Hero(i * 10 + 1, 3, 1) })]);
        foreach (var i in Enumerable.Range(1, 5)) s.Failing.Add(i * 10);
        var log = new List<string>();
        var plans = Enumerable.Range(1, 5).Select(i => new RankUpPlan(i * 10, 3, [i * 10 + 1])).ToList();
        var e = await Assert.ThrowsAsync<PlayStopException>(() => FoodRankUpRunner.RunAsync(s, plans, Pool(s), false, log.Add, default));
        Assert.Contains("3 manual rank-ups failed in a row", e.Message);
        Assert.Equal(["manual 10", "manual 20", "manual 30", "finish"], s.Calls);
        Assert.Contains(log, l => l.StartsWith("autoplay: food rank-up grade 3 (manual)", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMinutes(30), FoodRankUpRunner.PauseAfterFailure);
    }

    [Fact]
    public async Task A_dry_run_presses_nothing_and_says_what_it_would_rank()
    {
        var s = new Screens([Hero(3, 3, 30), Hero(4, 3, 1)]);
        var log = new List<string>();
        var done = await FoodRankUpRunner.RunAsync(s, [new(3, 3, [4])], Pool(s), true, log.Add, default);
        Assert.Equal(0, done);
        Assert.Equal(3, s.Roster.First(c => c.Id == 3).Rank);
        Assert.Contains(log, l => l.Contains("would rank (dry run) 1"));
    }

    [Fact]
    public void Summary_line_names_the_grade_the_counts_and_why()
    {
        Assert.Equal("autoplay: food rank-up grade 4 (manual): at max before 31, ranked 2, left 29 (27 not due; #5 failed)",
            FoodRankUpRunner.Summary(4, "manual", 31, 2, 29, ["27 not due", "#5 failed"], false));
        Assert.Equal("autoplay: food rank-up grade 3 (manual): at max before 0, ranked 0, left 0", FoodRankUpRunner.Summary(3, "manual", 0, 0, 0, [], false));
    }

    [Fact]
    public void Stuck_food_eats_its_own_grade_newest_kept_vault_eaten_first()
    {
        var roster = new List<ChampionOut>
        {
            Hero(1, 3, 30), Hero(2, 3, 30), Hero(3, 3, 30), Hero(4, 3, 30) with { InVault = true }, Hero(5, 3, 30), // one group of 4, #5 left
            Hero(6, 3, 30, "Rare"), Hero(7, 3, 12), Hero(8, 3, 30, locked: true),                                 // never eaten
            Hero(9, 4, 40), Hero(10, 4, 40), Hero(11, 4, 40), Hero(12, 4, 40),                                    // 4 of grade 4: not enough
            Hero(20, 3, 30), Hero(21, 3, 1),                                                                      // #20 is planned
        };
        var pool = roster.Select(c => c.Id).ToHashSet();
        var plans = FoodRankUpRunner.StuckPlans(roster, pool, [new RankUpPlan(20, 3, [21])]);
        var only = Assert.Single(plans);
        Assert.Equal(5, only.HeroId);
        Assert.Equal(3, only.Rank);
        Assert.Equal([4, 1, 2], only.FoodIds);
        Assert.Null(FoodRankUpRunner.Refuse(only, roster, pool));
        Assert.Contains("level 12", FoodRankUpRunner.Refuse(new(5, 3, [7, 1, 2]), roster, pool));
    }

    [Fact]
    public void Stuck_plans_stop_at_the_pass_limit()
    {
        var roster = Enumerable.Range(1, 40).Select(i => Hero(i, 3, 30)).ToList();
        Assert.Equal(FoodRankUpRunner.MaxStuckPerPass, FoodRankUpRunner.StuckPlans(roster, roster.Select(c => c.Id).ToHashSet(), []).Count);
    }
}
