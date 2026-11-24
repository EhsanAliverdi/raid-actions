using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 5: Cursed City team searches leave out champions the level cannot take.</summary>
public class BotRound5Tests
{
    private static ChampionOut Champ(int id, string faction, int level = 60, double power = 100) => new(id, id, id, $"C{id}", "Epic", faction, "Force", "Attack", level, 0, 6, 0, 0, 0, null,
        false, false, false, power, [], [], [], [], [], id);

    private static CcCondition Only(params string[] factions) => new(1, 1, 5, null, null, null, null, null, null, null, [.. factions], [], [], []);

    private static readonly IReadOnlySet<int> None = new HashSet<int>();

    [Fact]
    public void The_pool_keeps_only_champions_that_meet_the_criterion()
    {
        var champs = new[] { Champ(1, "Knights Revenant", power: 50), Champ(2, "Sylvan Watchers", power: 90), Champ(3, "Dark Elves", power: 999), Champ(4, "Knights Revenant", power: 70) };
        var pool = CursedCitySearchPool.From(champs, Only("Knights Revenant", "Sylvan Watchers"), None, None);
        Assert.Equal([2, 4, 1], pool);
    }

    [Fact]
    public void The_pool_leaves_out_locked_and_disabled_champions()
    {
        var champs = new[] { Champ(1, "Dark Elves", power: 10), Champ(2, "Dark Elves", power: 20), Champ(3, "Dark Elves", power: 30), Champ(4, "Dark Elves", power: 40) };
        var pool = CursedCitySearchPool.From(champs, null, new HashSet<int> { 4 }, new HashSet<int> { 2 });
        Assert.Equal([3, 1], pool);
    }

    [Fact]
    public void No_criterion_and_no_locks_leaves_the_search_its_own_pool()
        => Assert.Null(CursedCitySearchPool.From([Champ(1, "Dark Elves")], null, None, None));

    [Fact]
    public void The_pool_is_capped_and_prefers_level_40_plus()
    {
        var champs = Enumerable.Range(1, 30).Select(i => Champ(i, "Dark Elves", power: i)).Append(Champ(99, "Dark Elves", level: 10, power: 5000)).ToList();
        var pool = CursedCitySearchPool.From(champs, null, new HashSet<int> { 30 }, None)!;
        Assert.Equal(CursedCitySearchPool.Size, pool.Count);
        Assert.DoesNotContain(99, pool);
        Assert.Equal(29, pool[0]);
    }

    [Fact]
    public async Task A_refused_team_is_searched_again_not_played_from_the_old_search()
    {
        var start = new DateTime(2026, 11, 25, 1, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start)
        {
            Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, CursedCity = new CursedCityPlaySettings { Enabled = true } },
        };
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromMinutes(20)) h.Stop = true; };
        var game = new FakeCursedCityGame { Keys = 1, Forecast = 0.9 };
        game.Levels.Add(new FakeCursedCityGame.Level { Number = 8, Team = [(1, false), (4, false)], Open = true });
        game.RefuseFirstFight.Add(8);
        var engine = new AutoplayEngine([new CursedCityActivity(game) { SearchGrace = TimeSpan.Zero }], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Equal([(8, true), (8, true)], game.Simulations);
        Assert.Contains("refused 8", game.Calls);
    }

    // ----- status words

    [Fact]
    public void Stage_ids_become_the_games_names()
    {
        var dragon = new StageCostOut(5206106, "Dungeon", "DragonsLair", "Dragon's Lair", "Hard", 6, new());
        var story = new StageCostOut(1012, "Story", "Chapter12", "Chapter 12", "Brutal", 3, new());
        var tower = new StageCostOut(7001, "DoomTower", "Amber", "Amber Tower", "None", 120, new());
        Assert.Equal("Dragon's Lair Hard 6", StageNames.Of(dragon));
        Assert.Equal("Campaign Chapter 12 Brutal stage 3", StageNames.Of(story));
        Assert.Equal("Doom Tower Amber Tower floor 120", StageNames.Of(tower));
        Assert.Equal("Dragon's Lair Hard 6", StageNames.Of([dragon, story], 5206106));
        Assert.Null(StageNames.Of([dragon], 1));
        Assert.Null(StageNames.Of(null, 1));
    }

    [Fact]
    public void Areas_are_said_as_a_player_says_them_and_steps_lose_their_log_prefix()
    {
        Assert.Equal("Daily upkeep", AutoplayEngine.Say("Chores"));
        Assert.Equal("Spending energy", AutoplayEngine.Say("Energy"));
        Assert.Equal("Cursed City", AutoplayEngine.Say("Cursed City"));
        Assert.Equal("going to Dragon's Lair Hard 6", AutoplayEngine.PlainStep("STEP going to Dragon's Lair Hard 6"));
        Assert.Equal("going home", AutoplayEngine.PlainStep("autoplay: STEP going home"));
        var (now, _) = AutoplayEngine.StatusWords("playing", "STEP going to Campaign 12", "", null, "Spending energy", null);
        Assert.Equal("Spending energy: going to Campaign 12", now);
    }
}
