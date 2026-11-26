using RaidActions.App.Input;
using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Navigation;
using RaidExtractor;
using RaidExtractor.Autoplay;
using RaidExtractor.Battle;

namespace RaidActions.Tests;

/// <summary>Bot round 36: Doom Tower plain floors (control, survivability, damage; the start gate), the quest rows' Go jump, the use-the-PC wheel line.</summary>
public class BotRound36Tests
{
    private static TowerProfile P(int id, string name, double power, double control = 0, int sustain = 0, int damage = 0, int aoe = 0) => new(id, name, power, control, sustain, damage, [], aoe);

    private static Dictionary<int, TowerProfile> By(params TowerProfile[] ps) => ps.ToDictionary(p => p.Id);

    private static RoleEvidence Ev(string text, string target, int? cd = 3, double? chance = null, bool cond = false) => new("Skill", "A2", text, chance, cd, cd, null, target, cond);

    [Fact]
    public void Aoe_stun_and_fear_weigh_most_and_often_beats_rare()
    {
        var aoeStun = DoomTowerRoles.ControlWeight("crowdControl", Ev("Stun on all enemies", "AllEnemies", cd: 3));
        var single = DoomTowerRoles.ControlWeight("crowdControl", Ev("Stun on the target", "Target", cd: 3));
        var slow = DoomTowerRoles.ControlWeight("crowdControl", Ev("Stun on all enemies", "AllEnemies", cd: 6));
        var chance = DoomTowerRoles.ControlWeight("crowdControl", Ev("Fear on all enemies", "AllEnemies", cd: 3, chance: 0.5));
        var turnMeter = DoomTowerRoles.ControlWeight("reduceTurnMeter", Ev("turn meter down on all enemies", "AllEnemies", cd: 3));
        Assert.True(aoeStun > single * 2);
        Assert.True(aoeStun > slow);
        Assert.True(aoeStun > chance);
        Assert.True(aoeStun > turnMeter);
    }

    [Fact]
    public void Pool_and_seeds_hold_two_controllers_and_a_sustain_champion_when_the_account_has_them()
    {
        var all = new List<TowerProfile>
        {
            P(1, "Stunner", 100, control: 4.5, aoe: 1), P(2, "Fearer", 90, control: 4.5, aoe: 1), P(3, "Healer", 80, sustain: 2), P(4, "Nuker", 300, damage: 2),
            P(5, "Nuker2", 280, damage: 2), P(6, "Nuker3", 270, damage: 1), P(7, "Single", 70, control: 1.5),
        };
        var pool = DoomTowerRoles.Pool(all);
        Assert.Contains(1, pool);
        Assert.Contains(2, pool);
        Assert.Contains(3, pool);
        var by = all.ToDictionary(p => p.Id);
        var seeds = DoomTowerRoles.Seeds(all);
        Assert.NotEmpty(seeds);
        foreach (var seed in seeds)
        {
            var n = DoomTowerRoles.Count(seed, by);
            Assert.True(n.Control >= 2, string.Join(",", seed));
            Assert.True(n.Sustain >= 1, string.Join(",", seed));
            Assert.Equal(5, seed.Count);
            Assert.Equal(seed.Count, seed.Distinct().Count());
        }
    }

    [Fact]
    public void One_controller_account_gets_one_in_each_seed()
    {
        var all = new List<TowerProfile> { P(1, "Stunner", 100, control: 4.5), P(2, "Healer", 80, sustain: 1), P(3, "A", 50), P(4, "B", 40), P(5, "C", 30) };
        Assert.All(DoomTowerRoles.Seeds(all), s => Assert.Contains(1, s));
    }

    [Fact]
    public void An_account_without_control_still_gets_seeds()
    {
        var all = new List<TowerProfile> { P(1, "Healer", 80, sustain: 1), P(2, "A", 50), P(3, "B", 40), P(4, "C", 30), P(5, "D", 20) };
        Assert.NotEmpty(DoomTowerRoles.Seeds(all));
    }

    [Fact]
    public void Ties_go_to_the_team_with_more_control_then_sustain_then_less_damage()
    {
        var by = By(P(1, "S1", 1, control: 4.5), P(2, "S2", 1, control: 4.5), P(3, "H", 1, sustain: 1), P(4, "N1", 1, damage: 1), P(5, "N2", 1, damage: 1), P(6, "N3", 1, damage: 1));
        var control = new TowerCandidate([1, 2, 3, 4, 5], 0.80, "control team");
        var damage = new TowerCandidate([4, 5, 6, 3, 1], 0.82, "damage team");
        // 2 points apart: a tie, control wins.
        Assert.Equal("control team", DoomTowerRoles.Choose([damage, control], by)!.Source);
        // Clearly better (12 points): the forecast wins.
        var far = new TowerCandidate([4, 5, 6, 3, 1], 0.92, "damage team");
        Assert.Equal("damage team", DoomTowerRoles.Choose([far, control], by)!.Source);
        // Equal control count and score: sustain breaks the tie.
        var noHeal = new TowerCandidate([1, 2, 4, 5, 6], 0.80, "no sustain");
        Assert.Equal("control team", DoomTowerRoles.Choose([noHeal, control], by)!.Source);
        Assert.Null(DoomTowerRoles.Choose([], by));
    }

    [Fact]
    public void Two_controllers_beat_one_big_one_when_forecasts_tie()
    {
        var by = By(P(1, "Big", 1, control: 9), P(2, "S2", 1, control: 3), P(3, "S3", 1, control: 3), P(4, "N", 1, damage: 1), P(5, "N", 1, damage: 1));
        var one = new TowerCandidate([1, 4, 5], 0.70, "one");
        var two = new TowerCandidate([2, 3, 4], 0.70, "two");
        Assert.Equal("two", DoomTowerRoles.Choose([one, two], by)!.Source);
    }

    [Fact]
    public void The_description_names_each_champions_roles_and_control_skills()
    {
        var p = new TowerProfile(1, "Stunner", 1, 4.5, 0, 0, ["Skill (A2, cooldown 3): Stun on all enemies, 1 turn"], 1);
        var lines = DoomTowerRoles.Describe([1], By(p));
        Assert.Contains(lines, l => l.StartsWith("Stunner: control 4.5 (1 AoE", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("cooldown 3", StringComparison.Ordinal) && l.Contains("Stun on all enemies", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("team roles:", StringComparison.Ordinal));
    }

    [Fact]
    public void Profile_reads_control_from_the_role_evidence()
    {
        var evidence = new RoleMatch("crowdControl", [new RoleEvidence("Mass Stun", "A2", "Stun on all enemies, 1 turn", null, 3, 4, 1, "AllEnemies")]);
        var entry = new ChampionRoleEntry(77, "Stunner", "Epic", "Orcs", "Void", [evidence], ["crowdControl", "healer"], null);
        var cat = RoleCatalogue.Of([entry]);
        var champ = new ChampionOut(5, 77, 77, "Stunner", "Epic", "Orcs", "Void", "Support", 50, 0, 6, 0, 0, 0, null, false, false, false, 1000, [], [], [], [], [], 0);
        var prof = DoomTowerRoles.Profile(champ, cat);
        Assert.Equal(1, prof.AoeControl);
        Assert.True(prof.Control >= 4.5);
        Assert.Equal(1, prof.Sustain);
        Assert.Single(prof.ControlLines);
        Assert.Contains("cooldown 3", prof.ControlLines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Floors_after_stop_at_the_next_boss_and_the_tower_end()
    {
        Assert.Equal([2, 3, 4], DoomTowerRoles.FloorsAfter(1));
        Assert.Equal([8, 9], DoomTowerRoles.FloorsAfter(7));
        Assert.Empty(DoomTowerRoles.FloorsAfter(9));
        Assert.Equal([119], DoomTowerRoles.FloorsAfter(118));
    }

    [Fact]
    public void The_gate_starts_only_above_half_and_says_why_otherwise()
    {
        var yes = DoomTowerRoles.Gate(2, 0.80, [(3, 0.9)], "A, B");
        Assert.True(yes.Start);
        Assert.Contains("wins 80%", yes.Why, StringComparison.Ordinal);
        var half = DoomTowerRoles.Gate(2, 0.50, [], "A, B");
        Assert.False(half.Start);
        var no = DoomTowerRoles.Gate(2, 0.31, [(3, 0.1)], "A, B");
        Assert.False(no.Start);
        Assert.Contains(DoomTowerRoles.NotWinText, no.Why, StringComparison.Ordinal);
        Assert.Contains("floor 2", no.Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_climb_the_forecast_refuses_is_held_until_the_reset()
    {
        var start = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var host = new FakeHost(start) { Settings = new AutoplaySettings { Enabled = true, Pacing = new PacingSettings { SessionMinutes = 0 }, DoomTower = new DoomTowerSettings { Enabled = true } } };
        var game = new FakeDoomTowerGame { NormalDone = false, NormalNotStartedText = DoomTowerRoles.Gate(2, 0.2, [], "A").Why, Gold = 5 };
        host.OnDelay = h => { if (h.UtcNow - start >= TimeSpan.FromHours(18)) h.Stop = true; };
        var engine = new AutoplayEngine([new DoomTowerActivity(game)], new FakeArenaGame(() => host.UtcNow), host, false);
        await engine.RunAsync(once: false, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        // Held to the next reset (about 22 hours), not the 12 hours of a missing floor: one attempt in 18 hours.
        Assert.Equal(1, game.NormalAttempts);
    }

    [Fact]
    public void A_quest_Go_to_the_place_beats_the_path_from_the_quests_screen()
    {
        string[] stack = ["Village", "VillageHUD", "QuestsDialog"];
        var gos = new string?[] { "ArenaMapTransition", "DoomTowerMapTransition" };
        Assert.Equal("DoomTowerMapTransition", ScreenGraph.GoFor(stack, NavScreen.DoomTower, gos));
        Assert.Equal("ArenaMapTransition", ScreenGraph.GoFor(stack, NavScreen.ArenaMap, gos));
        // No row goes there: the normal path.
        Assert.Null(ScreenGraph.GoFor(stack, NavScreen.CursedCity, gos));
        // A transition outside the graph (hero level up) is no jump.
        Assert.Null(ScreenGraph.GoFor(stack, NavScreen.DoomTower, ["HeroLevelUpTransition"]));
        // Not on the quests screen: no Go.
        Assert.Null(ScreenGraph.GoFor(["Village", "VillageHUD", "BattleModeSelectionDialog"], NavScreen.DoomTower, gos));
        Assert.Equal(NavScreen.DoomTower, ScreenGraph.GoTarget("DoomTowerMapTransition"));
        Assert.Null(ScreenGraph.GoTarget("HeroSummonTransition"));
        Assert.Null(ScreenGraph.GoTarget(null));
    }

    [Fact]
    public void The_Go_button_is_a_known_target_kind() => Assert.Contains("quest-go", RaidActions.Game.Memory.PlayTargets.Kinds);

    [Fact]
    public void The_wheel_line_is_logged_once_in_five_seconds_with_the_sums()
    {
        var lines = new List<string>();
        var old = BackgroundMode.Log;
        BackgroundMode.Log = lines.Add;
        try
        {
            BackgroundMode.ResetWheelLog();
            var t = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
            BackgroundMode.NoteWheel(-4, t);
            BackgroundMode.NoteWheel(-2, t.AddSeconds(1));
            BackgroundMode.NoteWheel(3, t.AddSeconds(2));
            BackgroundMode.NoteWheel(-2, t.AddSeconds(6));
            Assert.Equal(2, lines.Count);
            Assert.Equal(BackgroundMode.WheelLine(1, 4), lines[0]);
            Assert.Equal(BackgroundMode.WheelLine(3, 7), lines[1]);
            Assert.StartsWith("autoplay: scrolled (use the PC)", lines[0], StringComparison.Ordinal);
        }
        finally { BackgroundMode.Log = old; BackgroundMode.ResetWheelLog(); }
    }

    [Fact]
    public void The_wheel_gesture_goes_the_background_way_in_use_the_PC_mode()
    {
        // Round 31's path (BackgroundInput.Wheel): one RealWheel per notch between the focus and its return (BackgroundInputTests checks the order of the native calls).
        Assert.True(BackgroundMode.UseBackground(Gesture.Wheel, true, null));
        Assert.False(BackgroundMode.UseBackground(Gesture.Wheel, false, null));
        Assert.False(BackgroundMode.UseBackground(Gesture.Wheel, true, "wheel"));
    }
}
