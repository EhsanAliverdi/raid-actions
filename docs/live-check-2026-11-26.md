# Live check of rounds 29 to 36 (bot round 37), 26 Nov 2026, 09:00 to 17:11 local (UTC+11)

Sources: the four `bot.log` (26 Nov part, merged by time; the file name is not the account of a session), `events-20261126.jsonl` (UTC), settings.json (read only). Window for errors: 12:46 on.
Sessions after 12:46: 165181897 12:48 to 13:28 and 16:44 to 17:11, 165001576 13:30 to 14:17, 163404481 (BlackLord65) 14:19 to 15:50, 165078741 16:04 to 16:43.

## Per item

| Round | Promised | Verdict | Evidence |
| --- | --- | --- | --- |
| 29 | arenas and Cursed City run beside a background battle | arenas work; Cursed City not exercised | 13:38 and 14:42 Doom Tower auto-climbs: one hold line saying what waits, none every 5 s. During the 14:42 to 15:08 climb Classic Arena (4 fights), Tag Team (2) and Live Arena (1) ran. Cursed City was not due. Live Arena "Unknown. 609 s" (10 minutes of "looking for an opponent", reward came): a result-read gap also seen 3 times on 23 to 25 Nov, not new |
| 29 | Gem Mine collected | **broken, fixed** | 14:06:56 and 14:20:02 "the gem Mine's context was not read": no node carries `GemMineBuildingContext`; the village binds the Mine as `BuildingUI 'GemMine'` with no context (2 Nov dump: its child `GemsCounter_h` is the clickable bubble). The fixed-spot fallback got 2 gems at 14:20 and nothing at 14:07. Fix: bubble found by that binding (change 1) |
| 29 | Market checked right after its refresh | partly | `chores/market` events 14:02, 14:20, 14:26 (nothing to buy, the dot job 6 min after a buy), 15:34 (2 shards in one visit, so that visit came a set late), 16:04. No log line shows the refresh time that was read, so the lag cannot be measured |
| 31 | Use the PC: focus flick | works | useThePc true on all four accounts; 3 taps lost in the whole afternoon ("the tap changed nothing ... sent once more": 13:51, 14:04, 16:50). The one "did not take the focus: no click sent" (12:48:54, then a BlockingView error and a PromoCode close error) is before round 33; none since |
| 31 | no yielding in this mode | **broken (cosmetic), fixed** | 6 "hands off: the last input on the PC was -0 s ago" lines (12:48 x2, 13:50, 14:01, 14:03 x2) with YieldToPersonMinutes 0: the idle clock reads a few ms ahead of ours, so `now - person < 0 min` was true. The waits ended at once. Fix: no yield check at 0 (change 3) |
| 36 | "scrolled (use the PC)" lines | works | 44 lines 14:20 to 16:28, 2 to 47 notches each, at most one per 5 s |
| 32 | step plan "next: X because Y" | works | 124 `order` events: quest rows first ("advances an open quest (ArenaBattle, 4 left)"), producers before consumers ("Free rewards ... gives keys or energy that Spending energy spends", 7 times), a fair turn only for Live Arena 03:58Z. Issues: (a) Spending energy chosen for "Summon, 3 left" at 05:51, 06:03, 06:07Z on 165181897 although the quest summon was paused until tomorrow at 01:51Z (the plan does not know the pause; the energy rows still ran, so only the reason is wrong); (b) Faction Wars at 05:25Z on 165078741 with the Tag Team quest (3) open: Tag did not run first (tokens unknown, not provable) |
| 32 | stuck-battle ending | works | 14:17 Spirit Keep 12 (owner: correct); no other stall |
| 32 | Next account response | not exercised | no request in the window; 11 rotation and 6 app stops. A rotation stop lands at the end of a step (05:43Z after a 17 minute Faction Wars step in a 45 minute slice) |
| 33 | Faction Wars Replay chains | not exercised | 05:37 to 05:42Z (165078741) three crypt battles at stages 3, 4, 5: each a new stage, so no Replay applies; "result open" on each. No "no Replay on the crypt result" line. Replay works on `BattleFinishStoryDialog` (16:17 result-replay); the crypt result's Replay name stays unverified |
| 34 | travel: direct trips, "travel summary" | **broken, fixed** | 12 trips after 14:18: every one "by the village" (or the path failed); 10 summaries all "saved about 0 s". The walks closed ArenaDialog, ArenaHUD, BattleModeSelectionDialog (14:58:34 to 37, 15:09:00 to 03) and then went on to the village: the Battle menu is not among the visible views under an arena screen, so `ScreenGraph.Plan` found no open node of the chain. Fix: a screen below the target in the tree counts (change 2). 16:51:03 "the path to the Battle menu from the Battle menu did not work" (nothing to close): the village fallback worked |
| 36 | Doom Tower plain floors, floor 70 boss, 71 to 79 | works | 163404481: floor 70 team search 14:19:45, fielded 14:28 (simulated 100%), boss won 14:31; floor 71 role search (6 seeds, control 6.8 for Conellia ...), auto-climb 14:42:35 from floor 71, 9 of 9 floors won 15:08:57, results collected 15:10. 165001576 13:38 auto-climb lost at floor 2 (before round 36); 165181897: Doom Tower locked |
| 36 | quest Go jumps | not exercised | no "by the quest's Go" line; the bot reads the quests and leaves |
| 32 | inbox token items over the cap in their last 2 hours | not exercised | over-cap entries seen had 10 to 24 hours left (14:49, 16:21 "would go over the cap: left"); the accept-with-loss button name is still unverified |

## Errors since 12:46

Three, all on 165181897 between 12:48 and 12:51 (before round 33's focus work): "Not clicked (tavern: empty the main slot): The game window did not take the focus" (12:48:54), "BlockingView: no back/close element identified" (12:49:54, chores paused), "the quest's summon paused until tomorrow: ... the screen shows PromoCodeOverlay" (12:51:35). Nothing since 13:15.
Costly warnings: 16:14:58 and 16:20:28 (165078741) "Start did nothing; the screen shows ... QuestNotification" after a Start whose answer took 25 s: two energy rows skipped for the turn although energy covered the cost. Cause not provable (notification queue on top, or a lost click); not changed.

## Screen visits that achieved nothing (since 12:46)

Pass hub "nothing came of it" 25; Claim All on 0 events 8; loyalty "nothing to collect" 4; "claimed nothing" 7; inbox visits with nothing in the last day 2 and over-cap Collect presses 3 (the game's warning, entry left); Market "nothing to buy" 4; Keeps "closed today" 8 (each a 10 s forecast plus the trip); the Doom Tower card on 165181897 (locked) once; trips through the village 12 (change 2); Faction Wars gear moves of 9 minutes before three stage runs.

## Changes (bot round 37)

1. Gem Mine bubble by the `BuildingUI 'GemMine'` binding when no context node exists; the log says which way was used. Test in `PlayTargetsTests`. Live look: the next collect should log "its bubble is tapped (found by the building's binding)".
2. Navigator: `ScreenGraph.Plan` closes down to the target when a screen below it in the tree is open (arena dialogs or map to the Battle menu). Test in `BotRound37Tests`. Live look: `travel: ... by back to the Battle menu` and a non-zero "saved about N s".
3. No hands-off yield when YieldToPersonMinutes is 0. Test in `BotRound37Tests`.

Not changed (not provable from the logs): the Summon quest reason while paused, the Start-did-nothing skips, Live Arena Unknown results, the Market lag.
