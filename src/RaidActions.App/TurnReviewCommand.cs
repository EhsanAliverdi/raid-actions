using System.Text.Json;
using RaidActions.Autoplay;
using RaidExtractor.Autoplay;

namespace RaidActions.App;

/// <summary>
/// <c>turn-review --accounts &lt;output\accounts&gt; --days 2026-11-25,2026-11-26 --out &lt;folder&gt;</c> (bot round 42): reviews the turns in the accounts' event logs (read only) and writes
/// the report and one review-&lt;day&gt;-&lt;account&gt;.jsonl per account into <c>--out</c> (never into the accounts' folders).
/// </summary>
public static class TurnReviewCommand
{
    public static int Run(string[] args, TextWriter output)
    {
        string? Opt(string n) => Array.IndexOf(args, n) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        var accounts = Opt("--accounts"); var outDir = Opt("--out"); var days = (Opt("--days") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (accounts is null || outDir is null || days.Length == 0) { output.WriteLine("turn-review --accounts <output\\accounts> --days <yyyy-MM-dd,...> --out <folder>"); return 2; }
        Directory.CreateDirectory(outDir);
        var one = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var reviews = new List<DayReview>();
        foreach (var dir in Directory.GetDirectories(accounts).OrderBy(d => d))
        {
            var id = Path.GetFileName(dir);
            var auto = Path.Combine(dir, AutoplaySettings.Folder);
            if (!Directory.Exists(auto)) continue;
            var events = new List<AutoplayEvent>();
            foreach (var f in Directory.GetFiles(auto, "events-*.jsonl"))
                foreach (var line in File.ReadLines(f))
                    try { if (JsonSerializer.Deserialize<AutoplayEvent>(line, AutoplayJson.Options) is { } e) events.Add(e); } catch (JsonException) { }
            foreach (var day in days)
            {
                var recPath = DayRecord.PathIn(dir, day);
                DayRecord? rec = null;
                try { rec = File.Exists(recPath) ? JsonSerializer.Deserialize<DayRecord>(File.ReadAllText(recPath), AutoplayJson.Options) : null; } catch (JsonException) { }
                var r = TurnReviewReport.ForDay(id, day, events, rec);
                if (r.Turns.Count == 0) continue;
                reviews.Add(r);
                File.WriteAllLines(Path.Combine(outDir, $"review-{day}-{id}.jsonl"), r.Turns.Select(t => JsonSerializer.Serialize(t, one)));
            }
        }
        var md = TurnReviewReport.Markdown($"Turn reviews, game days {string.Join(", ", days)}", reviews,
            "Made by `turn-review` over the accounts' event logs (read only). A game day runs from the 10:00 UTC reset (21:00 local in November). Only the day's last turn of each account knows what was left (the record at the day's end); earlier turns are reviewed for their time and what they did.");
        File.WriteAllText(Path.Combine(outDir, "turn-reviews.md"), md);
        output.WriteLine($"{reviews.Count} account-day(s) reviewed; report: {Path.Combine(outDir, "turn-reviews.md")}");
        return 0;
    }
}
