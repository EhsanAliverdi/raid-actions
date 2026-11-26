# Turn reviews, 26 and 27 November 2026 (bot round 42)

Owner, 27 Nov: "our app is not efficient at all; many things stayed undone ... 3 hours is more than enough to handle each account." This is the review run over the event logs of
all five accounts (`output\accounts\<id>\autoplay\events-*.jsonl` and the day records, read only) for the game days 2026-11-25 (21:00 local 25 Nov to 21:00 local 26 Nov, complete) and
2026-11-26 (21:00 local 26 Nov onward, still running when this was made, so its "left" is the state at the time of the run). The report below is the output of
`RaidActions.exe turn-review --accounts <output\accounts> --days 2026-11-25,2026-11-26 --out <folder>`; the per-turn lines are in `review-<day>-<account>.jsonl` beside it
(scratch only, nothing was written into the accounts' folders). From round 42 the live bot writes the same review at every turn end.

## What the numbers say

- Time is not the shortage the owner suspects, the order is. On the complete game day 25 Nov the accounts played 244 to 517 minutes: 163404481 (BlackLord65, 90-minute slices) 517 min in 20 turns, the others 244 to 281 min in 7 to 10 turns. That is already about 4 hours or more each, against the 3 hours the owner says is enough.
- Where the minutes went (all accounts, both days): battles 57%, travel 15% (menus, reads, trips home), gear moves 11% (223 min), chores 11%, waits 4% (hands off, blocked input), errors 1%, idle 1%.
- Gear moves are the worst per minute: 163404481 spent 22 min on a Cursed City gear move that then played 0 battles; 165001576 16 min for Faction Wars that played 1 battle; 165181897 14 min for Faction Wars that played 2 battles. The step plan puts expiring keys first, but it does not weigh the move's cost against the battles the keys will buy.
- Classic Arena tokens sat at 8 to 10 of the cap 10 at the end of turns on four accounts (a capped resource is lost): the arena is "Endless" and so ranks in the plain order behind the energy rows, which take the whole slice.
- Cursed City, Hydra, Chimera, Doom Tower keys (Limited, on the game's schedule) were left while 24 to 29 minutes per turn went to Endless areas (energy, arenas): the plan's "expiring" tier only covers the crypt keys.
- Quest reads: the Advanced "Use 12 Crypt Keys" quest was read at 5/12 and then not updated for the 20 keys spent afterwards; the banner and the step plan used the stale read (fixed in round 42, see BOT-ROUNDS.md).

## Top causes of undone work, ranked across accounts (items left at the end of the game days)

1. No time: the turn's minutes ended first (28 item-days): Classic and Tag Team tokens, Cursed City, Hydra/Chimera keys, playtime gifts, Gem Mine. The fix is the order (above), not more minutes.
2. The dot stays lit but nothing can be claimed (24): Free Shop offers, Sparring Pit, Pass and challenge rewards. These cost visits (chores are 11% of the time) and never finish; they should be visited once a day at most.
3. Held (18): Chimera and Hydra (no key until the reset), Faction Wars keys kept back for Clan vs Clan. Correct, but they show as undone all day.
4. Not reached (12): items the bot never got to in a turn that did not end on its minutes (the account switched for another reason).
5. Switched off in settings (7): Live Arena on every account (an owner setting).
6. No team that wins (4): Doom Tower floors.
7. Waiting for a resource (2) and an error (0 in the day records; 25 min of errors in the logs, mostly Faction Wars and Chores screens that did not close).

Caveat: only the last turn of each game day knows what was left (the record at the day's end); the other turns are reviewed for their time and what they did. The causes are read from the
items' reasons in words, so a new reason text lands in "cannot today (other reason)" until the classifier learns it.

## Account 163404481, game day 2026-11-25

- 20 turn(s), 517 min played. Minutes: battles 292, travel 66, gear moves 49, chores 35, waits 65, errors 7, idle 4.
- Done: faction-wars 3 battles (3 won), 6 keys; classic-arena 15 battles (11 won), 15 token(s); tag-arena 16 battles (7 won), 16 token(s); live-arena 5 battles (3 won); clan-boss 4 battles (3 won), 4 key(s); energy 20 battles (19 won), 590 Energy; cursed-city 4 battles (1 won); doom-tower 6 battles (6 won).
- Left at the day's end (8 items):
  - not reached: Classic Arena (10 left); Cursed City (8 left); Live Arena (4 left); Hydra (3 left)
  - nothing to claim (the dot stays lit): Free Shop offers (cannot today); Sparring Pit (cannot today)
  - waiting for a resource: Chimera (cannot today)
  - held: Chimera (cannot today)
- What would have been better (most repeated): 1x 19 min were waits (hands off, blocked input): none of it played. | 1x 9 min were waits (hands off, blocked input): none of it played. | 1x 96% of the turn (12 min) went on travel, menus and reads: fewer switches between areas, or reads reused, would give battles that time. | 1x 20 min were waits (hands off, blocked input): none of it played.

## Account 165001576, game day 2026-11-25

- 8 turn(s), 271 min played. Minutes: battles 165, travel 43, gear moves 18, chores 38, waits 5, errors 2, idle 0.
- Done: classic-arena 17 battles (15 won), 17 token(s); tag-arena 7 battles (5 won), 7 token(s); faction-wars 5 battles (5 won), 9 keys; energy 47 battles (45 won), 624 Energy; clan-boss 3 battles (3 won), 3 key(s).
- Left at the day's end (10 items):
  - no time: Classic Arena (6 left); Tag Team Arena (2 left); Cursed City (8 left)
  - held: Chimera (cannot today); Faction Wars: Sylvan Watchers (cannot today); Hydra (cannot today)
  - nothing to claim (the dot stays lit): Free Shop offers (cannot today); Sparring Pit (cannot today)
  - no team that wins: Doom Tower (cannot today)
  - switched off in settings: Live Arena (cannot today)
- What would have been better (most repeated): 1x 4 min were waits (hands off, blocked input): none of it played.

## Account 165078741, game day 2026-11-25

- 7 turn(s), 244 min played. Minutes: battles 136, travel 40, gear moves 27, chores 36, waits 2, errors 3, idle 0.
- Done: tag-arena 5 battles (3 won), 5 token(s); energy 34 battles (34 won), 540 Energy; clan-boss 3 battles (3 won), 3 key(s); faction-wars 9 battles (8 won), 15 keys; classic-arena 14 battles (11 won), 14 token(s).
- Left at the day's end (11 items):
  - held: Chimera (cannot today); Faction Wars: Sylvan Watchers (cannot today); Hydra (cannot today); Cursed City (cannot today)
  - nothing to claim (the dot stays lit): Pass and challenge rewards (cannot today); Free Shop offers (cannot today); Sparring Pit (cannot today)
  - no time: Classic Arena (8 left); Tag Team Arena (2 left)
  - no team that wins: Doom Tower (cannot today)
  - switched off in settings: Live Arena (cannot today)
- What would have been better (most repeated): 1x Classic Arena has 8 tokens left (the cap is 10): tokens near the cap are lost; this area should have come before the rest.

## Account 165181897, game day 2026-11-25

- 10 turn(s), 281 min played. Minutes: battles 175, travel 46, gear moves 9, chores 46, waits 2, errors 3, idle 0.
- Done: energy 74 battles (74 won), 746 Energy; tag-arena 21 battles (9 won), 21 token(s); faction-wars 5 battles (5 won), 9 keys; classic-arena 23 battles (20 won), 23 token(s); clan-boss 2 battles (0 won), 2 key(s).
- Left at the day's end (12 items):
  - no time: Classic Arena (7 left); Tag Team Arena (1 left); Cursed City (8 left); Gem Mine (1 left)
  - held: Chimera (cannot today); Doom Tower (cannot today); Faction Wars: Sylvan Watchers (cannot today); Hydra (cannot today)
  - nothing to claim (the dot stays lit): Pass and challenge rewards (cannot today); Free Shop offers (cannot today); Sparring Pit (cannot today)
  - switched off in settings: Live Arena (cannot today)
- What would have been better (most repeated): 1x 3 min went on errors (Chores, Energy rows): the cause is worth fixing before more areas are added. | 1x The step plan puts a resource that expires (keys at the reset) before one that regenerates: Cursed City was left (8 left) while 27 min went on Endless areas (energy, arenas).

## Account 165514614, game day 2026-11-25

- 1 turn(s), 45 min played. Minutes: battles 25, travel 10, gear moves 7, chores 3, waits 0, errors 1, idle 0.
- Done: energy 3 battles (3 won), 36 Energy; clan-boss 2 battles (2 won), 2 key(s); faction-wars 6 battles (5 won), 11 keys; classic-arena 1 battles (1 won), 1 token(s).
- Left at the day's end: nothing recorded.

## Account 163404481, game day 2026-11-26

- 4 turn(s), 178 min played. Minutes: battles 86, travel 18, gear moves 62, chores 10, waits 0, errors 1, idle 0.
- Done: energy 4 battles (4 won), 104 Energy; tag-arena 4 battles (3 won), 4 token(s); hydra 2 battles (2 won); doom-tower 3 battles (3 won); classic-arena 8 battles (7 won), 8 token(s); clan-boss 1 battles (1 won), 1 key(s); live-arena 1 battles (1 won); cursed-city 7 battles (7 won).
- Left at the day's end (8 items):
  - no time: Playtime gifts (1 left); Classic Arena (10 left); Cursed City (3 left); Live Arena (1 left)
  - nothing to claim (the dot stays lit): Free Shop offers (cannot today); Sparring Pit (cannot today)
  - held: Chimera (cannot today); Hydra (cannot today)
- What would have been better (most repeated): 1x 22 min of gear moves for Cursed City, which then played 0 battle(s): a gear move should come only before an area that plays many battles, or be skipped. | 1x Classic Arena has 10 tokens left (the cap is 10): tokens near the cap are lost; this area should have come before the rest. | 1x The step plan puts a resource that expires (keys at the reset) before one that regenerates: Cursed City was left (3 left) while 24 min went on Endless areas (energy, arenas).

## Account 165001576, game day 2026-11-26

- 3 turn(s), 172 min played. Minutes: battles 110, travel 30, gear moves 20, chores 12, waits 0, errors 0, idle 0.
- Done: energy 33 battles (32 won), 400 Energy; classic-arena 5 battles (3 won), 5 token(s); tag-arena 3 battles (2 won), 3 token(s); clan-boss 3 battles (3 won), 3 key(s); faction-wars 1 battles (0 won), 1 keys.
- Left at the day's end (12 items):
  - no time: Playtime gifts (6 left); Classic Arena (9 left); Tag Team Arena (6 left); Cursed City (more to do); Hydra (more to do); Chimera (more to do); Faction Wars (more to do)
  - nothing to claim (the dot stays lit): Pass and challenge rewards (cannot today); Free Shop offers (cannot today); Sparring Pit (cannot today)
  - switched off in settings: Live Arena (cannot today)
  - no team that wins: Doom Tower (cannot today)
- What would have been better (most repeated): 1x 16 min of gear moves for Faction Wars, which then played 1 battle(s): a gear move should come only before an area that plays many battles, or be skipped. | 1x Classic Arena has 9 tokens left (the cap is 10): tokens near the cap are lost; this area should have come before the rest. | 1x The step plan puts a resource that expires (keys at the reset) before one that regenerates: Cursed City was left (more to do) while 28 min went on Endless areas (energy, arenas).

## Account 165078741, game day 2026-11-26

- 3 turn(s), 141 min played. Minutes: battles 81, travel 22, gear moves 14, chores 23, waits 0, errors 1, idle 0.
- Done: classic-arena 3 battles (2 won), 3 token(s); energy 27 battles (27 won), 340 Energy; tag-arena 3 battles (1 won), 3 token(s); faction-wars 11 battles (10 won), 11 keys; clan-boss 1 battles (1 won), 1 key(s).
- Left at the day's end (12 items):
  - no time: Playtime gifts (6 left); Classic Arena (8 left); Tag Team Arena (6 left); Cursed City (8 left)
  - nothing to claim (the dot stays lit): Pass and challenge rewards (cannot today); Free Shop offers (cannot today); Sparring Pit (cannot today)
  - held: Chimera (cannot today); Hydra (cannot today)
  - switched off in settings: Live Arena (cannot today)
  - no team that wins: Doom Tower (cannot today)
  - waiting for a resource: Chimera (cannot today)
- What would have been better (most repeated): 1x Classic Arena has 8 tokens left (the cap is 10): tokens near the cap are lost; this area should have come before the rest.

## Account 165181897, game day 2026-11-26

- 4 turn(s), 62 min played. Minutes: battles 18, travel 9, gear moves 14, chores 7, waits 0, errors 7, idle 7.
- Done: tag-arena 5 battles (2 won), 5 token(s); clan-boss 2 battles (0 won), 2 key(s); faction-wars 5 battles (5 won), 5 keys.
- Left at the day's end (12 items):
  - not reached: Playtime gifts (7 left); Classic Arena (10 left); Cursed City (more to do); Hydra (more to do); Chimera (more to do); Doom Tower (more to do); Faction Wars: Demonspawn (13 left); Faction Wars: Skinwalkers (18 left)
  - nothing to claim (the dot stays lit): Pass and challenge rewards (cannot today); Free Shop offers (cannot today); Sparring Pit (cannot today)
  - switched off in settings: Live Arena (cannot today)
- What would have been better (most repeated): 1x 7 min went on errors (Faction Wars): the cause is worth fixing before more areas are added. | 1x 14 min of gear moves for Faction Wars, which then played 2 battle(s): a gear move should come only before an area that plays many battles, or be skipped. | 1x 7 min were idle with no event: something waited without saying why. | 1x Classic Arena has 10 tokens left (the cap is 10): tokens near the cap are lost; this area should have come before the rest.

## Account 165514614, game day 2026-11-26

- 2 turn(s), 88 min played. Minutes: battles 55, travel 13, gear moves 4, chores 14, waits 0, errors 0, idle 1.
- Done: energy 3 battles (2 won), 60 Energy; classic-arena 32 battles (28 won), 32 token(s); tag-arena 5 battles (0 won), 5 token(s); clan-boss 1 battles (1 won), 1 key(s); faction-wars 3 battles (3 won), 6 keys.
- Left at the day's end (10 items):
  - no time: Playtime gifts (7 left); Tag Team Arena (6 left); Cursed City (more to do); Hydra (more to do)
  - nothing to claim (the dot stays lit): Pass and challenge rewards (cannot today); Free Shop offers (cannot today); Sparring Pit (cannot today)
  - held: Chimera (cannot today); Doom Tower (cannot today)
  - switched off in settings: Live Arena (cannot today)
- What would have been better (most repeated): 1x The step plan puts a resource that expires (keys at the reset) before one that regenerates: Cursed City was left (more to do) while 29 min went on Endless areas (energy, arenas).

## Causes of undone work, ranked across accounts

Latest game day, items left at its end:

1. no time: 19 item(s), e.g. 163404481 Playtime gifts; 163404481 Classic Arena; 163404481 Cursed City; 163404481 Live Arena
2. nothing to claim (the dot stays lit): 14 item(s), e.g. 163404481 Free Shop offers; 163404481 Sparring Pit; 165001576 Pass and challenge rewards; 165001576 Free Shop offers
3. not reached: 8 item(s), e.g. 165181897 Playtime gifts; 165181897 Classic Arena; 165181897 Cursed City; 165181897 Hydra
4. held: 6 item(s), e.g. 163404481 Chimera; 163404481 Hydra; 165078741 Chimera; 165078741 Hydra
5. switched off in settings: 4 item(s), e.g. 165001576 Live Arena; 165078741 Live Arena; 165181897 Live Arena; 165514614 Live Arena
6. no team that wins: 2 item(s), e.g. 165001576 Doom Tower; 165078741 Doom Tower
7. waiting for a resource: 1 item(s), e.g. 165078741 Chimera

All reviewed days together:

1. no time: 28 item(s), e.g. 163404481 Playtime gifts; 163404481 Classic Arena; 163404481 Cursed City; 163404481 Live Arena
2. nothing to claim (the dot stays lit): 24 item(s), e.g. 163404481 Free Shop offers; 163404481 Sparring Pit; 163404481 Free Shop offers; 163404481 Sparring Pit
3. held: 18 item(s), e.g. 163404481 Chimera; 163404481 Chimera; 163404481 Hydra; 165001576 Chimera
4. not reached: 12 item(s), e.g. 163404481 Classic Arena; 163404481 Cursed City; 163404481 Live Arena; 163404481 Hydra
5. switched off in settings: 7 item(s), e.g. 165001576 Live Arena; 165001576 Live Arena; 165078741 Live Arena; 165078741 Live Arena
6. no team that wins: 4 item(s), e.g. 165001576 Doom Tower; 165001576 Doom Tower; 165078741 Doom Tower; 165078741 Doom Tower
7. waiting for a resource: 2 item(s), e.g. 163404481 Chimera; 165078741 Chimera

## Where the minutes went, all accounts

- battles: 1144 min (57%)
- travel: 298 min (15%)
- gear moves: 223 min (11%)
- chores: 225 min (11%)
- waits: 74 min (4%)
- errors: 25 min (1%)
- idle: 12 min (1%)
