# Resource and quest check, 25 and 26 November 2026 (bot round 24)

Judged as the owner judges it: resources used and quests done per account, not errors. A capped resource is a bug.

## Method and limits

- Sources: `output\accounts\<id>\history\*.json.gz` (the account snapshots, every 15 minutes while a bot plays that account: the resource time series), `autoplay\events-20261125/26.jsonl`,
  `bot.log`, `today-2026-11-25.json`, `status.json`, `quests.json`, `settings.json` (read only). Times are local (UTC+11); the game day (daily reset: Tag tokens, Silver and Gold
  Doom Tower keys, Faction Wars keys come back) starts at 11:00 local (00:00 UTC). There is no `today-2026-11-26.json` yet: the 26 Nov game day starts at 11:00 local
  and this check ran at 01:10 on 26 Nov, so "26 Nov so far" is one hour of calendar day and the 25 Nov game day is still 10 hours from its reset. Leftovers below are
  "so far"; the ones marked (at reset) are the end of the 24 Nov game day, seen at 25 Nov 10:30 to 11:00.
- Energy and token waste is computed between two snapshots more than 25 minutes apart (the account was waiting for its slice): regen above the cap is lost,
  `max(0, start + gap / period - cap)`, period from `status.json` (167 to 182 s per Energy, about 1 h per Classic token), cap 130 and 10. It counts waiting time that was the
  owner's own stops (the bot was stopped from the app 25 times between 09:06 and 15:12 on 25 Nov), so it is an upper bound for the bot's share.
- Slices: BlackLord65 90 minutes, the others 45; a cycle of the four takes about 4.1 hours, so each account is away about 3.4 hours and plays about 6 times a day.

## What each resource did on 25 Nov (calendar day, snapshots)

| Resource | BlackLord65 163404481 | 165001576 | 165078741 | 165181897 |
| --- | --- | --- | --- | --- |
| Energy lost over the cap (cap 130) | 142 | 296 | 344 | **370** |
| Energy left when the last session ended | 18 | 162 | 58 | **381** (peak 422) |
| Classic Arena tokens | at the cap 10 on 4 arrivals; "nobody under the power limit" (by rule) | 9 battles, 3 under limit now | 9 | 14 |
| Classic tokens lost at the cap | 6 | 9 | 9 | 7 |
| Tag tokens left at the 11:00 reset (24 Nov game day) | 0 | 0 | 4 | 6 |
| Tag tokens left now (10 h to the reset) | 8 | 5 | 4 | 4 |
| Clan Boss keys | spent (0.1 to 1.2 held, never over 2) | 2.0 at most | 1.5 at most | 1.4 at most |
| Hydra keys | 3 held: "the Hydra Clash has not started" (kept) | 3: Hydra not unlocked in the clan | 3: same | 3: same |
| Chimera keys | 0 | 0 | 0 | 2: "Normal is locked in the game" |
| Doom Tower Silver / Gold keys | 10 silver spent by 14:35; **gold 10 never spent** | silver 10 to 15, gold 10: **never spent** | silver 10 to 15, gold 10: **never spent** | silver 10, gold 10: **never spent** (tower locked) |
| Faction Wars crypt keys now (Banner Lords / Sylvan Watchers) | 0 / 0 (12 + 6 spent) | 2 / 18 | 12 / 18 (16 / 18 at 22:27) | 0 / 18 |
| Cursed City keys | 8 all day, 2 battles | 8, not unlocked | 8, not unlocked | 8, not unlocked |
| Live Arena | out of tokens, 5 battles | off | off | off |
| Auto-battle tickets | 305 to 244 | 168 | 250 | 105 (never used) |
| Silver | 0.1 to 0.8 M (kept 600k) | 21 M | 10 M | 18 M |

## Ranked losses (units a day, 25 Nov)

| # | Loss | Per day | Why | Fixable |
| --- | --- | --- | --- | --- |
| 1 | Energy lost over the cap, all four | about 1,150 (about 55 % of what regenerates) | 165181897: **no row can spend it** (370 a day); the others: the slice (45 minutes) spends 60 to 90 Energy and the account is away 3.4 hours (regen 70 to 85) | 165181897 fixed (item A); the rest is time, see "Left open" |
| 2 | Doom Tower Gold keys (10 on every account) and Silver keys (10 to 15 on three) idle | about 40 gold + 30 silver | BlackLord65: floor 60 "not found on the Normal map (10 to 17 spots tried)", then a 1 h to 4 h hold; the three others: the tower's own auto-climb loses at floor 2 and is tried once a day (165181897: tower locked) | not in code today (map search needs a capture review; teams are weak) |
| 3 | Faction Wars keys left (Sylvan Watchers 18 on three accounts, Banner Lords 12 on 165078741) | about 60 so far, not final until 11:00 | a slice of 45 minutes ends after the gear move (12 pieces, 6 minutes) and 1 to 3 battles; "no Faction Wars boss beatable"; Banner Lords stage 7 simulated 0 % | partly (time slices) |
| 4 | Cursed City keys (8 idle on BlackLord65 all day) | 6 to 8 keys | 15 team plans for 2 battles: every level's plan is searched again after locked champions are found (3 to 11 minutes each) | open (round 15 file helps; re-measure) |
| 5 | Tag tokens at the reset | 10 (4 + 6 at the 24 Nov reset) | slice ends first | time |
| 6 | Classic tokens lost at the cap | about 31 | nobody under the power limit; **by rule, absolute** | no (rule) |
| 7 | Hydra / Chimera keys idle | 3 + 3 + 3 + 3 + 2 | not started / not unlocked / locked in the game | no |
| 8 | Auto-battle tickets (105 to 250 each) | no consumer in the bot | the bot only plays the game's Doom Tower auto-climb with them when it climbs (the climb loses at floor 2) | open |

## Quests

| Account | Not done (so far) | Could the bot have done it? |
| --- | --- | --- |
| BlackLord65 | Weekly "Beat a Dungeon Boss 15 times" 13 left; Mission "Upgrade an Affinity Bonus to Level 7"; Weekly and Monthly "Claim the reward for completing all Daily quests" (0 of 5, 10 of 30) | boss runs: yes, energy-bound (energy 15 to 40 in the evening, every row spends it: it plays 28-energy Super Raid rows first); the rest are not playable by the bot or end-of-period |
| 165001576 | Daily "Beat a Campaign Boss 3 times" (1 of 3 done), Weekly Rank 4, Advanced "Use 5 Silver Keys in the Doom Tower" (the tower's auto-climb loses at floor 2), "Defeat 1 Faction Wars Boss", "Win 30 Materials in Classic Arena battles" (15 left) | the Campaign boss quest and the arena materials: yes, with time; the silver keys: no (team) |
| 165078741 | Advanced "Use 12 Crypt Keys in Faction Wars" (10 left, 30 keys held), "Survive 20 turns against the Demon Lord", "Defeat 1 Faction Wars Boss", "Win 30 Materials" (18 left), Mission "Upgrade 2 pieces of Gear to Level 12" | FW keys: yes (gear move takes the slice); the rest partly |
| 165181897 | **Daily "Win Campaign Battles 7 times" 0 of 7** (daily quest, all day, planned in every quest read), Weekly "Upgrade a Champion to Rank 4", Advanced FW boss, Ascend gear, Forge craft | the Campaign wins: yes, trivially: it had 400 Energy and no Campaign farm row (item A fixes it) |

## What was fixed (code, safe)

**A. Surplus farm row (`EnergyActivity.SurplusFarmRow`).** 165181897's Energy rows were all done by the 2nd session of the day: the two Keeps (2 + 1 runs), the dungeon climbs
(forecast under 50 %, closed today, lost), and `brutal-push` (a climb of Region 12 Brutal, every stage beaten, so nothing to climb). It has no farm row (the other two referral
accounts have `farm-11-7` / `farm-12-3`), so "every row is done for today" at 216 to 422 Energy, about 370 Energy a day lost, and the quest "Win Campaign Battles 7 times" never
played. Now: when no Campaign row farms without a runs limit (not a climb, not 3 stars), and the Energy is at its cap or a quest asks for Campaign wins, the account's first
Campaign row is added at the end of the list as a farm (same place, stage, team, food; no climb, no limit, no loss wait), logged once as a `farm` event "surplus: ...".
It is the last row, so every row of the player still comes first; it spends nothing the rules forbid (Energy only, no gems, no shop).
Not touched: settings.json of any account.

Tests: `BotRound24Tests` (6): the copy, below the cap nothing, the quest below the cap, an account that already farms, a limited farm, no Campaign row or switched off.

## Left open (not safe to do blind)

1. **Slice versus regen.** 45 minutes spend 60 to 90 Energy; the account is away 3.4 h and regenerates 70 to 85. The two farm-row accounts would stop losing Energy only if the slice spent 20 more Energy
   or ended with the Energy under 45. Options for the owner: a longer slice when the account's Energy is over the cap at the start (borrowed from BlackLord65's 90 minutes costs it), or Super Raid on the
   referral accounts' farm rows (a Super Raid takes half the time per Energy; today `superRaid` is false on them). That is a spending-rule choice (Super Raid uses the Energy twice as fast), so it is left to the owner.
2. **Doom Tower gold keys on BlackLord65** (10 idle since 25 Nov 14:35): the floor 60 map search ("not found on the Normal map") is the time-audit item 10, needs the capture
   `tower-normal-*.png` looked at by a person.
3. **Faction Wars after the gear move**: the 45-minute slice ends with 30 keys left on 165078741; a slice that ends right after a gear move could be extended by `TurnExtraMinutes` (the planner has it for open follow-ups); left.
4. Re-measure Cursed City team searches on BlackLord65 after round 15 (15 plans for 2 battles on 25 Nov 03:00 to 09:40).
5. The 26 Nov game day: nothing seen yet; check the leftover FW keys, Tag tokens and the BlackLord65 Doom Tower gold keys at 11:00 local.
