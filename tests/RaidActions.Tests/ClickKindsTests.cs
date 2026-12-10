using System.Text.RegularExpressions;
using RaidActions.Game.Memory;
using Xunit;

namespace RaidActions.Tests;

/// <summary>10 Dec 13:29, BlackLord65: "Refused: clan-quick-battle is not an Auto Play click": the Quick Battle untick was added without its kind on the list.</summary>
public class ClickKindsTests
{
    [Fact]
    public void Every_kind_the_live_game_clicks_is_an_auto_play_click()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "RaidActions.App"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var allowed = PlayTargets.Kinds.Concat(["back", "dialog-close", "screen-close", "gear-tab", "gear-slot"]).ToHashSet();
        var missing = Directory.GetFiles(Path.Combine(dir!.FullName, "src", "RaidActions.App", "Play"), "LivePlayGame*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"await Click\(""([a-z-]+)""").Select(m => $"{Path.GetFileName(f)}: {m.Groups[1].Value}"))
            .Where(k => !allowed.Contains(k[(k.IndexOf(": ", StringComparison.Ordinal) + 2)..]))
            .Distinct().ToList();
        Assert.Empty(missing);
    }
}
