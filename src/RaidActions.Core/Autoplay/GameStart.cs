namespace RaidActions.Autoplay;

/// <summary>
/// Auto Play started while the game is not running (2026-11-23 22:41-23:09: the internet dropped, the game closed, and every bot the app started quit at
/// once): the bot starts the game itself through Plarium Play and retries every <see cref="Wait"/> until it comes up or Auto Play is stopped.
/// </summary>
public static class GameStart
{
    /// <summary>Between two starts that did not bring the game up (Plarium Play offline, a lost login).</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(5);

    /// <summary>The game could not be opened because it is not running (GameSession: "Raid.exe is not running. ..."); other problems are not a start.</summary>
    public static bool ShouldStart(string? problem) => problem is not null && problem.Contains("is not running", StringComparison.OrdinalIgnoreCase);

    public static string Message(int attempt) => attempt == 1
        ? "the game is not running: starting it through Plarium Play"
        : $"the game is still not running: starting it again (try {attempt}, every {Wait.TotalMinutes:0} minutes until it comes up)";
}
