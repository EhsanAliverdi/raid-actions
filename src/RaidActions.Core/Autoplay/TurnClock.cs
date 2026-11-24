using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>
/// The account's turn counts only the time the bot plays (bot round 4, Ehsan 2026-11-25: "if I pause the bot for 1 h and it only played 2 minutes, you
/// should not say its 45 minutes are finished"; 08:10 on 165001576: the bot started after hours stopped, "its 45 minutes are used", 0 turns). A pause moves
/// the turn's start by its length (<c>IAutoplayHost.PauseEnded</c>); the time no bot process runs is found from a heartbeat beside turn.json (the turn
/// record itself belongs to raid-extractor) and added the same way at the next start.
/// </summary>
public static class TurnClock
{
    /// <summary>A silence in the heartbeat longer than this is a stop (a restart or deploy takes seconds; Ehsan: "about 2 minutes").</summary>
    public static readonly TimeSpan GapThreshold = TimeSpan.FromMinutes(2);

    /// <summary>How often the running bot writes its heartbeat.</summary>
    public static readonly TimeSpan BeatEvery = TimeSpan.FromSeconds(20);

    public sealed record Beat(long Id, DateTime Utc);

    public static string PathIn(string turnJsonFolder) => Path.Combine(turnJsonFolder, "turn-heartbeat.json");

    /// <summary>The time no bot ran, when it is more than <see cref="GapThreshold"/>; else zero.</summary>
    public static TimeSpan Gap(Beat? beat, long account, DateTime nowUtc) =>
        beat is not null && beat.Id == account && nowUtc - beat.Utc is var gap && gap > GapThreshold ? gap : TimeSpan.Zero;

    /// <summary>The turn's start moved on by the time the bot was not running, never past now.</summary>
    public static DateTime ShiftedStart(DateTime startedUtc, TimeSpan gap, DateTime nowUtc) => startedUtc + gap > nowUtc ? nowUtc : startedUtc + gap;

    public static Beat? Load(string folder)
    {
        try { return File.Exists(PathIn(folder)) ? System.Text.Json.JsonSerializer.Deserialize<Beat>(File.ReadAllText(PathIn(folder)), AutoplayJson.Options) : null; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(string folder, Beat beat)
    {
        try { Directory.CreateDirectory(folder); AutoplayJson.WriteAtomic(PathIn(folder), beat); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
