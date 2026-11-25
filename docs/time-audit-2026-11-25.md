# Time audit, 2026-11-25 (bot round 15)

Ehsan's complaint: the bot wastes time. This is where the wall-clock time of all four accounts went on 24 and 25 November, from the logs, and what was done about it.

## Method and limits

- Sources: `output\accounts\<id>\autoplay\bot.log` (all four, sessions split by their "Auto Play." header, de-duplicated; each log holds sessions of other accounts), `events-20261124/25.jsonl`,
  `scratch\bot-1125*.out`. Window: 24 Nov 10:56 to 25 Nov 15:42, 29 bot sessions, **20.5 h of bot time** (73,751 s between first and last line of each session; no gap inside a session
  was over 25 minutes). Between sessions the bot was stopped (the owner's stops, pauses, account switches): not counted as waste here, except the switches (item 6).
- Every second inside a session belongs to the gap between two log lines; the gap was put on the line that ended it. That is exact where the bot logs every step, and it
  mixes two things when an action is logged only at its end (a turn line). Where a number below is a sum of such gaps it says so. Per-24-h figures are the window's figure times 1.17.
- Most of the window ran on builds from before rounds 6 to 14 (round 6 deployed 25 Nov 10:25, round 9 at 11:38, round 11 at 12:22, round 12/13 after 14:47). Only about 1.5 h
  (`bot-1125d/e.out`, the 15:32 session) ran on the late builds. Each item says whether a later round already fixed it.

## Where the 20.5 h went (gap sums, so the categories overlap a little at the edges)

| Bucket (gap ends on a line of this kind) | Seconds | Share | Note |
| --- | --- | --- | --- |
| Battles (waiting for the result, result taps, Auto) | 25,578 | 35 % | the useful part; x2 speed is already on |
| Account-read lines | 13,383 | 18 % | the gap before a read line holds the step before it; the reads themselves were 2,085 x 2.4 s = **4,934 s (6.7 %)** |
| Navigation and closing screens | 9,747 | 13 % | of it 3,565 s is "travel" (591 trips, 1,110 screens, 3.2 s a screen) |
| Gear moves, pickers, upgrades | 7,779 | 11 % | Faction Wars team gear and put-back are the big part (item 7) |
| Shop, market, pass, quests, claims | 6,506 | 9 % | items 2, 3, 12 |
| Other single lines (stops, hold notes, reads of boards) | 5,895 | 8 % | |
| Simulation and team-search lines | 4,863 | 6.6 % | of it about 3,900 s is Cursed City (item 1) |

Per account (gap sums, seconds): battles 6,481 / 7,615 / 6,062 / 5,420 for 165001576 / 163404481 (BlackLord65) / 165078741 / 165181897; **simulation waits 379 / 3,929 / 352 / 203**:
one account carries almost all of the simulation waiting.

## Ranked wastes (seconds in the 20.5 h window; per 24 h of play in brackets)

| # | Waste | Window | Per 24 h | Status |
| --- | --- | --- | --- | --- |
| 1 | **Cursed City: the first team search of each level is thrown away, every BlackLord turn.** Each bot start learns again which champions a level locks. The first search runs over all champions (150 to 560 s, a level 20 search took 510, 639, 562 s on three turns), the team is refused on the team screen (the list scan finds the locked ones), the level is searched again without them (11 to 30 s). 6 of 7 levels per turn, 4 to 5 BlackLord turns a day. | 3,860 | about 4,500 | **fixed in round 15** |
| 2 | **Shop sweeps that claim nothing.** The Shop's red dot stays lit; the sweep clicks 17 to 22 dotted tabs (4.5 s each, 107 s a sweep). 22 sweeps, 3 claimed something. Round 6 (25 Nov 10:25) leaves such a dot for 4 h: still 6 empty sweeps a day on each account. | 2,351 (2,000 empty) | 2,750 before round 6; about 2,400 left with the 4 h cap | **escalated in round 15** (4 h, 8 h, 12 h) |
| 3 | **The quest board read again every 3 to 6 minutes** (4 tabs, Missions, two closes, 25 s a read): 65 reads in the window, 40 yesterday. | about 1,600 | about 1,900 | already fixed (rounds 7 and 9: "quests not opened: no red dot ... today's record knows the board", seen in the 14:17 and 15:01 sessions) |
| 4 | **Account reads repeated with no input in between** (the engine's read, the plan's read and the simulation's read of one state). 324 of 2,085 reads came within 10 s of the previous with nothing sent to the game (201 within 6 s). The 3 s reuse window of 6 Nov missed them. | 789 | about 920 | **fixed in round 15** (8 s window, same input guard) |
| 5 | **Second-opinion simulations** (`sim2:`) of the old gates: energy-push 31 x 14 s, Faction Wars, Cursed City (a 10 s box each, and in Cursed City the old search's own cost). | about 600 | about 700 | already fixed (round 11: only where the old engine decides) |
| 6 | **Account switches.** 29 sessions: the close/start of the game takes 77 to 90 s between two sessions (15 switches a day, about 1,200 s). On 10 of 12 switches before 24 Nov 20:11 the bot then waited another 76 to 128 s before its first read; after that 3 to 5 s, but 09:44 (300 s), 11:34 and 15:32 (84 s) show it again after a manual start. | about 3,300 | about 3,900 (about 1,200 avoidable) | open: the 84 s wait after a start is not in this repo's logs (needs a live look at what runs between "Auto Play started" and the first read) |
| 7 | **Faction Wars gear moves**: "High Elves team geared" 1,216 s, "Ogryn Tribes team geared" 1,380 s, "Banner Lords" 414 s, plus 5 "champions put back" at 250 s. | about 5,000 | about 5,800 | mostly before round 10 (5 s a piece instead of 9 s, one read per champion); re-measure |
| 8 | **Travel**: 3.2 s per screen closed. One close = settle (500 ms, 1,000 ms at the first and the last), a fresh read, 150 to 350 ms before the click, the click, the check. | 3,565 | 4,170 | round 2 trimmed it; the 1 s hold at each arrival is the part left (about 590 s) |
| 9 | **Locked content visited**: Hydra 8, Cursed City 7, Doom Tower 3 (open the Battle menu, drag, open the card, close, go home, 25 to 35 s). The hold is 6 h and survives a restart; a newly opened area must still be tried ("as they open we try them"). | about 500 | about 600 | open (needs an account-level or campaign trigger instead of a timer) |
| 10 | **Doom Tower map search for a floor** ("floor 50 not found on the Normal map (17 spots tried)", 44 map looks of 9 s, then a 4 h hold). | about 400 | about 470 | open |
| 11 | **Free refresh of the Classic Arena** with nobody under the power limit ("0 opponent(s) under 100,000", 35 turns of about 35 s): by Ehsan's rule of 30 Oct; the limit is absolute. | about 1,200 | about 1,400 | by rule |
| 12 | Pass hub sweep: 140 to 170 s a visit, every card and tab clicked, most "nothing came of it" (19 visits). Claims the red dot brought, so by rule; the per-card dots are not read. | about 3,000 | about 3,500 | open (would need the card dots read) |

Not waste: 5 stops from the app, one pause, "the game is frozen" 114 s once, the owner's manual restarts (4 sessions of under 2 minutes).

## What round 15 changes

1. **Cursed City keeps what a level showed locked** (`CcDisabledStore`, file `autoplay\cc-disabled.json` per account). It is saved when a level's list is scanned and when the team screen refuses a champion, loaded when a bot starts
   (`LivePlayGame.LoadDisabled`, from `LoadLocked` on the first plan and on a new rotation), valid for the rotation and 24 h from when it was first learnt. Effects: the first team search of a level already leaves them out
   (the pool is smaller and the search 5 to 20 times faster: second searches took 11 to 30 s against 150 to 560 s), and a level whose list an earlier bot read is not scanned again (the scan is two screens and about 60 s).
   Estimated: 3,000 s a day on BlackLord65. The refusal path (`LockedHeroException` on the team screen) still learns anything the list missed.
2. **A dot that stays lit empty is left longer each time** (`ChoresActivity.NotClaimableAfter`): 4 h after the first empty run (as before), 8 h after the second in a row, 12 h after the third. A run that claims, or the dot going out, starts again
   at 4 h. The count is saved with the other chores state (`Saved.EmptyStreak`). Rewards are still claimed only from lit dots and a lit dot that brings a claim runs at once as in round 6. Estimated 1,500 s a day.
3. **The account read is reused for 8 s** (`AccountReadReuse.Window`, was 3 s) when no input was sent to the game since the read began (the guard is unchanged: `MouseInput.LastSentUtc` covers clicks, wheel, drags and Esc). Estimated 450 to 650 s a day.

Not touched: spending, food-farm order, the arena limit, pause behaviour, the areas of rounds 9 to 14 (nothing in these logs shows them wasting time except item 2, which is round 6's own cap).

## Tests

`BotRound15Tests`: the wait doubles to the cap and the cap holds; 4 then 8 then 12 h in the activity; a dot going out or a claim restarts at 4 h; the streak survives a restart through `SaveState`/`LoadState`;
the read reuse window (inside, outside, input during or after the read, unknown input time, clock step back); the locked-champion file (round trip, empty levels dropped, other rotation, a day old, from the future, missing or broken file).
The full suite on a scratch build: 748 tests, 31 failures, all in tests that need the repo checkout or the screen (repo root, Unity UI, window fit, vision, CLI usage) because the build runs from the scratch folder; one
timing-sensitive Cursed City test (`BotRound5Tests.A_refused_team_is_searched_again...`) failed under the load of the full run and passes alone.

## Needs a live look

- Cursed City: the first "Cursed City: N level(s)' locked champions known from an earlier bot" line, that the first search of a level then takes under a minute, and that no level is skipped that the old way would have played
  (a champion locked only by "used elsewhere in the city" can free up inside the rotation; the 24 h bound and the refusal path cover it).
- The Shop's "dot stays lit but the Free items job claimed nothing: ... (8 hours)" line on the second empty run.
- That an 8 s reuse does not hide a result a background battle brought (every action still reads fresh: input resets the window).
