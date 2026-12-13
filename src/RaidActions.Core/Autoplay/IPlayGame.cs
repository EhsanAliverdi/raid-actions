using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// What an activity may ask of the game, in game terms. The live game does it with clicks (raid-actions App/Play: every click on an
/// allow-list, checked before and after); tests use <see cref="Fake.FakeArenaGame"/>. A method that cannot do what it says throws
/// <see cref="PlayStopException"/> (the engine sends the game home and backs off); a dry run never presses anything that spends a
/// resource or changes the account (it shows the click instead).
/// </summary>
public interface IPlayGame : IRefillGame
{
    /// <summary>A running team search (also in the background) in words for the status: "simulating teams for stage N (42 s, best so far 63%)"; null: none.</summary>
    string? ActivityNote => null;

    /// <summary>Bot round 20: the one-line summary of the clicks since the last call (count, median, p90 of each part); null: none or not recorded.</summary>
    string? TakeClickTiming() => null;

    /// <summary>The battle just fought was ended as stuck (<see cref="BattleStall"/>, bot round 32): its note, once; null: it ended by itself.</summary>
    string? TakeStall() => null;

    /// <summary>Whether the last arena fight really used the 4-affinity team (read once, then reset).</summary>
    bool TookAffinityTeam() => true;

    /// <summary>The amounts that regenerate (and gems, never spent): read from the account, timers from the HUD when it shows them.</summary>
    Task<GameResources> ReadResourcesAsync(CancellationToken ct);

    /// <summary>What the account holds now, for the rewards log (<see cref="Gains"/>); null when it cannot be read (the fakes).</summary>
    Task<Holdings?> ReadHoldingsAsync(CancellationToken ct) => Task.FromResult<Holdings?>(null);

    /// <summary>The game's background battle (a run it plays by itself, or the Doom Tower auto-climb), read from the client's state; empty when none (the fakes).</summary>
    Task<IReadOnlyList<BackgroundBattleInfo>> ReadBackgroundBattlesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BackgroundBattleInfo>>([]);

    /// <summary>
    /// Collects a finished background battle's results: goes to its stage list (campaign chapter, dungeon, Doom Tower) and presses the results button
    /// (or the status window's), closes the reward list. Returns what happened for the log; never stops or starts a run.
    /// </summary>
    Task<string> CollectBackgroundBattleAsync(BackgroundBattleInfo battle, CancellationToken ct) => Task.FromResult("");

    /// <summary>
    /// The village's red dots as the game shows them now, with no input: null when the game is not at the village (or cannot say). One memory read; the engine
    /// asks it on every arrival at the village (Ehsan 2026-11-25: "any time we are in the village the red dots should be evaluated").
    /// </summary>
    Task<IReadOnlyList<(string Button, string Dot)>?> PeekVillageRedDotsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<(string, string)>?>(null);

    /// <summary>Back to the village with back/close elements only (waits out a running battle).</summary>
    Task GoHomeAsync(CancellationToken ct);

    /// <summary>After an area was held or found locked (not an error): leaves its screens for the next step; the live game stops at the Battle menu when it is open (bot round 34), others go home.</summary>
    Task LeaveAfterHoldAsync(CancellationToken ct) => GoHomeAsync(ct);

    /// <summary>The Classic Arena's battle tab, opened from wherever the game is (village → Battle → Arena → Classic), and its board.</summary>
    Task<ArenaBoard> OpenClassicArenaAsync(CancellationToken ct);

    /// <summary>
    /// Fights <paramref name="userId"/> from the open board: its Battle button, the team selection's Start (the team the game has set),
    /// auto on, the battle watched to its end, the result read and left (back on the board). A dry run stops before Start (shown, not
    /// pressed) and returns <see cref="BattleResult.NotStarted"/>.
    /// </summary>
    Task<BattleOutcome> FightArenaOpponentAsync(long userId, bool dryRun, CancellationToken ct);

    /// <summary>
    /// The quest "a team from 4 different Affinities" (Ehsan 2026-10-31): like <see cref="FightArenaOpponentAsync"/>, with the team screen
    /// set to <see cref="ArenaAffinityTeam.Build"/> from the team it shows; the team it showed is put back before the next arena fight.
    /// </summary>
    Task<BattleOutcome> FightArenaVariantAsync(long userId, TeamVariant variant, bool dryRun, CancellationToken ct) => FightArenaOpponentAsync(userId, dryRun, ct);

    /// <summary>The board's free refresh (never a paid one): false when the game does not offer it free now. Returns the new board.</summary>
    Task<ArenaBoard?> RefreshArenaFreeAsync(bool dryRun, CancellationToken ct);

    /// <summary>
    /// The simulated win rate of the account's Classic Arena attack team against this defence team (read only, no game input). The default says it cannot:
    /// the activity then keeps today's pick.
    /// </summary>
    Task<ArenaForecast> ForecastArenaAsync(ArenaEnemyTeam enemy, int runs, CancellationToken ct) =>
        Task.FromResult(new ArenaForecast(null, 0, "this game cannot forecast"));

    /// <summary>Collects the arena tokens waiting in the inbox; returns how many tokens came (0: none there). Leaves the inbox closed.</summary>
    Task<int> CollectInboxTokensAsync(bool dryRun, CancellationToken ct);
}

/// <param name="TokenTimer">Time to the next arena token, when the game shows it.</param>
/// <param name="TokenCap">The regeneration cap, when the game shows it ("7/10").</param>
/// <param name="All">Every resource of the account by the game's name (keys of each area: DoomTowerGoldKey, ...), read from memory wherever the game is:
/// an area knows from the village whether it has a key before it goes anywhere (Ehsan 2026-11-10: "from village you should be able to see if there is a key
/// for specific area or not ... you went to doom tower while there is no key there").</param>
public sealed record GameResources(DateTime Utc, double Tokens, double Energy, double Gems, TimeSpan? TokenTimer = null, TimeSpan? EnergyTimer = null,
    int? TokenCap = null, int? EnergyCap = null, IReadOnlyDictionary<string, double>? All = null, int? Level = null);

/// <param name="FreeRefreshIn">Time to the next free refresh, when the game shows it.</param>
/// <param name="MyPower">My Classic Arena attack team's power (the team last used there), for "up to my power"; null when not known (the fixed limit applies).</param>
/// <param name="Teams">The opponents' defence teams by user id, as the board's memory holds them (null / missing: not read); only the Classic Arena forecast uses them.</param>
public sealed record ArenaBoard(DateTime Utc, List<ArenaOpponentInfo> Opponents, bool FreeRefreshAvailable, TimeSpan? FreeRefreshIn, int? MyPower = null,
    Dictionary<long, ArenaEnemyTeam>? Teams = null);

/// <summary>Retry: nothing was fought, but the game showed something the plan must take in first (Cursed City: champions locked in the city).</summary>
public enum BattleResult { Victory, Defeat, Draw, Unknown, NotStarted, Retry, Refused }

/// <param name="Text">What happened, for the event log (opponent, power, result, how long).</param>
/// <param name="Team">The champions fielded (read from the team screen when Start was pressed), when known.</param>
public sealed record BattleOutcome(BattleResult Result, string Text, IReadOnlyList<int>? Team = null)
{
    /// <summary>" [team 1,2,3]" for the event log (empty when the team is not known); no '#' so the gear/remove regexes never see it.</summary>
    public string TeamTag => Team is { Count: > 0 } t ? $" [team {string.Join(",", t)}]" : "";
}

/// <summary>A stage's simulated win rate for the team the bot would field (the push gate), with a one-line why.</summary>
/// <summary>A crypt stage's forecast: <paramref name="WinRate"/> with the gear the gear-up would put on, <paramref name="NowRate"/> with the gear the team wears now
/// (null: not simulated; then the gear-up's rate stands in, as before).</summary>
public sealed record StageForecast(double WinRate, string Text, double? NowRate = null);

/// <summary>The game is not where it should be, or a check failed: nothing more is clicked in this turn.</summary>
public sealed class PlayStopException(string message) : Exception(message);

/// <summary>
/// A food champion the game guards (2026-12-07: "This Champion can be used to Fuse another Champion. Are you sure you want to sacrifice this Champion?"):
/// the warning was cancelled, the champion is kept out of the food from now on, and the rank-up is skipped (not a failure).
/// </summary>
public sealed class FoodKeptException(int heroId, string message) : Exception(message)
{
    public int HeroId { get; } = heroId;
}

/// <summary>Bot round 40: a gear move stopped between pieces because the banner asked (Stop, Next account); not an error.</summary>
public sealed class AreaInterruptedException(string message) : Exception(message);

/// <summary>
/// The area is not open on this account yet (a new account, plan/starter-account.md): not an error; the engine holds the area for
/// <see cref="AutoplayEngine.LockedHold"/> and tries it again then (Ehsan 2026-11-04: "as they open we try them").
/// </summary>
public sealed class AreaLockedException(string message) : Exception(message);
