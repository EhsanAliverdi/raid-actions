using System.Text.RegularExpressions;

namespace RaidActions.Autoplay;

/// <summary>
/// The playtime gifts button's countdown (bot round 41): the text the game shows ("4m 9s", "1h 2m", "45m 1s"; the bot's note "timer 4m 9s") as a time span,
/// and the moment of the next check (the countdown's end plus a small margin).
/// </summary>
public static class GiftTimer
{
    /// <summary>Waited past the countdown's end before the gifts are looked at (the game's own clock and the bot's differ by a few seconds).</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(20);

    private static readonly Regex Part = new(@"(\d+)\s*([dhms])\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The span in <paramref name="text"/> (days, hours, minutes, seconds in any order, "(ready not read)" and a leading "timer" ignored); null when no part is found or it is zero.</summary>
    public static TimeSpan? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var total = TimeSpan.Zero;
        foreach (Match m in Part.Matches(text))
        {
            var n = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            total += char.ToLowerInvariant(m.Groups[2].Value[0]) switch { 'd' => TimeSpan.FromDays(n), 'h' => TimeSpan.FromHours(n), 'm' => TimeSpan.FromMinutes(n), _ => TimeSpan.FromSeconds(n) };
        }
        return total > TimeSpan.Zero ? total : null;
    }

    /// <summary>The next check: the countdown's end plus the margin, never sooner than a minute and never later than a day.</summary>
    public static DateTime NextCheck(DateTime nowUtc, TimeSpan timer) =>
        nowUtc + TimeSpan.FromTicks(Math.Clamp((timer + Margin).Ticks, TimeSpan.FromMinutes(1).Ticks, TimeSpan.FromDays(1).Ticks));
}
