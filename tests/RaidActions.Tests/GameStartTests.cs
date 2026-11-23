using RaidActions.Autoplay;
using Xunit;

namespace RaidActions.Tests;

public class GameStartTests
{
    [Fact]
    public void Starts_the_game_only_when_it_is_not_running()
    {
        Assert.True(GameStart.ShouldStart("Raid.exe is not running. Start the game and log in first."));
        Assert.False(GameStart.ShouldStart(null));
        Assert.False(GameStart.ShouldStart("The game's memory could not be read."));
    }

    [Fact]
    public void Says_which_try_it_is()
    {
        Assert.Contains("starting it through Plarium Play", GameStart.Message(1));
        Assert.Contains("try 3", GameStart.Message(3));
        Assert.Equal(TimeSpan.FromMinutes(5), GameStart.Wait);
    }
}
