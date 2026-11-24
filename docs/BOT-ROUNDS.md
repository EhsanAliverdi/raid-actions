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
