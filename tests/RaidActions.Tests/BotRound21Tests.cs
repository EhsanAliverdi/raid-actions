using RaidActions.Game.Memory;

namespace RaidActions.Tests;

/// <summary>Bot round 21 (2026-11-25, docs/BOT-ROUNDS.md): static data kept, stable account reads, the own-work parts of the click timing line.</summary>
[Collection("ClickTiming")]
public class BotRound21Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bot21-" + Guid.NewGuid().ToString("N"));

    public BotRound21Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void A_kept_value_is_loaded_once_per_key()
    {
        var cache = new StampCache<string>();
        var loads = 0;
        string Load() => "v" + ++loads;
        Assert.Equal("v1", cache.Get("a", Load, out var hit1));
        Assert.False(hit1);
        Assert.Equal("v1", cache.Get("a", Load, out var hit2));
        Assert.True(hit2);
        Assert.Equal("v2", cache.Get("b", Load, out var hit3));
        Assert.False(hit3);
        Assert.Equal(2, loads);
        cache.Clear();
        Assert.Equal("v3", cache.Get("b", Load, out _));
    }

    [Fact]
    public void The_stamp_changes_when_a_file_is_written_or_added_and_not_otherwise()
    {
        var f = Path.Combine(_dir, "champions.json");
        File.WriteAllText(f, "[]");
        var s1 = StampCache<string>.StampOfFolder(_dir);
        Assert.Equal(s1, StampCache<string>.StampOfFolder(_dir));
        File.WriteAllText(f, "[1,2]");
        var s2 = StampCache<string>.StampOfFolder(_dir);
        Assert.NotEqual(s1, s2);
        File.SetLastWriteTimeUtc(f, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var s3 = StampCache<string>.StampOfFolder(_dir);
        Assert.NotEqual(s2, s3);
        File.WriteAllText(Path.Combine(_dir, "skills.json"), "[]");
        Assert.NotEqual(s3, StampCache<string>.StampOfFolder(_dir));
    }

    [Fact]
    public void A_missing_folder_or_file_has_its_own_stamp()
    {
        var missing = Path.Combine(_dir, "nope");
        Assert.StartsWith("missing:", StampCache<string>.StampOfFolder(missing));
        var a = StampCache<string>.StampOf([Path.Combine(_dir, "x.json")]);
        File.WriteAllText(Path.Combine(_dir, "x.json"), "{}");
        Assert.NotEqual(a, StampCache<string>.StampOf([Path.Combine(_dir, "x.json")]));
    }

    [Fact]
    public void A_stable_read_is_used_only_when_young_and_after_the_last_change()
    {
        var done = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        var age = TimeSpan.FromSeconds(20);
        Assert.True(StableRead.Usable(done.AddSeconds(5), done, age, DateTime.MinValue));
        Assert.True(StableRead.Usable(done.AddSeconds(19.9), done, age, done.AddSeconds(-1)));
        Assert.False(StableRead.Usable(done.AddSeconds(20), done, age, DateTime.MinValue));       // too old
        Assert.False(StableRead.Usable(done.AddSeconds(5), done, age, done.AddSeconds(1)));        // a gear flow ended after the read
        Assert.False(StableRead.Usable(done.AddSeconds(5), done, age, done));                      // at the same instant: not trusted
        Assert.False(StableRead.Usable(done.AddSeconds(-1), done, age, DateTime.MinValue));       // clock step back
        Assert.Equal(TimeSpan.FromSeconds(20), StableRead.MaxAge);
    }

    [Fact]
    public void Clicks_that_change_champions_are_listed_and_navigation_is_not()
    {
        Assert.True(StableReadKinds.Changes("fastrankup-go"));
        Assert.True(StableReadKinds.Changes("tavern-levelup"));
        Assert.True(StableReadKinds.Changes("portal-summon1"));
        Assert.False(StableReadKinds.Changes("arena-opponent"));
        Assert.False(StableReadKinds.Changes("team-start"));
        Assert.False(StableReadKinds.Changes("back"));
    }

    [Fact]
    public async Task A_source_without_stable_reads_gives_a_normal_read()
    {
        var src = new CountingSource();
        await ((RaidActions.Execution.IAccountSource)src).ReadStableAsync(CancellationToken.None, TimeSpan.FromSeconds(20));
        Assert.Equal(1, src.Reads);
    }

    [Fact]
    public void The_summary_lists_the_own_work_largest_first_with_counts()
    {
        var work = new Dictionary<string, (int N, long Ms)> { ["ui walk"] = (40, 6400), ["account read"] = (3, 5700), ["pause"] = (9, 900), ["forecast (outer)"] = (3, 1200) };
        var text = ClickTiming.Summary([(-1, 100, 200, 300)], [], work);
        Assert.Contains("own work, count x total ms: ui walk 40x6400, account read 3x5700, forecast (outer) 3x1200, pause 9x900", text);
        Assert.StartsWith("click timing: 1 clicks", text);
        Assert.DoesNotContain("own work", ClickTiming.Summary([(-1, 1, 1, 1)], [], new Dictionary<string, (int, long)>()));
    }

    [Fact]
    public void Work_is_added_up_drained_and_cleared_also_without_clicks()
    {
        ClickTiming.Drain();
        ClickTiming.Work("account read", 1800);
        ClickTiming.Work("account read", 1900);
        using (ClickTiming.Time("pause")) { }
        var text = ClickTiming.Drain();
        Assert.NotNull(text);
        Assert.Contains("account read 2x3700", text);
        Assert.Contains("pause 1x", text);
        Assert.Null(ClickTiming.Drain());
    }

    [Fact]
    public void Game_data_is_parsed_once_and_again_when_a_file_changes()
    {
        // The real cache is a StampCache keyed by the gamedata folder's stamp (StaticData); the same two calls against a counting loader.
        var gd = Path.Combine(_dir, "gamedata");
        Directory.CreateDirectory(gd);
        File.WriteAllText(Path.Combine(gd, "meta.json"), "{}");
        var cache = new StampCache<string>();
        var loads = 0;
        string Load() => "gd" + ++loads;
        cache.Get(StampCache<string>.StampOfFolder(gd), Load, out _);
        cache.Get(StampCache<string>.StampOfFolder(gd), Load, out var hit);
        Assert.True(hit);
        File.WriteAllText(Path.Combine(gd, "champions.json"), "[]");
        cache.Get(StampCache<string>.StampOfFolder(gd), Load, out hit);
        Assert.False(hit);
        Assert.Equal(2, loads);
    }

    private sealed class CountingSource : RaidActions.Execution.IAccountSource
    {
        public int Reads;

        public Task<RaidExtractor.SavedExport> ReadAsync(CancellationToken ct)
        {
            Reads++;
            return Task.FromResult<RaidExtractor.SavedExport>(null!);
        }
    }
}
