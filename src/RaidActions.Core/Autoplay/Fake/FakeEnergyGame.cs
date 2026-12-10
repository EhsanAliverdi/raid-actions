using RaidExtractor;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay.Fake;

/// <summary>
/// A fake account for Energy's tests: Dragon's Lair beaten to Normal 25 and Hard 5, stage costs, energy regenerating 1 per 3 minutes
/// on the host's clock, an inbox with energy, a refill window with a gem price. Records every call.
/// </summary>
public sealed class FakeEnergyGame(Func<DateTime> now) : IEnergyGame
{
    public BotOptions Options { get; set; } = new();
    public BotOptions LoadBotOptions() => Options;
    public double Energy { get; set; } = 100;
    public int EnergyCap { get; set; } = 130;
    public double FortressKeys { get; set; }
    public double Gems { get; set; } = 1000;
    public double InboxEnergy { get; set; }
    public int RefillPrice { get; set; } = 30;
    public double RefillAmount { get; set; } = 130;
    public TimeSpan RunTime { get; set; } = TimeSpan.FromMinutes(1);
    public int SuperRaidMultiplier { get; set; } = 2;
    public bool LoseAll { get; set; }
    /// <summary>The dungeons the (fake) dungeon map shows shut today.</summary>
    public HashSet<string> ClosedOnMapSet { get; } = [];
    public IReadOnlySet<string> ClosedOnMap => ClosedOnMapSet;
    /// <summary>A run really costs this much instead of the exported price (the learnt cost test).</summary>
    public double? RealCost { get; set; }
    public List<StageCostOut> Costs { get; set; } =
    [
        .. Enumerable.Range(1, 25).Select(n => new StageCostOut(5_206_000 + n, "Dungeon", "DragonsLair", "Dragon's Lair", "None", n, new() { ["Energy"] = n < 20 ? 8 : 16 })),
        .. Enumerable.Range(1, 10).Select(n => new StageCostOut(5_206_100 + n, "Dungeon", "DragonsLair", "Dragon's Lair", "Hard", n, new() { ["Energy"] = 24 })),
    ];
    public List<string> Calls { get; } = [];
    /// <summary>The roster (Campaign food tests); null: not read.</summary>
    public List<ChampionOut>? Champions { get; set; }
    public int MysteryShards { get; set; }
    public bool FailSummon { get; set; }
    /// <summary>Levels a run gives each team member.</summary>
    public int LevelsPerRun { get; set; } = 4;

    private DateTime _tick = now();

    /// <summary>The Campaign's progress (3-star tests); null: none.</summary>
    public AreaProgressOut? Story { get; set; }
    /// <summary>A Campaign run's result: won or not, and the stars it gives (kept when better than the stage's).</summary>
    public Func<EnergyRun, (bool Victory, int Stars)>? StoryResult { get; set; }
    /// <summary>The Campaign run's result screen is not read (the outcome is Unknown, the account still changes).</summary>
    public bool UnknownResult { get; set; }

    /// <summary>The saved 3-star sweeps (as the live game's file).</summary>
    public Dictionary<string, ThreeStarState> ThreeStars { get; } = [];
    public IReadOnlyDictionary<string, ThreeStarState> LoadThreeStars() => new Dictionary<string, ThreeStarState>(ThreeStars);
    public void SaveThreeStars(IReadOnlyDictionary<string, ThreeStarState> states) { ThreeStars.Clear(); foreach (var (k, v) in states) ThreeStars[k] = v; }

    /// <summary>The forecast an unbeaten push stage gets (default: a sure win, 100% on both engines); null: none.</summary>
    public Func<EnergyRun, PushForecast?> Forecast { get; set; } = _ => new PushForecast(1, 1, "fake");
    public Task<PushForecast?> ForecastPushAsync(EnergyRun run, CancellationToken ct) { Calls.Add($"forecast {run.Region} {run.Number}"); return Task.FromResult(Forecast(run)); }

    public Dictionary<string, PushLoss> PushLossBook { get; } = [];
    public Dictionary<string, PushLoss> LoadPushLosses() => new(PushLossBook);
    public void SavePushLosses(IReadOnlyDictionary<string, PushLoss> losses) { PushLossBook.Clear(); foreach (var (k, v) in losses) PushLossBook[k] = v; }

    private void Regen()
    {
        while (now() - _tick >= TimeSpan.FromMinutes(3))
        {
            _tick += TimeSpan.FromMinutes(3);
            if (Energy < EnergyCap) Energy++;
        }
    }

    /// <summary>When set, every Start does nothing with this text.</summary>
    public string? NotStartedText { get; set; }

    /// <summary>The Dragon's Lair Normal results as exported (null: stages 1-25 beaten with 5 wins each).</summary>
    public List<StageResultOut>? DragonNormal { get; set; }

    public Task<EnergyAccount> ReadAccountAsync(CancellationToken ct)
    {
        Regen();
        var progress = new List<AreaProgressOut>
        {
            new("Dungeon", "Dungeons", [new("DragonsLair", "Dragon's Lair",
            [
                new("None", 25, 25, 75, 25, null, DragonNormal ?? [.. Enumerable.Range(1, 25).Select(n => new StageResultOut(5_206_000 + n, n, true, 3, 5, 0))]),
                new("Hard", 10, 5, 15, 5, null, [.. Enumerable.Range(1, 5).Select(n => new StageResultOut(5_206_100 + n, n, true, 3, 5, 0))]),
            ])]),
        };
        if (Story is not null) progress.Add(Story);
        return Task.FromResult(new EnergyAccount(new Dictionary<string, double> { ["Energy"] = Energy, ["Gem"] = Gems, ["DoubleAscend_FortressKey"] = FortressKeys },
            Costs, progress, SuperRaidMultiplier, Champions?.ToList(), MysteryShards));
    }

    /// <summary>Called at each run (a test moves its clock here: a run takes time).</summary>
    public Action? OnRun { get; set; }

    public Task<BattleOutcome> RunStageAsync(EnergyRun run, bool dryRun, CancellationToken ct)
    {
        OnRun?.Invoke();
        Regen();
        if (dryRun)
        {
            Calls.Add($"show {run.Target.Difficulty} {run.Number}{(run.Target.SuperRaid ? " super" : "")}");
            return Task.FromResult(new BattleOutcome(BattleResult.NotStarted, "Start shown, not pressed"));
        }
        var cost = (RealCost ?? run.Cost / (run.Target.SuperRaid ? SuperRaidMultiplier : 1)) * (run.Target.SuperRaid ? SuperRaidMultiplier : 1);
        if (run.Resource == "Energy")
        {
            if (Energy < cost) throw new PlayStopException($"not enough energy ({Energy} for {cost}): the game would offer a refill");
            Energy -= cost;
        }
        if (NotStartedText is { } nothing) { Calls.Add("start did nothing"); return Task.FromResult(new BattleOutcome(BattleResult.NotStarted, nothing)); }
        Calls.Add($"run {run.Difficulty} {run.Number}{(run.Target.SuperRaid ? " super" : "")}{(run.Team is { } team ? " team " + string.Join(",", team) : "")}");
        if (run.Target.Area == "Story") Drops += DropsPerRun;
        if (Champions is not null && run.Team is { } members)
            for (var i = 0; i < Champions.Count; i++)
                if (members.Contains(Champions[i].Id))
                    Champions[i] = Champions[i] with { Level = Math.Min(Champions[i].Rank * 10, Champions[i].Level + LevelsPerRun) };
        if (run.Target.Area == "Story" && StoryResult is { } result && Story is not null)
        {
            var (won, stars) = result(run);
            if (won)
                Story = Story with { Regions = [.. Story.Regions.Select(r => r.Region != run.Region ? r : r with { Difficulties = [.. r.Difficulties.Select(d => d.Difficulty != run.Difficulty ? d : d with
                {
                    Results = [.. d.Results.Select(x => x.Number == run.Number ? x with { Passed = true, Stars = Math.Max(x.Stars, stars) } : x)],
                })] })] };
            return Task.FromResult(new BattleOutcome(UnknownResult ? BattleResult.Unknown : won ? BattleResult.Victory : BattleResult.Defeat, $"{RunTime.TotalSeconds:0} s"));
        }
        return Task.FromResult(new BattleOutcome(LoseAll ? BattleResult.Defeat : BattleResult.Victory, $"{RunTime.TotalSeconds:0} s"));
    }

    /// <summary>A rank-up pass that ranks nothing (the game's screen did not take it; live 10 Dec 06:41).</summary>
    public bool RankUpNone { get; set; }

    public Task<int> RankUpFoodAsync(IReadOnlyList<RankUpPlan> rankUps, IReadOnlySet<int> pool, bool dryRun, CancellationToken ct)
    {
        Calls.Add(dryRun ? "show rank-up" : $"rank-up {string.Join(",", rankUps.Select(r => r.HeroId))}");
        if (dryRun || Champions is null || RankUpNone) return Task.FromResult(0);
        var done = 0;
        foreach (var r in rankUps)
        {
            if (!pool.Contains(r.HeroId) || r.FoodIds.Any(f => !pool.Contains(f))) throw new PlayStopException($"#{r.HeroId}: not food");
            Champions.RemoveAll(c => r.FoodIds.Contains(c.Id));
            var i = Champions.FindIndex(c => c.Id == r.HeroId);
            Champions[i] = Champions[i] with { Rank = Champions[i].Rank + 1, Level = 1 };
            done++;
        }
        return Task.FromResult(done);
    }

    public Task<int> SummonMysteryAsync(int count, bool dryRun, CancellationToken ct)
    {
        Calls.Add(dryRun ? "show summon" : $"summon {count}");
        if (FailSummon) throw new PlayStopException("the Portal was not reached");
        if (dryRun || Champions is null) return Task.FromResult(0);
        var n = Math.Min(count, MysteryShards);
        for (var k = 0; k < n; k++)
        {
            var id = Champions.Max(c => c.Id) + 1;
            Champions.Add(new ChampionOut(id, 1, 1, $"Food {id}", "Common", "BannerLords", "Force", "Attack", 1, 0, 1, 0, 0, 0, null,
                false, false, false, null, [], [], [], [], [], 0));
        }
        MysteryShards -= n;
        return Task.FromResult(n);
    }

    /// <summary>Campaign drops waiting to be sold (each victory adds <see cref="DropsPerRun"/>).</summary>
    public int Drops { get; set; }
    public int DropsPerRun { get; set; }

    /// <summary>Runs that start from the last result screen (tests set it).</summary>
    public bool Chain { get; set; }

    public bool CanChain(EnergyRun run) => Chain;

    public Task<string> GearRowTeamAsync(IReadOnlyList<int> team, string fight, bool dryRun, CancellationToken ct)
    {
        Calls.Add($"gear {string.Join(",", team)}{(dryRun ? " (dry run)" : "")}");
        return Task.FromResult("2 pieces");
    }

    public Task<int> GearAfterBattleAsync(string? area, GearSellSettings settings, bool dryRun, CancellationToken ct)
    {
        if (area is null || !settings.Areas.On(area) || Drops < settings.Every) return Task.FromResult(0);
        Calls.Add(dryRun ? "show sell" : $"sell {Drops}");
        if (dryRun) return Task.FromResult(0);
        var n = Drops;
        Drops = 0;
        return Task.FromResult(n);
    }

    public Task<double> CollectInboxAsync(string resource, bool dryRun, CancellationToken ct)
    {
        Calls.Add("inbox");
        var got = resource == "Energy" ? InboxEnergy : 0;
        if (dryRun) return Task.FromResult(0d);
        Energy += got;
        InboxEnergy -= got;
        return Task.FromResult(got);
    }

    public Task<RefillResult> BuyRefillAsync(string resource, int maxGems, bool dryRun, CancellationToken ct)
    {
        if (RefillPrice > maxGems)
        {
            Calls.Add("refill refused");
            return Task.FromResult(new RefillResult(false, RefillPrice, 0, $"the refill costs {RefillPrice} gems, more than the {maxGems} allowed"));
        }
        Calls.Add(dryRun ? "show refill" : "refill");
        if (dryRun) return Task.FromResult(new RefillResult(false, RefillPrice, 0, "dry run"));
        Gems -= RefillPrice;
        Energy += RefillAmount;
        return Task.FromResult(new RefillResult(true, RefillPrice, RefillAmount, "bought"));
    }
}
