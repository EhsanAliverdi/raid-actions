using RaidActions.App.Play;
using RaidActions.Game.Memory;
using RaidExtractor.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 19: the three items round 18 left open (first Events tap lost, pass card 4, inbox Collect on tokens).</summary>
public class BotRound19Tests
{
    private static UiTarget Item(float x) => new("menu-item", "side menu: AdventCalendar_h", null, "VillageHUD", new ClientRect(x, 100, 40, 40), true, true, true, false, "p", "AdventCalendar_h");

    [Fact]
    public void The_side_menu_is_out_only_while_an_item_is_on_the_screen()
    {
        Assert.True(LivePlayGame.SideMenuOut([Item(16)]));
        Assert.False(LivePlayGame.SideMenuOut([Item(-163)]));
        Assert.False(LivePlayGame.SideMenuOut([]));
    }

    [Fact]
    public void Closing_the_menu_is_a_known_click_that_is_never_repeated_as_an_opening_tap()
    {
        Assert.Contains("menu-close", PlayTargets.Kinds);
        Assert.DoesNotContain("menu-close", ClickGate.OpeningKinds);
        // The tap that follows the first one on the Events button is an opening tap (repeat only a lost one); the menu's own close is not.
        Assert.Contains("event-card", ClickGate.OpeningKinds);
    }

    [Theory]
    [InlineData(true, 50, false, "locked: reach account level 50", true)]
    [InlineData(true, null, true, "locked", true)]
    [InlineData(false, 50, true, "open, prize waiting", false)]
    [InlineData(false, 0, false, "open", false)]
    public void A_pass_card_the_account_level_does_not_reach_is_locked(bool locked, int? level, bool prize, string note, bool isLocked)
    {
        Assert.Equal(note, PassHub.Note(locked, level, prize));
        Assert.Equal(isLocked, PassHub.IsLocked(PassHub.Note(locked, level, prize)));
    }

    [Fact]
    public void Unreadable_pass_flags_leave_the_card_tapped_as_before()
    {
        Assert.Null(PassHub.Note(null, null, null));
        Assert.False(PassHub.IsLocked(null));
    }

    private static InboxEntry E(string msg, string icon, string expires = "23h 58m") => new("", msg, icon, true, null, expires);

    [Fact]
    public void Classic_tokens_at_the_cap_are_refused_by_the_game_so_not_pressed()
    {
        var res = new Dictionary<string, double> { ["Token"] = 10, ["Arena3x3Token"] = 7 };
        // The two entries of 25 Nov 16:32: "Quest Reward Token" and the Classic Arena refill the bot's text read called Silver.
        Assert.NotNull(InboxCaps.AtCap(E("Quest Reward", "Token item 4/0 UI/ResourceIcons/Token"), res));
        Assert.NotNull(InboxCaps.AtCap(E("Challenge Reward", "Silver item 3/0 UI/Icons/Bmi/ResourceTokensMax", "29m"), res));
        // Below the cap (7.4 of 10, regeneration counts): pressed.
        Assert.Null(InboxCaps.AtCap(E("Quest Reward", "Token item 4/0 UI/ResourceIcons/Token"), new Dictionary<string, double> { ["Token"] = 7.43 }));
        Assert.Null(InboxCaps.AtCap(E("Quest Reward", "Token item 4/0 UI/ResourceIcons/Token"), new Dictionary<string, double>()));
    }

    [Fact]
    public void Tag_and_live_tokens_have_their_own_resource_and_cap()
    {
        var tag = E("Quest Reward", "Token item 3/0 UI/Icons/Bmi/ResourceArena3X3TokensMax");
        Assert.Equal(("Arena3x3Token", 10), InboxCaps.TokenResource(tag));
        Assert.Null(InboxCaps.AtCap(tag, new Dictionary<string, double> { ["Token"] = 10, ["Arena3x3Token"] = 0 }));
        Assert.NotNull(InboxCaps.AtCap(tag, new Dictionary<string, double> { ["Arena3x3Token"] = 9 }));   // a refill only with none left
        Assert.NotNull(InboxCaps.AtCap(tag, new Dictionary<string, double> { ["Arena3x3Token"] = 10 }));
        var live = E("Reward", "LiveArenaToken");
        Assert.Equal(("LiveArenaToken", 5), InboxCaps.TokenResource(live));
        Assert.NotNull(InboxCaps.AtCap(live, new Dictionary<string, double> { ["LiveArenaToken"] = 5 }));
    }

    [Fact]
    public void Gifts_that_are_no_tokens_are_never_held_back_by_a_cap()
    {
        var gem = E("Event Reward", "Gem item 4/0 UI/ResourceIcons/Gem");
        Assert.Null(InboxCaps.TokenResource(gem));
        Assert.Null(InboxCaps.AtCap(gem, new Dictionary<string, double> { ["Token"] = 10, ["Gem"] = 99999 }));
    }

    [Fact]
    public void Inbox_rule_boosters_only_in_their_last_day_is_kept()
    {
        var xp = E("Free Gift", "XpBooster item 8/0 UI/Icons/Bmi/XpBooster", "70d 3h");
        Assert.True(LivePlayGame.IsBooster(xp));
        Assert.False(ChoreRules.ExpiresWithinADay(xp.Expires));
        var last = xp with { Expires = "5h 10m" };
        Assert.True(LivePlayGame.IsBooster(last) && ChoreRules.ExpiresWithinADay(last.Expires));
        // An unreadable time is never "last day".
        Assert.False(ChoreRules.ExpiresWithinADay(""));
    }
}
