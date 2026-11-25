using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;

namespace RaidActions.Tests;

/// <summary>Bot round 11: the engine per area (Forecast API behind the gates), its setting and the candidate ranking (docs/BOT-ROUNDS.md).</summary>
public class BotRound11Tests
{
    [Theory]
    [InlineData(EngineChoice.Dungeon, 0, EngineKind.New)]
    [InlineData(EngineChoice.Campaign, 0, EngineKind.New)]
    [InlineData(CursedCityActivity.AreaId, 0, EngineKind.New)]
    [InlineData(FactionWarsActivity.AreaId, 0, EngineKind.New)]
    [InlineData("clan-boss", 0, EngineKind.New)]
    [InlineData(DoomTowerActivity.AreaId, 30, EngineKind.New)]
    [InlineData(DoomTowerActivity.AreaId, 50, EngineKind.New)]
    [InlineData(DoomTowerActivity.AreaId, 40, EngineKind.Old)]   // the wave-3 opening the engine does not play yet
    [InlineData("hydra", 0, EngineKind.Old)]
    [InlineData("arena", 0, EngineKind.Old)]
    public void The_defaults_use_the_new_engine_except_floor_40_hydra_and_arenas(string area, int floor, EngineKind expected) =>
        Assert.Equal(expected, EngineChoice.For(new BotOptions(), area, floor));

    [Fact]
    public void The_options_file_switches_an_area_and_a_bad_word_keeps_the_default()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bot11-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BotOptions.PathIn(dir))!);
            File.WriteAllText(BotOptions.PathIn(dir), """{ "EngineFactionWars": "old", "EngineDoomTower": "new", "EngineCursedCity": "banana", "DoomTowerOldFloors": [40, 80] }""");
            var o = BotOptions.Load(dir);
            Assert.Equal(EngineKind.Old, EngineChoice.For(o, FactionWarsActivity.AreaId));
            Assert.Equal(EngineKind.New, EngineChoice.For(o, DoomTowerActivity.AreaId, 40));   // "new" ignores the floor list
            Assert.Equal(EngineKind.New, EngineChoice.For(o, CursedCityActivity.AreaId));
            Assert.Equal(EngineKind.New, EngineChoice.For(o, EngineChoice.Dungeon));
            Assert.Equal([40, 80], o.DoomTowerOldFloors);
            Assert.Equal(EngineKind.Old, EngineChoice.For(new BotOptions { EngineDoomTower = "AUTO", DoomTowerOldFloors = [80] }, DoomTowerActivity.AreaId, 80));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void The_words_name_the_engine_and_the_win_rate()
    {
        Assert.Equal("(new engine, 92% win)", EngineChoice.Words("new engine", 0.92));
        Assert.Equal("(old engine, 5% win)", new EngineScore(0.05, "old engine", "x").Words);
    }

    [Fact]
    public void The_best_candidate_by_the_engine_wins_and_candidates_without_an_answer_are_skipped()
    {
        double[] rates = [0.50, 0.90, 0.95];
        var (i, score, fromEngine) = EngineChoice.Best(3, (k, _) => k == 2 ? null : new EngineScore(rates[k], "new engine", "x"), null, () => 0);
        Assert.True(fromEngine);
        Assert.Equal(1, i);
        Assert.Equal(0.90, score!.Rate);
    }

    [Fact]
    public void No_answer_at_all_keeps_the_old_searchs_first_candidate()
    {
        var (i, score, fromEngine) = EngineChoice.Best(4, (_, _) => null, 40, () => 0);
        Assert.False(fromEngine);
        Assert.Equal(0, i);
        Assert.Null(score);
    }

    [Fact]
    public void The_time_budget_is_shared_by_the_candidates_still_to_do()
    {
        var seen = new List<double?>();
        var clock = 0.0;
        EngineChoice.Best(4, (_, left) => { seen.Add(left); clock += 10; return new EngineScore(0.5, "new engine", "x"); }, 40, () => clock);
        Assert.Equal([10.0, 10.0, 10.0, 10.0], seen);
        seen.Clear(); clock = 39;
        EngineChoice.Best(2, (_, left) => { seen.Add(left); return null; }, 40, () => clock);
        Assert.Equal([0.5, 1.0], seen);   // 1 s left over 2 teams: half a second each at least, then the rest
        seen.Clear();
        EngineChoice.Best(2, (_, left) => { seen.Add(left); return null; }, null, () => 0);
        Assert.All(seen, s => Assert.Null(s));
    }

    [Theory]
    [InlineData("Story", "x", PushEngine.New)]
    [InlineData("Dungeon", "DragonsLair", PushEngine.New)]
    [InlineData("Dungeon", "SpiderCave", PushEngine.None)]
    public void The_push_gate_uses_the_new_engine_by_default(string area, string region, PushEngine expected) =>
        Assert.Equal(expected, PushGate.EngineFor(area, region));

    [Fact]
    public void The_push_gate_follows_the_options_and_the_old_simulator_stands_behind_the_new_one()
    {
        var old = new BotOptions { EngineDungeon = "old", EngineCampaign = "old" };
        Assert.Equal(PushEngine.Old, PushGate.EngineFor("Dungeon", "DragonsLair", old));
        Assert.Equal(PushEngine.Old, PushGate.EngineFor("Story", "x", old));
        Assert.Equal(PushEngine.None, PushGate.EngineFor("Dungeon", "SpiderCave", old));
        Assert.Equal(0.7, PushGate.Decisive(PushEngine.New, new PushForecast(0.7, null, "x")));
        Assert.Equal(0.4, PushGate.Decisive(PushEngine.New, new PushForecast(0.7, 0.4, "x")));
        Assert.Null(PushGate.Decisive(PushEngine.Old, new PushForecast(null, 0.4, "x")));
    }
}
