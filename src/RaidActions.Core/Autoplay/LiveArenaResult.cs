namespace RaidActions.Autoplay;

/// <summary>
/// A Live Arena match's result in the bot's words (bot round 27). The game's result dialog (BattleFinishLiveArenaDialogContext._battleResultType: 1 Victory,
/// 2 Defeat, 3 Draw) is set when a battle was fought. When the opponent leaves the draft the server ends the match after the turn's timer
/// (BattleFinishCause.UserConnectionTimeout, the game's own wait of about 165 s) and no battle exists, so the dialog carries no result type: 26 Nov 06:33
/// (BlackLord65), the bot read "Unknown" (also 21 Nov 3 times, 25 Nov 19:35: all about 370 s). A match that ends with no fight while it was the opponent's turn
/// is a win by walkover; an unreadable result with a fight, or on our own turn, stays Unknown.
/// </summary>
public static class LiveArenaResult
{
    /// <summary>The longest the bot waits in a match (the draft's turns and the opponent's timer included).</summary>
    public static readonly TimeSpan MatchLimit = TimeSpan.FromMinutes(10);

    public static BattleResult Resolve(int? resultType, bool fought, bool opponentsTurnLast, out string? note)
    {
        note = null;
        switch (resultType)
        {
            case 1: return BattleResult.Victory;
            case 2: return BattleResult.Defeat;
            case 3: return BattleResult.Draw;
        }
        if (!fought && opponentsTurnLast)
        {
            note = "the opponent left before the fight (the game ended the match on its turn timer): counted as a win";
            return BattleResult.Victory;
        }
        return BattleResult.Unknown;
    }
}
