using System.Text.Json;

namespace RaidActions.App.Play;

/// <summary>
/// Bot round 18 (live check 2026-11-25): the pass job opened the same login programs on every run. "pressed loyalty: 0 on Loyalty90DOverlay" counted as a claim each
/// time (the program keeps the day's item pressable after it was taken, and its state cannot be read), so the job counted one claim, ran again at once while the dot was
/// lit (up to three times) and a visit of about 2.5 minutes was repeated twice on every account turn (15:40, 16:24, 17:10: 4 + 1 + 1 claims, the last two only this press).
/// Kept in a file per account: a program whose day item was pressed is left for the rest of the game day (UTC date), one that had nothing to collect for three hours.
/// </summary>
public sealed class LoyaltyVisits
{
    /// <summary>How long a "nothing to collect" look stands (the day's item is there all day, but a look made before the screen loaded must not hide it for good).</summary>
    public static readonly TimeSpan NothingFor = TimeSpan.FromHours(3);

    public sealed record Entry(DateTime AtUtc, bool Pressed);

    private readonly Dictionary<string, Entry> _items;

    public LoyaltyVisits(Dictionary<string, Entry>? items = null) => _items = items ?? [];

    /// <summary>True when the program <paramref name="item"/> need not be opened now.</summary>
    public bool Skip(string item, DateTime nowUtc)
    {
        if (!_items.TryGetValue(item, out var e)) return false;
        if (e.AtUtc.Date != nowUtc.Date || e.AtUtc > nowUtc + TimeSpan.FromMinutes(5)) return false;
        return e.Pressed || nowUtc - e.AtUtc < NothingFor;
    }

    public void Mark(string item, DateTime nowUtc, bool pressed) => _items[item] = new Entry(nowUtc, pressed);

    public static LoyaltyVisits Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) is { } d) return new LoyaltyVisits(d);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new LoyaltyVisits();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(_items));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
