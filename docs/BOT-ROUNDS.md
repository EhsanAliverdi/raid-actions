# Bot rounds

Rounds of making the bot faster and its errors fewer, from its own logs and the game's decompiled UI code
(`raid-re-work\dump-11.95\ghidra-c-all`, Unity.ViewModel.dll and Unity.View.dll).

## Round 1 (2026-11-25, branch bot-ui1)

Data: the four accounts' bot.log and events, 22-25 Nov (about 72 h of play). Ranking with minutes: `raid-re-work\scratch\bot1\ranking.md`.
Biggest: battles that never end (about 200 min, fixed on main 24 Nov), whole-account reads (84 min), gear runs (190 min of work, about 35 waste),
missed taps (about 60), screens closed one by one on the way (51), the pass card out of view (30, fixed 24 Nov).

What the UI code showed, and what the bot does now:

- **Lost taps**: `BlockUi` (AppViewModel._blockUi, `_blockingEventsCounter`) drives `BlockingViewContext._isVisible`; the always-open `BlockingView` is
  then up and takes every tap. A tap sent while it is up vanishes without a sound ("After clicking village: Battle, expected the battle menu opens; the
  screen shows VillageHUD", Clan "Demon Lord", the Doom Tower difficulty list, the gear picker's filter boxes and pieces). `ClickGate.WaitUnblockedAsync`
  waits up to 6 s for the counter to drop before every tap (both click paths). An opening tap (`ClickGate.OpeningKinds`: village buttons, mode buttons,
  Demon Lord, Hydra, Chimera, ...) that changed nothing is sent once more. The gear flow's taps (`RepeatKinds`: piece, filter boxes, slot, tab, ...)
  are sent up to three times, and what the tap was for is checked again before each repeat (a late tap on a toggle is not undone).
- **Upgrade "neither the level nor the silver changed"**: `ArtifactUpgrade.Start` returns silently while `ProgressBarContext.IsBusy` (the last attempt's
  result animation; longer on levels that unlock or raise a bonus). `UpgradeWatch`: after 6 s with no change the Upgrade tap is sent again, four taps a
  level; the run stops only after the last stays quiet 12 s. (`UpgradeArtifactContext._allowActions` is always true; the instant-upgrade confirmation
  opens a covering popup, which the loop already stops on.)
- **Classic Arena result**: `BattleFinishArenaDialogContext.OnContinueClick` turns the Reward and League page into the Stats page (`_dialogState` 0 to 1);
  only the second tap closes. The first tap now waits 2 s (was 6 s plus a 1.5 s pause) and the second follows at once.
- **Account reads**: the engine read the holdings before and after every turn (2-3 s each). A turn's closing read is the next turn's opening one when under
  40 s old and no background battle was collected in between (`AutoplayEngine.HoldingsReuse`). Regenerating resources are already tolerated by `Gains`.
- **Doom Tower map search**: the map opens on the open floor (`DoomTowerMapContext._openedStageId`, the item with `_status` 1); a beaten boss lies below
  it. `TowerSearch.StartsUp` starts the search towards the floor (it went up first and turned after three views).

Left, needs a live look or more code: the Events button never opens what the bot expects (12 of 12); screens are closed one tap at a time (51 min);
Iron Twins and the Keeps are found closed only by opening the list; the Doom Tower map's floors are world-space items (`DoomTowerItemControl`, camera
and canvas): their screen positions would need the camera's matrices, so the floors are still tapped at spots found in a capture.

Tests: `BotRound1Tests` (gate, repeat rule, upgrade rule, tower direction, holdings reuse on the fake arena).

## Round 2 (2026-11-25, branch bot-ui2)

Static reading of the UI code (`dump-11.95\ghidra-c-all`); nothing here has been run on the live game yet.

- **Going home** (51 min over 3 days, 3.2 s a screen). There is no way home the bot can press: `RaidViewMaster.CloseAll`, `Close` and
  `ProcessKeyboardBackEvent` are internal calls (the bot only reads memory), the Esc key runs the same one-view-at-a-time back event as a close button,
  and the village HUD has no home button on dialogs. What was wasteful was the waiting: each hop read the whole UI tree twice (go home, then the click),
  and waited for the top view to hold still for 1 s on every screen, plus the 1 s at the village. Now the tree read made for the hop is handed to the
  click (one walk, about 0.3 s), and a screen in the middle of the way (after a close of ours, not the village) needs 0.5 s of stillness
  (`HomeTiming.StableMs`); the village keeps 1 s (popups queue up on arriving), as does the first look. Estimate: about 1 s a screen, 460 screens: about
  8 min of the 51. Left: closing without reading targets (Esc) is faster still but closes a message box or wizard differently; needs a live test.
- **Events button** (12 of 12 failed). `SoloEventsButtonContext.OnEventsClick` calls `SoloEvents.OpenListOrSingle`: with several events the list
  (`SoloEventsDialog`), with one started event its own screen (`ThreelineEventDialogIndependent`, `UniversalEventDialogIndependent`,
  `BingoEventDialogIndependent`, `CooperationEventDialogIndependent`, `CooperationEventWorldBossDialogIndependent`, `ConquestEventDialog`, or
  `SoloEventInfoWebView` for an older type), the Seasonal Collection's hub, and with no event started nothing (`ViewToken.Undefined`). The red dot
  (`HasNewEventsOrRewards`: new events, event quests with rewards, co-op and conquest rewards, seasonal milestones) can be on with nothing to open. The
  bot waited only for the list or the web page. `EventViews` now knows every screen the button or a card may open; a native event screen gets its
  Claim All (`UniversalEventRewardModule.OnClaimAllClick`; a button named Claim All / Collect All, never a paid one; the element name is a guess and the
  dry run lists the screen's buttons when none matches); co-op events are left; a tap that opens nothing twice is "no event started" (no 8 s wait and go
  home, no error): the Events button is not tried again for 4 hours on that account. Saves about 5 min of waiting and the go-homes; what the claim
  takes needs a live look.
- **Closed dungeons** (24 visits, about 8 min). `DungeonRegionItemContext._regionState` (already read into the "dungeon-region" note) is the tile's
  `DungeonRegionState`: a Keep closed today is a `LockedByOpenDayDungeonRegionItem` (Locked 0); closed event items are Closed 6. When the dungeon map is on
  screen `DungeonMapStates.ClosedPoints` lists every shut tile (only when the read is believable: at least one tile reads open, all states read); the
  tile for the wanted dungeon is not tapped (no gem offer to close), and all shut dungeons are marked closed for the day at once (`IEnergyGame.ClosedOnMap`,
  an event "X closed today (the dungeon map shows it shut)" that a restart restores). Iron Twins are one tile for four fortresses (today's fortress is not
  in the tile's state), so they are left to the existing "stages of another day" check. Saves the tap, the offer and the close on each (about 8 s of 20 s), and
  the other Keeps' discoveries (each its own visit before).
- **Doom Tower floors**: the floors are `DoomTowerItemControl`s in world space (camera and canvas matrices); the map context holds no screen position or
  index the bot could use without the camera, so the capture approach stays.

Tests: `BotRound2Tests` (stillness rule, event screens, nothing-to-open rule, Claim All names, dungeon tile states, shut dungeons remembered and logged).

Needs a live test before deploying: the Esc-free faster home on a real stack (the 0.5 s rule: a popup that queues up later than that on a middle screen),
an Events tap with no event started (cooldown) and with one started (the native screen's buttons: log line "no Claim All button found (its buttons: ...)"),
and the dungeon map's states on a Keep day and a closed day (the sanity guard stops a misread from marking everything shut).

## Round 3 (2026-11-25, branch bot-ui3): team searches beside the bot

What blocked (account 165001576, `bot.log`): "STEP Cursed City: simulating teams for Cobblemarket Normal level 20" at 08:27:49, the next action at 08:37:19:
9.5 minutes on the village with the whole bot standing still; more searches at 08:40, 08:43 and 08:49 (levels 15, Hard 15, Hard 14), a few minutes each. Doom
Tower's boss floors do the same ("simulating teams for stage", inside the climb, with the tower open).

What a search costs (`StageTeam.Find`, read from raid-extractor's source, not edited): seeds (saved teams plus the pool's top), then up to 6 rounds of swapping
one member for one of 18-20 pool champions in each of the 5 best teams (about 5 x 5 x 15 = 375 teams a round, each 40 runs of the old simulator), then 8 teams
at 200 runs, then 3 teams gear-up variants (100 runs each, then 200). `StageTeam.Best` had no time limit. `SimulateAsync` then simulated the picked team again
(`StageSim.WinRate`, same team and gear as the search's last run) and ran the second engine (`SecondOpinion`: 50 runs, 10 s box).

Changes:
- **Background search** (`BackgroundSearch<TKey,TResult>`, Core): one search at a time on a worker thread, first come first served; the caller polls. Cursed City
  (`ChooseBySimAsync`) polls the candidates in its order (unbeaten first, higher first); a level whose result is not in is skipped for now, up to 3 levels are
  searched ahead, a ready level that passes 30% is played at once (a ready lower level is played while a higher one still runs). With nothing ready the area waits
  1 minute (`Decision.Wait`) and looks again; a search that fails leaves its level for the day (event "team search failed"). A turn waits at most 2 s for a search it
  just asked for (quick ones are used in the same turn). The per-day result cache (`_sim`) is unchanged; a gear change still invalidates the disk cache.
- **Budget** (`LivePlayGame.SearchTeam`): `StageTeam.Find` with `Allowed` ending the local search after 60 s (best so far goes on), the confirmation cut from 8 to 4 teams
  and the gear-up from 3 to 2; its own disk cache (`cache/bot-team-<stage>.json`, key: stage, runs, gear of the 18 strongest). A stage missing from the static data gives
  "no forecast" instead of an exception. Log line "team search for stage N: X team simulations in Y s (budget ...)".
- **No duplicate runs**: a freshly searched team is not simulated again (its win rate is the search's own, same plan); `SecondOpinion` runs once per area, stage, team and day,
  and now inside the background search.
- **Doom Tower**: the boss floor's search is asked on the first climb and answers "team search running in the background"; the climb rests 3 minutes
  (`DoomTowerActivity.SimPendingRest`) instead of 6-12 hours and the next climb uses the result (`_dtSearch`).
- Thread safety: `_names` is a ConcurrentDictionary (the search reads the account from its thread; the account reader is already locked).

Estimate: the 5 searches on 2026-11-25 cost about 25-30 minutes of standing still on that account; with the budget a search is about 2-3 minutes of CPU (the 60 s local
search plus the shorter confirmation) and none of it holds the bot, so about 25-30 minutes a day on an account that searches that often (fewer on days with cached levels).

Tests: `BotRound3Tests` (scheduler order and once-per-key, failure, expiry; Cursed City not blocked, waiting then playing, failed search). The full suite: 30 failures, all
environmental (repo-root lookups fail because the build goes to scratch\bot3-bin: CliTests, WindowFitTests, VisionTests, UnityUiTests, ReferenceScreenshotTests, OffsetMergeTests, RealStepTests).

Needs a live look: CPU load of a background search beside the bot's screen reading (the search is one thread; it was a blocking one before), the budget's quality (a 60 s
local search may pick a weaker team than before: compare the "sim" events' win rates with earlier days), the 3-minute Doom Tower retries (one "skip" event each).

## Round 4 (2026-11-25, branch bot-ui4): no trips without keys, Keeps last, the stage's team stays, turn clock, status words

**1. Keys before leaving the village.** Evidence (events 20-25 Nov, 4 accounts): 112 Dragon's Lair Hard 6 starts that did nothing for lack of energy
(one account, 21 Nov: a 20-minute hold each, a trip each); Tag Team opened about 60 times for 251 fights, Classic Arena about 88 times; the inbox was
visited every hour with nothing in it (9 "no Tag Team tokens", 8 "no gifts", 5 "no tokens expiring"); Hydra/Chimera/Clan Boss already read keys first
(22 "no key to spend" holds, no trip). The account read (memory) already gives every token, key and energy value; what still left the village was:
- Tag Team: opened to look at a board with no token. Now: after the inbox rule, no spendable token and no free refresh that may be due (`KeyGate`,
  board offered or its timer ran out) = not opened, one "skip" event an hour ("... nothing to spend ... not opened").
- Classic Arena: an out-of-date board alone no longer opens the arena without tokens (only never seen, or a due free refresh).
- Live Arena: `ReadLiveTokensAsync` (account read, `LiveArenaToken`); 0 tokens and no rewards visit due = not opened.
- Inbox visits that find nothing wait 4 hours (was 1); a visit that took something, 1 hour (`KeyGate.InboxNext`), for Tag, Classic and Live.
- Already gated (checked, unchanged): Clan Boss, Hydra, Chimera, Doom Tower (`NoKeys`), Cursed City (`Spendable`), the energy planner (cost vs stock).
  Left open: Faction Wars crypt keys and Iron Twins keys are planned from the same read (planner), so no trip is made for a row that cannot pay;
  the 112 Dragon starts were a read that showed enough energy for the cost while the game wanted more (Super Raid doubled): the existing 20-minute hold stays.

**2. Keep rows last.** `EnergyOrder.KeepRowsLast`: the rows keep-affinity and keep-arcane (Keep regions, no stage, not food, not quest rows) go after the
other rows and before the food farm, unless an open quest names a Keep or potions. Option `KeepRowsLast` (default true) in `autoplay\bot-options.json`
(`BotOptions`; raid-actions' own file because settings.json's schema is raid-extractor's). The "short of potions for planned ascensions" reason has no plan in the code: not done.

**3. The stage's team.** The Dragon team of 24 Nov 18:53 (Dorothy 793, Madame Serris 3658, Reliquary Tender 1315, Kael 1, Sepulcher Sentinel 3816) came from
`LivePlayGame.RunStageAsync` (energy rows with no fixed team, "the bot picks": `BotTeams.Pick` fresh each run, i.e. the Content teams' needs team, which changes with
gear); the earlier winning team (793,1,3,201,1315) was never remembered. `ApplyDefaultTeam`/`TeamTries.Pick` apply only to Doom Tower, Faction Wars and the
Teams card, not here. Now `StageTeamMemory` (stage-teams.json per account, key region|difficulty|stage): the team that last won stays; a full team on the screen
that the bot did not field (here or at another stage of the same dungeon and difficulty) is the player's: it stands and becomes the stage's team; after 2 losses in a row
(1 for a team on trial) another team is tried only if `StageSim` forecasts over 50% and over the current team's own forecast (candidates: Content tries and variants,
100 runs, 45 s cap); none: the current team stays; a lost trial returns to the last winner. Option `StageTeamMemory` (default true). Food rows are left alone.

**4. Turn clock.** `PauseEnded` already moves the turn's start by the pause (verified in code). Stops: a heartbeat `turn-heartbeat.json` beside turn.json (every 20 s with the
status write); at the first rotation look of a process, a silence over 2 minutes moves the start on by that gap (never past now; without a heartbeat yet, status.json's
last write stands in). Restarts and deploys of seconds are under the threshold. Log: "rotation: no bot ran for N min: not counted in this turn".

**5. Status words.** `AutoplayEngine.StatusWords` (same fields, fuller text): Now gets the area in front ("Energy: STEP going to ..."), a running team search (foreground or
background) adds "simulating teams for stage N (42 s, best so far 63%)" (`IPlayGame.ActivityNote`), waits get "(until HH:mm)".

Tests: `BotRound4Tests`. Full suite: 30 failures, all environmental (as round 3).
Needs a live look: the Tag/Live no-trip rule on a day with a free refresh due; the stage-team log lines ("stage team ...") on Dragon Hard 6 with a hand-set team; a stopped-bot restart.

## Round 5 (2026-11-25, branch bot-ui5; banner in raid-extractor branch banner5): Cursed City searches that respect locks, status words

**1. Cursed City loop.** Evidence (account 165001576, `bot.log` 08:27-09:06; account 163404481, events 09:35-09:42): the background search picks a team at 100% (Dorothy, Kael, ...),
the bot travels to the city, the team screen refuses the team ("N planned champion(s) are locked on this level (193 in all): planning it again without them"), the re-plan
simulates 0-1% and the level is left; repeated for levels 14, 15, 20, 23, 24.
Cause: `LivePlayGame.SearchTeam` (via `StageTeam.Find`) drew the 18 strongest champions of the whole account. It knew nothing of the game's rules for the level:
- the level's criterion (`CursedCityLockCause`, built from the stage's conditions: `HeroLockCause.WrongFraction`): every member must meet it (the team screen shows the others disabled/locked;
  "193 in all" is mostly this, not rotation locks);
- champions used in the city this rotation (`HeroLockCause.CursedCity`, learnt by the bot at the team screen: `cc-locked-<difficulty>.json`, `_ccLocked`);
- champions the screen showed disabled on that level (`_ccDisabled`).
The refusal then only moved the level to "own team" (the planner's team, which respects the criterion but is weak), simulated as it is: 0-1%.
What the game keeps: `CursedCityData` (rotation time, active condition per stage) is in the export; the used-in-the-city list is not exported by raid-extractor's reader
(not edited here), so locks are still learnt from the team screen; reading them from memory is left to a reader change in raid-extractor (cause 11, `CursedCity`, in `HeroLockCause`).
Fix: `CursedCitySearchPool.From` (Core): the pool = champions that meet the level's criterion, not in `_ccLocked`, not in the level's `_ccDisabled`, strongest 18 (level 40+, else level 2+),
passed as `StageTeam.Options.PoolList`; the disk cache key includes the pool. A refused team is searched again once with the newly learnt exclusions (`_simRefusals`; a second refusal
falls back to the planner's team); a level whose best allowed team forecasts 30% or less is never travelled to (existing gate, now on the right team).
**Slot that would not empty** (account 163404481, 09:42, "After clicking team slot: #1707 ... the screen shows CursedCityHeroesSelectionDialog"; #1707 Conellia is in that account's
rotation lock list): one tap on a team slot was sent once (`team-slot` was not a repeat kind, no "N times" in the message) and `EmptySlots` tolerated a stuck champion only for the last slot.
Fix: `team-slot` and `team-list` taps are repeated like the picker's (after a longer wait, only while the screen still does not show the result; a toggle is checked before a repeat), and
`EmptySlots` leaves a champion that still stays (locked-selected cannot be taken out) and empties the others (log "stays in its slot").
Honest limit: the logs of that moment were not kept in `bot.log` (the account's file ends at 08:11), only the event; whether it was a lost tap or a locked champion is decided by the next
occurrence's log line.

**2. Status words.** `AutoplayEngine.Say` (Chores = "Daily upkeep", Energy = "Spending energy"; the game's own area names stay), `PlainStep` (no "STEP "/"autoplay:" in "now"),
a running search says "picking a team for Dragon's Lair Hard 6 (42 s, best so far 63% win)" with the stage's name (`StageNames` from the account's stage list; Cursed City and Doom Tower pass their own names).
The banner (raid-extractor, `Raid.Desktop/Views/BannerWords.cs`) is a fixed 690 x 150 window with four one-line rows (Now, detail, Next, Account), long text cut with an ellipsis (full text on hover).

Tests: `BotRound5Tests` (pool: criterion, locks, disabled, cap; refused team searched again; stage names; area words). Full suite as before except environmental failures (scratch build).
Needs a live look: Cursed City on an account with many locks (the search log "team search for stage N" and the pool size), a level refused once (second search), the team-slot repeat on a real team screen,
and the banner after `scripts\publish.ps1` of raid-extractor and an app restart.

## Round 6 (2026-11-25, branch bot-ui6): village red dots are priority over everything

Ehsan: "Lots of red dots in the village means a lot of things to claim, and that is priority over everything. Any time we are in the village (home), the red dots should be
evaluated. It should not go to any screen to check for rewards unless there is a red dot."

**1. Dots read on every arrival, jobs first.** `IPlayGame.PeekVillageRedDotsAsync` (live: one memory read of the UI state, no taps; null when the top view is not the village).
`AutoplayEngine.LookAtVillageDots` asks it at the top of every loop (at most every 15 s) and hands the dots to `ChoresActivity.LookAtDots`. A job a dot brought (pass, free,
inbox, pit, market, check-in) goes before every other area's next action: before urgent areas and full resources (`RewardsBrought`, the pick and `ChainBreak`), not in the middle
of a battle (turns and chains end first; the peek only answers at the village). The dots job (which goes home to look) now waits 20 minutes after an arrival look.
Log: "village arrival: red dots: ..." when the set changes; "red dots: X -> job" when a job is brought.

**2. No flat 60-minute gap.** Evidence (165078741, 24 Nov 23:02-23:05 UTC): Forge Pass claimed 1, Shop claimed 2, then "EventsButton -> pass (ran 5 min ago: later), ShopButton -> free
(ran 3 min ago: later)" while the dots were still lit. Now: a job that claimed something runs again at once while its dot is lit (up to `MaxDotRepeats` = 3); a job that claimed nothing while
the dot stayed lit, or the third claim with the dot still lit, marks it "not claimable" until the dot goes out and comes back, or `NotClaimableFor` (4 hours); logged once:
"ShopButton dot stays lit but the free items job claimed nothing: not opened again until the dot goes out (or 4 hours)". A dot that goes out forgets the job's state.
The pass job's once-per-run limit no longer blocks a dot-brought run. Events and Tournaments dots count as the pass job's dots (same repeat rule).

**3. Events and Tournaments (what the UI code says).**
- Events button dot (`SoloEventsButtonContext.HasNewEventsOrRewards`): a new event prototype not yet seen, event quest rewards to collect (`HasEventRewardsToCollect`), co-op rewards
  (`CooperationAnyRewardsAvailable`, the leaderboard rewards) or a conquest reward (`ConquestEvent.AnyRewardAvailable`). The bot claims native events (Claim All) and web events, and leaves
  co-op events ("not built yet"): a lit Events dot that survives a visit is most likely a co-op reward, which stays unclaimed (logs: 24-25 Nov, one account only ever claimed events once,
  "Claim All tapped on 2 event(s)" with "CooperationEventWorldBossDialog ... left" and "BingoEventDialog: no Claim All button found").
  Fix: `ClaimEventsAsync` returned 0 always, so a pass run that did claim events counted "nothing"; it now returns the Claim All taps, and the repeat/not-claimable rule applies.
  Co-op events need their screen explored live (not done here).
- Tournaments button dot (`TournamentsButtonContext.Refresh`): new teasers, new level-locked or new active tournaments (seen by opening the page) or `HasAnyAvailableReward`, a reward claimed
  inside a web page the bot cannot read. 9 looks in 24 h over 4 accounts ("the red dot was looked at ... nothing claimed there: a web page") with the dot back each time = a reward waiting in the page.
  Fix: the look is made at most once per 6 hours per account (it was every pass run); claiming needs the page's elements (not readable) - left for a live exploration.

**4. Persistent dots (what lights them; what is read).**
- Inbox (`InboxButtonContext.HasUnseenOrUnreadPersonalMessage`): any unseen or unread mail, expiring or not; so the dot stays lit with non-expiring mail. The bot's rule (only items in their last
  day) stays; a visit that claims nothing now marks the dot not claimable (until it goes out, or 4 hours) instead of a visit every time.
- Shop (`BankIndicatorsContext`): free static offers (`HasStaticFreeOffers`), the free ancient/mystery shard, retention/progression prizes, triple-offer bonus, and indicators for open (new, paid)
  offers; the bare "Indicator" is that bank indicator. The state is in the user's offers, which raid-extractor's account read does not export: not read. A visit that claims nothing marks it not claimable.
- Academy (`AcademyBuildingContext.IndicatorEnabled`): the Academy shop's `HasIndicator` OR the Training Camp (Sparring Pit) `TrainingCampHasIndicator` (a free slot or a hero ready). The "Academy -> pit"
  mapping therefore also fires for the Academy shop's dot; the pit job claims nothing then and the dot is marked not claimable. Market's building dot has no logic in `MarketBuildingContext` (it only sets
  the level lock); it is a market-slot notice.
- Reading these states from memory (shop free offer, inbox expiry, camp slot) needs fields added to raid-extractor's account read (not edited here): the proper next step.

Tests: `BotRound6Tests` (repeat while claiming then left, nothing claimed left until out/back, retry after hours, pass repeat, engine priority over an urgent area, no dot = no priority);
the old "dot stays lit ... within the hour" test is replaced by these. Full suite: 30 failures, all environmental (scratch build, as in earlier rounds).
Needs a live look: `PeekVillageRedDotsAsync` on the real village (the read cost and the "village arrival" log line), a lit Shop dot with a free offer (repeat then stop), the Events dot after a claim,
the first "dot stays lit" lines for Market/Academy/Inbox on a real account.

## Bot round 7 (2026-11-25, branch bot-ui7; banner: raid-extractor branch banner7): the day record, a banner that covers the bot, Resume now

Ehsan: "I want the bot banner to be fixed size and styled better ... a section showing what needs to be done today and what is already done ... The banner should cover the bot in
one glance." "The buttons on the banner need proper style." "The bot is stateless: every time it comes to an account it starts everything from the beginning."

**1. The day record.** One file per account per game day (UTC date, the game's day): `output\accounts\<id>\autoplay\today-yyyy-MM-dd.json` (`DayRecord`, Core). Fields:
`date`, `updatedUtc`, `items[]` (`id`, `group`, `label`, `state` = Todo | Done | Cannot, `done` count, `left` count (-1: as many as the resource allows), `reason`, `updatedUtc`),
`quests[]` (`tab`, `done`, `total`, `cannot`: Daily, Weekly, Monthly), `questsReadUtc`, `questsDirty`, `needs[]` (the open quests as the areas spend them down), `counts{}` (battles per area).
An item's done count never goes down within the day; a file of another day is never taken (a new day starts a new record, quests read again).
Who writes it: the engine after every turn and at every stop (`AutoplayEngine.RefreshDay`), from `IActivity.DayItems` (new, optional): Energy rows (runs done and left, "cannot" for a closed
dungeon or nothing beaten), Classic Arena / Tag Team / Live Arena (battles done today, fights left from the tokens), Clan Boss / Hydra / Chimera / Doom Tower / Cursed City / Faction Wars
(battles done, keys left), Free rewards (playtime gifts), Chores (pass, free offers, inbox, Sparring Pit as done with their claims, "to do" while a dot brings them, "cannot" while the dot
stays lit with nothing to claim; clan check-in; gear clean-up). An area without its own items gets one from its decision. A hold of two hours or more shows as "cannot" with its reason.
Battles are counted by the engine from each area's counter around every turn (so a restart keeps counting; battles fought earlier today by a bot before this build are not in the record).
The quest board counts come from every read of the quests window (`DayQuests.Summarize`: done of all per tab, and the open quests the bot cannot play).

**What a new bot redid at every start (bot.log of the four accounts, 29 starts, 22-25 Nov), and what is stopped.**
- Quests window and Missions opened and all tabs read: 29 of 29 starts (20 of them "Claim all: not found", i.e. read only). The old skip needed "nothing playable at the last read".
  Now: the record knows the board (read today, nothing played or claimed since: `QuestsDirty`) and the quest dot is not lit -> not opened; the quests left to play come from the record
  (`needs`). A quest fight, a lit dot, a new day or the fallback minutes still read it.
- Pass/Events visit that claimed nothing while the dot stayed lit: 9 of 29 starts. The "not claimable" memory (and the repeat counters, the clan check-in and Clan vs Clan timers) was not
  kept across bots; they are now part of Chores' saved state, so the next bot leaves a dot that stayed lit with nothing to claim until it goes out (or 4 hours).
- Clan check-in and the Clan vs Clan page: their next-visit times were lost at every start (a visit at each start if switched on); kept now.
- Not changed: the arena board look (a battle changes the board, so the next bot must read it; the visit is also the fight), the gear clean-up (setting "every run"), playtime gifts
  ("none ready: not opened" costs nothing), the red-dot round (a memory read, no taps).

**2. Resume now.** The engine's yield on the person's own input (`PersonLastInputUtc`, status "yielding", "you are using the PC: hands off"; `--no-yield` sets `YieldToPersonMinutes` to 0 and so
never yields) now also reads `autoplay\resume-now.request` through `IAutoplayHost.TakeResumeNow` (consumed when read). It is its own file, not `pause.request`: no Pause or Resume of the app.
After it the person's input is ignored for 5 minutes (`ResumeNowGrace`), so a moving mouse does not put the bot straight back to waiting; the event "Resume now from the banner" is logged.
A stale request is deleted when the bot starts.

**3. The banner (raid-extractor `Raid.Desktop`, branch banner7).** Fixed 690 x 270. Header (account, minutes left in the turn, next account), Now / detail / Next in plain words, the "Today" headline
and list from the day record (two columns of six: `[ ]` to do with the count left and done, `[x]` done, `[-]` cannot with a short reason; more than twelve fold into "+N more", all on hover),
the quest line. One row of buttons, same size and rounded shape: Pause/Resume amber, Stop red, Resume now green (only while the hands-off wait is active), Kill now neutral; tooltips carry the shortcut
(P, S, R while the banner is in front; Ctrl+Alt+Esc anywhere for Kill). Long text: ellipsis, full text on hover.

Tests: `BotRound7Tests` (Resume now ends the wait and is no pause), `BotRound7DayTests` (record follows the arena, carry-on across a bot, new game day, update rules, file per day, quest counts,
quests not reopened with a known board and no dot / reopened with a dot or a quest fight, a stuck pass dot not visited by the next bot); desktop `BannerTodayTests`.
Needs a live look: the banner layout on a real screen (nothing could be run here), the day record's first files on each account, a restart with the quest dot dark (the log line "quests not opened:
... today's record knows the board"), and Resume now while "you are using the PC" shows.

## Bot round 8 (2026-11-25, branch bot-ui8; raid-extractor branch pity8)

**1. Opening taps that were missing from the repeat list.** Round 1's `ClickGate.OpeningKinds` sends a screen-opening tap once more when it changed nothing. The failures still in the four
bot.logs (22-25 Nov, "After clicking X, expected Y; the screen shows Z" with Z the screen the tap was made on) were checked against the list:
- `brew-open` (Tavern: Brew; 2026-11-25 10:34: "expected the Brew screen opens; the screen shows HeroesDevelopmentDialog"): added. Used by the Faction Wars push (the Brew screen).
- `pass-card` (pass hub card; "pass 4 left: ... expected pass 4 opens; the screen shows BattlePassAggregatorDialog", 4 times): added.
- Already in the list, still failing after the repeat: `village-events` is `event-card` (12 of 12, "the events open", the screen stays VillageHUD): the second tap does not open it either; needs a live look.
- Not opening taps, so not repeated: inbox Collect, the Plarium program dialog's close button, the picker filter boxes and artifact pieces (the gear flow's `RepeatKinds` covers those), the dungeon
  result's team button (a result-screen tap).
Tests: `BotRound1Tests.An_opening_tap_is_repeated_only_when_nothing_changed` (new rows for `brew-open` and `pass-card`).

**2. Pity (raid-extractor).** The Pity page now reads the game's own summon counters; see raid-extractor plan/pity.md. Nothing in the bot changes. The bot's own live reads
(`Exporter.Export` with `accountFolders: false`) also write `inventory.summonResults`; the recorder runs from raid-extractor's bin, so a raid-extractor rebuild must restart it.

## Bot round 9 (2026-11-25, branch bot-ui9): ready instead of fixed pauses, the top rewards of quests and challenges, quest bosses at the highest stage, the arena result

Ehsan 2026-11-25: the bot is slow (gear removing), the overall prize at the top of the quests and the Challenges is never claimed, a dungeon-boss quest played Dragon
Normal 1 while the account can do 12, and a Classic Arena result stayed open (165181897, 11:04: "After clicking arena result: Return to Arena, expected the result
screen closes; the screen shows BattleFinishArenaDialog").

**1. Ready, not a fixed pause.** `Readiness` (Game/Memory): the screen is ready when the UI block counter (`AppViewModel._blockUi`, round 1) is 0 and the visible
views (and the champion screen's champion and selected piece) are the same on two reads 120 ms apart (`Readiness.WaitAsync`; a floor only where the game moves its
targets; at most 6 s, then the caller goes on as before). `NavigatingDriver.Ready` / `LivePlayGame.ReadyAsync` use it. Measured from 22-25 Nov (4,675 clicks in the
four bot logs, gaps under 10 s): the median gap between two clicks is 1.5 s, the click itself costs about 0.27 s to read (`read`) and 0.26 s to send; 570 gaps (12%)
are a whole fixed `Pause(800..2500)` (the pause returns early only when the screen differs from the one the click was made on). A gear piece taken off (Muckstalker,
6 pieces, 20:23-20:25) took 10.0 s: slot tap 1.9 s, Manage 2.0 s, Remove 2.9 s (1.0 to 1.2 s of it `Settled`), the account check 2.3 s.
- Unequip: the screen after Remove is waited for with `Ready` (floor 250 ms) instead of 1 s of stillness: about 0.9 s a piece (10.0 s to about 9.1 s). The account
  read after each piece (2.3 s) stays: it is the safety check (the piece in the inventory, the others where they were), and `LiveGame` reads under one lock and
  re-reads after any input, so it cannot be hidden behind the next taps.
- Picker filter (a piece another champion wears): 500 (list settles), 500 (after Filter), 900 (panel slides), 400 x2 (boxes), 500 (end) = 2.9 s of fixed waits became
  floors of 250, 150, 450, 120 x2, 200 plus the ready check: about 1.2 s less a champion. The slide's floor is 450 ms (was 900): the targets are read again after it and
  the taps are still repeated up to three times with the check of what the tap was for; needs a live look.
- Swap / undress confirmation and Equip: 1.5 s before every account read became 150 ms for the first look (the read takes 2 s itself), 700 ms after; Equip's poll 400 to 150 ms:
  about 1.3 s a confirmed swap.
- Remove-gear through the Reserve Vault (three `Settled`, a second each): `Ready` with floors 400 / 250: about 1.5 s a champion.
- `Settled` (go home, vault, sell) and `LivePlayGame.Pause`: a UI block above 0 no longer counts as "still"; the click gate polls every 100 ms (was 150, same 6 s limit).
- Not changed (needs a live look, risk of racing the game): the 570 full pauses where a click changes nothing visible, the wheel's 300 ms after a scroll, the 6 s plus 2 s
  wait before a lost tap is repeated, the 60 to 150 ms human-like delay before a click.

**2. The top rewards.** `QuestTabContext` (`_isCompleted`, `_rewardClaimed`, `OnClaimClick` -> `ClaimPeriodicQuestRewardCmd`, allowed only when
`QuestExtensions.CanClaimReward`) is the daily / weekly / monthly tab's reward; `ChallengeContext` (`_challengeCompleted` / `_partCompleted`, `_prizeClaimed`,
`ClaimPrize` -> `Claim`) is a challenge category's prize. New offsets (`config/ui-names.json`, regenerated `config/ui-offsets.json` with `scripts/gen-ui-offsets.ps1`,
purely additions): `QuestTabContext._isCompleted 0x80, _rewardClaimed 0x88, _questGroupId 0x90`, `ChallengeContext._challengeCompleted 0x70, _prizeClaimed 0x78,
_partCompleted 0x80, _partIndex 0x98, _totalParts 0xA0`, `BattleFinishArenaDialogContext._dialogState 0x88`. New targets `quest-tab-reward` and `challenge-prize`
(note "ready" only when done and not claimed): the clickable element of the context outside its quest rows, bound to the claim command or named like a claim,
reward, prize or chest, never a Claim all / tab / info / close. The element's name is a guess (no tree dump of the tab exists): when every quest of a tab is done and no
element is found the quest pass dumps the screen once ("every quest is done but no reward element was found"). `QuestPassAsync` claims the tab's reward after the
tab's Claim all (also on a dry run: shown, not pressed) and `ClaimOn` claims a challenge category's prize after its card claims; the reward box that follows is closed.

**3. Quest bosses at the highest stage.** The row `quest-dungeon-any` for "Beat a Dungeon Boss" (no dungeon named, no minimum) was set to stage 1 on purpose (cheapest,
2026-11-02) and played Dragon's Lair Normal 1 as a Super Raid, 16 energy. Now `EnergyActivity.AnyBossStage`: `EnergyPlanner.HighestReliable` (no defeats, or at least 80%
wins over 3+ fights) on Normal, lowered to the highest stage whose normal run the energy now pays for (`QuestBossStage`; a cost not known is left to the planner).
Losses still step the row down 3 stages each (`_questRowLosses`) and the stage's own team memory (round 4) applies as for every row. A forecast of the simulator is not
consulted for quest rows (no forecast is kept for replays); the record of wins and losses is the gate.

**4. The arena result.** Round 1's three taps (2 s, 250 ms, 6 s) all failed once: `OnContinueClick` turns page 0 into page 1 and only a tap on page 1 runs `CloseImpl`
(which opens the ArenaDialog by routing, with the UI blocked); a tap lost to the page's animation or a block costs one of the three. `ArenaResultRead.DialogState`
reads `_dialogState`; `LeaveArenaResult` taps up to six times, each after `Readiness` (block 0, screen still), judging each tap by the page turning (0 to 1) or the dialog
gone, 2.5 s for a page-0 tap, 6 s for the closing tap, 250 ms x attempt between taps; the page is checked before every tap, so a tap never lands on the arena screen below.

Tests: `BotRound9Tests` (readiness: free screen, loading layer, changing screen, floor, stuck block; rest of a target; the reward note and button choice; allowed kinds;
quest boss stage; the page field), `EnergyActivityTests` (the quest row now plays the highest beaten stage). Full suite: 30 failures, the same environmental ones as
rounds 3 and 4 (`CliTests`, `RealStepTests`, `UnityUiTests`, `WindowFitTests`, `VisionTests`, `ReferenceScreenshotTests`, `OffsetMergeTests` need the repo root or a game window).
Needs a live look: the unequip, picker-filter and vault timings (no tap lost with the shorter floors: "attempt 2 of 3" lines in the log), the quest tab chest and the
challenge prize (the element names; the dump line when none matches), a quest boss at stage 12 or more with its Super Raid cost, an arena result with a long reward page.

## Bot round 10 (2026-11-25, branch bot-ui10): gear changes judged on the champion screen, one account read per champion

Ehsan 2026-11-25: "gear removing takes a lot of time; can't the bot act faster between clicks?" Round 9 measured a piece taken off at about 10 s (slot tap 1.9 s, Manage 2.0 s,
Remove 2.9 s, account check 2.3 s); after round 9 about 9.1 s.

**What the UI code shows (dump 11.95, `ghidra-c-all` and `redux/cs/il2cpp.cs`).**
- There is no "remove all" / "unequip all" on the champion screen. `HeroEquippedItemsContext` has only the nine slots (`_helmetSlot` .. `_bannerSlot`) and `ClearAllSlots`
  (a view reset, not a command); `HeroDetailsContext` / `HeroEquipmentContext` have no such button. The game's bulk commands (`DeactivateArtifactsCmd(heroId, ids)`,
  `RemoveAllInActiveArtifactsCmd`) are used by the sacrifice guard (`SacrificingHeroWithArtifactsGuard`) and the vault, not by a button on this screen. The one bulk path
  the bot can press is the Reserve Vault deposit (the game's "Manage Gear" prompt, `remove-gear` command), which already exists and is unchanged.
- Slot popup (`EquipedItemWindow`: Upgrade, Manage) -> Manage opens `RemoveArtifactOverlay` (`RemoveArtifactOverlayContext`: Remove/Unequip, Sell, Cancel). `Manage` is the
  only door to Remove: the slot's `Clicked` event opens the popup, the popup's button opens the overlay; no path skips Manage. Not shortened.
- The slot's own data is readable: `HeroDetailsContext.Equipment (0x80)` -> `HeroEquipmentContext._Artifacts_k__BackingField (0x50)` -> `HeroEquippedItemsContext._xxxSlot
  (0x58..0x98)` -> `EquipmentArtifactSlotContext._isEmpty (BoolProperty, 0x78)` and `_artifact (ArtifactAvatarContext, 0x68)` -> `Artifact.Id`. `Clear` sets `_isEmpty` true (and does
  not clear the avatar: a stale avatar after a removal is possible), so an empty slot is judged by `_isEmpty` first.

**1. Verify on the screen.** New offsets (`config/ui-names.json`, regenerated `config/ui-offsets.json`, additions only). `ChampionScreenState.Slots` (plan slot name -> artifact id,
0 = empty; optional, null when the offsets or objects are missing) and `GearScreenCheck.Compare` (Match / Pending = the changed slot still shows the old piece / Mismatch / Unknown).
- Unequip: before a piece the screen's slots must be as the account said (this slot shows the piece, the others as before); after Remove the slot must show empty and every other slot
  as it was, looked at again for up to 4 s while Pending. Mismatch (another slot changed, a different piece, another champion, a popup): stop at once. Unknown, or still Pending after
  4 s: that piece is judged by the account as before. One account read per champion at the end: every piece taken off is in the inventory (not sold), the champion wears nothing.
- Equip / swap / undress confirmation (prepare, FW and every plan run): after the Equip click (or its Continue) the slot of the step must show the step's piece and the others
  as before (the displaced piece leaves from the same slot); Mismatch stops. `ConfirmRemoveFromDonor` no longer reads the account when the screen verified the step. The runner
  (`IScreenVerifiedDriver`) skips a step's `VerifyStep` account read when the driver verified the step on the screen and the same champion has more steps to come; the champion's
  last step reads the account as before (a full plan verification of every piece), and `VerifyEnd` always reads. An unverified step is read as before.

**2. Remove all.** Not available (see above); the vault deposit path is the existing bulk remover.

**3. Shorter path per piece.** Skipping Manage is not possible; what was cut is the work between taps: the tree walk (`Read`, about 0.6 s on the champion screen) was done
five times a piece for the same screen with no input in between (loop head twice, the slot tap's own read, the popup read, the dialog read, the Remove tap's own read). Now one
walk per screen: the slot tap uses the read of the loop head, the Manage tap uses the targets the slot tap's check saw, the Remove tap uses the targets the Manage tap's check
saw (the check waits for the dialog's Remove to resolve, so a dialog still opening is waited for by the 100 ms poll instead of a fresh walk).

**Seconds per piece (expected, no live run here).** Taking off, before (round 9): about 9.1 s = slot tap 1.9 + Manage 2.0 + Remove 2.9 - 0.9 (round 9) + account check 2.3 + loop reads. After: the
account check (2.3 s) goes, about 5 walks (about 0.6 s each, 2 to 3 s) go, a slot look costs about 0.1 to 0.3 s: about 4.5 to 5.5 s a piece, plus one account read (about 2.3 s) a champion.
A six-piece champion: about 55 s before, about 32 s after. Equip steps in prepare / FW: before 2.3 s (Equip's account read) + 2.3 s (donor steps) + 2.3 s (`VerifyStep`)
= 4.6 to 6.9 s of account reads a piece; after about 0.3 s a piece plus one read per champion.

**Safety kept.** Only the plan's pieces and slots are ever targeted (unchanged click kinds, `_once` for Manage and Remove, the Sell button is never a target); a mismatch on the screen
stops at once; the screen cannot tell "taken off" from "sold" (both empty the slot), which the champion's final account read catches (the piece must still exist and be unowned);
an equip puts a piece in the slot, so the one-read-per-champion verification still checks every plan piece against the account. Locks are decided before the plan is made and are unchanged.

Tests: `BotRound10Tests` (slot check: match, pending, other slot changed, wrong piece, another champion, unreadable; equip; the reader on a fake graph incl. a stale avatar and missing
offsets; the runner reads the account once per champion with a screen-verifying driver, as before with an unverified step, and still catches a wrong piece at the champion's last read).
Needs a live look: that the slot contexts update within the 4 s after a Remove / Equip (log lines "the champion screen's slot is empty" versus "the slots do not settle ... asking the
account"), the offsets on the live game (a read of `ChampionScreen.Slots` on a real champion with gear), and a swap confirmation (slots read under the dialog).

## Bot round 11 (2026-11-25, branch bot-ui11): the gates use the new engine (Forecast API)

raid-extractor round 42 added `Forecast.Of / Rank / Best` (new engine, the old StageSim behind it for Hydra, arenas and runs that stop at a not-ported piece). Against 80 real
captures: Brier 0.060 against 0.087 overall, dungeons 0.031 against 0.077, Cursed City equal, Doom Tower worse (0.226 against 0.185, floor 40 only).

- **Setting** (`output\accounts\<id>\autoplay\bot-options.json`, raid-actions-owned like round 4's): `EngineDungeon`, `EngineCampaign`, `EngineCursedCity`, `EngineFactionWars`,
  `EngineClanBoss` = "new" (default) or "old"; `EngineDoomTower` = "auto" (default: new, old on the floors in `DoomTowerOldFloors`, default `[40]`), "new" or "old". A bad word keeps the
  default. Hydra and the arenas are not forecast by the new engine and stay on the old simulator whatever is set (the arena forecaster is unchanged).
- **Gates switched** (old -> new, `LivePlayGame.Engine.cs` `ForecastTeam`: `Forecast.Of`, 50 runs, 20 s box, the bot's gear plan, Fallback on):
  Cursed City (`SimulateAsync`: the level's own team and a cached pick without a gear plan), Faction Wars (`ForecastStageAsync`: crypt team at the stage, the push gate and the boss quests),
  Doom Tower (`SimulateTower`, a cached pick), stage team memory alternatives (`RememberedStageTeam`: dungeons and the Campaign, 30 runs, 4 s per team, 45 s in all as before),
  energy push gate (`PushGate.EngineFor` now asks the options: Dragon's Lair, Ice Golem, the Keeps, Arcane Keep, Iron Twins, the Campaign are all "new" by default; Spider, Fire Knight and the
  rest stay "no trusted forecast"; `Decisive` falls back to the old number when the new engine gave none).
- **Team search** (`SearchTeam`, round 3's 60 s budget and background search unchanged): the old `StageTeam.Find` still screens and gears up under its budget (Forecast.Best has no budget and no pool,
  so it is not called); its best 4 candidates are then forecast by `Forecast.Of` with their own gear plans, sharing a 40 s box (`EngineChoice.Best`, the same split as `Forecast.Rank`), and
  the best forecast wins. No answer from the engine: the old search's best stands. The cache key now carries the engine ("new" / "old"), so an old cached pick is not reused for the new engine.
- **Second opinion** (`sim2:` lines, `sim-compare.csv`): kept only where the old engine decides (an area set to "old", Doom Tower floor 40); where the new engine decides it would compare itself to itself.
- **Clan Boss**: the bot has no simulating gate there (the tune and gear come from `BotTeams` / `PrepareTeam`), so nothing is switched; `EngineClanBoss` is read by `EngineChoice.For("clan-boss")` for when a gate is added.
- **Log words**: `forecast faction-wars 5011009: 92% win (new engine, 50 runs, 6 s)`; the team search logs `... ranked by the new engine in 31 s: (new engine, 92% win)`; the status note
  while a search runs reads `picking a team for Doom Tower ... (42 s, best so far 63% win (new engine))` (old engine while the old screening runs, new engine while the candidates are ranked).
- Tests: `BotRound11Tests` (defaults and file, floor 40, words, ranking with fakes, the time split, the push gate and its fallback), `EnergyActivityTests` (the old engine by option).
- Needs a live look: the seconds one forecast really takes on the bot's machine (raid-extractor measured 0.15-1.2 s per fight; the 20 s and 40 s boxes cap it), that a Doom Tower pick on floor 30 / 50 is
  the same team the old engine picked, and the first Cursed City and Faction Wars gate lines.

## Bot round 12 (2026-11-25, branch bot-ui12; banner: raid-extractor branch banner12): Next account with held minutes, Forecast cache and early stop in the gates

**1. Next account (Ehsan: "a button that says move to the next account; it holds the remaining time of the current account and does it after the next account").**
- Banner (`KillSwitchWindow`, `BannerToday`): a blue "Next account" button in the same row (shortcut N while the banner is in front), shown while a rotation has a next account and the bot is not stopping or paused.
  It writes `autoplay\next-account.request` in the current account's folder (once). The header adds the held turns: `BlackLord65: 38 min held, back after Smasher8465` (read from `output\accounts\held-turns.json`).
- Bot: `IAutoplayHost.NextAccountAsked()` (the file exists; `LiveAutoplayHost`). `AutoplayEngine` checks it at the top of each loop and in `ChainBreak` (so a chain of runs ends too), only when `CanRotate()`; it never cuts a
  battle (both places are between actions) and returns `rotation: moved to the next account from the banner`. A new bot drops a stale request (`ClearNextAccount`).
- Rotation rule (`HeldTurns`, `AutoplayCommand.PickNext`, file `held-turns.json`, raid-actions-owned): a cut turn (the button, "the account is open on another device", and the game-reloaded case through the same text) switches to the pool's normal next account
  and records `{account, minutes left, after = that account}` (less than 3 minutes left: nothing held). When a turn ends on its own, the bot first goes to an account whose hold waits for the one that just played; that account's new turn lasts exactly the
  held minutes (`LiveAutoplayHost.ApplyHeld` writes turn.json with ExtraMinutes; the hold is marked Returning). When a returning turn ends, the normal order goes on from the account it came back after (so 1, 2, 1(held), 3 ...). A held account that was paused or
  disabled meanwhile is dropped. A second skip while holds exist queues them (each returns after the account it was skipped for). The pool's own choice (order or by urgency) is used as before.
- Tests: `BotRound12Tests` (rotation with fakes: return after the next account and order afterwards, little time held nothing, paused account dropped, chained skips, file round trip, remaining minutes, the engine on the request with and without another account, another device through `PickNext`);
  desktop `BannerTodayTests.Next_account_button_rules_header_and_held_turns_file`.

**2. Forecast cache and early stop (raid-extractor round 43).** `ForecastTeam` (Cursed City 30%, Faction Wars 50%, Doom Tower, dungeons, campaign alternatives 50%: `PlayThreshold(area)`), the team-ranking path in `SearchTeamCore` and the push gate's second
forecast pass `DecisionThreshold` = the gate's play threshold and `UseCache = true`. Log words: `forecast ... (new engine, cached (50 runs), 0 s)`, `... early stop after 23 runs ...`; the ranking logs one line per candidate.
Note: with an early stop a rate is a bound-side estimate (clearly above or below the threshold), so candidates all clearly above the threshold are ranked on fewer runs; the choice among them is less sharp. Tests: `Forecast_words_and_thresholds`.

**Deploy.** Build raid-actions bot-ui12 (accept the core lock if raid-extractor main moved: `-p:AcceptCoreChanges=true`, commit the lock) and raid-extractor banner12 (publish the app; the bot and banner share held-turns.json and next-account.request).
**Needs a live look:** the button row on a real screen (five buttons), a press mid-battle (the battle finishes first), the held minutes on the next account's turn and the return (log "comes back for its held N min"), another-device case, and the first "cached" / "early stop" lines.

## Bot round 13 (2026-11-25)

**1. Closed Iron Twins fortresses are never opened.** The game's static data (StageData Areas/Dungeon/Regions[].Condition.OpenDays, UTC weekdays) gives each fortress's days: Void Sunday, Spirit Monday and Thursday,
Magic Wednesday and Saturday, Force Tuesday and Friday. `DungeonOpenDays` holds them; `EnergyActivity` adds the shut ones to the planner's closed set (and to the quest rows' filter), so the "any Iron Twins" row goes straight
to the open one. Keeps are left to the learnt schedule (a new account has them open for 168 hours). The old learning missed "not open today" skips (raid-extractor's `LearnDungeonDays` only reads "closed today").

## Bot round 14 (2026-11-25)

**Stage team memory seeded from the battle history.** A stage with no entry in stage-teams.json is seeded (`StageTeamHistory`, `RememberedStageTeam`) from the account's `events-*.jsonl`: the energy battle text
("Victory Dragon's Lair Hard stage 6 (Super Raid): 40 Energy [row ...]. 618 s [team 793,1,3,3658,1315]") is inverted through `EnergyPlaces` (place name, difficulty, "stage N" or "12-3" for the Campaign) to the stage key, the
battles are replayed in time order through `StageTeamMemory.Record`, and the team with the best record (at least 2 wins, more wins than losses; most wins, then rate, then latest win) whose champions are all on the account and
out of the vaults becomes Current and LastWon. No such team: the replay's own entry stands when its Current is available. The entry is `Seeded`: the game's own swapped-in team on the screen at that first visit is not taken for the
player's hand-set team (the seeded team is fielded, log "seeded from the battle history"); afterwards the usual rule applies (a team the bot did not put there stands). Tests: `BotRound14Tests`.

## Bot round 15 (2026-11-25): time audit

Full audit and ranked wastes: [time-audit-2026-11-25.md](time-audit-2026-11-25.md). Three fixes:
- Cursed City keeps each level's locked champions across bots (`CcDisabledStore`, `autoplay\cc-disabled.json`, valid for the rotation and 24 h): the first team search of a level leaves them out and a level whose list is known is not scanned again.
- A red dot that stays lit with nothing to claim is left 4 h, then 8 h, then 12 h (`ChoresActivity.NotClaimableAfter`; a claim or the dot going out restarts at 4 h; saved with the chores state).
- The account read is reused for 8 s (was 3 s) while no input was sent (`AccountReadReuse`).
Tests: `BotRound15Tests`.

## Bot round 16 (2026-11-25): the wait before the first read after a switch

Time audit item 5/6. Measured from `bot.log` and `events-*.jsonl` of 24-25 Nov (40 session starts): the switch itself (Raid closed to "Auto Play started") takes 77 to 95 s; then the new bot's first account read came 3 to 5 s after its start in
the sessions started with `--no-yield` (20:23 on 24 Nov to 08:12 on 25 Nov), and **75 to 128 s after it in every session without it** (12 switches on 24 Nov, 11:34, 15:32 and 16:20 on 25 Nov: 84 to 86 s).
Cause: "yield to the person" (`YieldToPersonMinutes` = 2). `switch-account` sends real input to Plarium Play (the profile click with `mouse_event`, Esc), Windows counts it as the last input of the PC, and the new bot is a new process:
`MouseInput.LastSentUtc` is empty, so `PersonLastInputUtc` took that click for the person and the bot sat in "yielding" until two minutes after it. Nothing logged it (the status is not kept).
Also `MouseInput.ReleaseStuck` (key-ups at a pause) was not counted as the bot's own.

Changes:
1. `BotInputMark` (`output\last-bot-input.json`): `switch-account` writes the time of its last own input, when it ended and its phase timing; the bot reads it at start (`LiveAutoplayHost.InheritedBotInput`) and an input up to that time (+2 s) is the bot's,
   not the person's (`BotInputMark.IsBots`). A person's input after it still makes the bot yield. Saved about 75 to 128 s per switch in a bot without `--no-yield` (about 80 s x 15 a day = 1,200 s).
2. `ReleaseStuck` sets `LastSentUtc`.
3. Game start wait (`RestartGameCommand.StartAndWaitAsync`): first look after 15 s, then every 3 s (was every 10 s: about 5 s on average after the village showed). Relaunch of the bot waits 3 s (`ping -n 4`, was 7 s). About 8 s per switch.
4. Timing lines for the next audit: `switch timing: try 1: Raid closed .. s, Plarium Play .. s, game to the village .. s, account read .. s, total .. s`; `Raid is up (...) N s after its start`; `start-up: the switch ended N s ago; its last input, N s ago, is the bot's own ... (<switch timing>)`;
   `start-up: N s from the bot's launch to the game read and the areas ready`; engine event `yield` (once per input): "hands off: the last input on the PC was N s ago; waiting until HH:mm:ss".
Not changed: Raid close wait (8 s fixed sleep for Plarium Play to notice), the 5 s sleep after the avatar press, the 77 s of the switch itself (mostly the game's load); owner's rules kept (the switch goes to another id, start-up popups, no pause on stuck).
Tests: `BotRound16Tests` (mark rules, own clicks, file round trip and broken file, poll times, the engine's single yield line).
Needs a live look: the first `start-up:` line after a rotation and that "Auto Play started" to the first read is 3 to 5 s in a bot started without `--no-yield`; the 09:44 manual start (300 s) is not explained by this and may be the person.

## Bot round 17 (2026-11-25, branch bot17): event rewards behind red dots, and a Classic Arena Battle tap the game ignores

**1. Event and tournament rewards.** What was already there: the chores "pass" job opens the Events button when it has a red dot, then each card with a dot; a web-page event gets its Claim All at a fixed spot, an own-screen
event (Universal, Threeline, Bingo, Conquest) its Claim All by name; the overall prize of a Universal event is inside that Claim All (`UniversalEventRewardModule.OnClaimAllClick` takes `UncollectedRewardsInOnePrize`, all slots
and the final prize in one command). What was missing and is built now:
- **Co-op events** (Demon Coalition and kin: `CooperationEventDialog`, `CooperationEventWorldBossDialog`) were left at once ("not built yet"). Their Rewards tab lists items whose click claims
  (`CooperationEventPersonalRewardContext.OnClick` -> `TakeCooperationEventPersonalRewardCmd`, `CooperationEventGlobalRewardContext.OnClick`) only when `_available` and not `_collected`; otherwise the click does nothing or only
  pushes a toast. New offsets (`config/ui-names.json`, `ui-offsets.json` regenerated, additions only): `_collected 0x58/0x60`, `_available 0x60/0x68` (personal/global), `ConquestEventQuestRewardItemContext._isPremium 0x58,
  _isClaimed 0x68, _isAvailableToClaim 0x70`. New target `event-reward` (note ready / collected / not ready / unknown; `EventRewards.Note`: ready only when available true and collected false, an unreadable flag is never
  pressed) and `event-tab` (a clickable tab-named element or an off switch with a red dot, never info / close / offer / pass / buy / claim: `EventRewards.IsDottedTab`).
- `LivePlayGame.ClaimEventScreenAsync` (chores "pass" job, both the Events button's one-event screen and the card loop): presses every ready item (at most 40), opens each dotted tab (at most 6) and presses what is ready there, closes
  a reward box that follows, logs `events: <view>: N reward(s) claimed, M still ready, K item(s) whose flags could not be read`. Dry run shows `WOULD CLAIM` / `WOULD OPEN`. Own-screen events (Conquest milestones) run it
  before their Claim All. Only claims: an offer, a pass or a buy window is refused by the click gate as before; a Conquest premium tile is only pressed when the game says it is available to claim.
- **Tournaments** are one web page (`TournamentsWebView`, `TournamentsContext` is a `RefreshableWebViewContext`; the page's own JS calls `OnTakeTournamentRewardAction`): no element, no flag the bot can read, and a blind tap at a
  fixed spot would not be verifiable. NOT built: only the look at the dot (round 6) stays. The way forward is a template for the page's "Claim Reward" button captured once (TemplateLibrary exists); not done without the live page.
- The Rating tab's top prizes (`CooperationEventRatingItemWithRewardsContext`, claimed by clicking the rating item when `CanClaimRewards`; generic base, offset not resolved by ConfigGen) are NOT built; the dotted Ratings tab is opened
  and logged only.
Tests: `BotRound17Tests` (note rules, dotted-tab names, click kinds, loop limits). Needs a live look: the names of the tab buttons and reward items on a co-op event (the dry run lists `WOULD OPEN` / `WOULD CLAIM`), the flags on a
real Demon Coalition screen, that a press closes with a reward box.

**2. Classic Arena "the screen shows ArenaDialog" after Battle (165001576, 17:20, "zR BanE115 (7,550)"; also 14:04 "BIGTHOLIN57").** The log was in the other account's folder (the since-fixed bug). From the decompiled
`CurrentOpponentContext.OnStartClick` (ghidra-c-all, 11.95): the tap (1) with the arena team in quarantine pushes a toast, (2) with the opponent on cooldown throws `ArenaOpponentOnCooldownException` (a toast; Platinum league only, and only
after `PlatinumLeagueSameOpponentCooldownBattles` = 10 battles with him, 900 s), (3) with no defence team pushes "set defence", (4) otherwise opens `HeroesSelectionDialogToArena` or, Platinum point stop, `ArenaPointStopConfirmOverlay`.
It never looks at tokens (an empty token box shows the refill offer from the team screen, which the bot already refuses). `ArenaDialog` still on top is therefore a refusal of THAT opponent by a toast, not "no tokens": six minutes later
the same account fought Persian Boss on the same board; the opponent had never been fought (no cooldown); the defence was full (4 of 4). The cause of the toast could not be proven from the logs (the toast text is not read).
Handled: `FightArena` turns that answer into `BattleResult.Refused` (`ArenaBattleRefusal`): logs the board's flags and the tokens, does not go home, does not raise an error. `ClassicArenaActivity` leaves the opponent for the board (`_skip`,
cleared when the board changes) and logs a `warning`; the next turn takes the next one, and with none left the free refresh rule applies as before. No tokens left is caught by the token read as before (turn waits for the next token).
Tests: `BotRound17Tests` (`IsRefusal`, `Describe`, a refused opponent is skipped without an error and the next fights).

Deploy: build raid-actions bot17 (`-p:AcceptCoreChanges=true`); the new offsets are additions to `config/ui-offsets.json`.

## Bot round 18 (2026-11-25, branch bot18): live check of rounds 9 to 17

Full check: [live-check-2026-11-25.md](live-check-2026-11-25.md). Fixed: the login programs' day item no longer counts as a claim every pass run (`LoyaltyVisits`: pressed once a UTC day, empty for 3 h), which made the pass
job repeat itself twice per account turn (about 4 minutes); the "hands off" line is said once per input (jittering input time); the inbox "left this time" key leaves out the time left; errors from our own code name their first stack frame.
Tests: `BotRound18Tests`.

## Bot round 19 (2026-11-25, branch bot19): the three items round 18 left open

**1. The first tap on Events is lost on every visit (8 of 8; about 9 s each).** Cause: the side menu. The pass job reads the menu's login programs just before the Events visit; the last item (AdventCalendar_h) is absent, the menu stays
out, and `CloseSideMenuAsync` sent Esc because the toggle is off the window while the menu is out. In the village Esc is the game's back key: it opened the exit box (`step 0: clicked ExitMessageBox: BTN_Close1_h (stay in the game)`,
3 s, on every visit) and did not close the menu. The menu's out-of-panel catcher (`HiddenMenu/UiCollider_h`, `HiddenMenuContext.OnOutOfPanelClick` -> `Hide`; active only while the menu is out) then took the first Events tap and only closed
the menu; the repeat of an opening tap 8 s later landed. Fix: new target `menu-close` (a tap on the right part of that catcher); `CloseSideMenuAsync` uses it, then the toggle, never Esc; `ClaimEventsAsync` closes a menu still out before its first tap.
Expected: no exit box (3 s), no lost tap (9 s) on each Events visit.

**2. Pass card 4 never opens (165078741 only, 7 runs).** Cause: the card is a pass the account level does not reach. `BattlePassAggregatorItemContext.Set` sets `_locked` = account level < `MinRequiredLevelToUnlock` and `OpenBattlePass`
on a locked card only pushes the toast "reach level N" and returns (decompiled, 11.95). The bot tapped it twice and waited 6 s each. Fix: the card's `_locked` / `_unlockLevel` / `_anyPrizeAvailable` (offsets 0x68 / 0x88 / 0x60, added to
ui-names.json and ui-offsets.json) become the target's note (`PassHub.Note`: "locked: reach account level N"); the pass job logs "pass 4 is locked (...): not tapped" and goes on. An unreadable flag leaves the old behaviour.

**3. Inbox Collect does not take Token / "Silver" entries.** Cause: the cap. `InboxRewardItemContext.Collect` runs `ValidateCollect` first; a token prize goes through `ArenaTokenLimitValidator` (Tag: `Arena3x3TokenLimitValidator`,
Live: `LiveArenaTokenLimitValidation`) whose `Validate` is "not `TokensLimitReached`" (resource >= `MaxTokens` 10 / `MaxArena3X3Tokens` 10 / `MaxLiveArenaTokens` 5, from GameplayData). At the cap `Notify` pushes the toast "inbox collect
token refill" and the entry stays: no window, so the bot's tap "did not take it" after 8 s. The "Silver ... ResourceTokensMax" entries are the Classic Arena refill (item 3/0), mislabelled Silver by their resource type, and "Quest Reward Token"
is plain tokens: all five failures of the day are token-type, none a gift or booster. The owner's rule is kept: the token entries are taken only within a day (refills in the last 2 hours), gifts only in their last day, any entry with "boost" in it
only in its last day (`CollectInbox.match`, whatever the caller asked); an unreadable time is never taken. Fix: `InboxCaps.AtCap` (resource read before the visit and again after each token entry): a token entry whose resource is at its cap is not
pressed and logged once ("not pressed: Token are at the cap (10 of 10) ... the arena spends them first, a later visit takes it"). Not changed: a refill that would expire while the tokens stay full is lost (the arena spends tokens first).
Not proven from the logs: the token counts at 16:32 (the account file is overwritten); the cause is the code path, the evidence that every refused entry is a token entry.

Tests: `BotRound19Tests` (11): side menu out rule, `menu-close` allowed and not an opening kind, pass card lock notes (4 cases, unreadable flags), inbox cap (Classic at/below cap incl. fractional regeneration, Tag and Live caps, non-token gifts,
the "Silver" refill), the booster / last-day rule. Full suite on a scratch build: 793 tests, the same 31 environmental failures as rounds 3 to 18.
Needs a live look: `menu-close` on a real open menu (the dry run lists it as `village: outside the side menu`), the first Events visit after it (no "tap changed nothing"), "pass 4 is locked" on 165078741, the first "not pressed ... at the cap" line.

## Bot round 20 (2026-11-25, branch bot20): shorter clicks and a timing line per turn

Measured from `bot.log` of the four accounts, 17:57 to 19:56 on 25 Nov (newest builds; 447 "clicked" lines, 49 way-home trips with 95 screens closed in 261 s, 2.7 s a screen, 3.1 s for a one-screen trip).
Per click, median / p90 in ms: window fit 6 / 9 (3 s in all), UI read 163 / 342 (98 s), send 244 / 283 (110 s), wait before the click (the caller's own work since the last answer: readiness, two-reads-alike,
Pause) 1,752 / 15,935; of those gaps, the 271 inside a chain (up to 3 s) add 300 s, the rest is the area's own work (battles, reads). The wait after the click until the screen answered was not logged (only above 1.5 s);
it is now. Where a one-screen way home (3.1 s) goes, from the code: first hold 1,000 ms + up to 200 ms poll overshoot, fresh read 150, pre-click wait 60-150, cursor move 60, button hold 45-95, first answer poll 100 + read,
village hold 1,000 + overshoot. So about 2.2 s of each trip is holds, not clicking.

Changed (no check removed; a lost tap is still found by the answer wait and repeated as before, every click still needs the expected view on top and exactly one clickable target):
- `HomeTiming`: the way home holds a screen 750 ms (first look and the village; was 1,000) and 350 ms between our own closes (was 500), looking every 100 ms (was 200: a hold ended 1.0 to 1.3 s in).
  A popup that comes later than that is met by the next hop (it closes it) or by the next click's "expected view on top" check, as before.
- Pre-click waits: LivePlayGame 20-60 ms (was 40-110), NavigatingDriver 30-80 ms (was 60-150); the cursor move waits 40 ms (was 60); the button is held 45-80 ms (was 45-95, a frame is 16-33 ms).
- First answer look 70 ms after the click (was 100) in both click paths; `Pause` first look 100 ms (was 150), looks every 80 ms (was 120). Not changed: two identical looks still end `Pause`, the UI block counter (BlockUi) still holds the click, `Readiness` is untouched.
- `ClickTiming` (RaidActions.Game.Memory): each click records before / read (fit + UI read) / send / answer, each screen of a way home its ms. The engine writes one line per turn from `IPlayGame.TakeClickTiming()`:
  `[area] timing: click timing: N clicks, median/p90 ms: before a/b, read .., send .., answer .., send+answer ..; M screens closed on the way home, ms per screen x/y`.

Expected: about 0.9 s a one-screen trip (about 490 trips in 20 h: 440 s) plus about 0.2 s a click (send 90 ms, answer look 30 ms, pre-click 40 ms; about 4,500 clicks in 20 h: about 900 s); about 1,300 s a day,
of the 3,565 s travel measured. Not done: a cheaper top-view poll in `Pause` (it walks the whole tree every look, 160 ms) and dropping the village hold by the game's own popup-queue state (not found in the decompiled UI yet).
Tests: `BotRound20Tests` (holds and poll, median/p90, summary text, drain, interface default); `BotRound2Tests` values updated.
Needs a live look: the first `timing:` lines (compare "answer" and "ms per screen" with the figures above), no new "expected X on top; the screen shows <popup>" after arriving home.

## Bot round 21 (2026-11-25, branch bot21): what the bot does before a click, and less of it

Method. The round-20 timing lines (165001576 from 21:04, 165181897 from 20:17; the other two accounts ran older builds) lined up with the log lines before each "clicked ... [N ms before" line
(gap put on the line that ended it; the last gap to the click is unlogged work). "Before" is the time since the previous click's answer, so it also holds the battle itself
(a `Return to Arena` click is 14 to 65 s "before": the fight) and the way home; those are not the bot's own work. What is the bot's own work, from the logs and the code:
- **Account reads**, 1.8 to 1.9 s each (a full export written to disk), 2 per Classic Arena fight (one after the result for the rewards, one just before Start for the team pick) and 1 before Tag Start. The 8 s reuse
  cannot help the pick read: the Battle click in between is input.
- **Game data parsed on every `Account()` call**: `GameDataLookup.Load` (champions.json 13.7 MB + skills.json 10.5 MB, 24 MB in all) and the ratings, measured here at 0.4 to 0.6 s per call under load. `Account()` is called
  6 to 13 times per area turn and once per opponent by the Classic Arena forecast (3 opponents: about 1.5 s of the 3 s "forecast" gap; the 30 simulation runs themselves took about 0.4 s each).
- **Screenshots** with every `Start`: a capture, the marks and a PNG written, on the click's path (team-start, Clan Boss, Doom Tower, Cursed City, energy, Faction Wars, Tag).
- Unlogged UI walks and pauses (`ReadSync` 100 to 300 ms each; 40 to 60 of them in a Faction Wars turn).
Ranked by estimated seconds a day (4 accounts, about 100 Classic and 65 Tag fights, 100 energy runs, 44 Faction Wars runs, forecasts for every board): game data parsed again about 700 to 900 s;
the redundant pick/defence read about 400 to 500 s; screenshots about 40 to 90 s (not measured, a guess from the capture and PNG sizes). The estimate cannot be better than that without the new timing line.

Changed (no check removed; every click still needs the expected view on top and one clickable target):
- `StaticData` (`RaidActions.Game/Memory/BotRound21.cs`): the game data and the ratings are kept until a file of `gamedata\` (or champion-ratings.json) changes its name, length or write time (`StampCache`).
  `LivePlayGame.Account()` uses them.
- **Stable account reads** (`IAccountSource.ReadStableAsync`, `StableRead`): a team pick right after a navigation click takes the last read when it is under 20 s old and no gear flow ran since (`RunCommand`, and clicks that change
  champions: `StableReadKinds`) instead of a new 1.9 s read. Used by `ApplyDefaultTeam`, `NextTry`, the Classic Arena team pick and quest team, and the forecast. Resources, tokens and rewards are never read this way. The Classic
  Arena defence check uses it too, and a power of 0 is always read again.
- Screenshots at a click (`shot: true`) take the capture on the click's path (the pixels must show that screen) and mark and write the PNG on another thread (`Screen.Overlay(deferred)`); dry-run shots are as before.
- The turn's timing line gets the parts: `own work, count x total ms: ui walk 40x6400, account read 3x5700, ...` (account read / reused / stable, game data parsed / kept, ratings, forecast, ui walk, ui state, pause,
  screenshot, and the outer blocks battle wait, settle, gear command, forecast, which contain the others).

Expected: about 1,100 to 1,500 s a day (estimates). Not done: the 1.9 s read itself (the exporter is Core, writes every champion and piece of gear to disk); the 24 MB game-data files read by other commands.
Tests: `BotRound21Tests` (kept values and stamps, stable-read rule, kinds, default interface method, own-work summary and drain); `BotRound20Tests` and the new class share one xunit collection (static counters).
Full suite on a scratch build: 807 tests, 32 failures: the 31 environmental ones of earlier rounds plus two timing-sensitive tests (`BotRound5` Cursed City search, `BotRound3` background search) that pass alone.
Needs a live look: the first `own work` parts in the timing line (is "game data (parsed)" 1x per day and "(kept)" the rest?), "account read (stable)" before Start, a PNG for every Start, no "expected X on top" after a stable pick.

## Bot round 22 (2026-11-25, branch bot22): an inbox token refill is not lost at the cap

**Findings (logs of 25 Nov, code).** Six "Collect did not take it" lines on three accounts (16:32 x3, 11:49 x2 and one more) are all token entries; the game refuses an arena token entry while that token is at its cap (round 19), so a refill
that reaches its last day while the tokens stay full is lost. The logs do not say how often that happened (the token count is not logged at an inbox visit and the account file is overwritten), so the count is unknown; the code shows the ways
tokens stay full: no opponent under the power limit with the free refresh off or not ready, the Classic daily battle limit, the arena switched off, Live Arena closed. Before this round the chores inbox visit only logged "not pressed ... at the cap" and the
arena never knew (tokens at the cap and nobody to fight is a plain wait). The collection windows are unchanged (a refill picture "...TokensMax" is taken by chores in its last 2 hours, other token entries in the last day).

**1. Marker in the day record** (`RefillGate`, items `refill:Token`, `refill:Arena3x3Token`, `refill:LiveArenaToken`). Every inbox visit reads the entries once: one in its last day (a readable time under a day) whose token is at the cap is reported by the game
(`TakeCappedRefills`); the chores inbox job writes the item as Todo (`ChoresActivity.NoteCappedRefills`), or as Cannot with the reason when that arena is switched off (logged once), and closes it (Done) on the next visit that no longer sees such an entry.
The day record is a file per account and UTC day, so a rotation or new bot reads it.

**2. The arena's turn.** The arena never goes past its power limit or the arena power rules; nothing was changed in `ArenaRules`. With a refill pending and the tokens at the cap: the arena already opens its board and fights an opponent under the limit
(tokens above the kept ones); when it has nobody under the limit or hits its daily limit, `Decide` reports once `a <arena> token refill is in its last day with the tokens at the cap, and the arena cannot spend one: <why>; the refill cannot be used and is left`
(item Cannot, event kind `refill`); it stays wanted, so an opponent after a free refresh or a new board is fought as usual. After a fight with the item pending (Classic, Tag, Live), `RefillTaker` reads the token; below the cap it opens the inbox
(`CollectRefillAsync`: that token's entries in their last day only, never a booster with time left, an unreadable time never) and marks the item Done; a visit that took nothing is not repeated for an hour. Dry runs never visit. Live Arena closed: logged as cannot, left.

**3. Entry kind from the game data** (`InboxCaps.Classify`). The reader's item data, not the title or message, says what an entry is: item type 3 is a refill (its resource field holds a default, "Silver"; the arena is in the item's own picture: `ResourceTokensMax` Classic,
`ResourceArena3X3TokensMax` Tag, `...LiveArena...TokensMax` Live), item type 4 is plain resource tokens by the resource enum. Item data that describes a non-token (a Silver gift with "token" in its words) is never a token. Without item data the old text rules still apply.
Log lines say "Classic Arena token refill" instead of "Silver". The chores token and gift filters use it.

Tests: `BotRound22Tests` (15): kinds by item data (6 forms), the Silver refill and a token-word gift, marking and closing, arena off logged once, the marker through the day file, Classic with nobody under the limit (one log), a fight then the inbox visit, the cap / gap / dry-run rules of `RefillTaker`.
Needs a live look: an `inbox: ... not pressed ... at the cap` line followed by a `[classic-arena] refill:` event (taken or cannot); the Live refill picture name (not seen in a log yet: a Live refill reads as a Live entry only if its picture contains `LiveArena` and `TokensMax`).

## Bot round 23 (2026-11-26, branch bot23): the game's message boxes, one table

**Method.** Game side: `static-data-decoded\json\ClientLocalization.json` (static data 11.90) holds the game's texts under localisation keys; 325 of them are confirmations or warnings (list kept in
`scratch\bot23-confirm-keys.txt`). The running game exposes only the box's title and message (`MessageBoxInfo`), not the key, so the table matches by the key's English text and records the key beside each rule.
The decompiled UI was not walked per screen: the key list is the complete set of texts, and the bot's paths (battle start, team screens, arena, rewards, inbox, gear, shop, market, events) can show only those.
Bot side: every `bot.log` and `events-*.jsonl` of the four accounts (29 Oct to 25 Nov).

**Boxes the bot actually met.**
| Box | Times | What the bot did | Now |
| --- | --- | --- | --- |
| "maximum number of Scrolls ... Do you wish to continue?" (Minotaur team start) | 97 | closed (Energy special case since 15 Nov), labyrinth closed for the day | table entry `dungeons/all-heroes-have-max-masteries`, same outcome |
| "The Hydra Clash has not started yet ... Are you sure?" | 2 | stopped the turn (25 Nov), then the hand-made special case | table entry `alliance/alliance-hydra/attention-description`, same outcome (NotStarted, keys kept) |
| Re-log in / Support (session taken, token expired) | 14 | nothing pressed, error, going home failed | table: leave alone, never pressed (unchanged) |
| Continue / Retry (connection error) | 3 | host presses Retry every 2 min | unchanged |
| OneTimeOffer close box ("stay in the game", BTN_Close1) | 28 | closed by the go-home walk | unchanged (offer close is also a table entry: decline) |
| Sell confirmation, Skip Battle confirm, Tavern reset / ascension confirms | 7 / 5 / few | pressed by their own flows | unchanged; the yes is now checked against the table first (`PressYes`) |

**Classes** (`MessageBoxTable`, `RaidActions.Core/Autoplay/MessageBoxTable.cs`): Decline (answered no / closed; the rule's rest time, an hour by default, 15 min for a background battle, 2 min for plain information boxes),
Yes (spends and loses nothing: skip a mini game, the stalled-round Skip Battle; pressed only by the flow that opened the box), LeaveAlone (session, connection, forced download, update, maintenance: nothing pressed).
Declined by text, never yes: every purchase / unlock / pass / Life Token price, sales, destroy, sacrifice, fuse, empower, unbind, rework, delete, clan leave/kick/quest, language / avatar / account changes,
blessing choices, XP barrel / feast, gear swaps that move gear to storage, wasted-token refills, storage / inbox overflow on a battle start, point-stop ("will not affect your Ranking"), the Demon Lord reward already taken,
saved-team edits, busy champions (Pit, defences, locked), error-report and notification questions.

**Handler** (`LivePlayGame.Refuse` -> `RefuseBox`): a box where a click expected a screen is looked up; LeaveAlone or any "Re-log in" button: the old stop, nothing pressed. Otherwise it is closed (close button, else Esc),
the full text is logged, and `AreaHoldException` (new, Core) ends the turn: the engine rests that area (hold event) and logs a `wait` event, no error counted, so three boxes never stop Auto Play. An unknown box is closed
the same way and its area rests an hour. A box with no close button is left (nothing pressed) as before. `PressYes` refuses a yes on a box the table declines or leaves alone. Hydra's special case is now `catch (AreaHoldException) when RuleKey == HydraNotStartedKey`.
Not changed: the Fast Rank Up and Tavern level-up message boxes still close and stop their own step (a rest of an hour there would hold Chores); the Sell and Deposit flows' own box handling.

Tests: `BotRound23Tests` (known boxes, declines, session rules win, yes rules, holds, tag stripping, table sanity), `AutoplayEngineTests` (a closed box rests the area, no error).
Needs a live look: an `autoplay: ... answered no (closed ...)` line for the next unknown box, with its full text, then a `hold` event; add the text to the table if it repeats.

## Bot round 24 (2026-11-26, branch bot24): resources and quests per account

**Method.** Account snapshots (`history\*.json.gz`, the resource time series), `events-20261125/26.jsonl`, `bot.log`, the day record, `status.json`, `quests.json` of the four accounts for 25 Nov and the first hour of 26 Nov.
Full tables and ranking: [resource-check-2026-11-26.md](resource-check-2026-11-26.md).

**Ranked losses (a day).** 1. Energy over the cap, about 1,150 in all (165181897 alone 370: every row done at 216 to 422 Energy; the others 140 to 340, the 45-minute slice spends 60 to 90 while 3.4 hours away regenerate 70 to 85).
2. Doom Tower Gold keys idle on all four accounts (BlackLord65: floor 60 not found on the map) and Silver keys on three. 3. Faction Wars keys left (30 on 165078741 after a gear move ate the slice). 4. Cursed City keys on BlackLord65 (15 plans, 2 battles).
5. Tag tokens at the reset (4 + 6). 6. Classic tokens at the cap, about 31 (by rule: the power limit is absolute). Nothing piled up on BlackLord65 except Doom Tower Gold (10), Cursed City (8) and the Hydra keys that wait for a Clash.

**Fix.** `EnergyActivity.SurplusFarmRow`: an account with no Campaign farm row (not a climb, no runs limit) whose Energy is at its cap, or a quest asks for Campaign wins, plays its first Campaign row as a farm after every other row
(165181897: the quest "Win Campaign Battles 7 times" stayed 0 of 7 all day). Logged once as a `farm` event "surplus: ...". Tests: `BotRound24Tests` (6).
Not changed: settings.json, spending rules, Super Raid on the referral farm rows (owner's choice: it doubles the energy rate), slice lengths.
Needs a live look: on 165181897 a `farm` event "surplus: brutal-push-surplus farms Brutal Region12 stage 3" and Energy falling below the cap over the next turns; the "Win Campaign Battles" quest done.

## Bot round 25 (2026-11-26, branch bot25): keys left at the reset (Faction Wars), Cursed City on BlackLord65, Doom Tower silver keys

**1. Faction Wars (165078741, 25 Nov, 30 keys left).** Keys are 12 per open crypt at the UTC reset (+6 from the daily Tag quest, 18 in all) and neither regenerate nor carry over (history snapshots: 12, 18 after the quest, then only down).
The slice started 08:30 UTC; Chores, Classic, Tag, the Keeps and Super Raid rows took the first 33 minutes; Faction Wars started at 09:03, the gear move of 12 pieces for 2 champions (3 out of a vault) took 09:04 to 09:10,
one 3-minute battle followed and "rotation: its 45 minutes are used" ended the turn with 17 keys of Banner Lords (and Sylvan Watchers never touched).
Why the gear move is long: each piece is 35 to 45 s: open the slot, filter, then 12 to 20 one-second wheel scrolls through the picker's virtualized list (the piece is not a target until it is on screen; `NavigatingDriver.Scrolled`
goes down to the end, then back up). Not shortened blind (it is the shared gear driver; needs a capture review: scroll towards the piece's expected place by the list's sort).
Fixes: (a) `IActivity.KeysExpiring` (new, default false): Faction Wars reports it in the last 12 hours of the UTC day while a gear or fight step is open; the engine picks it before the plain order
(after the Chores window, below urgent areas, not past the three-in-a-row step-aside). (b) `TurnHold`: a blocked Faction Wars put-back follow-up (gear lent, keys not used) keeps the turn up to `TurnExtraMinutes` (15) while the area acts, so a gear move is not followed by one battle and a rotation.
Not changed: slice lengths, settings, spending rules.

**2. Cursed City on BlackLord65 (15 plans for 2 battles).** The 24 Nov events (before the round 15 build at 16:31 local) show the pattern: each level was planned with the strongest champions (100% win), the team screen then showed 5 to 40 of them locked ("195 in all" locked: used elsewhere this rotation or outside the level's criterion), and the level was searched again (150 to 560 s the first time).
Since the round 15 build (25 Nov 12:27 UTC bot): one search per level, 22 runs each, all 0% (the champions left, e.g. Sentinel, Slayer, Grinner, Umbral Enchantress, win nothing at over 30%), so the keys are idle for a real reason (the game's locks leave only weak champions), not a planning loop.
What was still wrong: the area that waits for a finished search sits behind every area that always has something to do, so the finished searches (seconds) were judged at 13:03 UTC (19 minutes after they started), and in the 14:47 bot not at all before the slice ended; the first search of a bot is also lost with the bot.
Fix: `BackgroundSearch.Completed`; `CursedCityActivity.Urgent` is true when a search has finished and the area waits for it (it reads the result next turn, whatever the order), and `Decide` does not take a turn while every search still runs.
Not changed: the 30% play gate (owner's rule), the saved lists (round 15). Needs a live look: a `sim` event within a minute or two of "team search running" and the keys played when a level passes 30%.

**3. Doom Tower silver keys on the referral accounts (10 to 15 idle).** Silver keys can only be spent on a beaten boss floor or an open secret room (`DoomTowerRules.Pick`; the map read keeps only bosses that are beaten and the top boss). The three referral accounts have no boss beaten: the tower's
auto-climb starts at floor 2, loses in under two minutes ("lost at floor 2", 23, 24, 25 Nov), and rests a day (`AutoClimbEnded`). The plain floor's team is the Teams card's choice, never simulated (only boss floors have a team search), so a better team for floors 2 to 9 is the fix that would
unlock the silver keys, but it needs the floor's stage data in the simulator and a live check of the auto-climb with the picked team: left open (not safe blind). Nothing was changed in code.

Tests: `BotRound25Tests` (order early and late in the day, TurnHold rule, `BackgroundSearch.Completed`). Full suite on a scratch build: 821 of 854 pass; the 33 failures are the usual environmental ones (CLI, window, reference screenshots) plus 2 timing flakes under load
(BotRound3Tests, BotRound5Tests; both pass alone) and CampaignActivityTests.A_three_star_sweep_stops_on_a_defeat_when_asked (one area, not touched by this round).

## Bot round 26 (2026-11-26, branch bot26): gear moves, finding a piece in the picker

**Measured** (all four accounts' `bot.log`, 136 equip steps, `OpenChampion` to `Equip`; steps over 5 minutes dropped). Median per piece: 163404481 24.5 s (60 pieces), 165001576 35.5 s (66, max 143 s), 165181897 32 s, 165078741 16 s.
Where a 20 s piece goes (165078741, 25 Nov 20:09, step 11): close the worn piece's popup 1.5 s, open the slot 2 s, filter 9 s (panel, 2 kind ticks of about 2 s each, reads of 0.6 s each), scroll 5 s (6, 2, 13 notches, a read of 0.6 s per turn),
select 1 s, Equip 2 s. The slow ones are the same with 7 blind turns of 6 notches (140 px each, a viewport is about 300 px) and a retrace after an end of the list. The fixed part (popup, slot, select, Equip) is already about 6 s, so under 8 s a piece needs the
filter and the search to cost 2 s together: that is only possible by computing the scroll from the game's own list.

**Changed (no live run: the game was not touched).**
1. Picker wheel (`PickerScroll`, `NavigatingDriver.Scrolled`): the notch is 23.3 px in every log, so it is the start value (kept across pieces, re-measured and kept only inside 10 to 60 px) and a seen piece is brought to the middle in one turn from the first sight (was: 15, 8, 4, 2 notches until measured).
A blind turn is 4/5 of the viewport (10 notches, was 6); blind turns wait 150 ms (was 300); at an end of the list one jump goes back over everything seen (net notches moved + one turn) instead of retracing a viewport at a time. Simulated: 24 turns to 13 for a piece above the start.
2. Filter (`PickerFilter`): no read after each Storage / Equipped tick and none for the log line (each tick is checked by its own click): about 1 to 2 s a piece when the filter is set.
3. Timing line per piece (`PieceTimer`): `step 11 timing: #1489 Chest 19.9 s: champion 0.1, slot 2.3, filter 9.0, find 5.2 (3 turns, 33 notches, 4 reads), select 1.1, equip 2.2`, logged after every Equip (also a failed one).
Every safety check is as before: the target is resolved afresh by artifact id in `Click`, the selection must show the planned id (VerifySelection), a lost tap is retried (`RepeatKinds`), the equip is confirmed from memory.
Expected: about 3 to 5 s less a piece (about 15 s, not 8 s). Read the timing lines on the next gear move and compare.

**Left open (needs the live game, so not done blind).** Compute the scroll from the game's data: `InventoryViewContext` (`_currentSort`, `_mixSets`, `_filters`, `_currentFilter`) holds the item order; groups are `ArtifactsSetGroupContext` (`ContextList<...> InventoryItems`, `Fold`, `FoldedAll`).
Read the ordered item list of the shown tab (offsets from the dump with `scripts/gen-ui-offsets.ps1`, names in `config/ui-names.json`), take the piece's row, `distance = row * rowHeight - viewport` and turn once (`KnownNotches`); the same data gives the filter-free list and so no filter clicks.
Also open: a faster read for the picker (the walk of the whole champion screen costs 0.6 s per turn; reading only the InventoryWindow subtree would make each turn about 0.2 s).

Tests: `BotRound26Tests` (13: turn sizes, notch measure range, jump back, simulated searches, timing line).

## Bot round 27 (2026-11-26, branch bot27, with app27): the day list in the game's units, and a Live Arena opponent who left

**1. The banner's Today list (owner, 26 Nov: "nothing is crossed as being done ... Hydra, Chimera, Faction War ... on Super Raid 3 runs max, why 6 done ... '+20 more' ... if something is done it should not be in the chores").**
What the day record (`today-<date>.json`, BlackLord65 25 Nov) held: an aggregate "Faction Wars 6 done" beside the two crypts (3 Super Raid runs in Banner Lords and 3 in Sylvan Watchers: 18 to 12 keys each, "Super Raid x2" = one run that costs two battles' keys), "Hydra" and "Chimera" to do (-1 left) beside their "held" rows (cannot), the placeholder "Spending energy" and old energy rows, and to-do rows with 0 left (Tag Team, Clan Boss, the crypts).
Units checked per area: Faction Wars (per crypt, runs, and "left" was keys), Doom Tower (a Super Raid run on a silver stage costs two battles' keys; "left" was keys), Hydra, Chimera, Clan Boss, Cursed City, Classic and Tag Arena (one battle one key or token: right), Live Arena (open-ended), Energy (runs: right).
Changes: `FactionWarsActivity.CryptItem` / `RunsLeft`: one item per crypt, `Done` = runs of that crypt today (`faction-wars:<faction>:runs`), `Left` = keys / (price x Super Raid multiplier) after the Clan vs Clan hold, label "(Super Raid)"; finished is Done (or Cannot with no run). `DoomTowerActivity.RunsLeft`: the next floor's key kind and price decide.
`DayItemKit.Fights`: nothing left to spend is Done (with a count) or Cannot, not a to-do. `DayItemKit.Retire` (engine `RefreshDay`): an area's placeholder is dropped once it reports rows of its own, and a to-do row of an old plan the new plan lacks; a held area's own to-do item is replaced by the held one (Hydra waiting for the Clash is one line).
The banner (app27 `BannerToday`) crosses out finished items, lists them after the to-do items, pages a long list (12 a page, 6 s) instead of "+N more", and hides old placeholders. Not changed: settings, spending rules.

**2. Live Arena, the opponent left (BlackLord65, 26 Nov 06:33 to 06:36).** The draft sat on "Ban Champions" after our confirm for 165 s, then the result dialog opened with no result type: the bot logged "Unknown. 370 s" (also 21 Nov x3, 25 Nov 19:35: 5 of 24 recent matches; each about 370 s because the loop stopped at 6 minutes).
From the 11.95 dump: `BattleFinishCause` has `UserConnectionTimeout` (5) and `IsLeftTheBattle`; `LiveArenaBattleWrapper.BattleResult`; the result dialog's `_battleResultType` (1 Victory, 2 Defeat, 3 Draw) is only set for a fought battle, and the game has no message for it (only the match-making disconnect strings). The 165 s is the server's turn timer: shortening it would need `LiveArenaBattleCancelCmd`, a forfeit, not done.
Fix: `LiveArenaResult.Resolve`: a match that ends with no fight after the opponent's turn (seen after our last confirm) is a Victory, with the note "the opponent left before the fight ... counted as a win" in the event and the log; an unreadable result with a fight, or on our own turn, stays Unknown. The match limit is 10 minutes (was 6). The result screen is left at once as before (the 165 s are the game's wait, not the bot's).
Needs a live look: the next opponent who leaves (a `battle` event "Victory. NNN s; the opponent left ...", and the Wins counter).

Tests: `BotRound27Tests` (12: Faction Wars per crypt, runs, retire, finished arena, Live Arena results). Banner tests: raid-extractor `BannerTodayTests` (paging, finished items, placeholders).

## Bot round 28 (2026-11-26, branch bot28, with app28): the day record in the owner's five groups

**Owner's spec (26 Nov):** Endless (Classic Arena and Clan Boss keys by time, rewards), Limited (Faction Wars, Iron Twins, Live Arena 5 + 5, ... done when the allowance is used, unable with a reason), Missions, Quests (Daily, Weekly, Monthly), each done / not done / unable; later a fifth group: the bot's own once-a-day jobs ("gear clean-up ... should have their own level of visibility").

**Record (`DayItem.Kind`, `Status`, `NextUtc`; `DayRecord.Board`, `TabRewards`, `Jobs`, `Level`).** `DayKinds.Stamp` (engine `RefreshDay`, before each item goes in): Endless = Classic Arena, Tag Team Arena, Clan Boss, Energy places (status: "3 tokens to spend" with the next token time, "keeping up", "unable: <held reason or no opponent under the power limit>");
Limited = Faction Wars (per crypt), Live Arena, Doom Tower, Cursed City, Hydra, Chimera, Iron Twins (an Energy row `energy:iron*`); Daily chores = `chores:*`, `free-rewards:*`, inbox refills, the account read (`account:read`).
An area switched off in the settings gets `<area>:off` (unable: "switched off in settings"); a held area shows its reason, with the account level when the game's lock text has no level (`DayKinds.LockedWords`, `GameResources.Level` from the account read). Clan Boss is Endless (the owner's list), not Limited.
Live Arena: counts from the account's `LiveArenaToken`: Left = tokens, done at 10 used (5 a day + 5 after the first 5), else "no token (5 a day, 5 more after the first 5)".
Daily chores: `ChoresActivity.Report` keeps what each job did and when (`DayRecord.Jobs`); items: pass, free, inbox, pit, market shards, gear upgrades, clan check-in, gear clean-up ("sold 4 piece(s)", or "not done yet" with the next time), playtime gifts, account read.
Missions and quests: `DayQuests.Items` (every quest of the last board read: done, to do, or cannot with the planner's reason), tab "Mission" = the missions; Advanced added to the tab counts; `QuestPass.TabRewards` = each tab's chest from the game's tab context (claimed / ready / not ready; a ready one the pass claims is written as claimed).
**Allowances.** Faction Wars 12 keys per open crypt a day (+6 for the Tag Team quest), Live Arena 5 + 5 are in the words (`DayKinds.Allowance`); the numeric values of the other areas live in the game's static data (binary, not read here), so the bot uses the account's live key counts, which are exact, and the lock/hold text for "unable". Account level unlocks are not tabulated for the same reason (the game's own lock text is shown with the level). Open: tabulate them from the static data.
Tests: `BotRound28Tests` (kinds, endless status, off area, Live Arena tokens, lock words, quest board, chores, JSON). Full suite: only the usual CLI/real-step environmental failures.

## Bot round 29 (2026-11-26, branch bot29): what runs beside a background battle, the gem Mine, the Market's refresh

**1. Background battles (owner, 26 Nov: "the whole purpose of background battle ... research what can be done while a background battle is being done"; he played Arena on BlackLord65 during the Doom Tower auto-climb, 07:30 to 07:45).**
What the engine did: every battle area was held while a background battle ran, and `ctx.Hold` wrote a `hold` event on each turn start (about every 5 s: `doom-tower|...|a background battle is running` in BlackLord's events-20261126.jsonl).
What the game does (11.95 client, Ghidra output under `dump-11.95/ghidra-c-all`, static data `static-data-decoded/json/GameplayData.json`): a battle's Start goes through `CurrentBackgroundBattle.TryShow`, which opens "a background battle is running" and stops the start while a background battle exists and its result is not seen (running or finished and uncollected). Two forms:
- `TryShow(RegionTypeId)` (the generic team screen, so Classic Arena, Tag Team Arena, Cursed City, Foggy Forest, Clan Boss; and the Live Arena start validator): lets the battle through when its region is not the background battle's own and is in the server's `AutoBattleSettings.ParallelBattlesEnabledRegionIds`. The list (static data, builds 11.90 and 11.95): Arena, Arena3x3, LiveArena, CooperationEventWorldBoss, CursedCityDistrict1-4 and MainBoss, the four Foggy Forest zones. `ParallelBattlesEnabledCount` is 2. AllianceBoss (Clan Boss) is not in it.
- `TryShow(false)` (the Doom Tower, Faction Wars and PvE team screens: campaign, dungeons, Champion Journey; the tower map's own item): always stops. Hydra and Chimera override `StartBattleClick` with no client check, but the server refuses a region outside the list (`Battle_ParallelInvalidRegion` 6045), so they are treated as stopped.
- The champions of the background battle's team are locked for every other battle (`HeroLocked`/`HeroesLocked`, and `HeroLockerUtils.TryShow(true)` for their gear): the team screens already treat locked champions (`LockedHeroException`).
- Not checked at all: rewards, Shop, Market, inbox, quests, free items, gem Mine, champion screens of free champions. Chores and Free rewards always ran.
Change: `BackgroundRules` (Core): `ParallelAreas` = classic-arena, tag-arena, live-arena, cursed-city run beside the battle; every other battle area (doom-tower, faction-wars, energy, clan-boss, hydra, chimera) is held, with the game's reason. `PlayContext.Hold(..., record: false)` renews the hold every look without an event; one `hold` event per background battle (`BackgroundRules.Key`: kind, first stage, state); the holds are lifted the moment no battle runs (a climb that ended, a collected run). `ChainBreak` re-reads the background state once a battle was running and ends a chain of runs when it is over, so a climb's end is collected within one battle (was: at the next turn start, behind the arena's chain). Hold span 1 minute (was 3, so a held area started up to 3 minutes late).
Not done (needs the live game): the Live Arena and Cursed City flows with a battle running beside them have not been watched; if a screen shows "a background battle is running" for a region the list should allow, the 15-minute `MessageBoxTable` rule still holds that area. Tests: `BotRound29Tests`.

**2. Gem Mine (owner: "the bot never really collects it").** Before: `CollectFreeAsync` tapped a fixed spot (`village-gems`, 8% x 52% of the window) and never checked. Now: `GemMineBuildingContext` (11.95: `_locked`, `_isFull`, `_collectAvailable`, `_minedGems`, `_maxMinedGems`, in `config/ui-names.json`/`ui-offsets.json`) is read in the village scan (`PlayScan.GemMine`, `GemMineState.Waiting`), the building's own button is the target `village-gems` (the old spot is only the fallback `village-gems-spot` when the context was not read), and `LivePlayGame.CollectGemMineAsync` taps it and waits up to 4 s for the account's `Gem` count to rise (`GemMineOutcome`: "collected 1,200 gems from the Mine (...; 100 to 1,300)" or "tapped but the count did not rise"); a window the tap opened is closed.
Job: `ChoresActivity` job `gems` (own job, before the free-shop job; the free job no longer taps): brought by the `GemMine` red dot (`RedDots`: now `gems`, was `free`) and looked at every 3 hours otherwise (a look taps nothing when the game says nothing waits). Event `chores/gems` only when it collected; the day record `chores:gems` ("Gem Mine": Daily chores, status = last result and when) and the banner counter "Mine gems". Live check needed: that the village scene is among the views read when VillageHUD is on top (the red-dot read already shows `Village` buildings, so it should be), and the bubble's own button (else the spot fallback runs and the gem count still decides).

**3. Market.** Game side (11.95 `MarketContext.TimeToRefresh`): next refresh = `UserMagicShopData.LastRefreshTime` + static `MagicShopSettings.RefreshSec` 3600 (+ `OffsetRefreshSec` 5). Read from memory with three manual offsets (`UserWrapper.MagicShop` 0x58, `MagicShopWrapperReadOnly.MagicShopData` 0x20, `UserMagicShopData.LastRefreshTime` 0x28: `MarketRefreshReader`, CLI `RaidActions market-refresh`). `ChoresActivity.SyncMarket` follows that time (a read every 2 minutes at most) instead of `MarketEveryMinutes`; after a visit the next check is the game's new time; an account whose time cannot be read keeps the fixed interval. The Market red dot still brings the job at once.
**Measured (events-2026112x.jsonl of the four accounts, 20 to 26 Nov; one `chores/market` event per visit):** the Market job is on only for BlackLord65 (marketShards true, every 15 min); the other three have it off in settings (referral accounts: shards are not bought), their 1 or 2 visits a day are the Market quest. BlackLord65: visits in 6 distinct hours of 24 on 24 Nov (7 visits), 10 hours on 25 Nov (17 visits), 4 hours so far on 26 Nov; shards bought 6, 10 and 4: about one Mystery shard per fresh hourly set. The account is played in 11 to 12 hours a day and visited in 10 of them, so about 12 refreshes a day (about 12 shards) fall in other accounts' turns, plus 2 inside its own. If sets do not pile up (the client asks the server for a new set only when the Market is opened after last+3600 s; not verifiable offline), the loss is one set per unvisited hour. A visit costs about 11 s (05:58:17 to 05:58:28 on 26 Nov) plus the account switch; whether a short hourly visit to BlackLord65 during the others' turns is worth the switch is the owner's call. The other accounts would give about the same per hour if the Market were switched on for them.

Tests: `BotRound29Tests` (areas, event count, release at the climb's end), `BotRound29ChoresTests` (Mine state, own job, red dot, no event on an empty look, Market follows the game's time, fixed interval fallback, DateTime decode); `BackgroundBattleTests` (the arena fights beside a dungeon run), `RedDotsTests` (GemMine is `gems`).

## Bot round 30 (2026-11-26, branch bot30, with app30): the energy order in the owner's rule, the plan of the day, banner wording

**1. Energy plan (owner, 26 Nov: "a page showing where energy goes. If the mission is about Force Keep and Force Keep is open today, that should come to the top ... Something with keys is also important, e.g. Iron Twins ... then the bot should show the order in which energy will be consumed. If something is being done it moves to the end of the list and is crossed. It is refreshed daily with the game").**
Order (`EnergyPlanOrder`, `EnergyGroup`; the planner takes it as `EnergyPlanner.Plan(settings, world, order)`, a stable sort so the owner's own order stands inside a group; raid-extractor Core change, lock accepted):
(a) Quest: rows that serve an open mission or daily / weekly / monthly / advanced quest (`quest-*` rows from `QuestRows`), and only when the place is open today (the game's open days `DungeonOpenDays`, the closed set seen today, and now also the learnt schedule for the Keeps, `ScheduleClosed`; was only the first two);
(b) Keys: rows that spend their own keys (Iron Twins, the "whichever is open today" row); (c) List: the owner's other rows in his order (Keep rows still after the others by `KeepRowsLast`); then Food (the food farm always after the rest), then Surplus (round 24's farm).
Change from before: key rows used to come before everything, quest rows included; a quest row now goes first, key rows second. (Campaign "win N battles" quests are still met by the owner's Campaign rows where they stand: promoting an unlimited climb above the dungeons would starve them; not done.)
Plan file: `autoplay\energy-today.json` (`EnergyToday`, `EnergyTodayRow`: Core), written by `EnergyActivity.Publish` whenever the content changes (each decision, at a run's start with the row "in progress", after a run with the energy it took), through `IAutoplayHost.SaveEnergyToday`; date = the game's UTC day, so it starts empty at the reset (`NewDay`; a restarted bot restores runs and energy from the day's battle events, `RestoreSpent`). Pure builder `EnergyTodayBuilder`: live rows (in progress / next / waiting for the resource / later) in the order of spending, then skipped rows with the reason (closed today, nothing beaten, a quest row set aside: lost twice, mission not moving, held, closed), then done rows (runs and energy; a quest row that played and left the plan stays as done).
Not written in a dry run or from a food step's partial list. App: page "Energy today" (Auto Play, `AutoPlayEnergyTodayPage`, `EnergyTodayText`), read every 3 s, the row in progress marked NOW, rows numbered, done rows crossed at the bottom, skipped ones with the reason, a reason line under each (tooltip too).

**2. Banner (app30 `BannerToday`).** A Limited item whose keys are used up shows done: Faction Wars `CryptItem` is Done when the crypt has no key (the keys come back at the reset; was "unable: no key left" when this bot had not counted a run), and the banner treats an old "Cannot" with "no key left" or runs as done ("[x] Faction Wars: Banner Lords: all used today"); the headline's unable count follows. Live Arena with tokens left reads "6 of 10 done, 4 left" (done of done + left; was "4 left, 6 done"). Doom Tower "(3x)" is now "(3 battles)" with the hover: a battle is one floor climbed (also by the auto-climb) or one Super Raid run, and costs the floor's keys (two for a Super Raid on a silver floor).

Tests: `BotRound30Tests` (groups, planner order, reasons, builder, file, engine run: 11), raid-extractor `EnergyTodayTests` (page lines, headline, day check, the three banner fixes). Full suite on a scratch build: 932 of 944 pass; the 12 failures are the usual environmental ones (CLI, RealStep) and 3 BotRound3 timing flakes under load.
Needs a live look: `energy-today.json` appearing in an account's autoplay folder with a quest row first and Iron Twins second; the page following a run; the next-day reset.

## Bot round 31 (2026-11-26, branch bot31, with app31): "Use the PC" mode, banner tabs

**1. Use the PC.** The 26 Nov probe (raid-extractor plan/background-play.md): the game ignores posted clicks unless its window has focus; a focus flick works (321 ms). `BackgroundInput` Click, Drag and Wheel are now that flick: wait for the person's idle input (about 1 s, own flicks discounted), Alt tap, SetForegroundWindow(game), cursor to the point, posted messages, cursor back, SetForegroundWindow(previous). The game not taking the focus sends nothing (a reason is returned). Escape is a posted key, no focus, no wait. New `IBackgroundNative` members: Foreground, TakeFocus, GiveFocus.
Mode switch: `AutoplaySettings.UseThePc` (Core change, lock accepted), read live: `LiveAutoplayHost.LoadSettings` sets `BackgroundMode.Live` and, in this mode, YieldToPersonMinutes 0 (no yielding). Normal mode is unchanged (no flag, no setting: the old foreground input). The CLI flag and env var still force it on.
Not verified live (no game contact this round): the flick in a full turn, SessionGuard and restarts in this mode, typing feel, Alt tap side effects in other applications.

**2. Banner (app31).** Tabs Today / Energy / Quests / Chores replace the auto-paging; the tab and its page stay until changed (Prev / Next, wheel); the Energy tab shows round 30's order (page kept in the menu); mode button on the tab row writes every account's settings.json.

Tests: `BackgroundInputTests` (focus flick order, focus returned, no flick when busy or when the focus is refused, drag and wheel one flick each, Esc without focus, live setting) and `UseThePcSettingTests` (host reads the setting, yield 0); raid-extractor `BannerTabsTests` (tabs, rows, manual paging, mode words, settings write) and `BannerTodayTests` (paging made manual).

## Bot round 32 (2026-11-26, branch bot32, with app32): the step plan, stuck battles, "Next account", expiring token items, banner height

**1. Step plan (owner, 26 Nov: "with correct priority, even with 30 minutes within 24 hours, it should be able to handle everything ... like a dynamic graph which is constantly changing, one step to the next"; "a quest that uses energy comes first").**
Before: a chain of overrides (plan-first, full, fair turn, Chores window, expiring, urgent, red dots), with the settings order as the base. Now `StepPlan.Build` (Core), rebuilt before every step from the areas that want to act:
(a) Quest tier: the area advances an open quest or mission (`StepPlan.QuestKinds` per area from `QuestNeedKind`, `ctx.QuestLeft`) or an open follow-up / quest task is due (task book); the energy area first inside the tier;
(b) Producer: an area that grants keys or energy another step spends moves in front of that consumer whatever the tiers (Tag Team while the Tag Team quest is open before Faction Wars; free rewards before energy and Faction Wars);
(c) Expiring: `IActivity.KeysExpiring` (round 25: keys lost for good at the reset go before a capped resource, which only stops regenerating, and round 25's test says so; the owner listed them in the other order, say if he wants it swapped); (d) Full: `IActivity.Full`; (e) Value: the page's order.
Kept: Chores window, red-dot Chores, urgent areas (after the plan, as before), the owner's hard rules inside the areas (power limit, spending rules, food farm last in the energy rows, Doom Tower silver only after gold). The step-aside after 3 turns in a row and the fair turn only apply to the Full / Expiring / Value tiers; a quest step may go 6 turns in a row. Chains inside an area (Faction Wars crypt with Super Raid, Doom Tower Replay from the result screen, arena runs) are unchanged and a quest step does not break another area's chain (only urgent / full areas, red dots and the rotation do).
Log: one event per changed choice, kind `order`: "next: Faction Wars because it advances an open quest (FactionWars, 2 left)". `AutoplayStatus.NextTasks` is now the plan's next steps with reasons (banner Today tab shows three).
Not done: new chaining in the game (live work); promoting an unlimited Campaign climb above the dungeons stays off.

**2. Stuck battles.** Logs: seven "The battle did not end in 20 minutes" errors on 19 to 23 Nov (energy 6, Faction Wars 1, Cursed City 1), none after the 15-minute rule of 24 Nov. The HUD has no enemy HP in the reader, so "no progress" = the run's battle count unchanged. `BattleStall`: 8 minutes at speed x2, 12 when x2 is not set (was a fixed 15); ended through battle-pause, battle-giveup, battle-giveup-yes; `IGearDropGame/IPlayGame.TakeStall` then holds the stage until the reset (Energy row `PushKey`, Doom Tower stage); anything unhandled is logged as a `stall` event. Arena rounds keep their own 2-minute skip. Boss fights (Clan Boss, Hydra, Chimera) and an unread count are never ended.

**3. "Next account" slow.** Found: the request was read only at the top of the engine loop and in the chain break; every wait that loops inside itself (the session break of about 8 minutes, "no input reaches the game", the error back-off, holds until a time, 5-second ticks that did not poll) ignored it for the whole wait, and a turn in the middle of an action finishes it. `Idle` now polls `NextAsked()` (request and another account to play) every second and every break loop stops on it. During a battle the request is met at the next chain break (after the battle), as before. Not changed: a long team search inside a turn (no check inside it).

**4. Inbox token items about to expire.** `InboxLoss` (Game): an arena-token item with 120 minutes or less left is claimed through the game's MissingResourceOverlay (new target kind `inbox-accept-loss`, the overlay's confirming button found by node name OK / Apply / Confirm / Accept; the live node name is not dumped yet: if it is not found the bot logs a screen dump and leaves the entry as before). Earlier than that, and at exactly the cap, behaviour is unchanged. Log: "claimed ... with the loss: Token 9 before, 10 after (cap 10)". Needs a live look for the button's name.

**5. Banner (app32).** Height 600 (was 300), 12 list rows a column, the plan's next three steps on the Today tab.

Tests: `BotRound32Tests` (plan tiers, producers, expiring, follow-up, "Next account" ends a break within 15 s, choice logged, stall limits, inbox loss, button names); raid-extractor `BannerRound32Tests`, `BannerTodayTests`.

## Bot round 33 (2026-11-26, branch bot33, with app33): focus flick that waits, Replay in crypts, the boss after an auto-climb, banner layout

**1. Banner (app33).** Owner: "the buttons should always be at the bottom ... now you have more room for the text, organise stuff better". The window is a dock layout: the tab row (Today / Energy / Quests / Chores, Prev, Next, mode) and the action row (Pause, Stop, Resume now, Next account, Kill now) are docked at the bottom and never move; above them, in sections with small captions: status header (account, bot state), NOW (what it does, then its why on two lines), NEXT STEPS (the plan's three steps, numbered, with reasons; the one "Next" line stands in when the bot sends no plan), then the tab's headline and its list over all the height that is left (star rows, no wasted space). The text is composed by the pure `BannerCompose.Build` (the window only places it), tested for every tab with empty, short and long data, several pages, stopping and paused (`BannerRound33Tests`; the 26 Nov bug threw every tick).

**2. "Use the PC" focus.** Live 12:48 to 12:52 (165181897): "The game window did not take the focus: no click sent" threw a stop for the click (then "BlockingView: no back/close element" and overlay closes that did not take). Now `TakeFocus` tries in turn: Alt tap + SetForegroundWindow; AllowSetForegroundWindow(ASFW_ANY); AttachThreadInput to the foreground window's thread (and the game's) with LockSetForegroundWindow(unlock) and BringWindowToTop; a topmost flip. `BackgroundInput.AcquireFocus` retries after a pause and the person's idle wait (`WaitStill`) for up to 120 s (`FocusWaitMs`), re-reading the person's window each try; only after that is the click left to the normal way (FallbackSignal), never an error that stops the turn. Settle times (the game reads input once a frame): 90 ms after the focus, 60 ms after the cursor move (was 60/30), 200 ms after the release before the focus goes back (was 80), so the release is read while the game has the focus. Not verified live (no game contact).

**3. Same-place chains.** Measured from the 25 to 26 Nov bot.log (165001576, Banner Lords stage 6 Super Raid): a crypt battle took 87 to 98 s; between two runs the trip (result Lobby, village, Battle, Faction Wars, crypt, stage, team check, Super Raid box, Start) took 25 to 40 s (11 s of it a futile search for a locked champion), i.e. about 25 percent of each run; events show crypt battles of 117 to 189 s each including that trip. Dungeons already Replay (round before) and Doom Tower bosses Replay (round 20): their gaps in the events are 2 to 20 s.
- Faction Wars: a won crypt battle leaves its result screen open (`FinishCryptBattle`, text mark `, result open`); the next run of the same crypt, stage and Super Raid setting is `ReplayCryptAsync` (result-replay target, now also looked for on `BattleFinishFractionWarsDialog`; the crypt keeps its team and Super Raid). A missing Replay button, a refill offer or a changed stage takes the long way (screen dumped). The chain's end (also an error or a stop) closes the result and then does the gear check that waited (`LeaveCryptResultAsync`). Replay applies while the stage repeats (farm of the highest stage, or a repeated stage after keys allow); a move to the next stage is still the long way (no Next button is known for crypts).
- Doom Tower: Replay for boss farms was already there. New: when the game's auto-climb ended without a loss, the area is `Full`/`Urgent` at once (`_bossNow`) so the boss floor it stopped at is fought next turn start, not at the next rotation.
Live check needed: the result button's name on the crypt result (`result-replay` is matched by name Replay/Repeat/Restart/Again; if none, the log has "no Replay on the crypt result" and a screen dump).

Tests: `BackgroundInputTests` (retry after idle, fallback after the wait, focus kept until the release is read), `BotRound33Tests` (crypt replays and the closing, long way without an open result, auto-climb end makes the area full), raid-extractor `BannerRound33Tests`.

## Bot round 34 (2026-11-26, branch bot34): a screen graph and a navigator instead of the village

Owner, 26 Nov: "You have access to the game UI, then you should be able to handle the navigation a lot better. There are better ways to go from one place to another instead of always going back to the village; that takes time."

**1. Measured (logs of all four accounts, 47 sessions with an overlay date of 25 or 26 Nov, 25.4 h of bot time; `travel:` lines, the screens closed before them, the next click after them).**
807 trips, 4,083 s of closing (3.2 s a screen): about 3,860 s per 24 h, 16 % of the bot's time. By kind (the "from" area is the last turn line before the trip, so it is approximate):

| Kind | Trips | Closing s | Trip s (closing + the taps to the next card) |
| --- | --- | --- | --- |
| to a village screen (quests, missions, inbox, Champions, Tavern, Market, gifts, passes) | 382 | 1,852 | 1,180 plus the opens |
| a battle screen to another battle area, through the village | 181 | 1,004 | 1,474 |
| village screens to a battle area (Battle, card) | 98 | 531 | 974 |
| straight back to the Battle menu (round 2's way) | 48 | 180 | 146 |
| other, no click read after | 98 | 516 | - |

Largest pairs (trip s): chores to Battle to Arena 395 (40), Classic Arena to Arena 211 (20), energy to Dungeons 120 (14), energy to Clan Boss 107 (7), Classic Arena to Clan Boss 102 (11), Classic Arena to Dungeons 92 (15), Tag Arena to Arena 73 (16), energy to Arena 82 (12), Faction Wars to Faction Wars 51 (17). Village-to-village trips (Quests to Missions 33 trips, Tavern, Market, Upgrade, 3 to 4 s each) start at the village by design and are not touched.
Why the battle-to-battle trips went to the village: 104 of the 181 had the Battle menu open under the screens (stack seen in the "step 0: clicked ..." lines: Arena dialog, Arena HUD, Battle menu, then an offer) and still closed it and opened it again. Causes found in the code: Tag Team Arena's and Live Arena's go-to loops called HomeAsync("to the village") for any screen that was not theirs (21 + 5 trips and the Classic-to-Tag ones); the engine's go-home after a locked or held area (37 "go home" trips, 12.5 s each with the next click); and the Classic Arena closing its way down to the Battle menu and opening Arena again when the arena map was one close away. 52 of the 104 went on to the Arena card.

**2. The graph** (`RaidActions.Game.Navigation.ScreenGraph`, pure, tested): a tree of "opens from" links with the target kind of each tap. Village: Battle menu (village-battle), Inbox, Quests, Missions, playtime gifts, Champions, Tavern, Portal, Market, clan. Battle menu: Campaign (mode-campaign), Dungeons (mode-dungeon), arena map (mode-arena) with Classic (arena-classic) and Tag (arena-tag), Live Arena (live-open), Faction Wars, Cursed City, Doom Tower, Clan Boss. Every screen's back (its close button, the driver's back kinds) goes to its parent, so the Battle menu is reachable from any mode screen by its back. The view names are the ones the areas already use (HUD or map as the top view of a mode, dialog over it). Result screens: Lobby of a dungeon, crypt and Doom Tower result lands on the village (seen in the logs), an arena result's button on its arena, the Campaign result's WorldMap on the map; Replay and Next stage start the next battle (the areas' chains). Not in the graph: quest and mission "Go" buttons (not looked at in the decompiled UI this round; the missions' Go would jump to a mode screen and would be one more edge), events, a dungeon's stage lists (the areas' own loops handle those).

**3. The navigator** (`LivePlayGame.Towards`): given the open screens and the target the area's loop needs open (Battle menu for a mode card, arena map for the arenas), it plans "close down to the deepest screen of the target's chain that is open, then open the rest" (`ScreenGraph.Plan`, fewest taps) and closes with the existing `GoHome` (new `stopViews`: any of the target's views on top ends the way back; each close is still one back or close tap, read and checked as before). It goes to the village only when nothing of the chain is open, a result screen is up (the old way), the target is a village screen, or the way fails: a close that cannot be done or no screen closed raises the old way (`travel: the path to X from Y did not work (...): going to the village`). Wired: `TowardsBattleMenu` (Campaign, dungeons, Clan Boss, Cursed City, Doom Tower, Faction Wars) now plans through the graph; Classic Arena goes to the arena map, Tag Team Arena and Live Arena no longer call the village; if the arena map does not show the next arena's item after the shortcut the long way is taken (`_viaMapShortcut`). `IPlayGame.LeaveAfterHoldAsync`: the engine's cleanup after a locked or held area (not after an error) stops at the Battle menu when it is open instead of going to the village (every area finds its own way from there; village areas close one more screen). `GoHomeAsync` stays for errors, pauses, the start and the background battle.

**4. Logging.** Each trip: `travel: from Tag Team Arena to the arena map by back to the arena map (1 taps, 3.3 s)` (taps = closes plus the planned opens; seconds = the closing). Once per turn (with the click-timing event): `travel summary: N trip(s), X taps, T s; the old way (through the village) Y taps, about S s; saved about D s` (the old way priced at 3.2 s a close, the audit's figure). The old per-trip line `travel: <what>: N screen(s) closed in T s` is still written by the village-side routines.

**Expected saving.** 104 trips x about 6.3 s (the extra close of the Battle menu, the Battle tap and the menu opening, measured as the trip's time minus the direct trip's) plus 2.2 s on about 36 trips that next open the Arena card: about 730 s in the 25.4 h, **about 11 min per 24 h** (3 percent of the bot's time). Not saved by design: the 382 trips to village screens (1,852 s), the village-to-battle trips (a Battle tap is needed), and the 77 battle trips whose stack held no Battle menu (result screens and popups that closed it).
Needs a live look: the first Tag-to-Classic trip (that ArenaHUD on top shows the map's Classic item, else the log line "does not show Classic Arena's item" and the long way), `travel summary` lines, and the Battle menu stop after a locked area.

Tests: `BotRound34Tests` (shortest paths from the Tag dialog, mode screens, the Battle menu, village screens, a result screen, an unknown stack, always-open views, the tree, the summary line, the default hold cleanup).

## Bot round 36 (2026-11-26, branch bot36): Doom Tower plain floors by forecast, quest Go jumps, the wheel line

**1. Doom Tower plain floors.** Live 13:38-13:43 (165001576): the game's auto-climb started with the team the floor screen showed and "lost at floor 2", every day on the referral accounts. Now `ClimbDoomTowerAsync` treats a plain open floor like a boss floor: the team is searched and forecast in the background (`SimulatePlainFloors`, `_dtSearch` as for bosses: the climb rests 3 minutes while it runs), the team is set (`PrepareTeam`, gear-up, content area dt-floors, then the Teams card path with the simulated team), and the auto-climb starts only when the engine forecasts the open floor over 50% (`DoomTowerRoles.Gate`). Else the climb is held until the reset with the reason ("floor 2: best team A, B wins 31% in simulation (needs over 50%: auto-climb not started); next floors 3 10%"). The engine does forecast plain floors (`Forecast.Supported`: area DoomTower; stage id = the tower rotation's raw/10000*10000 + difficulty*1000 + floor, as the boss path computes it); nothing needed porting. A floor whose stage id cannot be computed is not started (retry in 15 minutes). The floors after the open one (to the next boss, three at most) are forecast with the chosen team and only logged and shown in the hold reason; the gate is the open floor.
Owner's rule (26 Nov, "control, survivability, and at the end damage"; "control is a very important part"; "AOE, stun, AOE fear"): `DoomTowerRoles` (Core) takes each champion's roles from the skill data (`RoleCatalogue`: effects, targets, cooldowns). Control weight per skill: AoE (all enemies) stun / fear / freeze / sleep / provoke 3, single-target crowd control 1, turn meter down or Block Active Skills 1 (AoE 1.5); times how often it comes up (cooldown 3 or less x1.5, up to 5 x1, longer x0.6); chance or conditional effects half. Sustain: heal, revive, shield, protect, block damage, cleanse, DEF. Damage last. Candidates: role seeds (two controllers where the account has them, one otherwise, a sustain champion, the strongest to fill) forecast with their own gear plan, plus the team search over a role pool (best controllers first, then sustain, then the strongest). Pick: highest forecast; forecasts within 3 points tie and the order is at least two control champions, control score, sustain, less pure damage. Log: each champion's roles and each controller's control skills with cooldowns, and "team roles: N control champion(s) (score), N sustain, N damage only".
A held climb (forecast too low) rests to the reset (`DoomTowerRoles.NotWinText`); the refused-team and "stage id not known" cases keep their 15-minute rest. Needs a live look: a plain-floor search on a referral account (duration; the search shares the 60 s budget of the boss floor, now 45 s here plus up to 6 seed forecasts at 30 runs), the roles log, and the first auto-climb that starts after a forecast over 50%.

**2. Quest "Go" jumps.** From the decompiled UI: a quest row's Go runs the row's `QuestTransition` (`Client.ViewModel.Contextes.Quests.Transitions`); the bot already reads that class name as the quest's Type. `ScreenGraph.GoTransitions` maps the transitions that land on a graph screen (Campaign map and region, Dungeon map and region, arena map, Classic and Tag arena, Live Arena, Faction Wars map and region, Cursed City, Doom Tower map, Clan Boss, Battle menu, Market, playtime gifts, Champions). New target kind `quest-go` (node `GoButton_h` under the row, seen in the 1 Nov dump; note = the transition). `Towards(..., place)`: when the next area's place is that of a row's Go and the quests screen is on top, one tap on it (`TryQuestGo`; `ScreenGraph.GoFor` decides only when the path from the quests screen is longer than one tap); the area loops (Campaign, Clan Boss, Cursed City, Doom Tower, Faction Wars) already read their own screen first, so they carry on from the place the game opened. Log: "travel: from the quests to Doom Tower by the quest's Go (DoomTowerMapTransition; 1 tap, 3.1 s; the path was 3 taps)"; a Go that does not land logs and takes the normal path. Not covered: the missions (their tiles have no Go node in the dumps; a tile opens RecommendedQuestItemOverlay), dungeons and the arena areas (their loops do not pass a place yet), transitions that land outside the graph. Needs a live look: that a Go lands on the map the area expects (e.g. Doom Tower Go may open the tower map, then the area's loop reads dt-stage).

**3. Wheel in "Use the PC".** Confirmed from the code: every long-list scroll (gear picker `NavigatingDriver` scroll-picker, the arena board, the sell list, the vault, Cursed City, Faction Wars, Campaign) calls `MouseInput.Wheel`, which in this mode goes `TryBackground(Gesture.Wheel)` -> `BackgroundInput.Wheel` -> `WithFocus` with one real wheel event (`mouse_event`) per notch between the focus and its return (round 31). New line (at most one per 5 seconds, turns and notches summed): `autoplay: scrolled (use the PC): N turn(s), M notch(es) as real wheel events inside the focus flick`. Needs a live look: that the line appears with the gear picker and the arena list and the list really moves.

Tests: `BotRound36Tests` (control weights, pool and seeds hold two controllers and a sustain champion, ties, profile from role evidence, description, floors after, the gate, a refused climb held to the reset on a fake tower, Go decisions, the wheel line). Core lock rewritten for raid-extractor main (`core-sources.lock`).

## Bot round 37 (2026-11-26, branch bot37): live check of rounds 29 to 36

Full table in [live-check-2026-11-26.md](live-check-2026-11-26.md). Works: arenas beside a background battle, "scrolled (use the PC)", step plan reasons, stuck-battle end, Doom Tower floor 70 boss and 71 to 79 climb. Not exercised: Next account, Faction Wars Replay (stages advanced, so none applied), quest Go, inbox accept-with-loss.
Fixed: (1) the gem Mine context is on no node, so its bubble is found by the BuildingUI GemMine binding; (2) the navigator never saved a second (every trip by the village) because the Battle menu is not a visible view under an arena screen: a screen below the target now counts; (3) hands-off lines at -0 s in Use the PC mode (0 minutes now never yields). Tests: BotRound37Tests, PlayTargetsTests.

## Bot round 38 (2026-11-26, branch bot38): why the navigator saved 0 s, the Mine's state, the gear slot after an offer

**1. Navigation "saved about 0 s" (live 17:30 to 18:37).** Read from the logs of 165001576, 163404481 and 165181897 after 17:30: 13 `travel:` lines. Three kinds. (a) Battle area to battle area: "from Classic Arena to the Battle menu by back to the Battle menu (2 taps, 4.2 s)" worked, yet the summary said "the old way 2 taps, saved 0". Cause: `Towards` fed `ScreenGraph.Plan` only the Visible views. A Classic Arena shows ArenaDialog alone (the 26 Nov 10:44 dump lists no other view); ArenaMap/ArenaHUD and the Battle menu under it are Active but hidden. So the plan counted 1 close and a village way of 2, while the walk really closed ArenaDialog, ArenaHUD and the map (3) and the village way would have been 5 or more (the Battle menu closed too, then a Battle tap). The trip was direct and the saving real (about 5 to 6 s), only the estimate read 0. Now the stack is every Active view. (b) Dungeon to dungeon and Campaign to dungeon, "from TripleOfferOverlay / RetentionGiveOfferOverlay / AggressiveOfferOverlay to the Battle menu by the village": the dungeon result's only way out in the bot was `LobbyButton`, which lands on the village, where a daily offer pops up (7 of the 13 trips; the offer then has to be closed, 6 s). The result has a `WorldMapButton`; the 11.95 dump says `BattleFinishDungeonDialogContext.WorldMapViewKey` returns `DungeonsMap`. New target kind `result-map` (the one WorldMapButton on `BattleFinishDungeonDialog`) and `TryResultToMap` in `OpenDungeon`: when a dungeon result is on top and the next stop is a dungeon, one tap lands on the Dungeons map, where `OpenDungeon` reads the tiles (Lobby is the fallback if the button is missing or the map does not open; `_openDungeon` reset). Saves the village, the offer, Battle and the Dungeons card (about 3 taps, 7 s, per dungeon-to-dungeon trip). (c) "from the champions ... by the village": a village screen, by design.
Needs a live look: `travel: from the dungeon result to the Dungeons map by its map button` and the next tile click without a village; a "summary ... saved about N s" above 0 for arena trips. Not covered: Doom Tower, crypt and Campaign results (their WorldMap keys differ: Campaign's WorldMap is already `ScreenGraph` result exit; not wired).

**2. Gem Mine state.** `GemMineBuildingContext` hangs on no node, but the village root (`VillageView`) carries `VillageContext`, whose `_gemMine` (0x78 in the 11.95 dump) is that context. `PlayTargets` now reads it from there (`ReadGemMine`; `VillageContext._gemMine` added to ui-names.json and regenerated ui-offsets.json, 13 lines), the bubble still by the BuildingUI 'GemMine' binding. Scheduling: after a look with nothing to collect, the next look is `GemMineState.NextLook`: 20 minutes when full or the collect flag is up, else the longest (3 h) scaled by how much room is left (min 20 min); a read failure keeps 3 h. The red dot still brings the job at once.

**3. "gear-slot Weapon: not fully visible" (18:20, 163404481, chores gear step).** Screenshots of the step (`output/autoplay/20261126-181757/02,03,09-step0-*.png`): the window is 896x504 (no fit problem, nothing scrolled); the Weapon slot is selected but its picker never opens, then the gear panel slides off to the right while an offers overlay (DoubleOffersOverlay, closed by the go-home at 18:20:29) opens over the champion screen. So the slot was outside its viewport because the panel was sliding, the cause an offer popup. The old retry sent one more click and let that error stop the step (the chores job then waits an hour). `OpenPicker` now retries up to three times: an overlay over the champion screen is closed by the usual way home and the champion screen opened again (gear tab on); otherwise it waits up to 8 s for the slot to be whole and clicks again.

Tests: `BotRound38Tests` (arena stack with hidden views, summary reports a saving, dungeon result exit, Mine look schedule), `PlayTargetsTests` (Mine read through VillageContext, the result-map target). The full suite run from the scratch output folder shows 34 failures that need the repo root or a CLI process (they fail the same outside the tree: VisionTests, CliTests, UnityUiTests, RealStepTests, BotRound3/5 timing); none in the navigation, targets or chores tests.

## Bot round 39 (2026-11-26, branch bot39): gear moves from the picker's own list order, filter once per champion, Faction Wars map after the reset

**1. Gear moves (live 26 Nov 20:48-21:01, 165001576, Demonspawn crypt team, 18 pieces, 3 champions).** The 18 `timing:` lines add to 366 s: **20.4 s a piece** (the 13 minutes also hold the gear upgrade and the put-back). Per piece: slot 3.6 s (popup close 1.5, slot click 2), filter 6.7-9.7 s on 15 of 18 (none set 0.9 s when the piece was already listed), find 0.6-14.6 s (up to 9 turns, 143 notches, 10 reads), select 1.4, equip 1.6. Batching by champion was already so: the plan runs a champion's six slots in a row ("champion 0.1 s" on 15 of 18; only the first piece of a champion pays the 6 s to open it).
- **List order from memory.** `UiStateReader.ReadPickerOrder` (optional read, `LiveGame.ReadPickerOrder`): HeroesInfoOverlayContext._inventoryContext (InventoryViewContext) `_tabsContext` 0x98 -> `Items` array (0x60, elements from 0x20) at `_tabIndex` (0x68) -> ArtifactTabContext `_groupsContext` 0x88 -> InventoryGroupsContext `_setGroups` 0x60 (ContextList, `_list` 0x78) -> each ArtifactsSetGroupContext: `Folded` 0x68, `InventoryItems` 0x78 (ContextList, `_list` 0x78), `_setKindId` 0x80 -> InventoryArtifactContext -> Avatar -> Artifact.Id. The 11.95 dump gives no offsets for generic classes (TabsContext, ContextList, InventorySetGroupContext), so those are counted from the base class's end (SimpleContext ends 0x50, Context 0x48, ContextList 0x78); every hop is checked by class name and any mismatch (or the accessory tab) returns null: the search then runs blind as in round 26. `_currentSort`, `_mixSets` and `_filters` need no read: the groups already hold the displayed order.
- **Layout** (`PickerLayout.GapToTarget`, pure): from the pieces on screen it takes the columns (most pieces in one row), the row pitch, and a set header height (measured from two seen pieces of different groups, else 50 px), and returns the signed pixels from the viewport's middle to the target. `Scrolled` turns once by that (`KnownNotches`), reads, and repeats up to 5 times; then the blind search takes over. A target in a folded group gets no estimate. Log: `scrolled ... by the list order (N px away)` and `picker list order read: N set group(s), M piece(s)`. Simulated on 196 pieces in 14 groups: a piece 12 groups down takes 1 to 3 turns, blind turns need 6 or more.
- **Filter once per champion** (`PickerFilterRule`): with 3 or more plan steps on the champion and a readable order, the filter ticks Storage, Equipped and every kind (the list then holds all six slots, the scroll is by order); each later piece reads the open panel (Storage, Equipped and all kinds read on) and clicks nothing. A tick that cannot be read, or Equipped off (the game turns it off when the panel closes), is no proof: the full filter runs. With the picker open and the order holding the piece, `OpenSlot` sends no slot click either (the list is virtualized, so an off-screen piece was no target before).
- **Expected** (no live run, as the rules say): later pieces of a champion: close popup 1.6 + find 0.6 to 2.5 + select 1.4 + equip 1.6 = about 5 to 7 s; the first piece of a champion about 15 s (filter with all kinds, once). Over the 18 pieces: about 3 x 15 + 15 x 6 = 135 s against 366 s. Needs a live look: the three new log lines, that the order read is not null (else the log has no "list order read" line), and the first estimate turns landing within a viewport; a wrong header guess costs one extra turn.

**2. Faction Wars 21:05 "expected Demonspawn's stages open; the screen shows FractionWarsHUD".** Only one failure in all accounts' logs (about 60 crypt taps). Sequence on 165001576: battle at 21:03:09, defeat at 21:05:15 (the game's reset at 21:00 fell inside the battle), result closed, village, Battle, Faction Wars, `fw-crypt` tap at 21:05:24, still the map 8 s later. The taps before the reset (21:01:31, 21:02:50) worked; no screen dump was taken at the failure, so the cause (a map refreshing its crypts after the reset, or a lost tap while the game reloaded) is a hypothesis; the daily reset is the only difference. Handled three ways: `fw-crypt` is now an opening tap (`ClickGate.OpeningKinds`: the tap is sent once more after 1 s when the screen is unchanged); if that fails too `OpenCrypt` waits 2.5 s (map settles), logs a screen dump and starts the hop again once; a crypt missing from the map (rotation after the reset) gets one 2.5 s wait and re-read before the "not found" stop.

Tests: `BotRound39Tests` (layout, filter rule, reader on a raw-offset object graph, clock estimate), `BotRound39FactionWarsTests`. raid-extractor's plan was not edited (raid-actions never modifies it).

## Bot round 40 (2026-11-26, branch bot40): Pause, Stop and Next account during gear moves

**Cause (owner 22:41: "Next account did nothing, pause neither, when gearing up").** The gear commands (unequip, equip plan, upgrade, sell, vault, remove-gear, Faction Wars lending) run in-process through `LivePlayGame.RunCommand` -> `Cli.RunAsync`, which saw neither the banner's requests nor a cancellation token for them. Stop (stop.request) and Next account (next-account.request) were read only by the engine loop between actions, i.e. after the whole move (10+ minutes). Pause only refused each input (`PauseGate.Check`), which failed the piece with "Paused from the app" instead of holding.

**Fix: `GearGate` (App/Input).** `RunCommand` (and the chores gear upgrade loop) call `GearGate.Begin(poll, ct, log)`; the poll (`LivePlayGame.GearPoll`) reads stop.request (account folder and the shared output folder), next-account.request (account folder; ignored with --no-rotation) and the pause state. `GearGate.CheckpointAsync` runs before every piece: unequip (each slot), plan executor (OpenChampion and OpenSlot actions, so before each piece and champion), upgrade (each piece), sell (each slot list), vault withdraw / remove-gear (start), and in every battle wait (`NoBattle`).
- Pause: held at the checkpoint (poll every 0.4 s, log "gear: paused before ..." and "gear: resumed"), and `PauseGate.Hold` makes every single click (wheel, key, mouse) wait while paused instead of refusing it, so a pause during a long scroll or battle wait is honoured as soon as the current click is done and the move then continues where it was (no failed piece).
- Stop / Next account: the checkpoint throws a `StopException` ("Gear move interrupted (...)") that the commands already treat as a stop; `RunCommand` then throws the new `AreaInterruptedException` (Core), which the engine logs as a wait, not an error, and its own stop / next checks end the turn. The gear stays as it is; the log says "stopped before X after N piece(s)". Within one piece at most (about 6 to 20 s) the banner sees the effect.
- Faction Wars / team gear-up: the lent gear's put-back record (`TeamPrep` snapshot) is saved before the exception leaves (it was saved only after the commands), and the day's gear-up marker is cleared so the move is retried at the next turn; the put-back itself (`PutBackAsync`) keeps entries due until done, so an interrupt there leaves them for later. A kill (ct) still cancels as before.
- Not covered: a Stop during the single in-piece sequence is honoured after that piece, not mid-click, by design. Needs a live look: press Next account / Pause during a gear-up and watch the banner and "gear:" log lines.

Tests: `BotRound40Tests` (a fake gear run sees Pause held then resumed, Next and Stop between pieces with the piece count, kill while paused, click held by PauseGate.Hold, plain refusal without a gear move). Core is changed (PauseGate.Hold, AreaInterruptedException, one engine catch); core-sources.lock (raid-extractor's) is unchanged.

## Bot round 41 (2026-11-27, branch bot41): playtime gifts never collected, and the day record's day

Owner: "why didn't the app collect the rewards for most accounts ... even the bot banner shows 0 out of 10 rewards collected."

**1. Why the gifts were not collected.** Read from the decompiled code (11.95 cpp2il dump, `HourlyGiftsButtonContext.Refresh`): `_timerEnded` is `HourlyGifts.Ended`, which is true only when every threshold of the day has been reached (the last gift), not "a gift is ready". `_timer` is `TimeToNextReward`, the time to the next threshold not yet reached (`TryGetUnreachedThreshold` against today's playtime), so while a reached gift waits the button already shows the countdown to the NEXT one. "A gift is ready" is `HasAnyRewardsToCollect`, which Refresh writes to the button's `_indicator` (`IndicatorContext._isActive`, 0x60 and 0x50 in the dump; the red dot). The bot used `_timerEnded` as "ready", so it opened the gifts only once all ten were reached (the "collected 10 in one visit" lines), and in between logged "none ready (timer ...)": 165181897 at 23:32 local "timer 4m 9s" (the 60-minute gift came due at 23:36), the next look at the fixed interval 23:53 "timer 45m 1s" (the gift still waiting, the countdown already on the next), and the same all day (13:03 19m, 16:44 14m, 17:07 21m, 04:34 17m) until 05:11 "one is ready" with 3 collected at once. The countdown does not tell "ready" at any point.
- `PlayTargets` reads `_indicator._isActive`; `gifts-status` is ready (id 1) when the dot is on or the day's last threshold is reached, not ready (id 0, note "timer X") when the dot reads off, and not known (id 2, "timer X (ready not read)") when the dot cannot be read: the gifts are then opened to look, never skipped on the countdown. `ui-names.json` and `ui-offsets.json` carry the two new fields (hand-added from the dump; the generator was not run).
- Next look at the countdown's end (`GiftTimer`: parses "4m 9s" / "1h 2m 3s", end plus 20 s, between 1 minute and 1 day). `CollectPlaytimeGiftsAsync` reads the countdown on the village after a collect too (the one for the next gift) and exposes it as `NextGiftIn`; `FreeRewardsActivity` schedules the next gifts look at its end (`GiftsAt`, kept in the saved state across rotations) and logs "next playtime gift in 4m 9s: next look at its end". No countdown read: the fixed interval as before. Playtime counts only while the account is played, so after a rotation the look is late and reads a new countdown (one extra look per return, no gift lost).
- Check against 165181897's log: at 23:32:44 local the countdown said 4m 9s; the look would have been at 23:36:53, where the dot is on (the 60-minute gift reached 23:36) and the gift collected, then the next countdown read after the collect. At 23:53 the old code read "timer 45m 1s" with the dot on; the new reads ready. Same for 13:03, 16:44, 17:07 and 04:34 (each countdown was a later gift while an earlier one waited). BlackLord 163404481 shows the same pattern. Test `BotRound41Tests` replays the 23:32 sequence on a fake game (second look at about 4m 29s, not the 20-minute interval) and the dot against the countdown on a raw-object graph.
- Needs a live look: that `_indicator._isActive` reads true when the village button shows its red dot (log "playtime gifts: one is ready" with a countdown beside it) and the first look at a countdown's end.

**2. The day record's day.** `DayRecord.DateOf` named the record by the UTC calendar date, but the game's day runs from the 10:00 UTC reset (`ClanBossRules.ResetHourUtc`, which the Clan Boss already used). The record is now named by the game day (`ClanBossRules.Day`): `today-2026-11-26.json` is 26 Nov 10:00 UTC to 27 Nov 10:00 UTC. In the data: 165181897's 10 gifts at 21:51Z on 25 Nov are in game day 25 (`today-2026-11-25.json` says 10 of 10), and its game-day-26 record showed 3 (taken at 18:12Z, 26 Nov); before this change the record rolled at 00:00 UTC, so between 00:00 and 10:00 UTC it still held the old day's gifts and counts as if they were the new day's, hiding that no gift had been taken since the reset. `FreeRewardsActivity.Restore` and the command's start use the game day for "Collected today".
- The banner is raid-extractor's `BannerToday.PathIn` (read only here), which opens `today-<UTC date>.json`. So `DayRecord.Save(dir, nowUtc)` also writes a copy under the UTC date between 00:00 and 10:00 UTC (when the two names differ); at the reset the names are the same again and the real record replaces the copy (a copy carries the old day's `date`, so the bot never loads it as the new day). The proper fix is one line in raid-extractor, `BannerToday.PathIn` using `ClanBossRules.Day(utc)`; then the copy can go.
- First day after the change: the file of the current game day may hold counts written since UTC midnight under the old key; it is right again from the next reset. Other tests written for UTC midnight (`BotRound7DayTests`) moved to the reset.
- Not changed: `TodoPlanner.NextReset` (00:00 UTC, raid-extractor Core) still schedules the quest re-read; other areas' own "today" (energy, Faction Wars restore) keep their rules.

Tests: `BotRound41Tests` (countdown parsing, next look, saved state, replay, day key, banner copy), `PlayTargetsTests` (red dot versus countdown, unread dot, last gift), `BotRound7DayTests` (reset time). The full suite shows 31 failures that need the repo root or a CLI process (the same environmental ones as round 38 plus BotRound5Tests timing); none touch gifts or the day record.

## Bot round 42 (2026-11-27, branch bot42): turn review at every turn end, live quest progress, Faction Wars key words

Owner: "our app is not efficient at all; many things stayed undone ... at the end of each switch review what is done, what is left, why it is not done, what could be done better"; and "Faction Wars can have up to 18 keys; the advanced quest 'use 12 keys' shows 5/12 while more than 18 keys are used".

**1. Turn review (`TurnReview`, pure; the engine calls it in `Stop`).** At every turn end (rotation, nothing due, next account, stop) the engine builds a `TurnReviewRecord` from the turn's events (`_turnEvents`, all areas), the day record's items and the resources, appends one JSON line to `autoplay\review-<game day>.jsonl` (`IAutoplayHost.SaveReview`) and says the same in plain words in bot.log (events of area `review`, kind `summary`).
- Minutes by activity: each gap between two events belongs to what the event that ends it is (battle: the battle's seconds, the rest travel; gear / remove / upgrade: gear moves; chores and free rewards: chores; error; a yield/wait event starts a wait for the next gap; a gap of more than 5 min after a battle, or an unexplained tail over 1 min: idle).
- Done: per area battles, wins, minutes in battle, what was spent (Energy, crypt keys, tokens). Left: the day record's open items with a cause: no time, held, locked, no team that wins, waiting for a resource, an error, not reached, switched off, nothing to claim (the dot stays lit), cannot today (other). Endless energy rows and refills are not listed (the energy is checked against the cap).
- Better (hindsight against the step plan's tiers): errors of 2 min or more; a gear move of 5 min or more before an area that then played 2 battles or fewer; travel over 30% of a turn of 10 min or more; waits and idle of 3 min or more; energy at 90% of the cap or an area whose resource is capped; arena tokens at 8 or more; a Limited allowance (expiring keys) left while 10 min or more went on Endless areas.
- `turn-review --accounts <output\accounts> --days <yyyy-MM-dd,...> --out <folder>` runs the same review over old logs (read only, writes into `--out`): `docs/turn-reviews-2026-11-27.md`. Not changed: nothing is reordered yet; the review names what the next round should (gear-move cost against the battles it buys, Limited keys before Endless areas, Classic Arena tokens near the cap).
- The old turns have no per-turn "left" (only the day's last turn knows the record at its end).

**2. Quest progress was stale, not wrong.** In 165078741's log the Advanced "Use 12 Crypt Keys in Faction Wars" (quest type `FractionWarsMapTransition`, kind FactionWars, one counter) read 5/12 at 16:43 and again at 08:44 (27 Nov), which was right at each time (5 keys had been spent); the bot then spent 9 more keys in 9 battles (Skinwalkers 08:56 to 09:15) and the next quest read is only after a quest fight or a dot, so the banner and the step plan ("Advanced FactionWars x7") kept the read. The Faction Wars area only dropped the boss need after a win, never the key need.
- Fix: after each win Faction Wars bumps `faction-wars:<faction>:keys` in the day's counts and spends the FactionWars need (the keys the battle cost). `QuestProgress.Sync` (called in `RefreshDay`) moves the day record's board on by what the needs dropped since the last look (5/12 becomes 8/12; a need spent to nothing makes the quest done), so the banner follows live. Other areas that already spend their needs down (Doom Tower, Cursed City, Chores, Summon) now show on the board too.

**3. Faction Wars key words.** A crypt has 12 keys a day, 6 more once the Tag Team quest is done (up to 18; seen in the logs: 18 keys at the first battle after the Tag quest, 12 before it). The crypt item's `Status` now says "6 of 18 keys used" (keys used today, counted by the bot, plus the keys there are now); the banner shows it after the runs left and in the hover with the 12 + 6 rule. "Left" stays in runs (round 27's unit). Not changed: the area's day turn (`NextUtcDay`, `KeysExpiring`) uses UTC midnight while the day record uses the 10:00 UTC reset; no log shows which one the crypt keys follow (a crypt had 12 at 05:37 UTC and 18 at 10:05 UTC the same day), so that is left for a look at a reset.

Tests: `BotRound42Tests` (minutes split, done counts, causes, hindsight, turn cutting, file round trip, quest sync, key words); raid-extractor `BannerRound42Tests` (Last turn tab).

## Bot round 43 (2026-11-27, branch bot43): resources in the turn review, gear moves that fit, lit dots with nothing to claim, crypt keys at 00:00 UTC, two taps that did not take

Owner: "one of the most important things the review needs to write is how much resources before and after ... without this we cannot measure performance."

**1. Resources before and after, per turn and per game day (`ResourceLedger`, pure).** The review (review-<day>.jsonl, bot.log summary, the banner's "Last turn" tab, which shows the record's `Lines`) now lists every tracked resource at the turn's start and end, with spent, gained and lost over the cap. Tracked: Energy (and its cap), Silver, Gems, Classic / Tag / Live Arena tokens, Clan Boss, Hydra, Chimera, Doom Tower gold and silver, Cursed City and Iron Twins keys, Faction Wars keys per crypt (`FractionWarKey_*`), auto-battle tickets, brews and potions (by name), shards (`Shard_<kind>`, added to `GameResources.All` from the account read's inventory).
- Source: the account reads the bot already makes (`PlayContext.StartResources` = the turn's first read, `LastResources` = the last read before the turn ended, its time is in the record: `StartReadUtc`, `EndReadUtc`); no extra screen. The end read can be a few minutes old (reads run every 2 minutes and after battles).
- Spent: from the turn's battle events where they name it (Energy cost, one token per arena battle, one key per Clan Boss battle, FW "keys a -> b" per crypt); resources that do not regenerate are spent as far as they went down. Regenerating ones (Energy, Classic tokens, with the clocks' cap and period): expected = start + regeneration that fits under the cap - spent; above it is "gained" (rewards, collected items), below it is spent. Lost in the turn = regeneration that ran over the cap (`Overflow`: room = max(0, cap - start) + spent). Lost since the last turn = the same from the previous turn's end read (kept in its review line, `EndValues`) to this turn's start, up to 3 days. Tag tokens, Clan Boss keys and other keys have no known rate: their regeneration shows as "gained".
- Per game day: the sum of the day's turn rows per account (first start, last end, spent, gained, lost), as the "Game day ... so far" lines of each review and `DayResources` in the record. `TurnReview.Load` and `Last` read the files; hosts `ReviewsOf` and `LastReview`.

**2a. Gear moves that fit (`GearBudget`).** A move starts only when `IAutoplayHost.TurnLeft` (the rotation's minutes left; unknown: no limit) holds the move (pieces x the mean seconds of the logged "timing:" events, default 20.4 s, pieces = 6 per champion) and at least one battle after it, and the move costs at most 3 times the battles it serves (battle time from the area's events, default 110 s). Faction Wars (`GearWorthStartingAsync`) puts the crypt's move off for 30 minutes (the area waits, logs `skip`), and leaves it out when the forecast with the gear the team wears already wins (rate 0.9 or more; the forecast uses the current gear): the crypt fights as it is and nothing is taken back. Cursed City holds 30 minutes the same way. Order by capped / expiring resources was already the step plan's (round 32); this only stops a gear move from eating a turn that cannot use it. Not covered: Energy rows' gear review and Doom Tower.
**2b. Lit dots with nothing to claim.** A dot whose job ran and claimed nothing (or claimed 3 times and is still lit) is no longer retried after 4 to 12 hours: it is left until the dot goes out and comes back (`NotClaimableUntilChange`, 3 days as a safety net). Round 15's back-off tests are replaced.
**2c. Which reset the crypt keys follow.** The account snapshots (history, every 15 minutes) show the keys jump 0 to 12 at 11:00:17 local (UTC+11) = 00:00 UTC on 165078741 (Skinwalkers and Demonspawn, 26 Nov), and 2 to 12 / 12 at 11:14, 11:35 on two others; the 12 to 18 jumps are the Tag quest (done after the 10:00 UTC quest reset). So the crypt keys follow UTC midnight, and the area's `NextUtcDay` and `KeysExpiring` were right; the wrong one was the day record (10:00 UTC): the runs and keys used counters (the "6 of 18 keys used" words) are now per UTC date (`FactionWarsActivity.KeyCount`). Other UTC-midnight resources (Tag tokens, Doom Tower keys per the round 24 check) are not changed.

**3. Picker filter tick that never took (27 Nov 09:48, 165181897, Shield step).** The failure screenshot (output\screenshots\20261127-094719-504e28d7-step3.png) shows the selected piece's popup (Upgrade / Manage) open over the left side of the picker, covering the filter's first kind row (kinds 0 to 2); the Equipped tick refreshes the list and the game opens that popup again after it was closed before the panel. The three taps at kind 2 (y about 75) hit the popup, not the box (not a double toggle, not a read before the update: the box was never reached). `CloseCoverOverFilter` closes a piece popup before the kind boxes are clicked and before each kind (a tick refreshes the list); `PickerFilterRule.PopupCoversKinds` is the rule. Needs a live look: log "a piece popup is over the filter's kind boxes: closing it first".
**4. Taps that did not take in Use the PC (09:57, Classic Arena Start).** The flick timing of the failed tap (sent 568 ms, focus 90 ms, cursor 60 ms, release 200 ms) equals the ones that worked, so no timing difference is visible in the logs; the game was slow at the time (account reads 1.9 s, an earlier close tap also needed a second try). Changes: the press lasts 100-140 ms (was 70-100: shorter than a slow frame can be missed), and a Start (`team-start`) or an arena opponent's Battle (`arena-opponent`) that left the screen unchanged is sent once more, a second flick, only when the screen on top is still the same (so no battle began); round 1's "a battle's Start is never repeated" is changed for that. Back / close taps and the gear panel's taps already repeat.

Tests: `BotRound43Tests` (ledger: spent, gained, lost, lost while away, crypt keys, day totals, record round trip; gear budget; piece timing; popup cover; repeated taps; crypt key days; dot back-off), `BotRound6Tests` / `BotRound15Tests` (back-off) and `BotRound1Tests` (Start) updated; the fake Faction Wars forecast is now 0.8 so fakes are still geared. The full suite shows 33 environmental failures (CLI, vision, window fit, offsets) and the usual BotRound3/5 timing flakes.
