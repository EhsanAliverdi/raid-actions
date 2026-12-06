# Auto Play: technical design

The plan (goal, decisions, phases, status) is raid-extractor's [plan/autoplay.md](../../raid-extractor/plan/autoplay.md). This file
is how it is built and how to add an area.

## Layers

```
raid-extractor app (Auto Play page)          raid-actions (autoplay process)
  settings.json  ──── written by the page ───►  AutoplayEngine (scheduler)     RaidActions.Core/Autoplay
  stop.request   ──── written by Stop ──────►     ├─ IActivity: ClassicArenaActivity, (later: Inbox, Energy, Quests…)
  status.json    ◄─── written every pass ────     ├─ PlayContext: settings, clocks, events, human pauses
  events-<day>.jsonl ◄── one line per event ─     └─ IPlayGame ─┬─ LivePlayGame (clicks)  RaidActions.App/Play
                                                                 └─ FakeArenaGame (tests, --fake)
shared contract: raid-extractor src/RaidExtractor.Core/Autoplay (settings, status, ResourceClock, GameText, ArenaRules)
```

All files live in raid-extractor's `output/autoplay/` (never committed). The bot is its own process (the page starts it with
`RaidActions autoplay --dir <raid-extractor output>`, no redirected output), so it keeps playing when the app closes; the page finds it
again by `status.json` (fresh and its process alive).

## Engine rules

- Every pass: reload settings; stop request or master switch off → stop; outside active hours → rest; break due → rest; the person
  used the PC (GetLastInputInfo newer than the bot's own last input, `MouseInput.LastSentUtc`) → hands off for N minutes.
- Activities are asked in priority order (`Decide`: quick, no game reads). The first that wants to act runs one turn (`RunTurnAsync`:
  one battle, one refresh, one inbox visit). Otherwise the engine waits until the earliest time an activity named (re-checking
  every 5 s, and never a busy loop: an idle step always waits at least 1 s).
- An exception in a turn: event `error`, game sent home (`GoHomeAsync`), back-off 30 s, 60 s, 120 s…; `MaxErrorsInARow` (3) stops.
- Priority (Ehsan, 2026-10-30): Classic Arena, Energy, Faction Wars, Cursed City. The arena refreshes for free whenever nobody under
  the power limit is on the board (even with no token, so an opponent waits for the next one) and never while someone is.
- Energy (raid-extractor plan/energy.md): one activity for every place that spends energy; its settings are a priority list of rows
  (place, difficulty, stage or highest beaten, runs per day or unlimited, Super Raid) and sources per resource (keep, inbox, gem
  refills off unless switched on, with per-day / price / gems-to-keep limits). `EnergyPlanner` (raid-extractor Core) is pure and
  tested; the live dungeon route (`LivePlayGame.Energy.cs`) **plays** (2026-10-30: Dragon's Lair Hard 4 Super Raid, 5 wins). Seen
  live: the dungeon map is a 3D scene (`DungeonsMap`, each dungeon a 0x0 point named and bound by its RegionTypeId name, dragged
  into view: `dungeon-region`); the stage list is `DungeonsDialog` (`dungeon-stage` rows); the difficulty is its `Dropdown`
  (`dungeon-dropdown`; the items are the `cc-difficulty-item` kind), the right one shown when the wanted stage id is in the list;
  the team screen `HeroesSelectionDialogToDungeons` has the Super Raid `Checkbox` under the `MultiRun` block (`super-raid`, state
  from `HeroesSelectionPveDialogContext.MultiRun` → `MultiRunContext._active`, "locked"/"unavailable" stop a row that wants it);
  the result `BattleFinishDungeonDialog` is left by `LobbyButton`.
- Battles: auto on, then speed x2 (`battle-speed`, `BattleHUDContext._speedString`/`_speedInt`; Ehsan: x2 is the game's most;
  button name to confirm live; never stops a battle). A battle may take 20 minutes (dungeon runs took 9-10 at x1).
- Classic Arena "Up to my power" (`ClassicArenaSettings.UpToMyPower`): the limit is my defense team's power
  (`progress.classicArena.defensePower`, `ArenaDefenseTeamSetup.CombatPower`; 18,459 on 2026-10-30, while the bot beat 41,873 the
  day before, so it is off by default). A free refresh's event says why the rest of the board is skipped.
- `--once`: stops when nothing is to be done now (dry runs, tests). `--dry-run`: the game shows (overlay picture) and does not press
  anything that spends or changes the account (Start, Refresh, Collect).

## Finding things on screen (PlayTargets)

Same principle as the gear targets: never a position. An element is found by the **view-model context the game binds to it**, read
from memory with the offsets in `config/ui-offsets.json` (names in `config/ui-names.json`, generated offline from the dump by
`scripts/gen-ui-offsets.ps1`).

| Kind | View | Found by |
| --- | --- | --- |
| `village-battle`, `village-inbox` | VillageHUD | BattleMapButtonContext, InboxButtonContext |
| `mode-arena` | BattleModeSelectionDialog | ArenaModesContainerContext |
| `arena-classic` | ArenaMap | the ArenaMapItemContext that ArenaMapContext keeps as `_arena1x1` |
| `arena-opponent` (Key = user id) | ArenaDialog | CurrentOpponentContext; `_opponent` → ArenaOpponent (UserId, Name, TotalPower, Status); the row's button named Battle/Start/Fight |
| `arena-refresh` | ArenaDialog | a button named Refresh, in ArenaBattleTabContext (`_freeRefreshAvailable`, `_freeRefreshTimeLeft`) |
| `arena-tab` (Id = order) | ArenaDialog | toggles under a "Tab" path; `ArenaDialogContext._tabIndex` 0 = battle |
| `team-start` | HeroesSelectionDialogToArena | the button named Start/Battle (rule to confirm live) |
| `battle-auto` | BattleHUD | a button named Auto; `BattleHUDContext._isAutoEnabled` |
| result | BattleFinishArenaDialog | `_battleResultType` (1 victory, 2 defeat, 3 draw), `_enemyCombatPower`; left by the existing `back` kind (never Replay/Next) |
| `inbox-collect` | InboxDialog | InboxItemContext (`_title`, `_message`, `_iconUrl`), its Collect/Claim button; tokens by text (`IsArenaTokens`) |
| HUD counters | any | UserResourceContext (`_resource`, `_value` "7/10", `_incrementStatusText` "05:12") |

Seen live 2026-10-29 (the dump's guesses corrected): many buttons have no context of their own and are bound **by path** instead:
the village's Battle (`BattleMap`) and Inbox (`Inbox`), the battle menu's Arena card (`Arenas`; its clickable `Panel` below) and Faction
Wars card (a binding with "Fraction"), the arena map's Classic Arena (`Arena1x1`: a label over the 3D scene, under a canvas inside the
view, which `UnityUi` now reads). The opponent's team power is the row's text ("198.04K", `_teamPower`); `ArenaOpponent.TotalPower` is the
whole account. The free refresh is `RefreshBlock/FreeResfreshAvailable_h/BTN_1` (the paid one under `FreeResfreshNotAvailable_h` is
forbidden). The team screens' Start is `Default_h`; our slots are `HeroSlotContext` under `MySquad`. The arena result closes with its
RETURN TO ARENA bar (`CloseBlock/Content`, no button component). A target that finds nothing writes a screen dump (every active
element: name, binding, context, rectangle) next to the run's overlays.

| Faction Wars | View | Found by |
| --- | --- | --- |
| `mode-fw` | BattleModeSelectionDialog | binding containing "Fraction" |
| `fw-crypt` (Id = HeroFraction) | FractionWarsMap | FractionWarsRegionItemContext (`_id`, `_name`, `_resourceCount`) |
| `fw-stage` (Id = stage id) | FractionWarsDialog | FactionWarsStageContext (StageContext `_id`, `_name` "Stage 11"); the row's Battle button |
| team | HeroesSelectionDialogToFractionWars | slots `HeroSlotContext._heroId` under `MySquad`; Start `Default_h` |
| result | BattleFinishFractionWarsDialog | BattleFinishPveDialogContext (`_battleResultType`, `_stars`) |

Campaign and food (raid-extractor plan/campaign.md; from the dump 2026-10-30, **to confirm with autoplay-explore**):

| Kind | View | Rule |
| --- | --- | --- |
| `mode-campaign` | BattleModeSelectionDialog | binding containing "Adventure" (AdventureModeContext) |
| `campaign-region` (Id = RegionTypeId 101..112) | the campaign map | MapRegionItemContext (`_regionType`, `_regionName`, `_isLocked`); the map is dragged when the chapter is not shown |
| `dungeon-stage` | the chapter's stage list | StorylineStageContext (a StageContext, the same kind as the dungeons'); difficulty `Dropdown` as the dungeons' |
| result | BattleFinishStorylineDialog | BattleFinishPveDialogContext fields |
| `village-tavern`, `tavern-rankup-tab`, `tavern-fast-rankup` | village, HeroesDevelopmentDialog | TavernBuildingContext / HUD binding "Tavern"; the Rank Up toggle; a button named FastRankUp |
| `fastrankup-grade` (Id = grade), `fastrankup-item` (Id = hero), `fastrankup-go` | FastRankUpOverlay | GradeItemContext; HeroRankUpItemContext with its FoodItemContext avatars; the overlay's Rank Up button |
| `village-portal`, `portal-shard` (Id = ShardTypeId), `portal-summon1` | village, Portal | HUD binding "Portal"; ShardItemContext; SummonTabContext's single summon (`_selectedShardTypeId` must be 1, Mystery) |

Fast Rank Up presses Rank Up only when every ticked champion and every food the game picked is in the food pool (Common/Uncommon,
unlocked, no gear, not the farmer); others are unticked first. A message box after Rank Up is closed and the step stops. A summon is
pressed only with Mystery selected (checked right before the click).

Where a context holds several buttons, the one whose name or binding says what it does is taken; when that is not exactly one the
target is left unclickable with a note listing the candidates. **`RaidActions autoplay-explore`** (read only) prints every target,
whether it may be clicked and why, the board, the HUD counters and the inbox: run it on each screen in the first live session and
fix the rules in `PlayTargets.cs`.

## Safety (in code)

- Allow-list: `LivePlayGame` clicks only `PlayTargets.Kinds` and the ways back (`back`, `dialog-close`, `screen-close`); a purchase
  view on top (Bank, Offer, Shop, Refill, Purchase) refuses every click but its close.
- No gems: refresh only when `_freeRefreshAvailable` is true; out of tokens the game's refill window is closed and the turn stops.
  The one exception is Energy's gem refills, only when switched on in its sources and within their limits; the live game does not
  buy yet (the refill window is to be explored first) and answers "not explored".
- Spending clicks (Start, Refresh, Collect) are shown, not pressed, in a dry run.
- One bot at a time: Auto Play holds the mutex `Local\RaidActions.Autoplay`; the clicking commands refuse while it is held.
- Ctrl+Alt+Esc aborts (the kill switch is registered for `autoplay`).

## Adding an area

1. Contract: a settings record in `AutoplaySettings` (a new property: older files get its defaults) and, if needed, pure rules.
2. Engine: an `IActivity` (Decide quick; one short turn per RunTurnAsync; counters and timers in `Status`), methods on `IPlayGame`
   in game terms, a fake for tests (virtual time: `FakeHost`).
3. Live: targets in `PlayTargets` (contexts from the dump: `dump/redux/cs/il2cpp.cs`; add fields to `config/ui-names.json` and run
   `scripts/gen-ui-offsets.ps1`), the flow in `LivePlayGame`, kinds added to the allow-list.
4. App: a card on the Auto Play page (move it out of "Coming later").
5. Live session with Ehsan: `autoplay-explore` on each screen, `autoplay --dry-run --once --enable`, then one real turn.

## Commands

```powershell
RaidActions autoplay-explore                        # read only: what Auto Play sees now
RaidActions autoplay --dry-run --once --enable      # navigate, show the battle and refresh clicks, press none, stop
RaidActions autoplay --once --enable                # play until nothing is to be done now
RaidActions autoplay --fake                         # the made-up arena (no game), for the page
```

## Second opinion of the simulating gates (2026-11-21)
Doom Tower's boss gate, Faction Wars' ForecastStageAsync and Cursed City's SimulateAsync also run the ported engine (GameSimBuilder.WinRate: 50 runs, 10 s box, same stage, team and gear plan) after the old StageSim. READ ONLY: the decision uses the old number. Each pair is logged (`sim2: <area> <stage>: old X% new Y% (n runs)`, or `new engine: not ported: X`) and appended to `output/sim-compare.csv` (time, account, area, stage, team, old, new, runs, note, real). `real` (win/loss) is filled when the area's next battle event arrives (LiveAutoplayHost.Event -> SimCompare.ResolveFromEvent: newest open row of that area, within 6 h; a Cursed City event naming its team must name the row's champions).

## Background clicks (off by default)
`autoplay --background-clicks` or env `RAID_BACKGROUND_CLICKS=1`: clicks, drags, wheel turns and Esc go to the game window as posted
messages (cursor flick: move the real cursor to the point, posted move/down/up, cursor back); the game is never brought to the front, a
minimized window is restored without activating, and the bot does not yield to the person except for a 1 s wait for the mouse to be
still before each flick (up to 60 s, then that click is refused). `RAID_BACKGROUND_FALLBACK=wheel,drag` keeps those gestures on the
normal foreground input. Code: `Input/BackgroundMode.cs`, `Input/BackgroundInput.cs`, routing in `Input/MouseInput.cs`. Typing text
(promo codes) still needs the front. Unverified live: posted wheel, posted drag, clicks while another window covers the game.

## Gear optimiser behind the gear-ups (2026-12-05)
raid-extractor's plan/gear-optimiser.md (phases 2-8) is connected to the bot's gear-up and stage choice (code: `Autoplay/OptimizerWiring.cs`, `Play/GearUpOptimiser.cs`,
`Play/LivePlayGame.Optimiser.cs`; tests `OptimizerWiringTests`, `GearUpOptimiserTests`). Read-only simulation; no new silver spending, no change to upgrades or to the locks.
- **Policy per gear-up**: `OptimizerWiring.PolicyId` maps the bot's area (and dungeon region) to a Core content policy (`config/content-policies.json` over Ehsan's table); the stage beaten
  = farming mode, new = progression. `PrepareTeam` (energy, Faction Wars, Doom Tower, Clan Boss, Hydra), Cursed City's `GearAsync` and the campaign gear review call `GearUpOptimiser.Make`:
  with a stage the simulator knows, `Prepare.MakeBest` simulates the variants and the current gear and the best by confidence is worn (the current gear when nothing is separated: no moves).
  `SearchTeam` passes the policy and `Cleared` to `StageTeam.Find`. Every gear-up logs `gear-up <tag>: content policy ..., mode ..., variants ... -> chosen`.
- **Failure loop** (phase 6): once per stage, team, gear and day (cache/gear-loop-<stage>.json) when the last two real battles on the stage were defeats (events) or the forecast of the plan
  to be worn is not above the area's play threshold; 3 rounds, 2,400 runs, 240 s; the result is used only when separated (phase 5 confidence); the diagnosed cause is logged.
- **Stage of a farming row**: a dungeon row with no stage of its own (not a push, not food, not a "whichever is open" group, not keys) plays the highest beaten stage at or above the
  policy's farming minimum win rate (`StageEconomy.Rank`, real record and the bot's timed fights in the logged table); a stage the player set is never changed.

## Turn order (owner, 2026-12-07)

Limited content (arenas, Hydra, Chimera, Clan Boss, Faction Wars, Doom Tower, Live Arena, Cursed City, chores, free rewards) goes before energy; energy without a quest is the last tier (`StepTier.Energy`) and gets the time that is left. Classic Arena tokens within 2 of the cap go before everything (`StepTier.NearCap`). A turn ends at its slice: energy no longer extends it. Cursed City plays only new levels (or an open quest) and at most `CursedCityMinutesPerTurn` (bot-options.json, default 10) per turn. Details: raid-extractor plan/autoplay.md, "Turn order".
