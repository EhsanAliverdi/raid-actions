using System.Text;
using RaidExtractor.Autoplay;

namespace RaidActions.Autoplay;

/// <summary>One account's game day in the review: its turns, the summed minutes and the record at the day's end.</summary>
public sealed record DayReview(string Account, string Day, List<TurnReviewRecord> Turns, Dictionary<string, double> Minutes, List<ReviewLeft> Left);

/// <summary>
/// The review over old logs (bot round 42, owner 27 Nov): the events of an account are cut into turns (start to stop), each turn reviewed like the live bot does, the minutes
/// summed per game day, and the day record's items at the day's end (what the account still had) given their causes. The causes are ranked across accounts. Pure.
/// </summary>
public static class TurnReviewReport
{
    public static DayReview ForDay(string account, string day, IEnumerable<AutoplayEvent> events, DayRecord? record)
    {
        var turns = TurnReview.Turns(events).Where(t => DayRecord.DateOf(t.End) == day).ToList();
        var records = new List<TurnReviewRecord>();
        for (var i = 0; i < turns.Count; i++)
        {
            var t = turns[i];
            var last = i == turns.Count - 1;
            // Only the day's last turn knows what was left at the end (the record is the end-of-day state); earlier turns are reviewed for their time and what they did.
            IReadOnlyList<DayItem> items = last && record is not null ? record.Items : [];
            records.Add(TurnReview.Build(account, t.Events, t.Start, t.End, t.EndedBy, items, new ReviewFacts()));
        }
        var minutes = TurnReview.Splits.ToDictionary(s => s, s => Math.Round(records.Sum(r => r.Minutes.GetValueOrDefault(s)), 1));
        var left = records.Count > 0 ? records[^1].Left : record is not null ? TurnReview.LeftOf(record.Items, [], false) : [];
        return new DayReview(account, day, records, minutes, left);
    }

    /// <summary>The causes ranked by how many items of the day they hold up, across the accounts.</summary>
    public static List<(string Cause, int Items, List<string> Examples)> RankCauses(IEnumerable<DayReview> days) =>
        [.. days.SelectMany(d => d.Left.Select(l => (l, d.Account))).GroupBy(x => x.l.Cause)
            .Select(g => (g.Key, g.Count(), g.Select(x => $"{x.Account} {x.l.Item}").Take(4).ToList())).OrderByDescending(x => x.Item2)];

    public static string Markdown(string title, IReadOnlyList<DayReview> days, string note)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {title}").AppendLine().AppendLine(note).AppendLine();
        foreach (var d in days.OrderBy(x => x.Day).ThenBy(x => x.Account))
        {
            var span = d.Turns.Sum(t => (t.EndUtc - t.StartUtc).TotalMinutes);
            sb.AppendLine($"## Account {d.Account}, game day {d.Day}").AppendLine();
            sb.AppendLine($"- {d.Turns.Count} turn(s), {span:0} min played. Minutes: " + string.Join(", ", TurnReview.Splits.Select(s => $"{s} {d.Minutes[s]:0}")) + ".");
            var done = d.Turns.SelectMany(t => t.Done).Where(x => x.Area != "chores").GroupBy(x => x.Area).Select(g => $"{g.Key} {g.Sum(x => x.Battles)} battles ({g.Sum(x => x.Wins)} won)" + Spent(g));
            sb.AppendLine("- Done: " + (done.Any() ? string.Join("; ", done) : "no battles") + ".");
            if (d.Left.Count == 0) sb.AppendLine("- Left at the day's end: nothing recorded.");
            else
            {
                sb.AppendLine($"- Left at the day's end ({d.Left.Count} items):");
                foreach (var g in d.Left.GroupBy(l => l.Cause).OrderByDescending(g => g.Count()))
                    sb.AppendLine($"  - {g.Key}: " + string.Join("; ", g.Take(8).Select(l => $"{l.Item} ({l.Left})")) + (g.Count() > 8 ? $"; {g.Count() - 8} more" : ""));
            }
            var better = d.Turns.SelectMany(t => t.Better).GroupBy(b => b.Length > 40 ? b[..40] : b).OrderByDescending(g => g.Count()).Take(4).ToList();
            if (better.Count > 0) sb.AppendLine("- What would have been better (most repeated): " + string.Join(" | ", better.Select(g => $"{g.Count()}x {g.First()}")));
            sb.AppendLine();
        }
        sb.AppendLine("## Causes of undone work, ranked across accounts").AppendLine();
        if (days.Count > 0)
        {
            sb.AppendLine("Latest game day, items left at its end:").AppendLine();
            var n = 1;
            foreach (var (cause, items, ex) in RankCauses(days.Where(d => d.Day == days.Max(x => x.Day)))) sb.AppendLine($"{n++}. {cause}: {items} item(s), e.g. {string.Join("; ", ex)}");
            sb.AppendLine().AppendLine("All reviewed days together:").AppendLine();
            n = 1;
            foreach (var (cause, items, ex) in RankCauses(days)) sb.AppendLine($"{n++}. {cause}: {items} item(s), e.g. {string.Join("; ", ex)}");
        }
        var totals = TurnReview.Splits.ToDictionary(s => s, s => days.Sum(d => d.Minutes[s]));
        var all = totals.Values.Sum();
        sb.AppendLine().AppendLine("## Where the minutes went, all accounts").AppendLine();
        foreach (var s in TurnReview.Splits) sb.AppendLine($"- {s}: {totals[s]:0} min ({(all > 0 ? totals[s] / all : 0):P0})");
        return sb.ToString();
    }

    private static string Spent(IGrouping<string, ReviewArea> g)
    {
        var unit = g.First().Spent.Split(' ') is { Length: > 1 } p ? string.Join(' ', p[1..]) : "";
        var sum = g.Sum(x => int.TryParse(x.Spent.Split(' ')[0], out var v) ? v : 0);
        return unit.Length > 0 ? $", {sum} {unit}" : "";
    }
}
