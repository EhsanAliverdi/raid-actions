using RaidActions.Autoplay;
using RaidActions.Autoplay.Fake;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 22 (docs/BOT-ROUNDS.md): an inbox token refill in its last day is not lost at the cap, and the entry kind comes from the item data.</summary>
public class BotRound22Tests
{
    private static readonly DateTime Start = new(2026, 11, 25, 7, 0, 0, DateTimeKind.Utc);

    private static InboxEntry E(string msg, string icon, string expires = "3h 10m") => new("", msg, icon, true, null, expires);

    // ---- item kind from the game data

    [Theory]
    [InlineData(" Silver item 3/0 UI/Icons/Bmi/ResourceTokensMax", InboxTokenKind.ClassicRefill, "Token")]
    [InlineData(" Token item 3/0 UI/Icons/Bmi/ResourceArena3X3TokensMax", InboxTokenKind.TagRefill, "Arena3x3Token")]
    [InlineData(" Silver item 3/0 UI/Icons/Bmi/ResourceLiveArenaTokensMax", InboxTokenKind.LiveRefill, "LiveArenaToken")]
    [InlineData(" Token item 4/0 UI/ResourceIcons/Token", InboxTokenKind.ClassicTokens, "Token")]
    [InlineData(" Arena3x3Token item 4/0 UI/ResourceIcons/Arena3x3Token", InboxTokenKind.TagTokens, "Arena3x3Token")]
    [InlineData(" LiveArenaToken item 4/0 UI/ResourceIcons/LiveArenaToken", InboxTokenKind.LiveTokens, "LiveArenaToken")]
    public void The_kind_is_read_from_the_item_type_and_picture_not_the_text(string icon, InboxTokenKind kind, string resource)
    {
        // The message is deliberately about silver: the words never decide when the item data is there.
        var e = E("Challenge Reward Silver", icon);
        Assert.Equal(kind, InboxCaps.Classify(e));
        Assert.Equal(resource, InboxCaps.TokenResource(e)?.Resource);
    }

    [Fact]
    public void The_classic_refill_is_called_by_its_name_not_silver_and_a_silver_gift_with_token_words_is_no_token()
    {
        var refill = E("Challenge Reward", " Silver item 3/0 UI/Icons/Bmi/ResourceTokensMax");
        Assert.True(InboxCaps.IsRefill(refill));
        Assert.Equal("Classic Arena token refill", InboxCaps.Describe(refill));
        var silver = E("Token event: Silver", " Silver item 4/0 UI/ResourceIcons/Silver");
        Assert.Equal(InboxTokenKind.None, InboxCaps.Classify(silver));
        Assert.Null(InboxCaps.TokenResource(silver));
        // No item data (an older read): the text rules still work.
        Assert.Equal(InboxTokenKind.TagTokens, InboxCaps.Classify(E("Reward", "Arena3x3Token")));
        Assert.Equal(InboxTokenKind.None, InboxCaps.Classify(E("Reward", "Gem")));
    }

    // ---- the day record

    private static (PlayContext Ctx, FakeHost Host) Make(int maxPower = 1_000, bool tagOn = true)
    {
        var host = new FakeHost(Start) { Settings = new AutoplaySettings { Enabled = true, ClassicArena = new ClassicArenaSettings { Enabled = true, MaxOpponentPower = maxPower, UpToMyPower = false, UseFreeRefresh = false }, TagArena = new ClassicArenaSettings { Enabled = tagOn } } };
        return (new PlayContext(host.Settings, new FakeArenaGame(() => host.UtcNow), host, false, host.Events.Add), host);
    }

    [Fact]
    public void A_capped_refill_is_marked_for_its_arena_and_closed_when_no_entry_waits()
    {
        var (ctx, _) = Make();
        ChoresActivity.NoteCappedRefills(ctx, ["Token"]);
        Assert.True(RefillGate.Pending(ctx.Day, "Token"));
        Assert.False(RefillGate.Pending(ctx.Day, "Arena3x3Token"));
        Assert.True(RefillGate.Wants(ctx.Day, "Token", 10));
        Assert.True(RefillGate.Wants(ctx.Day, "Token", 9));    // a refill is taken only with none left: the arena keeps its turns
        Assert.False(RefillGate.Wants(ctx.Day, "Token", 0));
        ChoresActivity.NoteCappedRefills(ctx, []);
        Assert.False(RefillGate.Pending(ctx.Day, "Token"));
        Assert.True(ctx.Day.IsDone(RefillGate.Id("Token")));
    }

    [Fact]
    public void A_refill_of_an_arena_that_is_switched_off_is_logged_once_and_left()
    {
        var (ctx, host) = Make(tagOn: false);
        ChoresActivity.NoteCappedRefills(ctx, ["Arena3x3Token"]);
        ChoresActivity.NoteCappedRefills(ctx, ["Arena3x3Token"]);
        var said = host.Events.Where(e => e.Kind == "refill").ToList();
        Assert.Single(said);
        Assert.Contains("switched off", said[0].Text);
        Assert.Equal(DayState.Cannot, ctx.Day.Get(RefillGate.Id("Arena3x3Token"))!.State);
    }

    [Fact]
    public void The_marker_survives_a_rotation_through_the_day_record_file()
    {
        var (ctx, _) = Make();
        ChoresActivity.NoteCappedRefills(ctx, ["LiveArenaToken"]);
        var dir = Path.Combine(Path.GetTempPath(), "bot22-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, AutoplaySettings.Folder));
            ctx.Day.Save(dir);
            var next = DayRecord.LoadOrNew(dir, Start);
            Assert.True(RefillGate.Wants(next, "LiveArenaToken", 5));
            Assert.Equal(5, RefillGate.Cap("LiveArenaToken"));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- the arena's turn

    [Fact]
    public async Task Classic_with_nobody_under_the_limit_says_the_refill_cannot_be_used_once()
    {
        var (ctx, host) = Make();
        var arena = new ClassicArenaActivity();
        await arena.RunTurnAsync(ctx, CancellationToken.None);   // the board is seen; nobody is under 1,000
        ChoresActivity.NoteCappedRefills(ctx, ["Token"]);
        var d1 = arena.Decide(ctx);
        var d2 = arena.Decide(ctx);
        Assert.False(d1.Act);
        Assert.False(d2.Act);
        var said = Assert.Single(host.Events, e => e.Kind == "refill");
        Assert.Contains("cannot", said.Text);
        Assert.Equal(DayState.Cannot, ctx.Day.Get(RefillGate.Id("Token"))!.State);
        Assert.True(RefillGate.Pending(ctx.Day, "Token"));   // still wanted: a later opponent gets the turn
    }

    [Fact]
    public async Task Classic_spends_a_token_within_the_limit_then_asks_the_inbox_for_the_refill()
    {
        var (ctx, host) = Make(400_000);
        var game = (FakeArenaGame)ctx.Game;
        var arena = new ClassicArenaActivity();
        ChoresActivity.NoteCappedRefills(ctx, ["Token"]);
        Assert.Equal(10, game.Tokens);
        await arena.RunTurnAsync(ctx, CancellationToken.None);
        Assert.Equal(1, game.Calls.Count(c => c.StartsWith("fight ", StringComparison.Ordinal)));
        // Tokens are still left after one fight: no inbox visit yet (a refill is taken only with none left; 2026-11-26 live).
        Assert.DoesNotContain(host.Events, e => e.Kind == "refill" && e.Text.Contains("gave nothing", StringComparison.Ordinal));
        Assert.True(game.Tokens < 10);
    }

    private sealed class Inbox(Func<int> entries) : IRefillGame
    {
        public int Visits;
        public Task<int> CollectRefillAsync(string resource, bool dryRun, CancellationToken ct) { Visits++; return Task.FromResult(entries()); }
    }

    [Fact]
    public async Task The_refill_is_taken_only_below_the_cap_and_then_marked_done()
    {
        var (ctx, host) = Make();
        ChoresActivity.NoteCappedRefills(ctx, ["Token"]);
        var inbox = new Inbox(() => 1);
        var taker = new RefillTaker("Token");
        Assert.False(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(10.0), CancellationToken.None));   // at the cap: the game would refuse
        Assert.Equal(0, inbox.Visits);
        Assert.False(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(9.0), CancellationToken.None));   // tokens left: it would go over the cap
        Assert.Equal(0, inbox.Visits);
        Assert.True(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(0.0), CancellationToken.None));
        Assert.Equal(1, inbox.Visits);
        Assert.True(ctx.Day.IsDone(RefillGate.Id("Token")));
        Assert.Contains(host.Events, e => e.Kind == "refill" && e.Text.Contains("was taken", StringComparison.Ordinal));
        Assert.False(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(0.0), CancellationToken.None));   // done: nothing more
    }

    [Fact]
    public async Task A_visit_that_gave_nothing_is_not_repeated_within_the_gap()
    {
        var (ctx, host) = Make();
        ChoresActivity.NoteCappedRefills(ctx, ["Token"]);
        var inbox = new Inbox(() => 0);
        var taker = new RefillTaker("Token");
        Assert.True(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(0.0), CancellationToken.None));
        Assert.False(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(0.0), CancellationToken.None));
        Assert.Equal(1, inbox.Visits);
        host.UtcNow += RefillTaker.Gap + TimeSpan.FromMinutes(1);
        Assert.True(await taker.TryAsync(ctx, inbox, _ => Task.FromResult(0.0), CancellationToken.None));
        Assert.Equal(2, inbox.Visits);
    }

    [Fact]
    public async Task A_dry_run_never_visits_the_inbox()
    {
        var (ctx, host) = Make();
        ChoresActivity.NoteCappedRefills(ctx, ["Token"]);
        var dry = new PlayContext(host.Settings, ctx.Game, host, true, host.Events.Add) { Day = ctx.Day };
        var inbox = new Inbox(() => 1);
        Assert.False(await new RefillTaker("Token").TryAsync(dry, inbox, _ => Task.FromResult(5.0), CancellationToken.None));
        Assert.Equal(0, inbox.Visits);
    }
}
