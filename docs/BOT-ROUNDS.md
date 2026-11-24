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
