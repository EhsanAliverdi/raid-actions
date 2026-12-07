using RaidActions.Autoplay;
using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>The champion list's clean-up (Ehsan 2026-12-07): food stock to the Master Vault, unused champions to the Reserve Vault, active ones never.</summary>
public class VaultCleanupTests
{
    private static ChampionOut Hero(int id, int rank, int level, string rarity = "Common", bool locked = false, bool vault = false, bool reserve = false, int gear = 0) =>
        new(id, 100 + id, 100, $"Hero {id}", rarity, "BannerLords", "Force", "Attack", level, 0, rank, 0, 0, 0, null, locked, vault, reserve, null,
            [], [], Enumerable.Range(0, gear).ToDictionary(k => $"Slot{k}", k => 1000 + k), [], [], 0);

    [Fact]
    public void Food_stock_goes_to_the_Master_Vault_raw_food_stays()
    {
        var roster = new List<ChampionOut>
        {
            Hero(1, 3, 30), Hero(2, 4, 1), Hero(3, 3, 1, vault: true),        // stock: #1, #2 move; #3 is there already
            Hero(4, 2, 12), Hero(5, 1, 1),                                    // raw food: stays
            Hero(8, 3, 11),                                                   // being levelled: stays
            Hero(6, 2, 20, reserve: true),                                    // food in the Reserve Vault: to the Master Vault
            Hero(7, 3, 30, locked: true),                                     // locked: never
        };
        var moves = VaultCleanup.Pick(roster, new AutoplaySettings(), null, []);
        Assert.Equal([1, 2, 6], moves.Select(m => m.Id).Order());
        Assert.All(moves, m => Assert.Equal(VaultPlace.Master, m.To));
    }

    [Fact]
    public void Unused_go_to_the_Reserve_Vault_active_and_team_champions_stay()
    {
        var roster = new List<ChampionOut>
        {
            Hero(10, 5, 50, "Epic", gear: 6),       // unused: moves (its gear comes off)
            Hero(11, 6, 60, "Legendary"),           // Legendary: active
            Hero(12, 5, 50, "Rare"),                // marked active
            Hero(13, 5, 50, "Epic"),                // in the game's Clan Boss team (preset 4015)
            Hero(14, 5, 50, "Epic"),                // only in a Faction Wars team (preset 5015): moves
            Hero(15, 5, 50, "Rare"),                // the farm team
            Hero(16, 4, 40, "Rare", vault: true),   // already in a vault: stays
        };
        var settings = new AutoplaySettings { Vaults = new VaultCleanupSettings { ActiveIds = [12] } };
        var teams = new TeamsOut(new() { ["4015"] = [13, 0], ["5015"] = [14] }, []);
        var moves = VaultCleanup.Pick(roster, settings, teams, [15]);
        Assert.Equal([10, 14], moves.Select(m => m.Id).Order());
        Assert.All(moves, m => Assert.Equal(VaultPlace.Reserve, m.To));
    }

    [Fact]
    public void Leave_and_off_move_nothing()
    {
        var roster = new List<ChampionOut> { Hero(1, 3, 30), Hero(10, 5, 50, "Epic") };
        Assert.Empty(VaultCleanup.Pick(roster, new AutoplaySettings { Vaults = new VaultCleanupSettings { Enabled = false } }, null, []));
        Assert.Empty(VaultCleanup.Pick(roster, new AutoplaySettings { Vaults = new VaultCleanupSettings { FoodTo = VaultPlace.Leave, UnusedTo = VaultPlace.Leave } }, null, []));
    }

    [Fact]
    public void Training_stuck_rule_keeps_4_stars_and_the_held_3_stars()
    {
        var roster = Enumerable.Range(1, 12).Select(i => Hero(i, 3, 30)).Concat(Enumerable.Range(20, 5).Select(i => Hero(i, 4, 40))).ToList();
        var pool = roster.Select(c => c.Id).ToHashSet();
        var plans = FoodRankUpRunner.StuckPlans(roster, pool, [], training: true, keepMaxed3: 3);
        Assert.Equal(2, plans.Count);
        Assert.All(plans, p => Assert.Equal(3, p.Rank));
        Assert.DoesNotContain(plans.SelectMany(p => p.FoodIds.Append(p.HeroId)), id => id <= 3);
    }
}
