# Live check of rounds 9 to 17 (bot round 18), 25 Nov 2026, 13:42 to 18:30 local

Sources: the four `bot.log` (cut at the day's last midnight and 13:42, matched by time and the "rotation: from account X to Y" lines, because until 17:57 a rotation-started bot wrote into the previous
account's log), `events-20261125.jsonl` (UTC), `today-2026-11-25.json`, `state.json`, `scratch\bot-1125b.out`. The log file name is not the account of a session; the account is the one in the session's
"Settings and status" line or the champions on the screen. Sessions: BlackLord65 (163404481) 13:42 to 14:09 and 17:57 on; 165181897 15:32 to 15:43; 165078741 16:20 to 17:07 (the 16:2x lines);
the 17:08 to 17:57 session is 165001576.

## Round by round

| Round | Promised | Verdict | Evidence |
| --- | --- | --- | --- |
| 6 | red dots read on every village arrival, jobs first | works | 22 "village arrival: red dots: ..." lines, each followed by "red dots: X -> job" and the job (16:32:08 QuestButton -> quests, claimed at 16:32:15; 17:32:29 the same). A dot that stayed lit empty: "not opened again until the dot goes out (or 4 hours)" 6 times, saved in `state.json` (`notClaimable`) and kept by the next bot |
| 6 | repeat while a dot keeps claiming | **broken** | the pass job "claimed 1" on its 2nd and 3rd run every turn (15:42, 16:27, 16:29, 17:15, 17:17) with nothing claimed: the login program's day item pressed again ("pressed loyalty: 0 on Loyalty90DOverlay", 9 times). Each repeat is a 2.2 minute pass hub + challenges + menu + events visit (17:10:47 to 17:17:40: 4.3 minutes of it for nothing). **Fixed** (item 1 below) |
| 9 | quest tab and challenge overall prizes | not exercised | no daily/weekly/monthly tab and no challenge category was completely done in the window; neither "claimed quest tab N's reward" nor "every quest is done but no reward element was found" appears, and no `challenge-prize` line. The Advanced tab (3) has no tab chest: its progress items (`ProgressItem` + `PrizeBase`, sliders disabled) are not a target; its "0 claimable, N completed, Claim all: not found" line and a screen dump come on every quest read (6 times) |
| 9 | no reward screen opened without a red dot | partly | playtime gifts "none ready (timer ...): not opened" (6), quests "not opened: no red dot" (14:00:59, 14:03:19, 17:58:03), events "no red dot on the Events button: not opened" (18:06:14). Still opened with no dot of their own: the pass hub cards (31 "CollectAllRewardsButton ... nothing came of it"), the loyalty programs (9 "nothing to collect", 9 phantom presses), the five Challenges tabs, the Tournaments page (2 looks), Inbox (dot lit by non-expiring mail: "no gifts in their last day") |
| 9 | ready instead of fixed pauses, arena result | works | no "arena result stayed open" error; arena results closed in 17 battles |
| 10 | gear changes judged on the champion screen | works | 15:34 to 15:37 Medicus/Heiress/Fencer/Magister: every piece "the champion screen's slot is empty and the others are as they were", one account read per champion; Banner Lords equip 16:37 to 16:40: "verified on the champion screen" for all 6 steps |
| 11, 12 | gates on the new engine, cache, early stop | works | `forecast ... (new engine, early stop after 20 runs, 4 s)`, `sim2:` lines only where the old engine decides; the Cursed City search ranks 4 candidates in 2 s |
| 12 | held turns / Next account | not exercised | no `held-turns.json`, no `next-account.request` event; the 11 stops of the day were "stopped from the app" or rotation (45 and 90 minutes) |
| 7 | day record and Today checklist | works (file); banner not checked | `today-2026-11-25.json` exists on all four accounts and is current (07:31Z); items, quest counts, per-area battle counts, "cannot" with its reason (`chores:pass` "the dot stays lit but nothing can be claimed"). The quest board is not reread without a dot when the record knows it (3 lines). It is reread after every quest fight (5 "back after 1 run: reading the quests", 25 to 35 s each, by design) |
| 13 | Iron Twins closed days | not exercised | no Iron Twins row ran in the window. Keeps use the learnt schedule: "Void Keep Normal stage 12/13 ... closed today" at 17:02:45 and 17:44:05, each after a 10 s forecast and a trip |
| 14 | stage team history seeding | works | 16:47:46 Dragon's Lair Normal 11 "seeded from the battle history", fielded, won twice; 17:03:53 and 17:54:01 Magic Keep 11, 17:33:21 Dragon's Lair 11 on another account; a team found on a first visit was not taken for the player's |
| 15 | Cursed City locked champions kept | not exercised | no `cc-disabled.json` on any account: no Cursed City level was played or scanned since 17:08 (only background team searches, 0% win at level 1 on two accounts). BlackLord's turn (17:57 to 18:30) had not reached it |
| 15 | red-dot back-off 4 h / 8 h / 12 h | 4 h works; 8 h and 12 h not reachable yet | six "(or 4 hours)" lines; the second empty run is due after 20:30 |
| 15 | account read reuse 8 s | no evidence of harm | 219 reads in the window (453 s). 20 reads 3 to 8 s apart after 17:08, all with a click between them (the guard holds); a reuse hit logs nothing |
| 16 | no yield after a switch | works from the first switch that used it | 17:57:46: "start-up: the switch ended 3 s ago; its last input, 27 s ago, is the bot's own" and the first read 11 s after the start, no yield. The 17:08:42 start still waited 80 s (the switch before it was run by the old build) |
| 16 | "hands off" said once per input | **broken** | 17 lines in 2 minutes at 17:08 for one input. The input's time is now minus the idle milliseconds, a few ms different each call, so `_yieldSaidFor != person` was always true. **Fixed** (item 2) |
| 17 | co-op / Conquest claims | not exercised | the build went live at 17:57; no account had an Events dot since. Before it, 16 "CooperationEventWorldBossDialog (a co-op event) is not built yet: left", one per pass run |
| 17 | refused arena opponent | not exercised | no refusal since 17:57; the 17:20:08 error ("expected the team selection ... the screen shows ArenaDialog") is the one it handles |

## Errors after 13:42 (events and logs)

1. **13:44:21 to 13:46:00, BlackLord65: "Index was out of range ... (Parameter 'index')" three times** (free-rewards after the Daily tab click, "going home failed" twice, classic-arena twice). Auto Play stopped on 3 errors,
   the game was closed and started again; it did not come back. Round 9 to 12 build. No stack was logged, so the line cannot be found. **Change:** an error whose type is a bug of ours (argument, index, null, invalid operation, key, cast, format)
   now carries the first bot stack frame in its event text (` [at Namespace.Type.Method(...)]`), so the next one names its place.
2. **13:47:22, 13:52, 13:55:25, 13:58, 14:01:18, 14:08:47, BlackLord65: "unequip stopped (exit 2): The UI state could not be read"** at the first Champions click of the put-back (Mycolus, Old Ghrukkus, Shatterbones, Lorn the Cutter,
   Rockbeast). `stopped.png` shows the champion screen up and drawn (Dorothy Gale). `ReadUi` (raid-extractor Core) returned no state for 15 reads (4.5 s) and gave a reason only once ("the UI changed between reads"). The same screen read
   fine on 165181897 at 15:34 and on BlackLord at 17:59. Not provable from the logs (Core's reader, no stack); not changed. Each failure cost about 25 s.
3. 16:20:08 / 17:20:08 Classic Arena Battle tap: "the screen shows ArenaDialog" (round 17 handles it as a refusal; not seen since 17:57).
4. Inbox "Collect ... did not take it" three times (16:32:53 Challenge Reward Silver 29 min, 16:33:02 Quest Reward Token 23h 58m, 16:33:11 the same Silver again; 11:49 twice earlier with the same Token). After each, the entry is still listed. Why the game
   does not take them is not shown (the dump is a plain list; the resource may be at its cap with no warning window). **Fixed:** the same Silver was pressed twice because the "left this time" key held the time left ("30m" then "29m").
5. Warning 16:44:31 "red dot on RecommendedQuestButton_h: the bot does not handle it yet" (the quest job runs from QuestButton at the same time, so the dot is covered).
6. Taps that changed nothing and were sent again: 13 (event-card on 8 of 8 Events visits: the first tap on the Events card is lost every time; pass-card 3: card 4 of the pass hub never opens, 2 tries each run; mode-dt 1; village-battle 1).
   The resend works; the cost is about 3 s each. Not changed (the cause is the game's, not provable from the logs).

## Screen visits that achieved nothing (after 13:42)

- Pass hub "CollectAllRewardsButton ... nothing came of it": 31 (about 11 s each, 4 per pass run). Challenges: five tabs every run.
- Loyalty programs: 9 x "nothing to collect" (Loyalty14DayProgram, aggregator) and 9 phantom presses ("pressed loyalty: 0"): about 25 s a run. **Fixed** (item 1).
- Pass job repeats with only the phantom press: 5 runs, about 2.2 minutes each (11 minutes). **Fixed.**
- Events: "Claim All tapped on 0 event(s)" 7; the co-op screen opened and left 16 times (before round 17).
- Shop sweeps with nothing to claim: 16:29:36 (86 s, 16 tabs), 17:17:40 (100 s). 18:27:46 claimed one offer (92 s). Sparring Pit "claimed nothing" twice (15 to 27 s). Both go to 8 and 12 hours on later empty runs (round 15).
- Tournaments page looked at twice ("a new tournament; nothing claimed there: a web page").
- Inbox visit with nothing in its last day (16:32 to 16:33, 50 s); inbox Collect x3 failed.
- Quest board read after every quest fight (5, 25 to 35 s) and a screen dump of the Advanced tab on every read (6 dumps).
- Locked content tried: Doom Tower card on 165181897 (16:45:28 to 16:45:45), Hydra on 165001576 and 165181897 (held 6 h).
- Forecasts before a "closed today" Keep: 2 x 10 s plus the trip.
- Classic Arena free refresh with nobody under the limit: 6 (by the owner's rule: the limit is absolute).
- Faction Wars gear moved for 7 to 17 minutes before the stage forecast said 0 % / 17 % ("stays at stage 6 / 13 today"): the lower stage is still played with that gear, so not empty.

## Fixes in this round (branch bot18)

1. **Loyalty programs once a day.** `LoyaltyVisits` (`autoplay\loyalty-visits.json` per account): a program whose day item was pressed is not opened again until the next UTC day, one that had nothing to collect for 3 hours;
   the menu loop skips it before opening. The press no longer makes the pass job repeat itself. Expected: two pass runs of about 2.2 minutes saved on every account turn that starts with a lit Events/Battle Pass dot, and about 25 s on the
   first run too.
2. **"Hands off" said once per input** (`AutoplayEngine.SameInput`, two-second tolerance).
3. **Inbox "left this time" key without the time left** (`LivePlayGame.InboxEntryKey`).
4. **Bug site in error events** (`AutoplayEngine.CodeSite`).

Tests: `BotRound18Tests` (6): jittering input time says the line once (engine with the fake host), same-input rule, code-site rules, inbox key, loyalty skip rules (pressed for the day, empty for 3 h, new day, clock back), file round trip and broken file.
Full suite on a scratch build: 782 tests, 31 failures, the same environmental ones as rounds 3 to 17 (CLI, real-step, Unity UI, vision, window fit, reference screenshots, offset merge, and the timing-sensitive `BotRound5Tests` refused-team test).

## Left open (needs more than the logs)

- The BlackLord "Index out of range" stop and the six "UI state could not be read" stops: wait for a stack frame (item 4).
- The first tap on the Events card is lost on every visit; the Collect tap on inbox Tokens and Silver does not take; pass card 4 never opens (could be remembered per day).
- Round 9's quest-tab chest and challenge prize, round 12's Next account, round 13's Iron Twins days, round 15's Cursed City file, round 17's co-op claims and refused opponent: look again when each has had a chance to run.
