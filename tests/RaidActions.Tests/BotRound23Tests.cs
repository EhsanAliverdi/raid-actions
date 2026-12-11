using RaidActions.Autoplay;

namespace RaidActions.Tests;

/// <summary>Bot round 23 (docs/BOT-ROUNDS.md): the table of the game's message boxes and what the bot does with each.</summary>
public class BotRound23Tests
{
    [Theory]
    [InlineData("ATTENTION", "The Hydra Clash has not started yet. Damage dealt before the Hydra Clash starts will not earn you Clash Points.\r\n\r\nAre you sure you want to continue?", MessageBoxTable.HydraNotStartedKey)]
    [InlineData("ATTENTION", "All selected Champions have already earned the maximum number of Scrolls.\r\n\r\nDo you wish to continue?", MessageBoxTable.MaxScrollsKey)]
    public void The_two_boxes_met_live_are_known_declined_and_keep_their_old_outcomes(string title, string text, string key)
    {
        var rule = MessageBoxTable.Classify(title, text);
        Assert.Equal(key, rule?.Key);
        Assert.Equal(BoxClass.Decline, rule!.Class);
        Assert.False(MessageBoxTable.MayAnswerYes(title, text));
    }

    [Theory]
    [InlineData("Purchase {0} for 100?")]
    [InlineData("Are you sure you want to sell 3 Artifacts?")]
    [InlineData("Are you sure you want to destroy this Artifact?")]
    [InlineData("Are you sure you want to sacrifice an Ascended Champion?")]
    [InlineData("Fuse this Champion now? All Champions used in this Fusion will be lost.")]
    [InlineData("Are you sure you want to use this Feast? It will instantly take this Champion to Rank 6.")]
    [InlineData("Are you sure you want to leave this Clan?")]
    [InlineData("Unlock this Slot?")]
    [InlineData("If you refill your Classic Arena Tokens now, 4 Tokens will be wasted. Continue anyway?")]
    [InlineData("Your Champion Collection and Inbox are already full. If you win any Champions from this Battle, they will replace the oldest item in your Inbox.")]
    [InlineData("Battles between now and the Reset will not affect your Ranking. Are you sure you want to continue with the battle?")]
    public void Purchases_sales_losses_and_overflows_are_declined_and_never_answered_yes(string text)
    {
        var rule = MessageBoxTable.Classify("ATTENTION", text);
        Assert.NotNull(rule);
        Assert.Equal(BoxClass.Decline, rule!.Class);
        Assert.False(MessageBoxTable.MayAnswerYes("ATTENTION", text));
    }

    [Theory]
    [InlineData("This account is logged in on another device. Re-log in?")]
    [InlineData("Please re-log in to update.")]
    [InlineData("Connection Error. Retry?")]
    [InlineData("A data download is required to continue playing. Raid will now download the files. Continue?")]
    public void Session_connection_and_download_boxes_are_left_alone(string text)
    {
        Assert.Equal(BoxClass.LeaveAlone, MessageBoxTable.Classify("", text)?.Class);
        Assert.False(MessageBoxTable.MayAnswerYes("", text));
    }

    [Fact]
    public void The_session_rules_win_over_a_destructive_word_in_the_same_text()
    {
        Assert.Equal(BoxClass.LeaveAlone, MessageBoxTable.Classify("", "Your session was lost forever? Please re-log in.")?.Class);
    }

    [Fact]
    public void Harmless_confirmations_may_be_answered_yes_by_the_flow_that_opened_them_and_unknown_boxes_get_the_generic_hour()
    {
        Assert.True(MessageBoxTable.MayAnswerYes("", "Do you want to skip this mini game?"));
        Assert.True(MessageBoxTable.MayAnswerYes("", "Are you sure you want to finish the battle?"));
        Assert.Null(MessageBoxTable.Classify("", "Something new the game added"));
        Assert.True(MessageBoxTable.MayAnswerYes("", "Something new the game added")); // the bot's own flows are written for it; Refuse never presses it
        Assert.Equal(TimeSpan.FromHours(1), MessageBoxTable.HoldFor(null));
        Assert.Equal(TimeSpan.FromMinutes(15), MessageBoxTable.HoldFor(MessageBoxTable.Classify("", "A Background Battle is running. Would you like to stop it?")));
        Assert.Equal(TimeSpan.FromHours(1), MessageBoxTable.HoldFor(MessageBoxTable.Classify("", "Unlock this Slot?")));
    }

    [Fact]
    public void Tags_and_line_breaks_do_not_hide_a_box_and_an_empty_box_is_unknown()
    {
        Assert.Equal("purchase", MessageBoxTable.Classify("", "<color=#e1f444>Purchase</color>\r\n  Gem for 5?")?.Key);
        Assert.Null(MessageBoxTable.Classify(null, null));
    }

    [Fact]
    public void Every_rule_has_a_unique_key_and_a_pattern_that_compiles_and_the_yes_rules_are_harmless()
    {
        Assert.Equal(MessageBoxTable.Rules.Count, MessageBoxTable.Rules.Select(r => r.Key).Distinct().Count());
        foreach (var r in MessageBoxTable.Rules.Where(r => r.Class == BoxClass.Yes))
            Assert.DoesNotMatch("purchase|sell|destroy|sacrifice|delete", r.Pattern);
    }

    [Fact]
    public void The_game_s_server_error_box_is_known_and_no_other_box_is()
    {
        Assert.True(MessageBoxTable.ServerIssue("Error", "The game is currently experiencing some issues. If you continue to see this error, please contact the Support Team."));
        Assert.False(MessageBoxTable.ServerIssue("Error", "Server connection failed. Please check your internet connection."));
        Assert.False(MessageBoxTable.ServerIssue("Sell", "Do you want to sell this artifact?"));
    }
}
