using System.Text.Json;

namespace RaidActions.App.Input;

/// <summary>
/// The input the bot's own switch-account command sent to Plarium Play (its profile click, Esc), kept in a file for the bot that starts after it.
/// Windows counts those clicks as the person's last input (GetLastInputInfo), and the new bot is a new process that does not know them: with
/// "yield to the person" on it waited 2 minutes from that click, 75 to 128 s after every rotation switch (time audit item 5, 2026-11-25).
/// </summary>
public static class BotInputMark
{
    /// <summary>Two seconds of slack, as for the bot's own clicks.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromSeconds(2);

    public sealed record Mark(DateTime InputUtc, DateTime DoneUtc, string Timing);

    public static string PathIn(string outDir) => Path.Combine(outDir, "last-bot-input.json");

    public static void Save(string outDir, Mark mark)
    {
        try { File.WriteAllText(PathIn(outDir), JsonSerializer.Serialize(mark)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static Mark? Load(string outDir)
    {
        try { return File.Exists(PathIn(outDir)) ? JsonSerializer.Deserialize<Mark>(File.ReadAllText(PathIn(outDir))) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The system's last input at <paramref name="at"/> was the bot's own: this process sent input at <paramref name="lastSent"/>, or an earlier
    /// process (the switch command) at <paramref name="inherited"/>.
    /// </summary>
    public static bool IsBots(DateTime at, DateTime lastSent, DateTime? inherited)
        => at <= lastSent + Slack || inherited is { } m && at <= m + Slack;
}
