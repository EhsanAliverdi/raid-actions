using System.Text.RegularExpressions;

namespace RaidActions.Game.Memory;

/// <summary>An opponent row on the Classic Arena board, from its CurrentOpponentContext.</summary>
/// <param name="Status">ArenaOpponentStatus: 0 not fought, 1 defeated (beaten by us), 2 won (they beat us).</param>
/// <param name="Team">The opponent's defence heroes (ArenaOpponent.TeamSetup), null when not read. UNVERIFIED live (2026-11-20, from the dump).</param>
public sealed record ArenaRow(long UserId, string? Name, int Power, int Status, bool Playable, bool Quarantined, string? TeamPowerText, UiTarget? Battle,
    List<OpponentHero>? Team = null, int? TeamCombatPower = null, int? LeaderSlot = null)
{
    /// <summary>"type 123 L60 G5, ..." for the log.</summary>
    public string TeamText => OpponentHero.Describe(Team, TeamCombatPower);
}

/// <summary>One hero of an opponent's defence (HeroSlotSetup): HeroTypeId, Level, Grade (stars, HeroGrade), DoubleAscendGrade (null none), EmpowerLevel.</summary>
public sealed record OpponentHero(int Slot, int TypeId, int Level, int Grade, int? DoubleAscend, int Empower, HeroBuildRead? Build = null)
{
    public override string ToString() => $"{TypeId} L{Level} G{Grade}" + (DoubleAscend is { } a ? $" A{a}" : "") + (Empower > 0 ? $" E{Empower}" : "");

    public static string Describe(IReadOnlyList<OpponentHero>? team, int? power = null) =>
        team is null ? "team not read" : team.Count == 0 ? "team empty" : "team [" + string.Join(", ", team.OrderBy(h => h.Slot)) + "]" + (power is > 0 ? $" cp {power:N0}" : "");
}

/// <param name="Tab">ArenaDialogContext._tabIndex: 0 the battle tab.</param>
public sealed record ArenaBoardRead(List<ArenaRow> Rows, bool? FreeRefreshAvailable, string? FreeRefreshText, bool? Loading, int? Tab);

/// <param name="ResultType">BattleResultType: 1 victory, 2 defeat, 3 draw.</param>
/// <param name="DialogState">The Classic Arena result's page (BattleFinishArenaDialogContext._dialogState, bot round 9): 0 the Reward and League page, 1 the Stats page;
/// the tap on the first turns it into the second (OnContinueClick), only a tap on the second closes the dialog (CloseImpl). Null: not read.</param>
public sealed record ArenaResultRead(int? ResultType, int? EnemyPower, string? EnemyName, int? DialogState = null);

/// <summary>A resource counter on a HUD (UserResourceContext): its resource, the text it shows and its "next one in" text.</summary>
public sealed record HudResource(string? Resource, string? Value, string? Timer);

/// <summary>An inbox entry (InboxItemContext) and its collect button.</summary>
public sealed record InboxEntry(string? Title, string? Message, string? Icon, bool? Valid, UiTarget? Collect, string? Expires = null);

/// <summary>A crypt on the Faction Wars map (FractionWarsRegionItemContext): the faction (HeroFraction id), its name, state and key count text.</summary>
public sealed record CryptRead(int FactionId, string? Name, int? State, string? Keys, string? OpenInfo, UiTarget? Open);

/// <summary>A stage in a crypt's list (StageContext): its game id, name ("Stage 11"), state and its button.</summary>
public sealed record StageRead(int Id, string? Name, int? State, int? ButtonState, UiTarget? Start);

/// <summary>A Cursed City level on the map (CursedCityMapItemContext): stage id, state (0 closed, 1 opened, 2 completed), type (0 common, 2 boss, 4 main boss).</summary>
public sealed record CcMapRead(int StageId, int? State, int? Type, int? District, string? Label, UiTarget? Open);

/// <summary>A champion in a team screen's list (SelectableHeroAvatarContext): its id, its state (0 idle, 1 selected, 2 disabled, 3+ locked), the target that picks it.</summary>
public sealed record TeamPickRead(int HeroId, int? State, UiTarget? Pick);

/// <summary>A PvE result screen (BattleFinishPveDialogContext): 1 victory, 2 defeat, 3 draw; stars; the stage.</summary>
public sealed record PveResultRead(int? ResultType, int? Stars, string? StageName, bool? NextStageAvailable);

/// <summary>A champion in Fast Rank Up's list (HeroRankUpItemContext): its id, whether it is ticked, the food the game picked for it.</summary>
public sealed record RankUpItemRead(int HeroId, bool? Active, List<int> FoodIds, UiTarget? Toggle);

/// <summary>What Auto Play reads on the screens it plays: click targets and the facts next to them.</summary>
/// <summary>A red dot on the screen (Ehsan 2026-11-16: "a reward to claim or an activity to do"): its screen, the button it sits on, its own name and path.</summary>
public sealed record RedDotRead(string View, string Button, string Dot, string Path);

public sealed record PlayScan(List<UiTarget> Targets, ArenaBoardRead? Arena, bool? AutoOn, ArenaResultRead? Result, List<HudResource> Hud,
    List<InboxEntry> Inbox, List<string> Notes, List<CryptRead>? Crypts = null, List<StageRead>? Stages = null, List<int>? TeamIds = null,
    PveResultRead? Pve = null, List<CcMapRead>? CcLevels = null, List<TeamPickRead>? Picks = null, int? CcDifficulty = null,
    List<RankUpItemRead>? RankUps = null, int? SelectedShard = null, string? ClanDamage = null, List<RaidExtractor.Autoplay.QuestRead>? Quests = null,
    ArenaBoardRead? Tag = null, int? TeamSlots = null, int? TowerStage = null, List<RedDotRead>? RedDots = null,
    RaidActions.Autoplay.GemMineState? GemMine = null)
{
    public static PlayScan Empty => new([], null, null, null, [], [], []);

    public PlayScan Merge(PlayScan o) => new([.. Targets, .. o.Targets], Arena ?? o.Arena, AutoOn ?? o.AutoOn, Result ?? o.Result, [.. Hud, .. o.Hud],
        [.. Inbox, .. o.Inbox], [.. Notes, .. o.Notes], [.. Crypts ?? [], .. o.Crypts ?? []], [.. Stages ?? [], .. o.Stages ?? []],
        [.. TeamIds ?? [], .. o.TeamIds ?? []], Pve ?? o.Pve, [.. CcLevels ?? [], .. o.CcLevels ?? []], [.. Picks ?? [], .. o.Picks ?? []], CcDifficulty ?? o.CcDifficulty,
        [.. RankUps ?? [], .. o.RankUps ?? []], SelectedShard ?? o.SelectedShard, ClanDamage ?? o.ClanDamage, [.. Quests ?? [], .. o.Quests ?? []], Tag ?? o.Tag,
        TeamSlots is null && o.TeamSlots is null ? null : (TeamSlots ?? 0) + (o.TeamSlots ?? 0), TowerStage ?? o.TowerStage, [.. RedDots ?? [], .. o.RedDots ?? []], GemMine ?? o.GemMine);
}

/// <summary>
/// Auto Play's click targets (plan/autoplay.md), found like the gear targets by the game's own contexts, never by position: the
/// village Battle and Inbox buttons are the elements bound to BattleMapButtonContext and InboxButtonContext, the battle menu's Arena
/// is bound to ArenaModesContainerContext, the arena map's Classic Arena is the ArenaMapItemContext that ArenaMapContext keeps as
/// _arena1x1, an opponent row is bound to CurrentOpponentContext (its _opponent names the player). Where a context holds several
/// buttons the one whose name says what it does is taken (Battle/Start/Fight, Refresh, Collect/Claim, Auto); when that is not
/// exactly one, the target is left unclickable with a note listing the candidates (autoplay-explore shows it; fix the rule here).
/// Found offline in the dump (2026-10-29); every rule is to be checked on the first live session.
/// </summary>
public static partial class PlayTargets
{
    public const string ArenaDialogView = "ArenaDialog", ArenaMapView = "ArenaMap", ArenaHudView = "ArenaHUD", TeamView = "HeroesSelectionDialogToArena",
        BattleHudView = "BattleHUD", ArenaResultView = "BattleFinishArenaDialog", InboxView = "InboxDialog", BattleMenuView = "BattleModeSelectionDialog",
        VillageHudView = "VillageHUD", ShopView = "BankOverlay", RefillView = "ResourceRefillOverlay", FwMapView = "FractionWarsMap", FwDialogView = "FractionWarsDialog",
        FwTeamView = "HeroesSelectionDialogToFractionWars", FwResultView = "BattleFinishFractionWarsDialog",
        CcMapView = "CursedCityMap", CcTeamView = "CursedCityHeroesSelectionDialog", CcResultView = "BattleFinishCursedCityDialog",
        CcHudView = "CursedCityHUD",
        // The dungeon's result (from BattleFinishDungeonDialogContext's name, as the other results; to confirm live).
        DungeonResultView = "BattleFinishDungeonDialog",
        // The Iron Twins' result (seen live 2026-10-31).
        TwinsResultView = "BattleFinishDoubleAscendDungeonDialog",
        // The dungeon map (the 3D scene under DungeonsHUD; seen live 2026-10-30).
        DungeonsMapView = "DungeonsMap",
        // A dungeon's stage list (seen live 2026-10-30).
        DungeonsDialogView = "DungeonsDialog",
        // Campaign (plan/campaign.md; from the dump 2026-10-30, names to confirm live): the stage's result, the Tavern, its Fast Rank Up.
        // The campaign map: the 3D scene under MapHUD (seen live 2026-10-30).
        CampaignMapView = "Map",
        // Clan Boss (plan/clan-boss.md; from the dump 2026-10-31, names to confirm live).
        ClanMapView = "AllianceActivityMap", ClanDialogView = "AllianceBossesDialog", ClanResultView = "BattleFinishAllianceBossDialog",
        HydraResultView = "BattleFinishAllianceHydraDialog", ChimeraResultView = "BattleFinishAllianceChimeraDialog", DtResultView = "BattleFinishDoomTowerDialog",
        StoryResultView = "BattleFinishStoryDialog", TavernView = "HeroesDevelopmentDialog", FastRankUpView = "FastRankUpOverlay";

    /// <summary>A team screen (the views where a squad is picked before a battle).</summary>
    /// <summary>"10,000" → 10000, "101.3K" → 101300, "1.14M" → 1140000; 0 unknown.</summary>
    public static long Silver(string? text)
    {
        if (text is null) return 0;
        var t = text.Replace(",", "", StringComparison.Ordinal).Trim();
        var scale = t.EndsWith('K') ? 1_000 : t.EndsWith('M') ? 1_000_000 : 1;
        return double.TryParse(t.TrimEnd('K', 'M'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? (long)(v * scale) : 0;
    }

    public static bool IsTeamView(string view) => view.StartsWith("HeroesSelectionDialog", StringComparison.Ordinal) || view.EndsWith("HeroesSelectionDialog", StringComparison.Ordinal) || view == "LiveArenaDraftDialog"
        || view == ArenaDefencePickView || view == TagDefencePickView;

    /// <summary>The Classic Arena's defence picker (seen 2026-11-16: the Defence tab's slot opens it; 4 slots under "Squad", the compact list, BTN_2 saves).</summary>
    public const string ArenaDefencePickView = "PickArenaDefenceOverlay";

    /// <summary>The Tavern's warning when a fusion ingredient is ticked as food (2026-12-07).</summary>
    public const string FuseWarningView = "FuseSacrificeConfirmationOverlay";

    /// <summary>Tag Team Arena's dialog and its defence picker (seen 2026-11-17: 3 squads of 4 under "Squads", the compact list, SaveButton).</summary>
    public const string TagDialogView = "Arena3x3Dialog", TagDefencePickView = "PickArena3x3DefenceOverlay";

    /// <summary>"The leader has no aura skill: start anyway?" after a team's Start (seen 2026-11-17 on a Faction Wars crypt).</summary>
    public const string NoAuraView = "NoAuraSkillConfirmationOverlay";

    private const string BattleMapButton = "Client.ViewModel.Contextes.Village.HUD.BattleMapButtonContext";
    private const string InboxButton = "Client.ViewModel.Contextes.InboxButtonContext";
    private const string ArenaModes = "Client.ViewModel.Contextes.BattleModeSelectionDialog.ArenaModesContainerContext";
    private const string ArenaMap = "Client.ViewModel.Contextes.ArenaMap.ArenaMapContext";
    private const string ArenaMapItem = "Client.ViewModel.Contextes.ArenaMap.ArenaMapItemContext";
    private const string ArenaDialog = "Client.ViewModel.Contextes.ArenaDialogContext";
    private const string BattleTab = "Client.ViewModel.Contextes.ArenaDialog.ArenaBattleTabContext";
    private const string CurrentOpponent = "Client.ViewModel.Contextes.ArenaDialog.CurrentOpponentContext";
    private const string Opponent = "SharedModel.Meta.Battle.Arena.ArenaOpponent";
    private const string BattleHud = "ECS.ViewModel.BattleHUDContext";
    private const string ArenaResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishArenaDialogContext";
    private const string LiveResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishLiveArenaDialogContext";
    private const string UserResource = "Client.ViewModel.Contextes.Generic.UserResources.UserResourceContext";
    private const string MultiRefill = "Client.ViewModel.Contextes.ResourceRefillsOverlay.ResourceMultiRefillOverlayContext";
    /// <summary>The refill window a resource's "+" opens (energy, Live Arena tokens: 2026-11-12): items in the inbox or an offer for gems.</summary>
    public const string MultiRefillView = "ResourceMultiRefillOverlay";
    private const string InboxItem = "Client.ViewModel.Contextes.InboxDialog.Contexts.InboxItemContext";
    private const string ResourceEnum = "SharedModel.Meta.Account.ResourceTypeId";
    private const string FwRegionItem = "Client.ViewModel.Contextes.FractionWars.FractionWarsRegionItemContext";
    private const string FwStage = "Client.ViewModel.Contextes.FractionWars.FactionWarsStageContext";
    // Dungeons (plan/energy.md; from the dump 2026-10-30, not seen live yet).
    private const string DungeonRegionItem = "Client.ViewModel.Contextes.DungeonMap.DungeonRegionItemContext";
    private const string DungeonStage = "Client.ViewModel.Contextes.RegionDialog.DungeonStageContext";
    private const string DungeonResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishDungeonDialogContext";
    private const string TwinsResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishDoubleAscendDungeonDialogContext";
    // The PvE team screen's Super Raid box (seen live 2026-10-30: "Checkbox" under the 'MultiRun' block, no Toggle; its tick fades, so
    // its state is read from MultiRunContext._active, which the team context keeps as MultiRun).
    private const string PveTeam = "Client.ViewModel.Contextes.HeroesSelectionDialog.HeroesSelectionPveDialogContext";
    private const string FwTeamCtx = "Client.ViewModel.Contextes.HeroesSelectionDialog.HeroesSelectionFractionWarsDialogContext";
    // The Doom Tower's team screen does not derive from the PvE one: its MultiRunContext is its own field (_multiRun, 0x190; Ehsan 2026-11-20:
    // "Super Raid not set" on boss floor 30), under the same 'MultiRun' block (210x46, with BTN_Info at its right end).
    private const string DtTeamCtx = "Client.ViewModel.Contextes.HeroesSelectionDialog.HeroesSelectionDoomTowerDialogContext";
    private const string MultiRunCtx = "Client.ViewModel.Contextes.MultiRun.MultiRunContext";
    private const string StageCtx = "Client.ViewModel.Contextes.RegionDialog.StageContext";
    private const string FwResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishFractionWarsDialogContext";
    private const string PveResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishPveDialogContext";
    private const string HeroAvatar = "Client.ViewModel.Contextes.Generic.HeroAvatarContext";
    private const string SelectionSlot = "Client.ViewModel.Contextes.HeroesSelectionDialog.HeroSlotContext";
    private const string SelectableAvatar = "Client.ViewModel.Contextes.HeroesSelectionDialog.SelectableHeroAvatarContext";
    private const string CcMapItem = "Client.ViewModel.Contextes.CursedCity.Map.Items.CursedCityMapItemContext";
    // Doom Tower (plan/doom-tower.md; from the dump 2026-10-31, to explore live): the map's floors, rooms and bosses, and its result.
    // Chores (plan/chores.md, seen live 2026-10-31): the Market's slots, the Tavern's list.
    private const string MarketSlot = "Client.ViewModel.Contextes.MarketSlotContext";
    private const string MarketItem = "Client.ViewModel.Contextes.MarketItemContext";
    private const string ResourceAvatar = "Client.ViewModel.Contextes.ResourceAvatarContext";
    private const string TavernItem = "Client.ViewModel.Contextes.HeroesDevelopmentDialog.Items.HeroesDevelopmentItemContext";
    private const string ClanScore = "Client.ViewModel.Contextes.AllianceEnemies.ScoreItem.AllianceEnemyScoreItemContext";
    private const string ClanChest = "Client.ViewModel.Contextes.GachaChest.AllianceEnemyRewardItem.AllianceEnemyRewardItemContext";
    private const string LiveDraftDialog = "Client.ViewModel.Contextes.LiveArenaDraftDialog.LiveArenaDraftDialogContext";
    private const string LiveDraftState = "Client.ViewModel.Contextes.LiveArenaDraftDialog.IterativeHeroSelectionStateContext";
    private const string LiveBattleTab = "Client.ViewModel.Contextes.LiveArenaDialog.Tabs.Battle.LiveArenaBattleTabContext";
    public const string LiveWinStreakView = "LiveArenaWinStreakRegisterOverlay";

    /// <summary>
    /// What the Live Arena flow does with a screen over the search (Ehsan 2026-11-20: "always sign up" with a ticket; "whenever you see a window you
    /// don't understand, close it"). Register only for the win-streak overlay with a ticket; anything else unknown is closed; never a pause.
    /// </summary>
    public static string LiveOverlayAction(string? view, double? tickets) => view switch
    {
        null or "" => "none",
        LiveWinStreakView => tickets is >= 1 ? "register" : "close",
        "LiveArenaDialog" or "LiveArenaDraftDialog" or "LiveArenaMatchMakingDialog" or "BattleFinishLiveArenaDialog" or RefillView or MultiRefillView or UiState.MessageBoxView => "none",
        _ => "close",
    };

    private const string LiveRegisterButton = "Client.ViewModel.Contextes.LiveArenaWinStreakRegisterOverlay.LiveArenaWinStreakRegisterButtonContext";
    private const string LiveSchedule = "Client.ViewModel.Contextes.LiveArenaDialog.Tabs.Battle.LiveArenaCurrentScheduleContext";
    private const string LiveSlot = "Client.ViewModel.Contextes.LiveArenaDraftDialog.SelectableHeroSlotContext";
    private const string InboxReward = "Client.ViewModel.Contextes.InboxDialog.Contexts.InboxRewardItemContext";
    private const string ItemAvatarCtx = "Client.ViewModel.Contextes.Generic.Items.ItemAvatarContext";
    private const string ShopOffer = "Client.ViewModel.Contextes.Bank.Offers.StaticCommon.StaticCommonOfferContext";
    private const string GiftOffer = "Client.ViewModel.Contextes.Bank.Offers.Gift.GiftOfferContext";
    private const string GiveOfferModel = "Client.ViewModel.Contextes.Bank.Offers.ViewModelOffer.GiveOffer";
    private const string StaticOfferModel = "Client.ViewModel.Contextes.Bank.Offers.ViewModelOffer.StaticOffer";
    private const string UserOfferModel = "SharedModel.Meta.Offers.UserOffer";
    private const string ClientStaticOfferModel = "SharedModel.Meta.Offers.StaticOffers.ClientStaticOffer";
    private const string ResourcesPurchaseClass = "Client.ViewModel.Contextes.Bank.PurchaseTypes.Implementation.ResourcesPurchase";
    /// <summary>System.Collections.Generic.Dictionary's _count (il2cpp layout: _buckets 0x10, _entries 0x18, _count 0x20); Resources.RawValues is one.</summary>
    public const int DictionaryCountOffset = 0x20, ResourcesRawValuesOffset = 0x10;
    private const string DtMapItem = "Client.ViewModel.Contextes.DoomTowerMap.DoomTowerMapItemContext";
    private const string DtResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishDoomTowerDialogContext";
    private const string CcMap = "Client.ViewModel.Contextes.CursedCity.Map.CursedCityMapContext";
    private const string CcResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishCursedCityDialogContext";
    // Campaign (plan/campaign.md; from the dump 2026-10-30, not seen live yet).
    private const string MapRegionItem = "Client.ViewModel.Contextes.MapRegionItemContext";
    private const string StoryStage = "Client.ViewModel.Contextes.RegionDialog.StorylineStageContext";
    private const string StoryRegionDialog = "Client.ViewModel.Contextes.RegionDialog.StorylineRegionDialogContext";
    private const string StoryResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishStorylineDialogContext";
    private const string TavernBuilding = "Client.ViewModel.Contextes.Village.TavernBuildingContext";
    // The champion screen's Tavern button (the village's Tavern is a 3D building with no screen rect; seen 2026-10-30).
    private const string TavernButton = "Client.ViewModel.Contextes.HeroesInfoDialog.SelectedHero.TavernButtonContext";
    private const string FastRankUp = "Client.ViewModel.Contextes.FastRankUpOverlay.FastRankUpOverlayContext";
    private const string InstantUpgrade = "Client.ViewModel.Contextes.ArtifactsUpgrade.InstantUpgradeContext";
    private const string GradationSetup = "Client.ViewModel.Contextes.ArtifactsUpgrade.GradationSetupContext";
    private const string UpgradeArtifact = "Client.ViewModel.Contextes.ArtifactsUpgrade.UpgradeArtifactContext";
    private const string PowerUpOverlay = "Client.ViewModel.Contextes.ArtifactsUpgrade.ArtifactUpgradeOverlayContext";
    /// <summary>The window the instant upgrade's first press opens (ViewKey ArtifactInstantUpgradeConfirmOverlay): Continue, and a "don't ask again" box.</summary>
    public const string InstantConfirmView = "ArtifactInstantUpgradeConfirmOverlay";
    private const string RankUpGrade ="Client.ViewModel.Contextes.FastRankUpOverlay.GradeItemContext";
    private const string RankUpItem = "Client.ViewModel.Contextes.FastRankUpOverlay.HeroRankUpItemContext";
    private const string RankUpFood = "Client.ViewModel.Contextes.FastRankUpOverlay.FoodItemContext";
    private const string ShardItem = "Client.ViewModel.Contextes.PortalDialog.Summon.ShardItemContext";
    private const string SummonTab = "Client.ViewModel.Contextes.PortalDialog.Summon.SummonTabContext";
    // Clan Boss (plan/clan-boss.md; from the dump 2026-10-31).
    private const string ClanMap = "Client.ViewModel.Contextes.AllianceActivityMap.AllianceActivityMapContext";
    private const string ClanTeamDialog = "Client.ViewModel.Contextes.HeroesSelectionDialog.HeroesSelectionAllianceBossDialogContext";
    private const string ClanQuickBox = "Client.ViewModel.Contextes.HeroesSelectionDialog.QuickBattle.AllianceBossQuickBattleCheckboxContext";
    private const string ClanMapItem = "Client.ViewModel.Contextes.AllianceActivityMap.AllianceEnemyMapItemContext";
    // The Doom Tower's team screen: the stage it opened (2026-11-13: which floor a tap on the map opened).
    private const string DtSelection = "Client.ViewModel.Contextes.HeroesSelectionDialog.HeroesSelectionDoomTowerDialogContext";
    private const string StageType = "SharedModel.Meta.Stages.Stage";
    private const string ClanEnemy = "Client.ViewModel.Contextes.AllianceEnemies.EnemyItem.AllianceEnemyItemContext";
    private const string ClanResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishAllianceBossDialogContext";
    private const string ClanEnemyResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishAllianceEnemyDialogContext";
    private const string HydraResult = "Client.ViewModel.Contextes.BattleFinishDialog.BattleFinishAllianceHydraDialogContext";
    private const string ClanDialog = "Client.ViewModel.Contextes.AllianceEnemies.Dialog.AllianceEnemiesDialogContext";
    // Free rewards (plan/free-rewards.md; from the dump 2026-10-31): the village's playtime gifts.
    private const string GiftPrize = "Client.ViewModel.Contextes.HourlyGiftPrizeContext";
    private const string GiftsButton = "Client.ViewModel.Contextes.HourlyGiftsButtonContext";
    private const string IndicatorCtx = "Client.ViewModel.Contextes.IndicatorContext";
    private const string VillageHudCtx = "Client.ViewModel.Contextes.VillageHUDContext";
    private const string CvcReward = "Client.ViewModel.Contextes.CvcTournament.Tabs.Versus.CvcVersusRewardContext";
    private const string CvcButton = "Client.ViewModel.Contextes.CvcTournament.CvcTournamentButtonContext";
    private const string PassHubItem = "Client.ViewModel.Contextes.BattlePassAggregator.BattlePassAggregatorItemContext";
    private const string QuestClaimAll = "Client.ViewModel.Contextes.Quests.QuestClaimAllButtonContext";
    private const string QuestsDialog = "Client.ViewModel.Contextes.Quests.QuestsDialogContext";
    // The tab's own reward (bot round 9, 2026-11-25; Ehsan: "when you finish and claim all daily, weekly, monthly quests, for each there is a reward at the top that
    // needs to be claimed; same as Challenges"). QuestTabContext: _isCompleted (every quest of the group done), _rewardClaimed, OnClaimClick (ClaimPeriodicQuestRewardCmd,
    // only when QuestExtensions.CanClaimReward); ChallengeContext: _challengeCompleted / _partCompleted, _prizeClaimed, ClaimPrize (-> Claim, ClaimQuestRewardCmd).
    private const string QuestTab = "Client.ViewModel.Contextes.Quests.QuestTabContext";
    private const string ChallengeCtx = "Client.ViewModel.Contextes.ChallengesDialog.ChallengeContext";
    private const string ChallengeQuestCtx = "Client.ViewModel.Contextes.ChallengesDialog.ChallengeQuestContext";
    // Event rewards (bot round 17, 2026-11-25; Ehsan: claim every reward behind a red dot, events and tournaments included). The co-op events (Demon Coalition and kin)
    // list their personal and global rewards as items: a click claims one only when _available and not _collected (CooperationEventPersonalRewardContext.OnClick /
    // GlobalRewardContext.OnClick -> TakeCooperationEvent...RewardCmd, a no-op otherwise); a Conquest event milestone is _isAvailableToClaim and not _isClaimed.
    private const string CoopPersonalReward = "Client.ViewModel.Contextes.CooperationEventDialog.RewardsTab.CooperationEventPersonalRewardContext";
    private const string CoopGlobalReward = "Client.ViewModel.Contextes.CooperationEventDialog.RewardsTab.CooperationEventGlobalRewardContext";
    private const string ConquestReward = "Client.ViewModel.Contextes.ConquestEvent.BottomMenu.ConquestEventQuestRewardItemContext";
    // Tag Team Arena (plan/tag-arena.md; from the dump 2026-10-31).
    private const string TagOpponent = "Client.ViewModel.Contextes.Arena3x3Dialog.Tabs.Battle.Arena3x3BattleOpponentItemContext";
    private const string TagTab = "Client.ViewModel.Contextes.Arena3x3Dialog.Tabs.Battle.Arena3x3BattleTabContext";
    private const string MasteryNode = "Client.ViewModel.Contextes.Masteries.MasteryContext";
    private const string PitHero = "Client.ViewModel.Contextes.Academy.Tabs.TrainingCamp.Overlays.TrainingCampHeroSelectionItemContext";
    private const string TagReward = "Client.ViewModel.Contextes.BattleFinishArena3x3Dialog.BattleFinishArena3x3RewardDialogContext";
    private const string TagResult = "Client.ViewModel.Contextes.BattleFinishArena3x3Dialog.BattleFinishArena3x3DialogContext";
    private const string QuestItem = "Client.ViewModel.Contextes.Quests.QuestItemContext";
    private const string PeriodicQuest = "Client.ViewModel.Contextes.Quests.PeriodicQuestItemContext";
    private const string AdvancedQuest = "Client.ViewModel.Contextes.Quests.Advanced.AdvancedQuestsItemContext";
    // The village's Missions (the game's recommended quests; from the dump 2026-10-31).
    private const string MissionItem = "Client.ViewModel.Contextes.RecommendedQuests.RecommendedQuestItemContext";

    /// <summary>PeriodicQuestPrototypeId (from the dump): the daily, weekly and monthly quests' types.</summary>
    /// <summary>
    /// True only when the game itself prices the gift at nothing: the purchase method is a ResourcesPurchase (never BillingPurchase, never the alliance
    /// key one) and the offer has no client price (OfferExtensions.IsFree: a UserOffer's PriceId is -1, a ClientStaticOffer's PriceId is null) and no
    /// resource price (an empty Resources dictionary). Anything unreadable or unknown is not free.
    /// </summary>
    internal static bool IsFreeGift(IGameObjects g, ulong context, List<string> notes)
    {
        var method = Try(() => g.Ref(context, GiftOffer, "_purchaseMethod"), 0UL, notes, "GiftOfferContext._purchaseMethod");
        if (method == 0 || Try(() => g.ClassName(method), "", notes, null) != ResourcesPurchaseClass) return false;
        var offer = Try(() => g.Ref(context, GiftOffer, "_offer"), 0UL, notes, "GiftOfferContext._offer");
        if (offer == 0) return false;
        var cls = Try(() => g.ClassName(offer), "", notes, null);
        ulong price;
        if (cls == GiveOfferModel)
        {
            var user = Try(() => g.Ref(offer, GiveOfferModel, "_offer"), 0UL, notes, "GiveOffer._offer");
            if (user == 0 || Try(() => (int?)g.Int(user, UserOfferModel, "PriceId"), null, notes, "UserOffer.PriceId") != -1) return false;
            price = Try(() => g.Ref(user, UserOfferModel, "Price"), 0UL, notes, "UserOffer.Price");
        }
        else if (cls == StaticOfferModel)
        {
            var stat = Try(() => g.Ref(offer, StaticOfferModel, "_Offer_k__BackingField"), 0UL, notes, "StaticOffer.Offer");
            if (stat == 0) return false;
            var read = false;
            int? priceId = Try(() => { var v = g.NullableInt(stat, ClientStaticOfferModel, "PriceId"); read = true; return v; }, null, notes, "ClientStaticOffer.PriceId");
            if (!read || priceId is not null) return false;
            price = Try(() => g.Ref(stat, ClientStaticOfferModel, "Price"), 0UL, notes, "ClientStaticOffer.Price");
        }
        else return false;
        if (price == 0) return true;
        // Resources.RawValues (0x10) is read raw: raid-extractor's offsets.json already owns the Resources root key.
        if (Try(() => g.ClassName(price), "", notes, null) != "SharedModel.Meta.Account.Resources") return false;
        var raw = Try(() => g.RefAt(price, ResourcesRawValuesOffset), 0UL, notes, "Resources.RawValues");
        if (raw == 0) return true;
        return Try(() => (int?)g.IntAt(raw, DictionaryCountOffset), null, notes, "Resources.RawValues.count") == 0;
    }

    private static readonly Dictionary<int, string> QuestPrototypes = new()
    {
        [110000] = "SummonHero", [110001] = "AscendHero", [110002] = "SkillUpHero", [110003] = "LevelUpHero", [110004] = "RankUpHero",
        [110005] = "SummonThreeStarHero", [110006] = "AscendHeroToSpecificGrade", [110100] = "FightInArenaBattles", [110101] = "WinArenaBattles",
        [110102] = "ClearScenario", [110103] = "DefeatStoryBoss", [110104] = "DefeatDungeonBoss", [110200] = "PurchaseItemInMagicShop",
        [110201] = "CollectFreeShard", [110202] = "UseEnergy", [110203] = "UpgradeArtifacts", [110204] = "UpgradeArtifactsToSpecificLevel",
        [110300] = "PerformPack", [110301] = "CompleteQuests",
    };
    private static readonly string[] QuestTabs = ["Daily", "Weekly", "Monthly", "Advanced"];
    private const string IntProperty = "Client.MVVM.Base.ViewModel.Properties.IntProperty";
    private const string BoolProperty = "Client.MVVM.Base.ViewModel.Properties.BoolProperty";
    private const string StringProperty = "Client.MVVM.Base.ViewModel.Properties.StringProperty";
    private const string GemMineBuilding = "Client.ViewModel.Contextes.Village.GemMineBuildingContext";
    private const string VillageContextClass = "Client.ViewModel.Contextes.VillageContext";

    /// <summary>The Mine's state from its building context (bot round 29 fields; round 38 reaches the context through VillageContext._gemMine).</summary>
    internal static RaidActions.Autoplay.GemMineState ReadGemMine(IGameObjects g, ulong cx, List<string> notes) => new(
        Try(() => BoolValue(g, g.Ref(cx, GemMineBuilding, "_locked")), null, notes, "GemMineBuildingContext._locked"),
        Try(() => BoolValue(g, g.Ref(cx, GemMineBuilding, "_isFull")), null, notes, "GemMineBuildingContext._isFull"),
        Try(() => BoolValue(g, g.Ref(cx, GemMineBuilding, "_collectAvailable")), null, notes, "GemMineBuildingContext._collectAvailable"),
        Try(() => IntValue(g, g.Ref(cx, GemMineBuilding, "_minedGems")), null, notes, "GemMineBuildingContext._minedGems"),
        Try(() => IntValue(g, g.Ref(cx, GemMineBuilding, "_maxMinedGems")), null, notes, "GemMineBuildingContext._maxMinedGems"));

    /// <summary>The kinds Auto Play may click (each flow narrows it further; the spending ones only in a real run).</summary>
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>
    {
        "result-replay", "result-next", "result-team", "result-map",
        "village-battle", "village-inbox", "mode-arena", "arena-classic", "arena-tab", "arena-opponent", "arena-refresh", "team-start",
        "battle-auto", "battle-speed", "inbox-collect", "result-close", "mode-fw", "fw-crypt", "fw-stage", "mode-cc", "cc-level", "team-pick", "team-slot",
        "cc-difficulty", "cc-difficulty-item", "team-filter", "team-filter-vault", "filter-hide",
        "mode-dungeon", "dungeon-region", "dungeon-stage", "dungeon-difficulty", "dungeon-dropdown", "super-raid",
        "mode-campaign", "campaign-region", "village-tavern", "village-heroes", "champion-tavern", "tavern-rankup-tab", "tavern-fast-rankup", "fastrankup-grade", "fastrankup-item",
        "fastrankup-go", "fastrankup-filter", "food-filter-apply", "village-portal", "portal-shard", "portal-summon1",
        "mode-clan", "clan-quickjoin", "clan-demonlord", "clan-hydra", "clan-chimera", "clan-difficulty", "clan-quick-battle", "clan-battle", "clan-collect", "clan-continue", "clan-chests", "clan-score", "clan-chest", "live-open", "live-find", "live-register", "live-reward", "resource-add", "refill-use", "live-state", "live-phase", "live-slot", "live-confirm",
        "mode-dt", "dt-stage", "dt-final-boss", "live-badge", "pass-card", "menu-open", "menu-item", "menu-close", "reward-claim", "reward-tab", "event-card", "event-claimall", "event-close", "challenge-confirm", "wizard-next", "wizard-arrow", "mastery-tab", "mastery-open", "mastery-node", "mastery-learn", "mastery-getmax", "mastery-buy", "mastery-unlock", "village-academy", "pit-slot", "pit-hero", "pit-confirm", "dt-difficulty", "dt-difficulty-item", "battle-pause", "battle-giveup", "battle-giveup-yes", "battle-resume", "inbox-accept-loss", "village-market", "village-gems", "village-gems-spot", "village-shop", "shop-free", "shop-gift", "shop-claim", "shop-section", "shop-subtab", "village-pass", "village-challenges", "village-clan", "clan-tab", "clan-checkin", "pass-tab", "challenge-tab", "pass-claim", "market-item", "market-get", "tavern-level-tab", "tavern-hero", "tavern-deselect", "tavern-filter", "tavern-filter-apply", "fuse-cancel", "tavern-levelup", "tavern-rankup-go",
        "village-referral", "referral-getlink", "village-cvc", "cvc-tab", "cvc-claim", "cvc-reward", "cvc-status", "loyalty-claim",
        "village-gifts", "gifts-status", "battle-info", "gift-prize", "village-quests", "quest-tab", "quest-claim-all", "quest-claim", "quest-go", "quest-tab-reward", "challenge-prize", "event-reward", "event-tab", "village-missions", "mission-item",
        "arena-tag", "tag-opponent", "tag-refresh", "arena-defence-slot", "defence-save", "noaura-confirm", "tag-tab", "pit-levelup", "brew-open", "brew-grade", "brew-item", "brew-hero", "brew-upgrade", "brew-close", "ascend-tab", "ascend-max", "ascend-go", "bg-result", "bg-running", "autoclimb-checkbox",
        "auto-equip", "auto-equip-continue", "powerup-instant", "powerup-dropdown", "powerup-gradation-item", "powerup-instant-continue",
    };

    /// <summary>The reward's state in a target's note: "ready" only when the group is done and the reward not yet claimed; unknown flags are "unknown", never ready.</summary>
    public static string TabRewardNote(bool? done, bool? claimed) =>
        claimed == true ? "claimed" : done == true && claimed == false ? "ready" : done == false ? "not ready" : "unknown";

    /// <summary>
    /// The one clickable element of a quests tab / challenge outside its quest rows that is the group's reward: bound to its claim command or named like a
    /// claim, reward, prize or chest, and not a Claim all, an info, close or tab button. Null when none or when several different ones claim it.
    /// </summary>
    public static UiNode? TabRewardButtons(IReadOnlyList<UiNode> clickable)
    {
        var hits = clickable.Where(x => !TabRewardAvoid().IsMatch(x.Name) && (TabRewardName().IsMatch(x.Name) || x.BindingPath is { } b && TabRewardBinding().IsMatch(b))).ToList();
        if (hits.Count <= 1) return hits.FirstOrDefault();
        var bound = hits.Where(x => x.BindingPath is { } b && TabRewardBinding().IsMatch(b)).ToList();
        return bound.Count == 1 ? bound[0] : null;
    }

    [GeneratedRegex(@"Claim|Reward|Prize|Chest|Collect|Gift", RegexOptions.IgnoreCase)] private static partial Regex TabRewardName();
    [GeneratedRegex(@"^(OnClaimClick|ClaimPrize|Claim)$|ClaimClick|ClaimPrize", RegexOptions.IgnoreCase)] private static partial Regex TabRewardBinding();
    [GeneratedRegex(@"ClaimAll|CollectAll|Info|Close|Back|Tab|Help|Faq|Go|Buy|Skip", RegexOptions.IgnoreCase)] private static partial Regex TabRewardAvoid();

    /// <summary>The picker header's Auto-Equip element (docs/READING-THE-GAME.md; the game's QuickEquipContext.OnQuickEquipClick).</summary>
    public const string AutoEquipButtonName = "QuickEquipButton";

    /// <summary>The view Auto-Equip opens when it would swap out worn pieces (the dump's QuickEquipSwapConfirmOverlayContext; its only command is OnContinue).</summary>
    public const string AutoEquipConfirmView = "QuickEquipSwapConfirmOverlay";

    /// <summary>The picker tab an Auto-Equip element belongs to, from its path ("accessories" / "artifacts"); null when the path names neither (the flow then checks the pieces listed).</summary>
    public static string? AutoEquipTab(string path) =>
        path.Contains("Accessor", StringComparison.OrdinalIgnoreCase) ? "accessories" : path.Contains("Artifact", StringComparison.OrdinalIgnoreCase) ? "artifacts" : null;

    /// <summary>The confirmation's Continue: named or bound as Continue (the context's OnContinue), never a Cancel or a close.</summary>
    public static bool IsAutoEquipContinue(string name, string? binding) =>
        (name.Contains("Continue", StringComparison.OrdinalIgnoreCase) || binding?.Contains("Continue", StringComparison.OrdinalIgnoreCase) == true)
        && !name.Contains("Cancel", StringComparison.OrdinalIgnoreCase) && !name.Contains("Close", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Doom Tower's team screen (game 11.95).</summary>
    public const string DoomTowerTeamView = "DoomTowerHeroesSelectionDialog";

    [GeneratedRegex(@"Vault|Storage", RegexOptions.IgnoreCase)] private static partial Regex VaultName();
    [GeneratedRegex(@"SuperRaid|DoubleRun|MultiRun", RegexOptions.IgnoreCase)] private static partial Regex SuperRaidName();
    [GeneratedRegex(@"Normal|Hard|Brutal|Nightmare", RegexOptions.IgnoreCase)] private static partial Regex DifficultyName();

    [GeneratedRegex(@"^Item (\d+): ?(.*)$")] private static partial Regex DropdownItem();
    [GeneratedRegex(@"^(Continue|Confirm|Ok|OkButton)(Button)?(_h)?$", RegexOptions.IgnoreCase)] private static partial Regex InstantContinueName();
    [GeneratedRegex(@"^Region(\d+)$")] private static partial Regex ChapterPoint();

    [GeneratedRegex(@"Battle|Start|Fight|Attack", RegexOptions.IgnoreCase)] private static partial Regex FightName();
    [GeneratedRegex(@"Confirm|Ready|Accept|Start", RegexOptions.IgnoreCase)] private static partial Regex ConfirmName();
    [GeneratedRegex(@"Info|Avatar|Profile|Hero|Skin|Preset|Auto|Relic|Filter|Sort|Result|Stop", RegexOptions.IgnoreCase)] private static partial Regex NotFightName();
    [GeneratedRegex(@"Refresh|Update|Reload", RegexOptions.IgnoreCase)] private static partial Regex RefreshName();
    [GeneratedRegex(@"Collect|Claim|Take|Get|Receive|Accept", RegexOptions.IgnoreCase)] private static partial Regex CollectName();
    [GeneratedRegex(@"AutoClimb|BackgroundBattle(Start|Run)|StartBackground", RegexOptions.IgnoreCase)] private static partial Regex BackgroundStartName();
    [GeneratedRegex(@"Auto", RegexOptions.IgnoreCase)] private static partial Regex AutoName();
    [GeneratedRegex(@"Speed", RegexOptions.IgnoreCase)] private static partial Regex SpeedName();
    [GeneratedRegex(@"RankUp|Rank_Up|Upgrade|Confirm", RegexOptions.IgnoreCase)] private static partial Regex RankUpName();
    [GeneratedRegex(@"Fast|Filter|Info|Faq|Close|Back|Help|Grade|Hero|Food|Avatar", RegexOptions.IgnoreCase)] private static partial Regex NotRankUpName();
    [GeneratedRegex(@"Single|Summon_?1|x1\b|One|Summon$|SummonButton", RegexOptions.IgnoreCase)] private static partial Regex SummonOneName();
    [GeneratedRegex(@"Multi|x10|10|Drop|Rate|Info|Dust|Event|Shard", RegexOptions.IgnoreCase)] private static partial Regex NotSummonOneName();
    [GeneratedRegex(@"Repeat|Multi|Climb|Settings", RegexOptions.IgnoreCase)] private static partial Regex NotAutoName();

    public static PlayScan Scan(UiTree t, IGameObjects g)
    {
        var nodes = t.Nodes;
        var targets = new List<UiTarget>();
        var notes = new List<string>();
        ArenaBoardRead? arena = null;
        bool? auto = null;
        ArenaResultRead? result = null;
        var hud = new List<HudResource>();
        var inbox = new List<InboxEntry>();
        List<CryptRead>? crypts = null;
        List<StageRead>? stages = null;
        List<int>? team = null;
        int? teamSlots = null;
        int? towerStage = null;
        List<CcMapRead>? ccLevels = null;
        List<TeamPickRead>? picks = null;
        PveResultRead? pve = null;
        int? ccDifficulty = null;
        List<RankUpItemRead>? rankUps = null;
        int? selectedShard = null;
        string? clanDamage = null;
        int? questTab = null;
        var quests = new List<RaidExtractor.Autoplay.QuestRead>();

        IEnumerable<UiNode> Below(int i)
        {
            for (var k = i + 1; k < nodes.Count && nodes[k].Depth > nodes[i].Depth; k++) yield return nodes[k];
        }
        IEnumerable<UiNode> SelfAndBelow(int i) => new[] { nodes[i] }.Concat(Below(i));

        // Whether an ancestor of nodes[i] is bound to this path (the nodes before i that are shallower, nearest first).
        bool UnderBinding(int i, string binding)
        {
            var depth = nodes[i].Depth;
            for (var k = i - 1; k >= 0 && depth > 0; k--)
                if (nodes[k].Depth < depth)
                {
                    if (nodes[k].BindingPath == binding) return true;
                    depth = nodes[k].Depth;
                }
            return false;
        }

        // The one clickable element of a context (its own Button, else the first below), as the gear targets take it.
        UiNode? Own(int i) => SelfAndBelow(i).FirstOrDefault(c => c.Interactable is not null && c.ActiveInHierarchy) ?? SelfAndBelow(i).FirstOrDefault(c => c.Interactable is not null);

        // The button among several whose name (or binding) says what it does; null with a note when that is not exactly one.
        (UiNode? Button, string? Note) Named(int i, Regex want, Regex? avoid)
        {
            var all = SelfAndBelow(i).Where(c => c.Interactable is not null && c.ActiveInHierarchy).ToList();
            bool Says(UiNode c, Regex r) => r.IsMatch(c.Name) || c.BindingPath is { } b && r.IsMatch(b);
            var named = all.Where(c => Says(c, want) && (avoid is null || !Says(c, avoid))).ToList();
            if (named.Count == 1) return (named[0], null);
            if (named.Count == 0 && all.Count == 1) return (all[0], "the only button there");
            return (null, $"{named.Count} of {all.Count} buttons match ({string.Join(", ", all.Select(c => c.Name + (c.BindingPath is { } b ? $" [{b}]" : "")).Distinct().Take(10))})");
        }

        // The upgrade screen's "upgrade to" dropdown (the game's LevelUpGradation: 0 = +16, 1 = +12, 2 = +8, 3 = +4, 4 = next level; GradationSetupContext._gradation
        // holds the one set) and, while it is open, its items ("Item <index>: <text>"). Opening it and picking an item only set the level.
        void AddPowerUpTargets()
        {
            // The dropdown and the instant box are bound by path ('GradationSetupContext', 'UpgradeContext.InstantUpgradeContext'; seen live 2026-12-03):
            // no node carries their contexts, so they are read through the screen's own context (overlay._upgradeContext._gradationSetup / _instantUpgradeContext).
            ulong upgrade = 0;
            foreach (var n in nodes.Where(n => n.Context?.Class == PowerUpOverlay).Take(1))
                upgrade = Try(() => g.Ref(n.Context!.Address, PowerUpOverlay, "_upgradeContext"), 0UL, notes, "ArtifactUpgradeOverlayContext._upgradeContext");
            int? gradation = null;
            var gradationCx = upgrade == 0 ? 0 : Try(() => g.Ref(upgrade, UpgradeArtifact, "_gradationSetup"), 0UL, notes, "UpgradeArtifactContext._gradationSetup");
            if (gradationCx != 0)
                gradation = Try(() => IntValue(g, g.Ref(gradationCx, GradationSetup, "_gradation")), null, notes, "GradationSetupContext._gradation");
            foreach (var n in nodes.Where(n => n.Context?.Class == GradationSetup))
                gradation ??= Try(() => IntValue(g, g.Ref(n.Context!.Address, GradationSetup, "_gradation")), null, notes, "GradationSetupContext._gradation");

            // The "instant upgrade" box: InstantUpgrade_h/Checkbox (click event, no Selectable). Its On_h/Check stay active when off (alpha tween), so the state
            // is the context's _enabled; Locked_h shows the account-level lock.
            var instantCx = upgrade == 0 ? 0 : Try(() => g.Ref(upgrade, UpgradeArtifact, "_instantUpgradeContext"), 0UL, notes, "UpgradeArtifactContext._instantUpgradeContext");
            foreach (var x in nodes.Where(x => x.Name == "Checkbox" && x.ActiveInHierarchy && x.Screen is not null
                && x.Path.Contains("/InstantUpgrade_h/", StringComparison.Ordinal)).Take(1))
            {
                bool? enabled = null, locked = null, feature = null;
                if (instantCx != 0)
                {
                    enabled = Try(() => BoolValue(g, g.Ref(instantCx, InstantUpgrade, "_enabled")), null, notes, "InstantUpgradeContext._enabled");
                    locked = Try(() => BoolValue(g, g.Ref(instantCx, InstantUpgrade, "_locked")), null, notes, "InstantUpgradeContext._locked");
                    feature = Try(() => BoolValue(g, g.Ref(instantCx, InstantUpgrade, "_featureEnabled")), null, notes, "InstantUpgradeContext._featureEnabled");
                }
                var lockShown = nodes.Any(y => y.Name == "Locked_h" && y.ActiveInHierarchy && y.Path.StartsWith(x.Path + "/", StringComparison.Ordinal));
                var state = locked == true || feature == false || lockShown ? "locked" : enabled switch { true => "on", false => "off", _ => "unknown" };
                targets.Add(new UiTarget("powerup-instant", "upgrade screen: Instant upgrade box", null, t.View, x.Screen, true, true, x.FullyVisible, false, x.Path, state,
                    ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
            }
            var note = gradation is { } gv ? $"gradation {gv}" : "gradation unknown";
            foreach (var x in nodes.Where(x => x.Name == "Dropdown" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                && x.Path.Contains("/LevelUpGradationDropdown_h/", StringComparison.Ordinal)).Take(1))
                targets.Add(Make("powerup-dropdown", "upgrade screen: upgrade-to dropdown", x, x, note));
            foreach (var x in nodes.Where(x => x.Screen is not null && x.ActiveInHierarchy))
                if (DropdownItem().Match(x.Name) is { Success: true } m)
                    targets.Add(Make("powerup-gradation-item", $"upgrade screen: dropdown item {m.Groups[1].Value} ({m.Groups[2].Value})", x, x, m.Groups[2].Value,
                        id: int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
        }

        UiTarget Make(string kind, string name, UiNode owner, UiNode? button, string? note, int? id = null, long? key = null)
        {
            var b = button ?? owner;
            return new UiTarget(kind, name, id, t.View, b.Screen, owner.ActiveInHierarchy && b.ActiveInHierarchy, button?.Interactable, b.FullyVisible,
                Forbidden: false, b.Path, note, ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight, Key: key);
        }

        // Pass 1: contexts that point at other elements (the arena map's classic arena item, the alliance map's Demon Lord).
        ulong classic = 0, demonLord = 0, hydra = 0;
        foreach (var n in nodes.Where(n => n.Context?.Class == ClanMap))
        {
            demonLord = Try(() => g.Ref(n.Context!.Address, ClanMap, "_demonLord"), 0UL, notes, "AllianceActivityMapContext._demonLord");
            hydra = Try(() => g.Ref(n.Context!.Address, ClanMap, "_hydra"), 0UL, notes, "AllianceActivityMapContext._hydra");
        }
        ulong tagItem = 0;
        foreach (var n in nodes.Where(n => n.Context?.Class == ArenaMap))
        {
            classic = Try(() => g.Ref(n.Context!.Address, ArenaMap, "_arena1x1"), 0UL, notes, "ArenaMapContext._arena1x1");
            tagItem = Try(() => g.Ref(n.Context!.Address, ArenaMap, "_arena3x3"), 0UL, notes, "ArenaMapContext._arena3x3");
        }
        List<(int Node, string? Note)>? passHub = null;
        List<ArenaRow>? tagRows = null;
        bool? tagFree = null;
        string? tagFreeText = null;

        List<ArenaRow>? rows = null;
        bool? free = null, loading = null;
        string? freeText = null;
        int? tab = null;
        // Cursed City's difficulty dropdown (bottom left of the map's HUD; seen 2026-10-29 as "Dropdown", no context) and, while it is
        // open, its items (Unity names them "Item <index>: <text>").
        // A team screen's champion filter (HeroFilterButton, binding 'Filter'; Ehsan 2026-10-30: its "include Master / Reserve Vault"
        // boxes make the list far longer) and, while its panel is open, the vault toggles (on or off in the note).
        for (var i = 0; i < nodes.Count; i++)
        {
            var x = nodes[i];
            if (PlayTargets.IsTeamView(t.View) && x.Name == "HeroFilterButton" && x.Screen is not null)
                targets.Add(Make("team-filter", "team screen: champion filter", x, x, null));
            else if (x.IsOn is not null && x.ActiveInHierarchy && x.Screen is not null && VaultName().IsMatch(x.Path)
                && x.Path.Contains("Filter", StringComparison.OrdinalIgnoreCase) && !x.Path.Contains("Avatar", StringComparison.OrdinalIgnoreCase))
                targets.Add(Make("team-filter-vault", $"filter: {x.Name} ({x.Path})", x, x, x.IsOn == true ? "on" : "off"));
        }
        // A team screen's Super Raid box (the game's DoubleRun; the FW team screen shows "SUPER RAIDS" with a check box; names to confirm
        // live) and a dungeon's Normal / Hard switch: toggles, on or off in the note.
        for (var i = 0; i < nodes.Count; i++)
        {
            var x = nodes[i];
            if (x.IsOn is null || !x.ActiveInHierarchy || x.Screen is null) continue;
            if (PlayTargets.IsTeamView(t.View) && SuperRaidName().IsMatch(x.Path))
                targets.Add(Make("super-raid", $"team screen: Super Raid ({x.Name})", x, x, x.IsOn == true ? "on" : "off"));
            else if (t.View.Contains("Dungeon", StringComparison.Ordinal) && DifficultyName().Match(x.Path) is { Success: true } dm)
                targets.Add(Make("dungeon-difficulty", $"dungeon: {dm.Value} ({x.Name})", x, x, $"{dm.Value} {(x.IsOn == true ? "on" : "off")}"));
        }
        // The Clan Boss team screen's QUICK BATTLE box (owner 2026-12-10: "always untick quick battle unless we are sure we will pass one key"; 10 Dec 01:54 a
        // Nightmare key went on a Quick Battle the box was left ticked for): its tick is the dialog context's _quickBattleCheckbox._active, the box is the
        // QuickBattleCheckbox_h node (seen in the 1 Nov screen dumps). The note is "on", "off", or "unknown" when the tick cannot be read.
        foreach (var n in nodes.Where(n => n.Context?.Class == ClanTeamDialog).Take(1))
        {
            var box = Try(() => g.Ref(n.Context!.Address, ClanTeamDialog, "_quickBattleCheckbox"), 0UL, notes, "HeroesSelectionAllianceBossDialogContext._quickBattleCheckbox");
            var on = box == 0 ? null : Try(() => BoolValue(g, g.Ref(box, ClanQuickBox, "_active")), null, notes, "AllianceBossQuickBattleCheckboxContext._active");
            var locked = box == 0 ? null : Try(() => BoolValue(g, g.Ref(box, ClanQuickBox, "_locked")), null, notes, "AllianceBossQuickBattleCheckboxContext._locked");
            // The click goes to its Checkbox child (a PointerClickEvent, no Selectable; 28x28 at the box's left, 21 Nov UI tree): 10 Dec 13:37 "not interactable" on
            // the parent, then 16:53 a tap on the parent's middle hit the words and changed nothing. Clickable as such, like the instant-upgrade box.
            if (nodes.FirstOrDefault(x => x.Name == "QuickBattleCheckbox_h" && x.ActiveInHierarchy && x.Screen is not null) is { } node
                && nodes.FirstOrDefault(x => x.Name == "Checkbox" && x.ActiveInHierarchy && x.Screen is not null && x.Path.StartsWith(node.Path + "/", StringComparison.Ordinal)) is { Screen: { } r } check)
                targets.Add(new UiTarget("clan-quick-battle", $"clan team screen: Quick Battle box{(locked == true ? " (locked)" : "")}", null, t.View,
                    r, true, true, check.FullyVisible, false, check.Path, on is null ? "unknown" : on.Value ? "on" : "off",
                    ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        }
        // A Campaign chapter's stage list (StorylineRegionDialogContext; its difficulty is a Dropdown like the dungeons').
        var storyDialog = nodes.Any(x => x.Context?.Class == StoryRegionDialog);
        // The open list may be built outside the HUD's view (Unity puts it under the canvas): its items are looked for in every view.
        for (var i = 0; i < nodes.Count; i++)
            {
                if (t.View == PlayTargets.CcHudView && nodes[i].Name == "Dropdown" && nodes[i].Screen is not null)
                    targets.Add(Make("cc-difficulty", "cursed city: difficulty dropdown", nodes[i], nodes[i], null));
                // A dungeon's difficulty dropdown (bottom left of DungeonsDialog, under the set list; seen live 2026-10-30); its open
                // items are the same "Item <index>: <text>" kind as Cursed City's.
                else if ((t.View is DungeonsDialogView or "MapHUD" || storyDialog) && nodes[i].Name == "Dropdown" && nodes[i].Screen is not null)
                    targets.Add(Make("dungeon-dropdown", "dungeon: difficulty dropdown", nodes[i], nodes[i], null));
                else if (DropdownItem().Match(nodes[i].Name) is { Success: true } m && nodes[i].Screen is not null && t.View != UiState.PowerUpView)
                    targets.Add(Make("cc-difficulty-item", $"cursed city: difficulty {m.Groups[2].Value}", nodes[i], nodes[i], m.Groups[2].Value,
                        id: int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
            }
        if (t.View == UiState.PowerUpView) AddPowerUpTargets();
        // The window the first instant press opens: its Continue, found as the one active button named Continue / OK (never its "don't ask again" box).
        if (t.View == InstantConfirmView
            && nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && InstantContinueName().IsMatch(x.Name)).ToList() is [var cont])
            targets.Add(Make("powerup-instant-continue", "instant upgrade confirmation: Continue", cont, cont, null));
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var c = n.Context;
            if (c is null) continue;
            switch (c.Class)
            {
                case CcMap:
                    // DifficultyId? (1 Normal, 2 Hard, 3 Brutal): the difficulty the map shows.
                    ccDifficulty = Try(() => g.NullableInt(c.Address, CcMap, "_currentDifficultly"), null, notes, "CursedCityMapContext._currentDifficultly");
                    break;
                case BattleMapButton:
                    targets.Add(Make("village-battle", "village: Battle", n, Own(i), null));
                    break;
                case InboxButton:
                    targets.Add(Make("village-inbox", "village: Inbox", n, Own(i), null));
                    break;
                case ArenaModes:
                    targets.Add(Make("mode-arena", "battle menu: Arena", n, Own(i), null));
                    break;
                case ArenaMapItem when classic != 0 && c.Address == classic:
                    targets.Add(Make("arena-classic", "arena map: Classic Arena", n, Own(i), null));
                    break;
                case ArenaMapItem when tagItem != 0 && c.Address == tagItem:
                    targets.Add(Make("arena-tag", "arena map: Tag Team Arena", n, Own(i), null));
                    break;
                case TagTab:
                {
                    tagFree = Try(() => BoolValue(g, g.Ref(c.Address, TagTab, "_freeRefreshAvailable")), null, notes, "Arena3x3BattleTabContext._freeRefreshAvailable");
                    tagFreeText = Try(() => StringValue(g, g.Ref(c.Address, TagTab, "_freeRefreshTimeLeft")), null, notes, "Arena3x3BattleTabContext._freeRefreshTimeLeft");
                    // The free refresh as the Classic Arena's (FreeResfreshAvailable_h's BTN_1; to confirm live); the paid one is never clicked.
                    // The refresh is the tab's "BTN_1" above the opponent rows (seen 2026-10-31, top right); it is clicked only while
                    // _freeRefreshAvailable says free (checked again right before the click), so the paid refresh is never pressed.
                    var rowsTop = SelfAndBelow(i).Where(x => x.Context?.Class == TagOpponent && x.Screen is not null).Select(x => x.Screen!.Value.Y).DefaultIfEmpty(float.MaxValue).Min();
                    var tagFreeButtons = SelfAndBelow(i).Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Name == "BTN_1" && x.Screen is { } sr && sr.Y < rowsTop
                        && tagFree == true).ToList();
                    targets.Add(Make("tag-refresh", "tag arena: Refresh (free)", n, tagFreeButtons.Count == 1 ? tagFreeButtons[0] : null,
                        (tagFree == true ? "free now" : "not free now") + (tagFreeButtons.Count == 1 ? "" : $"; {tagFreeButtons.Count} free refresh buttons shown")));
                    foreach (var paid in SelfAndBelow(i).Where(x => x.Interactable is not null && x.Path.Contains("FreeResfreshNotAvailable", StringComparison.Ordinal)))
                        targets.Add(Make("forbidden", "tag arena: paid refresh (gems, never)", paid, paid, null) with { Forbidden = true });
                    tagRows ??= [];
                    break;
                }
                case TagOpponent:
                {
                    var o = Try(() => g.Ref(c.Address, TagOpponent, "_arenaOpponent"), 0UL, notes, "Arena3x3BattleOpponentItemContext._arenaOpponent");
                    if (o == 0) break;
                    var id = Try(() => g.Long(o, Opponent, "UserId"), 0L, notes, "ArenaOpponent.UserId");
                    if (id == 0) break;
                    var name = Try(() => g.String(o, Opponent, "Name"), null, notes, "ArenaOpponent.Name");
                    var teamText = Try(() => StringValue(g, g.Ref(c.Address, TagOpponent, "_teamPower")), null, notes, "Arena3x3BattleOpponentItemContext._teamPower");
                    var power = RaidExtractor.Autoplay.GameText.Power(teamText) is { } tp ? (int)tp : 0;
                    var status = Try(() => IntValue(g, g.Ref(c.Address, TagOpponent, "_opponentStatusId")), null, notes, "Arena3x3BattleOpponentItemContext._opponentStatusId")
                        ?? Try(() => g.Int(o, Opponent, "Status"), -1, notes, "ArenaOpponent.Status");
                    var quarantine = Try(() => BoolValue(g, g.Ref(c.Address, TagOpponent, "_onQuarantine")), null, notes, "Arena3x3BattleOpponentItemContext._onQuarantine") == true;
                    var (button, why) = Named(i, FightName(), NotFightName());
                    var target = Make("tag-opponent", $"tag arena: Battle {name ?? "?"} ({power:N0})", n, button,
                        $"user {id}, teams power {power:N0}, status {status}" + (why is null ? "" : "; " + why), key: id);
                    targets.Add(target);
                    (tagRows ??= []).Add(new ArenaRow(id, name, power, status, button is not null && !quarantine, quarantine, teamText, target));
                    break;
                }
                case ArenaDialog:
                    tab = Try(() => IntValue(g, g.Ref(c.Address, ArenaDialog, "_tabIndex")), null, notes, "ArenaDialogContext._tabIndex");
                    break;
                case BattleTab:
                {
                    free = Try(() => BoolValue(g, g.Ref(c.Address, BattleTab, "_freeRefreshAvailable")), null, notes, "ArenaBattleTabContext._freeRefreshAvailable");
                    loading = Try(() => BoolValue(g, g.Ref(c.Address, BattleTab, "_isLoading")), null, notes, "ArenaBattleTabContext._isLoading");
                    freeText = Try(() => StringValue(g, g.Ref(c.Address, BattleTab, "_freeRefreshTimeLeft")), null, notes, "ArenaBattleTabContext._freeRefreshTimeLeft");
                    // The refresh (seen 2026-10-29): RefreshBlock/FreeResfreshAvailable_h/BTN_1 is the free one (the game's spelling);
                    // RefreshBlock/FreeResfreshNotAvailable_h/BTN_1_MultiResources_1Row is the paid one (gems): never clicked.
                    var freeButtons = SelfAndBelow(i).Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Name == "BTN_1"
                        && x.Path.Contains("/FreeResfreshAvailable_h/", StringComparison.Ordinal)).ToList();
                    targets.Add(Make("arena-refresh", "arena: Refresh (free)", n, freeButtons.Count == 1 ? freeButtons[0] : null,
                        (free == true ? "free now" : "not free now") + (freeButtons.Count == 1 ? "" : $"; {freeButtons.Count} free refresh buttons shown")));
                    foreach (var paid in SelfAndBelow(i).Where(x => x.Interactable is not null && x.Path.Contains("/FreeResfreshNotAvailable_h/", StringComparison.Ordinal)))
                        targets.Add(Make("forbidden", "arena: paid refresh (gems, never)", paid, paid, null) with { Forbidden = true });
                    rows ??= [];
                    break;
                }
                case CurrentOpponent:
                {
                    var o = Try(() => g.Ref(c.Address, CurrentOpponent, "_opponent"), 0UL, notes, "CurrentOpponentContext._opponent");
                    if (o == 0) break; // an empty pooled row
                    var id = Try(() => g.Long(o, Opponent, "UserId"), 0L, notes, "ArenaOpponent.UserId");
                    if (id == 0) break;
                    var name = Try(() => g.String(o, Opponent, "Name"), null, notes, "ArenaOpponent.Name");
                    // The arena team's power is the row's text ("198.04K"); ArenaOpponent.TotalPower is the whole account (seen 2026-10-29).
                    var accountPower = Try(() => g.Int(o, Opponent, "TotalPower"), 0, notes, "ArenaOpponent.TotalPower");
                    var teamText = Try(() => StringValue(g, g.Ref(c.Address, CurrentOpponent, "_teamPower")), null, notes, "CurrentOpponentContext._teamPower");
                    var power = RaidExtractor.Autoplay.GameText.Power(teamText) is { } tp ? (int)tp : 0;
                    var status = Try(() => g.Int(o, Opponent, "Status"), -1, notes, "ArenaOpponent.Status");
                    var playable = Try(() => BoolValue(g, g.Ref(c.Address, CurrentOpponent, "_playable")), null, notes, "CurrentOpponentContext._playable") == true;
                    var quarantine = Try(() => BoolValue(g, g.Ref(c.Address, CurrentOpponent, "_onQuarantine")), null, notes, "CurrentOpponentContext._onQuarantine") == true;
                    var (button, why) = Named(i, FightName(), NotFightName());
                    var (oppTeam, teamCp) = ReadOpponentTeam(g, o, notes);
                    var target = Make("arena-opponent", $"arena: Battle {name ?? "?"} ({power:N0})", n, button,
                        $"user {id}, team power {power:N0} (account {accountPower:N0}), status {status}, {(playable ? "playable" : "not playable")}" + (why is null ? "" : "; " + why), key: id);
                    targets.Add(target);
                    rows ??= [];
                    rows.Add(new ArenaRow(id, name, power, status, playable, quarantine, teamText, target, oppTeam, teamCp, ReadLeaderSlot(g, o, notes)));
                    break;
                }
                case FwRegionItem:
                {
                    var id = Try(() => IntValue(g, g.Ref(c.Address, FwRegionItem, "_id")), null, notes, "FractionWarsRegionItemContext._id");
                    if (id is not { } fid) break;
                    var name = Try(() => StringValue(g, g.Ref(c.Address, FwRegionItem, "_name")), null, notes, "FractionWarsRegionItemContext._name");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, FwRegionItem, "_regionState")), null, notes, "FractionWarsRegionItemContext._regionState");
                    var keys = Try(() => StringValue(g, g.Ref(c.Address, FwRegionItem, "_resourceCount")), null, notes, "FractionWarsRegionItemContext._resourceCount");
                    var info = Try(() => StringValue(g, g.Ref(c.Address, FwRegionItem, "_openInfo")), null, notes, "FractionWarsRegionItemContext._openInfo");
                    var target = Make("fw-crypt", $"faction wars map: {name ?? fid.ToString(System.Globalization.CultureInfo.InvariantCulture)}", n, Own(i),
                        $"faction {fid} ({g.EnumName("SharedModel.Meta.Heroes.HeroFraction", fid)}), state {state}, keys \"{keys}\", \"{info}\"", id: fid);
                    targets.Add(target);
                    (crypts ??= []).Add(new CryptRead(fid, name, state, keys, info, target));
                    break;
                }
                case FwStage:
                {
                    var id = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_id")), null, notes, "StageContext._id");
                    if (id is not { } sid || sid <= 0) break;
                    var name = Try(() => StringValue(g, g.Ref(c.Address, StageCtx, "_name")), null, notes, "StageContext._name");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_state")), null, notes, "StageContext._state");
                    var buttonState = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_buttonState")), null, notes, "StageContext._buttonState");
                    var (button, why) = Named(i, FightName(), NotFightName());
                    var target = Make("fw-stage", $"crypt: {name ?? $"stage {sid}"}", n, button, $"stage id {sid}, state {state}, button state {buttonState}" + (why is null ? "" : "; " + why), id: sid);
                    targets.Add(target);
                    (stages ??= []).Add(new StageRead(sid, name, state, buttonState, target));
                    break;
                }
                case DungeonRegionItem:
                {
                    // A dungeon's tile on the dungeon map: the region it opens (RegionTypeId, e.g. 206 Dragon's Lair) and its name.
                    var rid = Try(() => (int?)g.Int(c.Address, DungeonRegionItem, "_setRegionTypeId"), null, notes, "DungeonRegionItemContext._setRegionTypeId");
                    if (rid is not > 0) break;
                    var name = Try(() => StringValue(g, g.Ref(c.Address, DungeonRegionItem, "_regionName")), null, notes, "DungeonRegionItemContext._regionName");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, DungeonRegionItem, "_regionState")), null, notes, "DungeonRegionItemContext._regionState");
                    targets.Add(Make("dungeon-region", $"dungeons: {name ?? g.EnumName("SharedModel.Meta.Stages.RegionTypeId", rid.Value)}", n, Own(i),
                        $"region {rid} ({g.EnumName("SharedModel.Meta.Stages.RegionTypeId", rid.Value)}), state {state}", id: rid));
                    break;
                }
                case DungeonStage:
                {
                    // A dungeon's stage row: a StageContext like Faction Wars' (id, name, state, its battle button).
                    var id = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_id")), null, notes, "StageContext._id");
                    if (id is not { } sid || sid <= 0) break;
                    var name = Try(() => StringValue(g, g.Ref(c.Address, StageCtx, "_name")), null, notes, "StageContext._name");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_state")), null, notes, "StageContext._state");
                    var buttonState = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_buttonState")), null, notes, "StageContext._buttonState");
                    var (button, why) = Named(i, FightName(), NotFightName());
                    var target = Make("dungeon-stage", $"dungeon: {name ?? $"stage {sid}"}", n, button, $"stage id {sid}, state {state}, button state {buttonState}" + (why is null ? "" : "; " + why), id: sid);
                    targets.Add(target);
                    (stages ??= []).Add(new StageRead(sid, name, state, buttonState, target));
                    break;
                }
                case ClanMapItem when demonLord != 0 && c.Address == demonLord:
                    targets.Add(Make("clan-demonlord", "clan: Demon Lord", n, Own(i), null));
                    break;
                case ClanMapItem when hydra != 0 && c.Address == hydra:
                    targets.Add(Make("clan-hydra", "clan: Hydra", n, Own(i), null));
                    break;
                case LiveBattleTab:
                {
                    // Find Opponent: enabled by the game only with a token.
                    var enabled = Try(() => BoolValue(g, g.Ref(c.Address, LiveBattleTab, "_battleButtonEnabled")), null, notes, "LiveArenaBattleTabContext._battleButtonEnabled");
                    foreach (var x in SelfAndBelow(i).Where(x => x.Name == "BattleButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                        targets.Add(Make("live-find", "live arena: Find Opponent", x, x, enabled == true ? "enabled" : "not enabled"));
                    // Its rewards (Ehsan 2026-11-10: "you dont collect the rewards for live arena ... there are two types of quests, live arena quest and
                    // progress quest"): the quest panel's progress and daily rewards and each daily-wins chest show an active Available_h (a glow) while
                    // ready, OwnedState_h once taken (seen in the 2026-11-03 tree); the progress reward also puts its Collect button where Battle is.
                    // The glow is not the button (2026-11-12: every reward read "not interactable" and none was ever taken): the click goes to the
                    // nearest clickable element above it (BaseReward_h, Reward_h, the wins chest's Base).
                    foreach (var x in SelfAndBelow(i).Where(x => x.Name == "Available_h" && x.ActiveInHierarchy && x.Screen is { Width: > 0 }))
                    {
                        var button = SelfAndBelow(i).Where(n => n.Interactable is not null && x.Path.StartsWith(n.Path + "/", StringComparison.Ordinal))
                            .OrderByDescending(n => n.Path.Length).FirstOrDefault();
                        targets.Add(Make("live-reward", $"live arena: reward ready ({x.Path.Split('/').Reverse().Skip(1).FirstOrDefault(p => p is "RegularQuest" or "DailyQuest" or "0" or "1" or "2" or "3" or "4") ?? "quest"})", x, button ?? x, null));
                    }
                    foreach (var x in SelfAndBelow(i).Where(x => x.Name == "CollectRegularRewardButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                        targets.Add(Make("live-reward", "live arena: Collect (the progress reward)", x, x, null));
                    break;
                }
                case LiveRegisterButton:
                {
                    // The win-streak overlay's Register (Ehsan 2026-11-20: always sign up when there is a ticket). Its price is the ticket alone by the
                    // game's own code (Cost; a missing ticket only notifies, never offers gems); _dontAskAgain on the overlay is never a target.
                    if (Own(i) is { } reg) targets.Add(Make("live-register", "live arena win streak: Register (the ticket)", n, reg, null));
                    break;
                }
                case LiveSchedule:
                {
                    var open = Try(() => BoolValue(g, g.Ref(c.Address, LiveSchedule, "_active")), null, notes, "LiveArenaCurrentScheduleContext._active");
                    targets.Add(Make("live-state", "live arena: hours", n, Own(i), open == true ? "active" : "closed"));
                    break;
                }
                case LiveDraftDialog:
                {
                    // The draft's state hangs off the dialog, no element is bound to it (recorded 2026-11-03).
                    var state = Try(() => g.Ref(c.Address, LiveDraftDialog, "_phase"), 0UL, notes, "LiveArenaDraftDialogContext._phase");
                    if (state == 0) break;
                    var phaseName = Try(() => StringValue(g, g.Ref(state, LiveDraftState, "_phaseName")), null, notes, "IterativeHeroSelectionStateContext._phaseName");
                    var mine = Try(() => BoolValue(g, g.Ref(state, LiveDraftState, "_isPlayerTurn")), null, notes, "IterativeHeroSelectionStateContext._isPlayerTurn");
                    var confirm = Try(() => BoolValue(g, g.Ref(state, LiveDraftState, "_canPressConfirm")), null, notes, "IterativeHeroSelectionStateContext._canPressConfirm");
                    targets.Add(Make("live-phase", "live arena: phase", n, Own(i), $"{phaseName}|{(mine == true ? "mine" : "theirs")}|{(confirm == true ? "confirm" : "no")}"));
                    if (confirm == true)
                        foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && ConfirmName().IsMatch(x.Name)).OrderByDescending(x => x.Name == "ConfirmButton").Take(1))
                            targets.Add(Make("live-confirm", "live arena: Confirm", x, x, x.Path));
                    break;
                }
                case LiveSlot:
                {
                    // A squad slot: mine left of the VS, the enemy's right. The champion's id for mine.
                    if (Try(() => BoolValue(g, g.Ref(c.Address, LiveSlot, "_isAvailable")), null, notes, "SelectableHeroSlotContext._isAvailable") == false || n.Screen is null) break;
                    var avatar = Try(() => g.Ref(c.Address, SelectionSlot, "Hero"), 0UL, notes, "HeroSlotContext.Hero");
                    var hero = avatar == 0 ? null : Try(() => (int?)g.Int(avatar, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                    var left = n.Screen.Value.Center.X < t.ClientWidth / 2f;
                    // Mine by the champion's id; the enemy's by slot number (0 is their first pick), with the name for the ban list.
                    var who = left || avatar == 0 ? null : Try(() => StringValue(g, g.Ref(avatar, HeroAvatar, "_name")), null, notes, "HeroAvatarContext._name");
                    targets.Add(Make("live-slot", $"live arena slot {n.Name}: {who}", n, Own(i) ?? n, left ? "mine" : "enemy", id: left ? hero : int.TryParse(n.Name, out var number) ? number : null));
                    break;
                }
                case ClanScore:
                {
                    // A line of the difficulty's clan table: who, damage today, keys today (read, never clicked).
                    if (Try(() => BoolValue(g, g.Ref(c.Address, ClanScore, "IsSet")), null, notes, "AllianceEnemyScoreItemContext.IsSet") != true) break;
                    var who = Try(() => StringValue(g, g.Ref(c.Address, ClanScore, "UserName")), null, notes, "AllianceEnemyScoreItemContext.UserName");
                    var dealt = Try(() => StringValue(g, g.Ref(c.Address, ClanScore, "DamageDealt")), null, notes, "AllianceEnemyScoreItemContext.DamageDealt");
                    var spent = Try(() => IntValue(g, g.Ref(c.Address, ClanScore, "KeysSpent")), null, notes, "AllianceEnemyScoreItemContext.KeysSpent");
                    targets.Add(Make("clan-score", $"{who}", n, Own(i), $"{dealt}|{spent}"));
                    break;
                }
                case ClanChest:
                {
                    var condition = Try(() => StringValue(g, g.Ref(c.Address, ClanChest, "_chestCondition")), null, notes, "AllianceEnemyRewardItemContext._chestCondition");
                    targets.Add(Make("clan-chest", $"clan chest {n.Name}", n, Own(i), condition));
                    break;
                }
                case ClanEnemy:
                {
                    // A Clan Boss difficulty in the Demon Lord's list (its name, unlocked, selected, its stage id; enemy type 1 the Clan Boss).
                    var name = Try(() => StringValue(g, g.Ref(c.Address, ClanEnemy, "_name")), null, notes, "AllianceEnemyItemContext._name");
                    var unlocked = Try(() => BoolValue(g, g.Ref(c.Address, ClanEnemy, "_unlocked")), null, notes, "AllianceEnemyItemContext._unlocked");
                    var selected = Try(() => BoolValue(g, g.Ref(c.Address, ClanEnemy, "_selected")), null, notes, "AllianceEnemyItemContext._selected");
                    var stage = Try(() => (int?)g.Int(c.Address, ClanEnemy, "_StageId_k__BackingField"), null, notes, "AllianceEnemyItemContext._StageId");
                    var type = Try(() => IntValue(g, g.Ref(c.Address, ClanEnemy, "_enemyType")), null, notes, "AllianceEnemyItemContext._enemyType");
                    // The row's chest button: the difficulty's list of chests (seen 2026-11-01).
                    foreach (var box in SelfAndBelow(i).Where(x => x.Name == "BTN_1" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                        targets.Add(Make("clan-chests", $"clan chests: {name}", box, box, null, id: stage));
                    // The row is selected by a click on the row itself (its only button, BTN_1, is the reward list; seen 2026-10-31): the
                    // target is the row's left part, clear of that button.
                    if (n.Screen is not { } row) break;
                    var inside = row.Y >= 60 && row.Y + row.Height <= t.ClientHeight - 10;
                    targets.Add(new UiTarget("clan-difficulty", $"clan boss: {name ?? $"stage {stage}"}", stage, t.View,
                        new ClientRect(row.X + row.Width * 0.1f, row.Y + row.Height * 0.25f, row.Width * 0.5f, row.Height * 0.5f), n.ActiveInHierarchy, true, inside, false, n.Path,
                        $"{name}; {(selected == true ? "selected" : "not selected")}; {(unlocked == false ? "locked" : "unlocked")}; type {type}",
                        ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
                    break;
                }
                case PassHubItem:
                {
                    // A pass card the account level does not reach opens nothing (bot round 19); the click only toasts "reach level N".
                    var locked = Try(() => BoolValue(g, g.Ref(c.Address, PassHubItem, "_locked")), null, notes, "BattlePassAggregatorItemContext._locked");
                    var unlock = Try(() => IntValue(g, g.Ref(c.Address, PassHubItem, "_unlockLevel")), null, notes, "BattlePassAggregatorItemContext._unlockLevel");
                    var prize = Try(() => BoolValue(g, g.Ref(c.Address, PassHubItem, "_anyPrizeAvailable")), null, notes, "BattlePassAggregatorItemContext._anyPrizeAvailable");
                    (passHub ??= []).Add((i, PassHub.Note(locked, unlock, prize)));
                    break;
                }
                case QuestClaimAll:
                {
                    // A quest tab's Claim all (available only when a quest's reward waits).
                    var available = Try(() => BoolValue(g, g.Ref(c.Address, QuestClaimAll, "_available")), null, notes, "QuestClaimAllButtonContext._available");
                    targets.Add(Make("quest-claim-all", "quests: Claim all", n, Own(i), available == true ? "available" : "not available"));
                    break;
                }
                case CoopPersonalReward or CoopGlobalReward or ConquestReward:
                {
                    // An event's own reward item (bot round 17): ready only by the game's flags; pressed only then (EventRewards.Note).
                    var conquest = c.Class == ConquestReward;
                    var available = Try(() => BoolValue(g, g.Ref(c.Address, c.Class, conquest ? "_isAvailableToClaim" : "_available")), null, notes, $"{c.Class.Split('.')[^1]}.{(conquest ? "_isAvailableToClaim" : "_available")}");
                    var collected = Try(() => BoolValue(g, g.Ref(c.Address, c.Class, conquest ? "_isClaimed" : "_collected")), null, notes, $"{c.Class.Split('.')[^1]}.{(conquest ? "_isClaimed" : "_collected")}");
                    targets.Add(Make("event-reward", $"event: {c.Class.Split('.')[^1].Replace("Context", "", StringComparison.Ordinal)} {i}", n, Own(i), EventRewards.Note(available, collected), id: i));
                    break;
                }
                case QuestTab or ChallengeCtx:
                {
                    // The group's own reward button (the top bar's chest of a quests tab, a challenge's prize): ready by the context's flags, the element found by its
                    // name or binding among the clickable ones that are not part of a quest row (the rows have their own Claim). The name is a guess from the
                    // view model's commands (OnClaimClick, ClaimPrize); when nothing matches the dry run and the quest pass dump the screen.
                    var isQuest = c.Class == QuestTab;
                    bool? done, claimedAlready;
                    if (isQuest)
                    {
                        done = Try(() => BoolValue(g, g.Ref(c.Address, QuestTab, "_isCompleted")), null, notes, "QuestTabContext._isCompleted");
                        claimedAlready = Try(() => BoolValue(g, g.Ref(c.Address, QuestTab, "_rewardClaimed")), null, notes, "QuestTabContext._rewardClaimed");
                    }
                    else
                    {
                        var all = Try(() => BoolValue(g, g.Ref(c.Address, ChallengeCtx, "_challengeCompleted")), null, notes, "ChallengeContext._challengeCompleted");
                        var part = Try(() => BoolValue(g, g.Ref(c.Address, ChallengeCtx, "_partCompleted")), null, notes, "ChallengeContext._partCompleted");
                        done = all == true || part == true ? true : all is null && part is null ? null : false;
                        claimedAlready = Try(() => BoolValue(g, g.Ref(c.Address, ChallengeCtx, "_prizeClaimed")), null, notes, "ChallengeContext._prizeClaimed");
                    }
                    // 2026-11-25 live: the tree walk threw "Index was out of range" on the quests tab and stopped the quest pass and going home: guarded,
                    // the reward is then left for this read (noted) and the rest of the screen reads as before.
                    try
                    {
                        var rowIndexes = new HashSet<int>();
                        for (var r = i + 1; r < nodes.Count && nodes[r].Depth > nodes[i].Depth; r++)   // positions in nodes (2026-11-25: a node's own index there threw out of range)
                            if (nodes[r].Context?.Class is PeriodicQuest or AdvancedQuest or QuestClaimAll or ChallengeQuestCtx)
                                foreach (var inner in SelfAndBelow(r)) rowIndexes.Add(inner.Index);
                        var found = TabRewardButtons(SelfAndBelow(i).Where(x => !rowIndexes.Contains(x.Index) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).ToList());
                        if (found is { } b)
                            targets.Add(Make(isQuest ? "quest-tab-reward" : "challenge-prize", isQuest ? "quests: the tab's reward" : "challenges: the prize", n, b,
                                TabRewardNote(done, claimedAlready)));
                    }
                    catch (ArgumentOutOfRangeException e) { notes.Add("the tab's reward button could not be read: " + e.Message); }
                    break;
                }
                case QuestsDialog:
                    questTab = Try(() => IntValue(g, g.Ref(c.Address, QuestsDialog, "_activeTabIndex")), null, notes, "QuestsDialogContext._activeTabIndex");
                    break;
                case MissionItem:
                {
                    // A mission (RecommendedQuestState: 1 active, 2 completed: a click collects it).
                    var text = Try(() => StringValue(g, g.Ref(c.Address, MissionItem, "_description")), null, notes, "RecommendedQuestItemContext._description");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, MissionItem, "_state")), null, notes, "RecommendedQuestItemContext._state");
                    var progress = Try(() => StringValue(g, g.Ref(c.Address, MissionItem, "_progressValue")), null, notes, "RecommendedQuestItemContext._progressValue");
                    var id = Try(() => (int?)g.Int(c.Address, MissionItem, "_questId"), null, notes, "RecommendedQuestItemContext._questId") ?? 0;
                    // The card has no button: its reward tile is what a click reaches (seen 2026-11-01).
                    var tile = SelfAndBelow(i).FirstOrDefault(x => x.Context?.Class.EndsWith(".RecommendedQuestRewardContext", StringComparison.Ordinal) == true && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null);
                    targets.Add(Make("mission-item", $"mission: {text}", n, tile ?? Own(i), $"state {state}", id: id));
                    // The active and completed missions (Ehsan 2026-11-02: "energy goes to the progress missions first"). State 0 is Locked (the game's
                    // RecommendedQuestState: Locked 0, Active 1, Completed 2): it does not count (2026-11-18: killer8465 won the Minotaur's Labyrinth 3
                    // times and BlackLord65 the Arcane Keep 3 times for locked missions; the chain waits behind "Get a Referral Link").
                    if (!string.IsNullOrWhiteSpace(text) && state is 1 or 2)
                        quests.Add(new RaidExtractor.Autoplay.QuestRead(id, "Mission", text.Trim(), null, progress, state == 2, state == 2));
                    break;
                }
                case PeriodicQuest or AdvancedQuest:
                {
                    // A quest row (plan/quests.md): its words, progress, done; its type (a periodic quest's prototype, an advanced quest's
                    // transition: the screen that does it).
                    // Only the rows on screen: every tab's list stays loaded, so a hidden tab's rows would be read under the shown tab's name
                    // (seen 2026-10-31: every quest four times).
                    if (!n.ActiveInHierarchy || n.Screen is null) break;
                    var text = Try(() => StringValue(g, g.Ref(c.Address, QuestItem, "ConditionName")), null, notes, "QuestItemContext.ConditionName");
                    if (string.IsNullOrWhiteSpace(text)) break;
                    var progress = Try(() => StringValue(g, g.Ref(c.Address, QuestItem, "ProgressString")), null, notes, "QuestItemContext.ProgressString");
                    var done = Try(() => BoolValue(g, g.Ref(c.Address, QuestItem, "IsCompleted")), null, notes, "QuestItemContext.IsCompleted") == true;
                    var id = Try(() => (int?)g.Int(c.Address, QuestItem, "_QuestId_k__BackingField"), null, notes, "QuestItemContext._QuestId") ?? 0;
                    string? type = null;
                    if (c.Class == PeriodicQuest)
                    {
                        var proto = Try(() => (int?)g.Int(c.Address, PeriodicQuest, "_questPrototypeId"), null, notes, "PeriodicQuestItemContext._questPrototypeId");
                        type = proto is { } pid ? QuestPrototypes.GetValueOrDefault(pid, pid.ToString(System.Globalization.CultureInfo.InvariantCulture)) : null;
                    }
                    else
                    {
                        var tr = Try(() => g.Ref(c.Address, AdvancedQuest, "_transition"), 0UL, notes, "AdvancedQuestsItemContext._transition");
                        type = tr == 0 ? null : Try(() => g.ClassName(tr), null, notes, "the transition's class")?.Split('.')[^1];
                    }
                    quests.Add(new RaidExtractor.Autoplay.QuestRead(id, c.Class == AdvancedQuest ? "Advanced" : "?", text.Trim(), type, progress, done, false));
                    // Bot round 36: the row's Go button (seen 2026-11-01: GoButton_h under the row) with the row's transition as its note: a jump to the place.
                    if (!done && SelfAndBelow(i).FirstOrDefault(x => x.Name == "GoButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null) is { } go)
                        targets.Add(Make("quest-go", $"quests: Go ({text.Trim()})", go, go, type ?? "", id: id));
                    break;
                }
                case TagResult:
                {
                    // The Tag Team series' result: _summaryDefeat (seen 2026-10-31).
                    var defeat = Try(() => BoolValue(g, g.Ref(c.Address, TagResult, "_summaryDefeat")), null, notes, "BattleFinishArena3x3DialogContext._summaryDefeat");
                    if (defeat is { } d) result = new ArenaResultRead(d ? 2 : 1, null, Try(() => StringValue(g, g.Ref(c.Address, TagResult, "_enemyUserName")), null, notes, "_enemyUserName"));
                    break;
                }
                case "Client.ViewModel.Contextes.Masteries.BuyMasteriesOverlayContext":
                {
                    var price = Try(() => StringValue(g, g.Ref(c.Address, c.Class, "_gemsPrice")), null, notes, "BuyMasteriesOverlayContext._gemsPrice");
                    // The price button is named ResetButton (seen 2026-11-02), the only other one is the X.
                    var buy = SelfAndBelow(i).FirstOrDefault(x => x.Name == "ResetButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null);
                    if (buy is not null) targets.Add(Make("mastery-buy", "masteries: buy for gems", buy, buy, price));
                    notes.Add($"the masteries' price in gems: {price}");
                    break;
                }
                case MasteryNode:
                {
                    // Id as in the game data: 500000 + tree×100 + tier×10 + column; a dry read compares it with the account before anything is pressed.
                    var tree = Try(() => IntValue(g, g.Ref(c.Address, MasteryNode, "_treeId")), null, notes, "MasteryContext._treeId");
                    var row = Try(() => IntValue(g, g.Ref(c.Address, MasteryNode, "_row")), null, notes, "MasteryContext._row");
                    var column = Try(() => IntValue(g, g.Ref(c.Address, MasteryNode, "_column")), null, notes, "MasteryContext._column");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, MasteryNode, "_state")), null, notes, "MasteryContext._state");
                    if (tree is { } tr && row is { } ro && column is { } co)
                        targets.Add(Make("mastery-node", $"mastery {tr}/{ro}/{co}", n, n, $"tree {tr} row {ro} column {co} state {state}", id: 500000 + tr * 100 + ro * 10 + co));
                    break;
                }
                case PitHero:
                {
                    var hero = Try(() => (int?)g.Int(c.Address, PitHero, "_heroId"), null, notes, "TrainingCampHeroSelectionItemContext._heroId");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, PitHero, "_state")), null, notes, "TrainingCampHeroSelectionItemContext._state");
                    if (hero is > 0) targets.Add(Make("pit-hero", $"sparring pit: #{hero}", n, Own(i), $"state {state}", id: hero));
                    break;
                }
                case TagReward:
                {
                    // The screen a series ends on (2026-11-02): every series was "Unknown" because only the summary screen was read.
                    var won = Try(() => BoolValue(g, g.Ref(c.Address, TagReward, "_isBattleWon")), null, notes, "BattleFinishArena3x3RewardDialogContext._isBattleWon");
                    if (won is { } w) result = new ArenaResultRead(w ? 1 : 2, null, null);
                    break;
                }
                case CvcReward:
                {
                    // A Versus gear slot (Ehsan 2026-11-20): RewardState 0 Inactive, 1 Active, 2 ClaimAvailable, 3 Claimed. The game claims on a click of the
                    // slot itself (CvcVersusRewardContext.OnClickStateChanged -> TryCollectReward sends the claim and takes the InboxItem prizes).
                    // Only our clan's slots: _opponent is the other clan's. Id = the reward state, note = "slot x".
                    var opponent = Try(() => BoolValue(g, g.Ref(c.Address, CvcReward, "_opponent")), null, notes, "CvcVersusRewardContext._opponent");
                    var hidden = Try(() => BoolValue(g, g.Ref(c.Address, CvcReward, "_hidden")), null, notes, "CvcVersusRewardContext._hidden");
                    var rs = Try(() => IntValue(g, g.Ref(c.Address, CvcReward, "_rewardState")), null, notes, "CvcVersusRewardContext._rewardState");
                    if (opponent != false || rs is not { } st || n.Screen is null) break;
                    var slotNo = targets.Count(x => x.Kind == "cvc-reward") + 1;
                    targets.Add(Make("cvc-reward", $"cvc: our gear slot {slotNo}", n, Own(i), hidden == true ? "hidden" : $"slot {slotNo}", id: st));
                    break;
                }
                case CvcButton:
                {
                    // The village's Clan vs Clan button: _state (None 0, Teaser 1 = starts in ..., Started 2, Finished 3), the shown title and countdown.
                    var state = Try(() => g.NullableInt(c.Address, CvcButton, "_state"), null, notes, "CvcTournamentButtonContext._state");
                    var title = Try(() => StringValue(g, g.Ref(c.Address, CvcButton, "_timerTitle")), null, notes, "CvcTournamentButtonContext._timerTitle");
                    var timer = Try(() => StringValue(g, g.Ref(c.Address, CvcButton, "_timer")), null, notes, "CvcTournamentButtonContext._timer");
                    targets.Add(Make("cvc-status", "village: Clan vs Clan status", n, null, $"{state}|{timer}|{title}", id: state));
                    break;
                }
                case VillageHudCtx:
                {
                    // The village's playtime gifts button. Its HourlyGiftsButtonContext hangs off the village's own context
                    // (VillageHUDContext._hourlyGiftsButtonContext). Bot round 41 (decompiled Refresh): _timerEnded is HourlyGifts.Ended = every
                    // threshold of the day has been reached (the last gift), NOT "a gift is ready"; _timer is TimeToNextReward = the time to the next
                    // threshold not yet reached, so while a reached gift waits the timer already shows the NEXT one. "A gift is ready" is
                    // HasAnyRewardsToCollect, which Refresh writes to the _indicator (IndicatorContext._isActive, the button's red dot).
                    // Note "ready" / "timer <text>" / "timer <text> (ready not read)"; id 1 ready, 0 not ready, 2 not known.
                    var gifts = Try(() => g.Ref(c.Address, VillageHudCtx, "_hourlyGiftsButtonContext"), 0UL, notes, "VillageHUDContext._hourlyGiftsButtonContext");
                    if (gifts == 0) break;
                    var ended = Try(() => BoolValue(g, g.Ref(gifts, GiftsButton, "_timerEnded")), null, notes, "HourlyGiftsButtonContext._timerEnded");
                    var timer = Try(() => StringValue(g, g.Ref(gifts, GiftsButton, "_timer")), null, notes, "HourlyGiftsButtonContext._timer");
                    var dot = Try(() =>
                    {
                        var ind = g.Ref(gifts, GiftsButton, "_indicator");
                        return ind == 0 ? (bool?)null : BoolValue(g, g.Ref(ind, IndicatorCtx, "_isActive"));
                    }, null, notes, "HourlyGiftsButtonContext._indicator");
                    if (ended is null && dot is null) break;
                    var ready = dot == true || ended == true;
                    var known = dot is not null || ended == true;
                    targets.Add(Make("gifts-status", "village: playtime gifts status", n, null,
                        ready ? "ready" : known ? $"timer {timer}" : $"timer {timer} (ready not read)", id: ready ? 1 : known ? 0 : 2));
                    break;
                }
                case GiftPrize:
                {
                    // A playtime gift (HourlyGiftItemState: 0 collected, 1 ready to collect, 2 on going).
                    var state = Try(() => IntValue(g, g.Ref(c.Address, GiftPrize, "_state")), null, notes, "HourlyGiftPrizeContext._state");
                    var title = Try(() => StringValue(g, g.Ref(c.Address, GiftPrize, "_title")), null, notes, "HourlyGiftPrizeContext._title");
                    targets.Add(Make("gift-prize", $"playtime gift: {title}", n, Own(i), $"state {state}", id: targets.Count(x => x.Kind == "gift-prize")));
                    break;
                }
                case ClanResult or HydraResult:
                    clanDamage = Try(() => StringValue(g, g.Ref(c.Address, ClanEnemyResult, "_damageDealt")), null, notes, "BattleFinishAllianceEnemyDialogContext._damageDealt");
                    break;
                case MapRegionItem:
                {
                    // A Campaign chapter on the campaign map (RegionTypeId 101..112 = Region1..Region12).
                    var rid = Try(() => (int?)g.Int(c.Address, MapRegionItem, "_regionType"), null, notes, "MapRegionItemContext._regionType");
                    if (rid is not > 0) break;
                    var name = Try(() => StringValue(g, g.Ref(c.Address, MapRegionItem, "_regionName")), null, notes, "MapRegionItemContext._regionName");
                    var locked = Try(() => BoolValue(g, g.Ref(c.Address, MapRegionItem, "_isLocked")), null, notes, "MapRegionItemContext._isLocked");
                    targets.Add(Make("campaign-region", $"campaign: {name ?? g.EnumName("SharedModel.Meta.Stages.RegionTypeId", rid.Value)}", n, Own(i),
                        $"region {rid} ({g.EnumName("SharedModel.Meta.Stages.RegionTypeId", rid.Value)}){(locked == true ? ", locked" : "")}", id: rid));
                    break;
                }
                case StoryStage:
                {
                    // A Campaign stage row: a StageContext like the dungeons' (the same kind, so the same stage steps play it).
                    var id = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_id")), null, notes, "StageContext._id");
                    if (id is not { } sid || sid <= 0) break;
                    var name = Try(() => StringValue(g, g.Ref(c.Address, StageCtx, "_name")), null, notes, "StageContext._name");
                    var state = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_state")), null, notes, "StageContext._state");
                    var buttonState = Try(() => IntValue(g, g.Ref(c.Address, StageCtx, "_buttonState")), null, notes, "StageContext._buttonState");
                    var (button, why) = Named(i, FightName(), NotFightName());
                    // The row's battle button is "DefaultButton_h" (seen live 2026-10-30, with the reward and enemy avatars around it).
                    if (button is null && SelfAndBelow(i).Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Name is "DefaultButton_h" or "DefaulCostButton_h").ToList() is [var only])
                        (button, why) = (only, null);
                    var target = Make("dungeon-stage", $"campaign: {name ?? $"stage {sid}"}", n, button, $"stage id {sid}, state {state}, button state {buttonState}" + (why is null ? "" : "; " + why), id: sid);
                    targets.Add(target);
                    (stages ??= []).Add(new StageRead(sid, name, state, buttonState, target));
                    break;
                }
                case TavernBuilding:
                    targets.Add(Make("village-tavern", "village: Tavern", n, Own(i), null));
                    break;
                case TavernButton:
                    targets.Add(Make("champion-tavern", "champion screen: Tavern", n, Own(i), null));
                    break;
                case RankUpGrade:
                {
                    // Fast Rank Up's grade tabs (1★, 2★, ...): the grade, whether it is selected, how many champions it would rank up.
                    var grade = Try(() => (int?)g.Int(c.Address, RankUpGrade, "_grade"), null, notes, "GradeItemContext._grade");
                    if (grade is null) break;
                    var selected = Try(() => BoolValue(g, g.Ref(c.Address, RankUpGrade, "_isSelected")), null, notes, "GradeItemContext._isSelected");
                    var count = Try(() => IntValue(g, g.Ref(c.Address, RankUpGrade, "_count")), null, notes, "GradeItemContext._count");
                    var locked = Try(() => BoolValue(g, g.Ref(c.Address, RankUpGrade, "_isLocked")), null, notes, "GradeItemContext._isLocked");
                    targets.Add(Make("fastrankup-grade", $"fast rank up: grade {grade}", n, Own(i),
                        $"{(selected == true ? "selected" : "not selected")}, count {count}{(locked == true ? ", locked" : "")}", id: grade));
                    break;
                }
                case RankUpItem:
                {
                    // A champion Fast Rank Up would rank up, with the food the game picked (FoodItemContext avatars below it).
                    var av = Try(() => g.Ref(c.Address, RankUpItem, "_heroAvatar"), 0UL, notes, "HeroRankUpItemContext._heroAvatar");
                    var hero = av == 0 ? null : Try(() => (int?)g.Int(av, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                    if (hero is not > 0) break;
                    var active = Try(() => BoolValue(g, g.Ref(c.Address, RankUpItem, "_isActive")), null, notes, "HeroRankUpItemContext._isActive");
                    var food = new List<int>();
                    foreach (var f in Below(i).Where(x => x.Context?.Class == RankUpFood))
                    {
                        var fav = Try(() => g.Ref(f.Context!.Address, RankUpFood, "_heroAvatar"), 0UL, notes, "FoodItemContext._heroAvatar");
                        var fid = fav == 0 ? null : Try(() => (int?)g.Int(fav, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                        if (fid is > 0 && !food.Contains(fid.Value)) food.Add(fid.Value);
                    }
                    var target = Make("fastrankup-item", $"fast rank up: #{hero}", n, Own(i), $"{(active == true ? "ticked" : "not ticked")}; food {string.Join(", ", food.Select(x => "#" + x))}", id: hero);
                    targets.Add(target);
                    (rankUps ??= []).Add(new RankUpItemRead(hero.Value, active, food, target));
                    break;
                }
                case FastRankUp:
                {
                    // Its Filter (bottom left; seen 2026-10-31): the food filter panel, where the vaults are included or not.
                    foreach (var f in SelfAndBelow(i).Where(x => x.Name == "FilterButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                        targets.Add(Make("fastrankup-filter", "fast rank up: Filter", f, f, null));
                    // The open filter panel (FoodFilterView) closes with its Apply.
                    foreach (var f in SelfAndBelow(i).Where(x => x.Name == "ApplyButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                        && x.Path.Contains("FoodFilterView", StringComparison.Ordinal)).Take(1))
                        targets.Add(Make("food-filter-apply", "fast rank up: filter Apply", f, f, null));
                    var available = Try(() => BoolValue(g, g.Ref(c.Address, FastRankUp, "_rankUpAvailable")), null, notes, "FastRankUpOverlayContext._rankUpAvailable");
                    var price = Try(() => IntValue(g, g.Ref(c.Address, FastRankUp, "_rankUpPrice")), null, notes, "FastRankUpOverlayContext._rankUpPrice");
                    var (button, why) = Named(i, RankUpName(), NotRankUpName());
                    targets.Add(Make("fastrankup-go", "fast rank up: Rank Up", n, button, $"available {available}, price {price}" + (why is null ? "" : "; " + why)));
                    break;
                }
                case ShardItem:
                {
                    var type = Try(() => IntValue(g, g.Ref(c.Address, ShardItem, "_shardTypeId")), null, notes, "ShardItemContext._shardTypeId");
                    if (type is null) break;
                    var count = Try(() => IntValue(g, g.Ref(c.Address, ShardItem, "_count")), null, notes, "ShardItemContext._count");
                    var selected = Try(() => BoolValue(g, g.Ref(c.Address, ShardItem, "_isSelected")), null, notes, "ShardItemContext._isSelected");
                    targets.Add(Make("portal-shard", $"portal: {g.EnumName("SharedModel.Meta.Shards.ShardTypeId", type.Value) ?? $"shard {type}"} shards", n, Own(i),
                        $"type {type}, count {count}, {(selected == true ? "selected" : "not selected")}", id: type));
                    // The summon tab's own context is not bound on a node (seen 2026-10-31): the selected shard is the row marked selected.
                    if (selected == true) selectedShard ??= type;
                    break;
                }
                case SummonTab:
                {
                    selectedShard = Try(() => IntValue(g, g.Ref(c.Address, SummonTab, "_selectedShardTypeId")), null, notes, "SummonTabContext._selectedShardTypeId");
                    var (button, why) = Named(i, SummonOneName(), NotSummonOneName());
                    targets.Add(Make("portal-summon1", "portal: Summon x1", n, button, $"selected shard {selectedShard}" + (why is null ? "" : "; " + why)));
                    break;
                }
                case FwResult or CcResult or DungeonResult or StoryResult or TwinsResult or DtResult:
                    pve = new PveResultRead(
                        Try(() => IntValue(g, g.Ref(c.Address, PveResult, "_battleResultType")), null, notes, "BattleFinishPveDialogContext._battleResultType"),
                        Try(() => IntValue(g, g.Ref(c.Address, PveResult, "_stars")), null, notes, "BattleFinishPveDialogContext._stars"),
                        Try(() => StringValue(g, g.Ref(c.Address, PveResult, "_stageName")), null, notes, "BattleFinishPveDialogContext._stageName"),
                        Try(() => BoolValue(g, g.Ref(c.Address, PveResult, "_nextStageAvailable")), null, notes, "BattleFinishPveDialogContext._nextStageAvailable"));
                    break;
                case var slotClass when (slotClass == SelectionSlot || slotClass.EndsWith(".SelectableHeroSlotContext", StringComparison.Ordinal)
                        || t.View is ArenaDefencePickView or TagDefencePickView && slotClass.EndsWith(".HeroSlotContext", StringComparison.Ordinal))
                    && IsTeamView(t.View) && (UnderBinding(i, "MySquad") || UnderBinding(i, "UserSquads") || t.View is ArenaDefencePickView or TagDefencePickView):
                {
                    // The defence pickers' slot class is their own (its fields read through it); the other screens' through HeroSlotContext.
                    var slotType = t.View is ArenaDefencePickView or TagDefencePickView ? slotClass : SelectionSlot;
                    // Our team's slots (seen 2026-10-29: the team screen's own HeroSlotContext under the group bound to MySquad; the enemy's
                    // under EnemySquad): the champion is the slot's Hero avatar's entity id; an empty slot is not filled.
                    var filled = Try(() => BoolValue(g, g.Ref(c.Address, slotType, "_filled")), null, notes, "HeroSlotContext._filled");
                    // Every shown slot, filled or empty: how many champions an empty team screen takes (2026-11-09; four on a five-slot Doom Tower
                    // screen did nothing, 2026-11-07).
                    if (n.ActiveInHierarchy) teamSlots = (teamSlots ?? 0) + 1;
                    var avatar = Try(() => g.Ref(c.Address, slotType, "Hero"), 0UL, notes, "HeroSlotContext.Hero");
                    var hero = avatar == 0 ? null : Try(() => (int?)g.Int(avatar, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                    if (filled != false && hero is > 0 && n.ActiveInHierarchy)
                    {
                        (team ??= []).Add(hero.Value);
                        // A filled slot: clicking it takes the champion out of the team (Cursed City sets its own team per level).
                        targets.Add(Make("team-slot", $"team slot: #{hero}", n, Own(i), null, id: hero));
                    }
                    break;
                }
                case "Client.ViewModel.Contextes.Generic.Items.RequiredItemContext":
                {
                    // A required item (the Tavern's Ascend tab, 2026-11-17: four potions, each with a "+" that buys): whether the account has enough. Read
                    // only, never clicked: Ascend is pressed only when every one is enough.
                    const string Req = "Client.ViewModel.Contextes.Generic.Items.RequiredItemContext";
                    var enough = Try(() => BoolValue(g, g.Ref(c.Address, Req, "_isEnough")), null, notes, "RequiredItemContext._isEnough");
                    var count = Try(() => IntValue(g, g.Ref(c.Address, Req, "_requiredCount")), null, notes, "RequiredItemContext._requiredCount");
                    targets.Add(Make("required-item", $"required item {count}", n, n, $"enough {enough}; need {count}"));
                    break;
                }
                case var statsClass when statsClass.EndsWith(".HeroBattleStatsContext", StringComparison.Ordinal):
                {
                    // A champion's line on a boss's result screen (2026-11-17): its damage dealt (_attack), taken (_defence) and healing (_heal), each a
                    // HeroBattleStatContext whose _absoluteValue is a LongProperty; _dead and the avatar's champion. For the Clan Boss calibration record.
                    const string Stat = "Client.ViewModel.Contextes.BattleFinishDialog.HeroBattleStatContext";
                    const string LongProp = "Client.MVVM.Base.ViewModel.Properties.LongProperty";
                    long? Value(string field)
                    {
                        var stat = Try(() => g.Ref(c.Address, statsClass, field), 0UL, notes, $"HeroBattleStatsContext.{field}");
                        if (stat == 0) return null;
                        var prop = Try(() => g.Ref(stat, Stat, "_absoluteValue"), 0UL, notes, "HeroBattleStatContext._absoluteValue");
                        return prop == 0 ? null : Try(() => (long?)g.Long(prop, LongProp, "_value"), null, notes, "LongProperty._value");
                    }
                    var avatar = Try(() => g.Ref(c.Address, statsClass, "_avatar"), 0UL, notes, "HeroBattleStatsContext._avatar");
                    int? hero = avatar == 0 ? null : Try(() => (int?)g.Int(avatar, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                    var dead = Try(() => BoolValue(g, g.Ref(c.Address, statsClass, "_dead")), null, notes, "HeroBattleStatsContext._dead");
                    var name = Try(() => StringValue(g, g.Ref(c.Address, statsClass, "_heroName")), null, notes, "HeroBattleStatsContext._heroName");
                    var avatarNode = SelfAndBelow(i).FirstOrDefault(x => x.BindingPath == "Avatar");
                    targets.Add(Make("boss-hero-stats", $"boss result: {name} #{hero}", n, avatarNode ?? n,
                        $"damage {Value("_attack")}; taken {Value("_defence")}; heal {Value("_heal")}; dead {dead}; name {name}", id: hero));
                    break;
                }
                case var brewClass when brewClass.EndsWith(".InstantBrewLevelUpHeroItemContext", StringComparison.Ordinal):
                {
                    // A champion on the Brew screen: its Hero, found by its offset (0x80, 2026-11-17; the field's name is not known) and accepted only when the
                    // object there is a SharedModel.Meta.Heroes.Hero (a game update that moves it gives no target, never a wrong one).
                    const string HeroModel = "SharedModel.Meta.Heroes.Hero";
                    var heroPtr = Try(() => g.RefAt(c.Address, 0x80), 0UL, notes, null);
                    int? hero = heroPtr != 0 && Try(() => g.ClassName(heroPtr), "", notes, null) == HeroModel
                        ? Try(() => (int?)g.Int(heroPtr, HeroModel, "Id"), null, notes, "Hero.Id") : null;
                    var box = SelfAndBelow(i).FirstOrDefault(x => x.Name == "BASE_HeroAvatar_Selectable" && x.Interactable is not null);
                    if (hero is > 0 && box is not null) targets.Add(Make("brew-hero", $"brew: #{hero}", n, box, null, id: hero));
                    break;
                }
                case SelectableAvatar when IsTeamView(t.View):
                {
                    // A champion in the team screen's list: clicking it puts it in the first free slot.
                    var avatar = Try(() => g.Ref(c.Address, SelectableAvatar, "Avatar"), 0UL, notes, "SelectableHeroAvatarContext.Avatar");
                    var hero = avatar == 0 ? null : Try(() => (int?)g.Int(avatar, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                    if (hero is not > 0) break;
                    var state = Try(() => IntValue(g, g.Ref(c.Address, SelectableAvatar, "_avatarState")), null, notes, "SelectableHeroAvatarContext._avatarState");
                    var target = Make("team-pick", $"team list: #{hero}", n, Own(i), $"state {state}", id: hero);
                    targets.Add(target);
                    (picks ??= []).Add(new TeamPickRead(hero.Value, state, target));
                    break;
                }
                case DtSelection:
                    towerStage = Try(() => (int?)g.Int(g.Ref(c.Address, DtSelection, "_stage"), StageType, "Id"), null, notes, "HeroesSelectionDoomTowerDialogContext._stage.Id");
                    break;
                case ShopOffer:
                {
                    // The Shop: only an offer the game itself marks free, not locked behind its timer, is ever a target.
                    var isFree = Try(() => BoolValue(g, g.Ref(c.Address, ShopOffer, "_isFree")), null, notes, "StaticCommonOfferContext._isFree");
                    var locked = SelfAndBelow(i).Any(x => x.Name == "LockedState_h" && x.ActiveInHierarchy);
                    // 2026-11-29 (Ehsan: a free silver ticket and the daily regular pack were left in the Shop): every offer is listed (never clicked) with
                    // what the game says of it, so the log shows why a free-looking one was not taken.
                    if (isFree != true || locked) { targets.Add(Make("shop-offer", $"shop: offer {n.Name}", n, Own(i), $"free {isFree?.ToString() ?? "?"}, locked {locked}")); break; }
                    targets.Add(Make("shop-free", $"shop: free offer {n.Name}", n, Own(i), "free"));
                    break;
                }
                case GiftOffer:
                {
                    // A gift / retention offer (the Shop's Limited tab; Ehsan 2026-11-20: a good bag and a small pack are free every day). Only one the
                    // game's own free test passes (IsFreeGift) is a target; its button is the "Button" under the context.
                    if (!IsFreeGift(g, c.Address, notes)) { targets.Add(Make("shop-offer", $"shop: gift {n.Name}", n, Own(i), "gift, not free")); break; }
                    var button = SelfAndBelow(i).FirstOrDefault(x => x.Name == "Button" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null);
                    if (button is not null) targets.Add(Make("shop-gift", $"shop: free gift {n.Name}", n, button, "free"));
                    break;
                }
                case MarketSlot:
                {
                    // A slot: empty, sold (its Price_h gone) or an item (MagicShopItemTypeId), priced by the icon (silver only is ever bought).
                    var item = Try(() => g.Ref(c.Address, MarketSlot, "_item"), 0UL, notes, "MarketSlotContext._item");
                    if (item == 0 || Try(() => BoolValue(g, g.Ref(c.Address, MarketSlot, "_isEmpty")), null, notes, "MarketSlotContext._isEmpty") == true) break;
                    var button = SelfAndBelow(i).FirstOrDefault(x => x.Name == "Price_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null);
                    if (button is null) break;
                    var type = Try(() => IntValue(g, g.Ref(item, MarketItem, "_itemType")), null, notes, "MarketItemContext._itemType");
                    var price = Try(() => g.Ref(item, MarketItem, "_price"), 0UL, notes, "MarketItemContext._price");
                    var count = price == 0 ? null : Try(() => StringValue(g, g.Ref(price, ResourceAvatar, "_count")), null, notes, "ResourceAvatarContext._count");
                    var icon = price == 0 ? null : Try(() => StringValue(g, g.Ref(price, ResourceAvatar, "_iconUrl")), null, notes, "ResourceAvatarContext._iconUrl");
                    var rarity = Try(() => StringValue(g, g.Ref(item, MarketItem, "_rarityName")), null, notes, "MarketItemContext._rarityName");
                    var amount = Silver(count);
                    var silver = icon?.Contains("Silver", StringComparison.OrdinalIgnoreCase) == true;
                    // Type 1 is the Mystery shard (bought for 5,000 silver, 2026-11-13: the reward was +1 Mystery shard); its rarity name is empty.
                    var what = type switch { 1 => "Mystery shard", 2 => "Ancient shard", _ => $"{rarity} type {type}" };
                    targets.Add(Make("market-item", $"market: {what}", n, button, $"type {type}, price {amount}{(silver ? ", silver" : $", icon {icon}")}", id: int.TryParse(n.Name, out var slot) ? slot : -1));
                    break;
                }
                case TavernItem:
                {
                    var avatar = Try(() => g.Ref(c.Address, TavernItem, "_HeroAvatar_k__BackingField"), 0UL, notes, "HeroesDevelopmentItemContext.HeroAvatar");
                    var hero = avatar == 0 ? null : Try(() => (int?)g.Int(avatar, HeroAvatar, "_EntityId_k__BackingField"), null, notes, "HeroAvatarContext._EntityId");
                    if (hero is not > 0) break;
                    var selected = Try(() => BoolValue(g, g.Ref(c.Address, TavernItem, "_isSelected")), null, notes, "HeroesDevelopmentItemContext._isSelected") == true;
                    var box = SelfAndBelow(i).FirstOrDefault(x => x.Name == "1_AvatarContainer_h" && x.Interactable is not null);
                    if (box is not null) targets.Add(Make("tavern-hero", $"tavern: #{hero}", n, box, selected ? "selected" : null, id: hero));
                    break;
                }
                case DtMapItem:
                {
                    // A floor, secret room or boss on the tower (DoomTowerMapItemStatus: 0 locked, 1 open, 2 beaten).
                    // _id is the whole stage id; _stageId only its floor's label ("801", seen 2026-10-31).
                    var id = Try(() => IntValue(g, g.Ref(c.Address, DtMapItem, "_id")), null, notes, "DoomTowerMapItemContext._id") ?? 0;
                    if (id <= 0) break;
                    var status = Try(() => IntValue(g, g.Ref(c.Address, DtMapItem, "_status")), null, notes, "DoomTowerMapItemContext._status");
                    var level = Try(() => StringValue(g, g.Ref(c.Address, DtMapItem, "_level")), null, notes, "DoomTowerMapItemContext._level");
                    targets.Add(Make("dt-stage", $"doom tower: {level ?? (id % 1000).ToString(System.Globalization.CultureInfo.InvariantCulture)}", n, Own(i),
                        $"stage {id}, status {status}", id: id));
                    break;
                }
                case CcMapItem:
                {
                    var stageText = Try(() => StringValue(g, g.Ref(c.Address, CcMapItem, "_stageId")), null, notes, "CursedCityMapItemContext._stageId");
                    var id = int.TryParse(stageText, out var sid) ? sid : Try(() => IntValue(g, g.Ref(c.Address, CcMapItem, "_id")), null, notes, "CursedCityMapItemContext._id") ?? 0;
                    if (id <= 0) break;
                    var state = Try(() => IntValue(g, g.Ref(c.Address, CcMapItem, "_state")), null, notes, "CursedCityMapItemContext._state");
                    var type = Try(() => IntValue(g, g.Ref(c.Address, CcMapItem, "_type")), null, notes, "CursedCityMapItemContext._type");
                    var district = Try(() => IntValue(g, g.Ref(c.Address, CcMapItem, "_districtId")), null, notes, "CursedCityMapItemContext._districtId");
                    var label = Try(() => StringValue(g, g.Ref(c.Address, CcMapItem, "_label")), null, notes, "CursedCityMapItemContext._label");
                    var target = Make("cc-level", $"cursed city: level {id % 1000} ({label})", n, Own(i), $"stage {id}, state {state}, type {type}, district {district}", id: id);
                    targets.Add(target);
                    (ccLevels ??= []).Add(new CcMapRead(id, state, type, district, label, target));
                    break;
                }
                case BattleHud:
                {
                    auto = Try(() => BoolValue(g, g.Ref(c.Address, BattleHud, "_isAutoEnabled")), null, notes, "BattleHUDContext._isAutoEnabled");
                    var (button, why) = Named(i, AutoName(), NotAutoName());
                    targets.Add(Make("battle-auto", "battle: Auto", n, button, (auto == true ? "auto on" : auto == false ? "auto off" : "auto unknown") + (why is null ? "" : "; " + why)));
                    // The speed button (Ehsan 2026-10-30: x2 is the most the game offers; button name to confirm live): the speed in the note.
                    var speedText = Try(() => StringValue(g, g.Ref(c.Address, BattleHud, "_speedString")), null, notes, "BattleHUDContext._speedString");
                    var speedInt = Try(() => IntValue(g, g.Ref(c.Address, BattleHud, "_speedInt")), null, notes, "BattleHUDContext._speedInt");
                    var (speedButton, speedWhy) = Named(i, SpeedName(), null);
                    targets.Add(Make("battle-speed", "battle: Speed", n, speedButton, $"speed {speedText ?? "?"} ({speedInt?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"})"
                        + (speedWhy is null ? "" : "; " + speedWhy)));
                    // The battle in progress (2026-11-24, Ehsan: "we are not handling infinite loops when the enemy and our team can not eliminate each
                    // other"): _startedBattleCount counts the battles of a run (Super Raid / auto repeat), so each battle gets its own time limit; the
                    // long boss fights (Clan Boss, Hydra, Chimera) are marked and never skipped. Note "count N boss B".
                    var started = Try(() => IntValue(g, g.Ref(c.Address, BattleHud, "_startedBattleCount")), null, notes, "BattleHUDContext._startedBattleCount");
                    var longBoss = Try(() => BoolValue(g, g.Ref(c.Address, BattleHud, "_isDemonLordBattle")), null, notes, "BattleHUDContext._isDemonLordBattle") == true
                        || Try(() => BoolValue(g, g.Ref(c.Address, BattleHud, "_isHydraBattle")), null, notes, "BattleHUDContext._isHydraBattle") == true
                        || Try(() => BoolValue(g, g.Ref(c.Address, BattleHud, "_isChimeraBattle")), null, notes, "BattleHUDContext._isChimeraBattle") == true;
                    targets.Add(Make("battle-info", "battle: in progress", n, null, $"count {started?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"} boss {(longBoss ? 1 : 0)}"));
                    break;
                }
                case ArenaResult:
                    result = new ArenaResultRead(
                        Try(() => IntValue(g, g.Ref(c.Address, ArenaResult, "_battleResultType")), null, notes, "BattleFinishArenaDialogContext._battleResultType"),
                        Try(() => IntValue(g, g.Ref(c.Address, ArenaResult, "_enemyCombatPower")), null, notes, "BattleFinishArenaDialogContext._enemyCombatPower"),
                        Try(() => StringValue(g, g.Ref(c.Address, ArenaResult, "_enemyUserName")), null, notes, "BattleFinishArenaDialogContext._enemyUserName"),
                        Try(() => IntValue(g, g.Ref(c.Address, ArenaResult, "_dialogState")), null, notes, "BattleFinishArenaDialogContext._dialogState"));
                    break;
                case LiveResult:
                    result = new ArenaResultRead(
                        Try(() => IntValue(g, g.Ref(c.Address, LiveResult, "_battleResultType")), null, notes, "BattleFinishLiveArenaDialogContext._battleResultType"),
                        null,
                        Try(() => StringValue(g, g.Ref(c.Address, LiveResult, "_enemyUserName")), null, notes, "BattleFinishLiveArenaDialogContext._enemyUserName"));
                    break;
                case UserResource:
                {
                    var id = Try(() => (int?)g.Int(c.Address, UserResource, "_resource"), null, notes, "UserResourceContext._resource");
                    // Its "+" (Ehsan 2026-11-12: "pressed + next to the 0/5 tokens and confirm ... the refill is the one I collected"): opens the refill window.
                    var resName = id is { } rn ? g.EnumName(ResourceEnum, rn) : null;
                    // Only tokens and energy: the Gem "+" opens the shop and Silver's an offer (never a target).
                    if (resName is { } rk && (rk == "Energy" || rk.Contains("Token", StringComparison.Ordinal)))
                    foreach (var x in SelfAndBelow(i).Where(x => x.Name.StartsWith("AddButton", StringComparison.Ordinal) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                        targets.Add(Make("resource-add", $"{resName ?? "resource"}: +", x, x, resName));
                    hud.Add(new HudResource(id is { } r ? g.EnumName(ResourceEnum, r) ?? r.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
                        Try(() => StringValue(g, g.Ref(c.Address, UserResource, "_value")), null, notes, "UserResourceContext._value"),
                        Try(() => StringValue(g, g.Ref(c.Address, UserResource, "_incrementStatusText")), null, notes, "UserResourceContext._incrementStatusText")));
                    break;
                }
                case MultiRefill:
                {
                    // Its Confirm only when the game has the inbox's items selected and has some (never the gem offer).
                    var toggle = Try(() => IntValue(g, g.Ref(c.Address, MultiRefill, "_toggleState")), null, notes, "ResourceMultiRefillOverlayContext._toggleState");
                    var inboxCount = Try(() => IntValue(g, g.Ref(c.Address, MultiRefill, "_inboxCount")), null, notes, "ResourceMultiRefillOverlayContext._inboxCount");
                    if (toggle == 0 && inboxCount is > 0)
                        foreach (var x in SelfAndBelow(i).Where(x => x.Name == "Default_h" && x.Path.Contains("/Buttons/", StringComparison.Ordinal) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                            targets.Add(Make("refill-use", $"refill: use from the inbox ({inboxCount} there)", x, x, $"inbox {inboxCount}"));
                    break;
                }
                case InboxItem:
                {
                    var title = Try(() => StringValue(g, g.Ref(c.Address, InboxItem, "_title")), null, notes, "InboxItemContext._title");
                    var message = Try(() => StringValue(g, g.Ref(c.Address, InboxItem, "_message")), null, notes, "InboxItemContext._message");
                    var icon = Try(() => StringValue(g, g.Ref(c.Address, InboxItem, "_iconUrl")), null, notes, "InboxItemContext._iconUrl");
                    // Titles come blank for many items (seen 2026-11-01): the reward's resource type says what it is.
                    var reward = Try(() => g.Ref(c.Address, InboxItem, "_inboxRewardItemContext"), 0UL, notes, "InboxItemContext._inboxRewardItemContext");
                    var rewardAvatar = reward == 0 ? 0UL : Try(() => g.Ref(reward, InboxReward, "_itemAvatar"), 0UL, notes, "InboxRewardItemContext._itemAvatar");
                    var resourceId = rewardAvatar == 0 ? null : Try(() => IntValue(g, g.Ref(rewardAvatar, ItemAvatarCtx, "_resourceType")), null, notes, "ItemAvatarContext._resourceType");
                    if (resourceId is { } rid) icon = $"{icon} {g.EnumName(ResourceEnum, rid) ?? rid.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                    // The item's own kind and picture: a Classic Arena Refill reads as "Silver" by its resource type alone (2026-11-03).
                    if (rewardAvatar != 0)
                    {
                        var itemType = Try(() => IntValue(g, g.Ref(rewardAvatar, ItemAvatarCtx, "_itemType")), null, notes, "ItemAvatarContext._itemType");
                        var kind = Try(() => IntValue(g, g.Ref(rewardAvatar, ItemAvatarCtx, "_kindId")), null, notes, "ItemAvatarContext._kindId");
                        var picture = Try(() => StringValue(g, g.Ref(rewardAvatar, ItemAvatarCtx, "_iconUrl")), null, notes, "ItemAvatarContext._iconUrl");
                        icon = $"{icon} item {itemType}/{kind} {picture}";
                    }
                    var valid = Try(() => BoolValue(g, g.Ref(c.Address, InboxItem, "_isValid")), null, notes, "InboxItemContext._isValid");
                    // The row's Collect is "BTN_2" (seen 2026-11-01), not a name that says so.
                    var (button, why) = Named(i, CollectName(), null);
                    if (button is null && SelfAndBelow(i).FirstOrDefault(x => x.Name == "BTN_2" && x.Interactable is not null && x.ActiveInHierarchy) is { } row) (button, why) = (row, null);
                    var target = Make("inbox-collect", $"inbox: Collect \"{title ?? message ?? "?"}\"", n, button, why, id: inbox.Count);
                    targets.Add(target);
                    var expires = Try(() => StringValue(g, g.Ref(c.Address, InboxItem, "_expirationTime")), null, notes, "InboxItemContext._expirationTime");
                    inbox.Add(new InboxEntry(title, message, icon, valid, target, expires));
                    break;
                }
            }
        }

        // The Super Raid box: on or off from the team context's MultiRunContext; "locked" or "unavailable" when it cannot be ticked.
        // The crypt's team screen's context derives from the PvE one (HeroesSelectionFractionWarsDialogContext : HeroesSelectionPveDialogContext; its
        // MultiRun at the same place): its box read the same way (2026-11-12 16:33: "the Super Raid box is not found" on the High Elves crypt).
        if (PlayTargets.IsTeamView(t.View) && nodes.FirstOrDefault(x => x.Context?.Class is PveTeam or FwTeamCtx or DtTeamCtx) is { } pveTeam)
        {
            var isDt = pveTeam.Context!.Class == DtTeamCtx;
            var mr = isDt ? Try(() => g.Ref(pveTeam.Context!.Address, DtTeamCtx, "_multiRun"), 0UL, notes, "HeroesSelectionDoomTowerDialogContext._multiRun")
                : Try(() => g.Ref(pveTeam.Context!.Address, PveTeam, "MultiRun"), 0UL, notes, "HeroesSelectionPveDialogContext.MultiRun");
            if (mr != 0)
            {
                var active = Try(() => BoolValue(g, g.Ref(mr, MultiRunCtx, "_active")), null, notes, "MultiRunContext._active");
                var enabled = Try(() => BoolValue(g, g.Ref(mr, MultiRunCtx, "_enabled")), null, notes, "MultiRunContext._enabled");
                var locked = Try(() => BoolValue(g, g.Ref(mr, MultiRunCtx, "_locked")), null, notes, "MultiRunContext._locked");
                var blocks = nodes.Where(x => x.BindingPath == "MultiRun").Select(x => x.Index).ToHashSet();
                var found = false;
                foreach (var x in nodes)
                {
                    if (x.Name != "Checkbox" || !x.ActiveInHierarchy || x.Screen is null || !blocks.Contains(x.Parent)) continue;
                    // What the box shows is the truth (2026-11-06: its tick On_h hidden while MultiRunContext._active read true, so every "off" click
                    // turned it on): the tick and the lock under the box, else the context.
                    var shown = nodes.Where(y => y.Parent == x.Index).ToList();
                    var tick = shown.FirstOrDefault(y => y.Name == "On_h");
                    var lockShown = shown.FirstOrDefault(y => y.Name == "Locked_h")?.ActiveInHierarchy;
                    var on = tick is not null ? tick.ActiveInHierarchy : active;
                    var state = locked == true || lockShown == true ? "locked" : enabled == false ? "unavailable" : on switch { true => "on", false => "off", _ => "unknown" };
                    found = true;
                    targets.Add(new UiTarget("super-raid", "team screen: Super Raid", null, t.View, x.Screen, true, true, x.FullyVisible, false, x.Path, state,
                        ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
                }
                // The Doom Tower's screen dump (2026-11-20 12:28) lists no Checkbox, only the 'MultiRun' block (210x46) and its BTN_Info: the block's left
                // part (clear of BTN_Info at the right end) is the control, its state from the context.
                if (!found && isDt)
                    foreach (var b in nodes.Where(x => x.BindingPath == "MultiRun" && x.ActiveInHierarchy && x.Screen is { } r && r.Width > 0).Take(1))
                    {
                        var r = b.Screen!.Value;
                        var state = locked == true ? "locked" : enabled == false ? "unavailable" : active switch { true => "on", false => "off", _ => "unknown" };
                        targets.Add(new UiTarget("super-raid", "Doom Tower team screen: Super Raid (the MultiRun block)", null, t.View,
                            new ClientRect(r.X + r.Width * 0.08f, r.Y + r.Height * 0.15f, r.Width * 0.55f, r.Height * 0.7f), true, true, b.FullyVisible, false, b.Path, state,
                            ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
                    }
            }
        }

        // Buttons the game binds by path rather than by a context of their own (seen 2026-10-29: the village HUD's sub-contexts are
        // fields of VillageHUDContext, bound by name: WorldMapButton → "BattleMap", InboxButton → "Inbox").
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.BindingPath is not { } bp || !n.ActiveInHierarchy) continue;
            var byPath = (t.View, bp) switch
            {
                (VillageHudView, "BattleMap") => ("village-battle", "village: Battle"),
                (VillageHudView, "Inbox") => ("village-inbox", "village: Inbox"),
                // The village's Tavern and Portal (names to confirm live; the 3D buildings may only be reachable by their HUD buttons).
                (VillageHudView, var b) when b.Contains("Tavern", StringComparison.OrdinalIgnoreCase) => ("village-tavern", "village: Tavern"),
                (VillageHudView, "HeroesInfo") => ("village-heroes", "village: Champions"),
                (VillageHudView, "HourlyGifts") => ("village-gifts", "village: playtime gifts"),
                (VillageHudView, "RecommendedQuests") => ("village-missions", "village: Missions"),
                // The Referral Programs button (seen 2026-11-18, top left): the missions' first step "Get a Referral Link".
                (VillageHudView, "ReferralProgram") => ("village-referral", "village: Referral Programs"),
                // Clan vs Clan (seen 2026-11-19 with Ehsan, KaelStormVex: top right, next to Tournaments).
                (VillageHudView, "CvcTournamentButton") => ("village-cvc", "village: Clan vs Clan"),
                (VillageHudView, var b) when b.Contains("Portal", StringComparison.OrdinalIgnoreCase) => ("village-portal", "village: Portal"),
                // The battle menu's Campaign card (AdventureModeContext, field _adventure: binding to confirm live).
                (BattleMenuView, var b) when b.Contains("Adventure", StringComparison.OrdinalIgnoreCase) || b.Contains("Campaign", StringComparison.OrdinalIgnoreCase)
                    => ("mode-campaign", "battle menu: Campaign"),
                // The battle menu's Clan Boss card (AllianceActivityModeContext, field _allianceActivity; binding to confirm live).
                (BattleMenuView, "ClanActivity") => ("mode-clan", "battle menu: Clan Boss"), // seen live 2026-10-31
                (ClanMapView, var b) when b.Contains("DemonLord", StringComparison.OrdinalIgnoreCase) => ("clan-demonlord", "clan: Demon Lord"),
                (ClanMapView, var b) when b.Contains("Chimera", StringComparison.OrdinalIgnoreCase) => ("clan-chimera", "clan: Chimera"),
                (ClanMapView, var b) when b.Contains("Hydra", StringComparison.OrdinalIgnoreCase) => ("clan-hydra", "clan: Hydra"),
                // The battle menu's Arena card (seen 2026-10-29: "Arena" bound to Arenas, its clickable Panel below).
                (BattleMenuView, "Arenas") => ("mode-arena", "battle menu: Arena"),
                // The battle menu's Faction Wars card: bound like the Arena card (name to confirm live: Fraction/Faction).
                (BattleMenuView, var b) when b.Contains("Fraction", StringComparison.OrdinalIgnoreCase) || b.Contains("FactionWars", StringComparison.OrdinalIgnoreCase)
                    => ("mode-fw", "battle menu: Faction Wars"),
                (BattleMenuView, var b) when b.Contains("CursedCity", StringComparison.OrdinalIgnoreCase) => ("mode-cc", "battle menu: Cursed City"),
                (BattleMenuView, "Tower") => ("mode-dt", "battle menu: Doom Tower"), // seen live 2026-10-31
                // The battle menu's Dungeons card (DungeonModeContext; binding name to confirm live).
                (BattleMenuView, var b) when b.Contains("Dungeon", StringComparison.OrdinalIgnoreCase) => ("mode-dungeon", "battle menu: Dungeons"),
                // The arena map's buildings: labels that follow the 3D scene (a canvas inside the view); Arena1x1 is the Classic Arena.
                (ArenaMapView, "Arena1x1") => ("arena-classic", "arena map: Classic Arena"),
                (ArenaMapView, "Arena3x3") => ("arena-tag", "arena map: Tag Team Arena"),
                _ => ((string?)null, (string?)null),
            };
            if (byPath.Item1 is not { } kind) continue;
            var own = Own(i);
            // A battle-menu card with its Locked_h showing (2026-11-20: Cursed City on the level 37-40 accounts; the tap does nothing): "locked".
            var lockedCard = t.View == BattleMenuView && SelfAndBelow(i).Any(y => y.Name == "Locked_h" && y.ActiveInHierarchy);
            if (own is not null && !targets.Any(x => x.Kind == kind && x.Path == own.Path)) targets.Add(Make(kind, byPath.Item2!, n, own, lockedCard ? "locked" : $"binding '{bp}'"));
        }

        // The dungeon map's dungeons (seen live 2026-10-30): a 3D scene with no contexts; each dungeon is a point named and bound by its
        // RegionTypeId name ("DragonsLair" at the building, 0x0), placed where the scene shows it (off screen until the map is dragged).
        // The target is a small square on that point; the click is checked by the stage list opening.
        if (t.View == DungeonsMapView)
            // The Iron Twins' point is "DoubleAscendDungeon" bound to "DoubleAscend" (seen 2026-10-31).
            foreach (var x in nodes.Where(x => x.ActiveInHierarchy && x.Screen is { Width: 0, Height: 0 }
                && (x.BindingPath == x.Name || x.Name == "DoubleAscendDungeon" && x.BindingPath == "DoubleAscend")))
            {
                var (px, py) = (x.Screen!.Value.X, x.Screen.Value.Y);
                var inside = px > 30 && py > 30 && px < t.ClientWidth - 30 && py < t.ClientHeight - 30;
                targets.Add(new UiTarget("dungeon-region", $"dungeons: {x.BindingPath}", null, t.View, new ClientRect(px - 25, py - 25, 50, 50), true, true, inside, false, x.Path,
                    $"region ({x.BindingPath})", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
            }

        // The campaign map (view "Map", seen live 2026-10-30) is a 3D scene like the dungeons': each chapter is a 0x0 point
        // "MapRegionItem" bound to "Region<N>" (RegionTypeId 100 + N), placed where the scene shows it (off screen until dragged).
        if (t.View == CampaignMapView && !targets.Any(x => x.Kind == "campaign-region"))
            foreach (var x in nodes.Where(x => x.ActiveInHierarchy && x.Screen is { Width: 0, Height: 0 } && x.Name.StartsWith("MapRegionItem", StringComparison.Ordinal)))
            {
                if (ChapterPoint().Match(x.BindingPath ?? "") is not { Success: true } m) continue;
                var (px, py) = (x.Screen!.Value.X, x.Screen.Value.Y);
                var inside = px > 30 && py > 30 && px < t.ClientWidth - 30 && py < t.ClientHeight - 30;
                // The point is the foot of the chapter's banner (seen 2026-10-30: a click there does nothing); the banner stands above it.
                targets.Add(new UiTarget("campaign-region", $"campaign: {x.BindingPath}", 100 + int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                    t.View, new ClientRect(px - 25, py - 95, 50, 60), true, true, inside && py > 110, false, x.Path, $"region ({x.BindingPath}), a map point", ClientWidth: t.ClientWidth,
                    ClientHeight: t.ClientHeight));
            }

        // The arena result closes on a tap (seen 2026-10-29: "CloseBlock", a click area with no button, over the lower part of the
        // screen with the champion avatars on it): the target is a strip at its bottom, clear of the avatars.
        if (t.View is ArenaResultView or FwResultView or DungeonResultView or StoryResultView or ClanResultView or HydraResultView or ChimeraResultView or TwinsResultView)
            foreach (var cb in nodes.Where(x => x.Name == "CloseBlock" && x.ActiveInHierarchy && x.Screen is not null).Take(1))
            {
                // Its "Content" child is the RETURN TO ARENA bar (seen 2026-10-29): the middle of that bar.
                var bar = nodes.FirstOrDefault(x => x.Parent == cb.Index && x.Name == "Content" && x.ActiveInHierarchy && x.Screen is not null)?.Screen ?? cb.Screen!.Value;
                var middle = new ClientRect(bar.X + bar.Width * 0.35f, bar.Y + bar.Height * 0.3f, bar.Width * 0.3f, bar.Height * 0.4f);
                targets.Add(new UiTarget("result-close", "arena result: Return to Arena", null, t.View, middle, true, true, true, false, cb.Path, "the RETURN TO ARENA bar",
                    ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
            }

        // A campaign or dungeon result's ways on (Ehsan 2026-11-05: "don't go back to base after each play"): Replay, Next and its team button, by name;
        // each only when exactly one element says so (the names are checked live: the bot dumps the screen when one is missing).
        if (t.View is DungeonResultView or StoryResultView or TwinsResultView or DtResultView or FwResultView)   // round 33: the crypt result too (Replay; a missing one is dumped)
            foreach (var (kind, want, label) in new[] { ("result-replay", ResultReplayName(), "Replay"), ("result-next", ResultNextName(), "Next"), ("result-team", ResultTeamName(), "team") })
            {
                var hits = nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                    && (want.IsMatch(x.Name) || x.BindingPath is { } bp && want.IsMatch(bp))).ToList();
                if (hits.Count == 1) targets.Add(Make(kind, $"{t.View}: {label}", hits[0], hits[0], hits[0].Name));
            }

        // Bot round 38: the dungeon result's WorldMapButton opens the Dungeons map (BattleFinishDungeonDialogContext.WorldMapViewKey = DungeonsMap in the 11.95 dump),
        // so the next dungeon is one tap from the result instead of Lobby, village, Battle, Dungeons. Only on the dungeon result, only when exactly one such button.
        if (t.View == DungeonResultView)
        {
            var maps = nodes.Where(x => x.Name == "WorldMapButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).ToList();
            if (maps.Count == 1) targets.Add(Make("result-map", $"{t.View}: Dungeons map", maps[0], maps[0], maps[0].Name));
        }

        // The Tag Team Arena's result screens (BattleFinishArena3x3RewardDialog, seen 2026-10-31: prizes and the league bar, no button) close
        // on a tap: the target is the empty strip near the bottom.
        // Live Arena's result (2026-11-03) too: its RETURN TO ARENA bar at the bottom is no element.
        if ((t.View.StartsWith("BattleFinishArena3x3", StringComparison.Ordinal) || t.View == "BattleFinishLiveArenaDialog") && !targets.Any(x => x.Kind == "result-close"))
            targets.Add(new UiTarget("result-close", "tag arena result: tap to continue", null, t.View,
                new ClientRect(t.ClientWidth * 0.40f, t.ClientHeight * 0.86f, t.ClientWidth * 0.2f, t.ClientHeight * 0.06f), true, true, true, false, t.View,
                "a tap on the empty bottom strip", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));

        // The game's background battles (2026-11-21: they block every new battle until their results are collected). A finished run shows
        // ResultBattleButton_h on its stage row (pressing it collects: free); a running one ActiveBackgroundBattle_h (icon BackgroundBattleRun_h or
        // BackgroundAutoClimb_h). What starts or stops a run is never pressed: the team screen's AutoBattleButton_h, StopBattleButton_h, any auto-climb button.
        for (var i = 0; i < nodes.Count; i++)
        {
            var x = nodes[i];
            // The status window's own ResultButton (seen 2026-11-15 under BackgroundBattleStatusOverlay; ResultClick opens the reward list). Its Stop/EndCurrent buttons are the game's message boxes, never pressed.
            if (x.Name == "ResultButton" && t.View.StartsWith("BackgroundBattleStatus", StringComparison.Ordinal) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null)
                targets.Add(Make("bg-result", $"background battle window: show results ({x.Path})", x, x, "the status window's results button"));
            else if (x.Name == "ResultBattleButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null)
                targets.Add(Make("bg-result", $"background battle: collect results ({x.Path})", x, x, "finished run: its results wait"));
            else if (x.Name == "ActiveBackgroundBattle_h" && x.ActiveInHierarchy)
            {
                var climb = Below(i).Any(c => c.Name == "BackgroundAutoClimb_h" && c.ActiveInHierarchy);
                targets.Add(Make("bg-running", $"background battle: running ({x.Path})", x, null, climb ? "auto-climb" : "run"));
            }
            else if (x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && (x.Name is "StopBattleButton_h" or "AutoBattleButton_h" || BackgroundStartName().IsMatch(x.Name)))
                targets.Add(Make("forbidden", $"background battle: {x.Name} (starts or stops a background run, never)", x, x, null) with { Forbidden = true });
        }

        // The team selection's Start (seen 2026-10-29: "Default_h", the big button bottom right; its Checkbox_h above is left alone).
        if (IsTeamView(t.View))
        {
            var start = nodes.Where(x => x.Name == "Default_h" && x.Interactable is not null && x.ActiveInHierarchy).ToList();
            // The Iron Twins' Start (Fortress Keys) is "DoubleAscend_h" (seen 2026-10-31); "AutoBattleButton_h" above it is never Start.
            if (start.Count == 0) start = nodes.Where(x => x.Name == "DoubleAscend_h" && x.Interactable is not null && x.ActiveInHierarchy).ToList();
            if (start.Count >= 1)
                targets.Add(Make("team-start", "team selection: Start", start[0], start.Count == 1 ? start[0] : null,
                    start.Count == 1 ? null : $"{start.Count} elements named Default_h"));
        }

        // The tower team screen's auto-climb checkbox (11.95: the small Checkbox_h above Start; on = Start launches a background auto-climb, 2026-11-22).
        // Offered only to turn it OFF (LivePlayGame checks the stored state first, never taps blind). Names that START a climb stay forbidden above.
        if (t.View == DoomTowerTeamView)
        {
            var boxes = nodes.Where(x => x.Name == "Checkbox_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).ToList();
            if (boxes.Count >= 1)
                targets.Add(Make("autoclimb-checkbox", "tower team screen: auto-climb checkbox (only to turn it off)", boxes[0], boxes.Count == 1 ? boxes[0] : null,
                    boxes.Count == 1 ? null : $"{boxes.Count} elements named Checkbox_h"));
        }

        // The game's Auto-Equip (Faction Wars gear mode GameAutoEquip, 2026-12-02): the picker header's "QuickEquipButton" on the champion screen (its name is in
        // docs/READING-THE-GAME.md; the game's QuickEquipArtifactsContext / QuickEquipAccessoriesContext behind it, one per picker tab, OnQuickEquipClick). Exactly one
        // shown button is a target (two shown: none, never a guess); its note names the tab when the element's path does (else null: the flow checks the listed pieces).
        // The swap confirmation Auto-Equip may open (QuickEquipSwapConfirmOverlay, whose context has only OnContinue): its one Continue-named button, nothing else.
        if (t.View == "HeroesInfoOverlay")
        {
            var quick = nodes.Where(x => x.Name == AutoEquipButtonName && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).ToList();
            if (quick.Count == 1) targets.Add(Make("auto-equip", "champion screen: Auto-Equip", quick[0], quick[0], AutoEquipTab(quick[0].Path)));
            else if (quick.Count > 1) notes.Add($"champion screen: {quick.Count} shown {AutoEquipButtonName} elements: no Auto-Equip target");
        }
        if (t.View == AutoEquipConfirmView)
        {
            var go = nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && IsAutoEquipContinue(x.Name, x.BindingPath)).ToList();
            if (go.Count == 1) targets.Add(Make("auto-equip-continue", "auto-equip confirmation: Continue", go[0], go[0], null));
            else notes.Add($"auto-equip confirmation: {go.Count} Continue buttons; buttons: " + string.Join("; ", nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy).Select(x => x.Path)));
        }

        // The champion screen's Tavern button: a "Button_h" whose path names the Tavern (when its context is not bound on the node).
        if (t.View == "HeroesInfoOverlay" && !targets.Any(x => x.Kind == "champion-tavern"))
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                && x.Path.Contains("Tavern", StringComparison.OrdinalIgnoreCase)).Take(1))
                targets.Add(Make("champion-tavern", "champion screen: Tavern", x, x, x.Path));
        if (t.View == "HeroesInfoOverlay" && !targets.Any(x => x.Kind == "champion-tavern"))
            notes.Add("champion screen buttons: " + string.Join("; ", nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Name == "Button_h").Select(x => x.Path)));

        // The Tavern (HeroesDevelopmentDialog): its Rank Up tab (a toggle whose path says RankUp) and the tab's Fast Rank Up button.
        if (t.View == TavernView)
            foreach (var x in nodes.Where(x => x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.IsOn is not null && x.Path.Contains("RankUp", StringComparison.OrdinalIgnoreCase) && !x.Path.Contains("Fast", StringComparison.OrdinalIgnoreCase))
                    targets.Add(Make("tavern-rankup-tab", "tavern: Rank Up tab", x, x, x.IsOn == true ? "on" : "off"));
                else if (x.Interactable is not null && (x.Name.Contains("FastRankUp", StringComparison.OrdinalIgnoreCase)
                    || x.BindingPath?.Contains("FastRankUp", StringComparison.OrdinalIgnoreCase) == true))
                    targets.Add(Make("tavern-fast-rankup", "tavern: Fast Rank Up", x, x, null));
            }

        // The Demon Lord's Battle button (in AllianceEnemiesDialog, by its name; to confirm live).
        if (t.View == ClanDialogView || nodes.Any(x => x.Context?.Class == ClanDialog))
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && FightName().IsMatch(x.Name)
                && !NotFightName().IsMatch(x.Name)).Take(1))
                targets.Add(Make("clan-battle", "clan boss: Battle", x, x, x.Path));

        // The alliance boss's Collect Chest (seen 2026-11-13 on killer8465 after the reset: BTN_2_CollectChest_h over a greyed Start; yesterday's chest
        // must be taken before the next battle).
        if (t.View == ClanDialogView || nodes.Any(x => x.Context?.Class == ClanDialog))
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && x.Name.Contains("CollectChest", StringComparison.OrdinalIgnoreCase)).Take(1))
                targets.Add(Make("clan-collect", "clan boss: Collect Chest", x, x, x.Path));

        // The Market's Get on the item's page (never in the real-money Shop, which the bot does not open).
        if (t.View is not "BankOverlay")
            foreach (var x in nodes.Where(x => x.Name == "BuyButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("market-get", "market: Get", x, x, x.Path));

        // A shard's page in the Market (seen 2026-10-31): its two ButtonContext buttons, Cancel ("0") and Get ("1").
        if (t.View == "PrizeInfoOverlay")
            foreach (var x in nodes.Where(x => x.Name == "1" && x.Context?.Class == "Client.ViewModel.Contextes.ButtonContext" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("market-get", "market: Get", x, x, x.Path));

        // The quests' Claim all (seen 2026-11-01: a plain button, its context not on it, so the context's case above never saw it: quests stood
        // done and unclaimed) and a row's own Claim, when the game enables them.
        if (t.View == "QuestsDialog")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.Name == "ClaimAllButton" && !targets.Any(o => o.Kind == "quest-claim-all" && o.Path == x.Path)) targets.Add(Make("quest-claim-all", "quests: Claim all", x, x, "available"));
                else if (x.Name == "ClaimButton_h") targets.Add(Make("quest-claim", "quests: Claim", x, x, x.Path));
            }

        // Clan Boss: the question before a normal battle (Continue; the rest is its close and the "don't ask again" box).
        if (t.View is "AllianceBossQuickBattleConfirmOverlay" or "ChimeraQuickBattleConfirmOverlay")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && x.IsOn is null && !x.Name.Contains("Close", StringComparison.OrdinalIgnoreCase)
                && !x.Name.Contains("Check", StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Screen!.Value.X).Take(1))
                targets.Add(Make("clan-continue", "clan boss: Continue", x, x, x.Path));

        // Clan Boss: a Quick Battle's result: CONTINUE is a tap on the bottom strip, no button.
        if (t.View == "AllianceBossQuickBattleOverlay")
            targets.Add(new UiTarget("back", "clan boss result: continue", null, t.View, new ClientRect(t.ClientWidth * 0.44f, t.ClientHeight * 0.875f, t.ClientWidth * 0.12f, t.ClientHeight * 0.045f),
                true, true, true, false, t.View, "a tap on CONTINUE", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));

        // A free offer's "Get this for free?": its Claim (the live game presses it only right after a tile marked free).
        if (t.View == "StaticOfferInfoOverlay")
            foreach (var x in nodes.Where(x => x.Name == "BuyPackButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("shop-claim", "shop: Claim", x, x, x.Path));

        // The battle menu's Live Arena button (seen 2026-11-01).
        if (t.View == BattleMenuView)
            foreach (var x in nodes.Where(x => x.Name == "OpenLiveArenaButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("live-open", "battle menu: Live Arena", x, x, null));

        // The Forge Pass and Challenges: the ways in, the tabs, and only their claim buttons (never "BuyPassOrLevels" or a Go).
        if (t.View == VillageHudView)
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.Name == "BattlePass_h") targets.Add(Make("village-pass", "village: Passes", x, x, null));
                else if (x.Name == "AllianceButton") targets.Add(Make("village-clan", "village: Clan", x, x, null));
                else if (x.Name == "ChallengesButton_h") targets.Add(Make("village-challenges", "village: Challenges", x, x, null));
            }
        if (t.View is "BattlePassDialog" or "ChallengesDialog")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.IsOn is not null && x.Name is "LevelReward" or "DailyQuests" or "WeeklyQuests_h" or "PermanentQuests_h") targets.Add(Make("pass-tab", $"forge pass: {x.Name}", x, x, null));
                else if (x.IsOn is not null && x.Name is "0_Heroes" or "1_Artifacts" or "2_Dungeons" or "3_Arena" or "4_Badges") targets.Add(Make("challenge-tab", $"challenges: {x.Name}", x, x, null));
                else if (x.Name.Contains("Claim", StringComparison.OrdinalIgnoreCase) || x.Name == "CollectAllRewardsButton") targets.Add(Make("pass-claim", $"claim: {x.Name}", x, x, x.Path));
            }

        // The Shop's sections (seen 2026-11-16: Packs, Bank, Gem, Daily & Progression, Limited Special Offers; the daily free gift is not in the one it
        // opens on) and a section's own tabs (Daily & Progression, Limited: DailyAndLimitedTabsButtonContext). Only to look for an offer the game marks free.
        if (t.View == ShopView)
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.IsOn is not null && x.Name is "Packs" or "Bank" or "Gem" or "Daily_h" or "Limited_h") targets.Add(Make("shop-section", $"shop: {x.Name}", x, x, x.Name));
                else if (x.Context?.Class.EndsWith(".DailyAndLimitedTabsButtonContext", StringComparison.Ordinal) == true && int.TryParse(x.Name, out var k))
                    // A tab with a red dot (an active Indicator under it) says so in its name: only those are visited each time (2026-11-20: all 11 took 30 s).
                    targets.Add(Make("shop-subtab", $"shop: tab {k}" + (nodes.Any(n => n.ActiveInHierarchy && RedDot(n.Name) && n.Path.StartsWith(x.Path + "/", StringComparison.Ordinal)) ? ShopDotSuffix : ""), x, x, x.Path, id: k));
            }

        // Clan vs Clan (seen 2026-11-19 with Ehsan, KaelStormVex): the left tabs (Versus, Milestones, PersonalMilestones_h, ...) and the Claim buttons.
        // Milestones: a ClaimButton_h under each milestone column, clickable when reached and not taken; taken columns have none, future ones are
        // disabled; a claim gives no popup (the button goes). Personal milestones and the Versus chest: a Claim/Collect appears after the event ends.
        if (t.View == "CvcTournamentDialog")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.Name is "Versus" or "Milestones" or "PersonalMilestones_h" && x.Context is null)
                    targets.Add(Make("cvc-tab", $"cvc: tab {x.Name}", x, x, x.Name));
                else if (x.Name.Contains("Claim", StringComparison.OrdinalIgnoreCase) || x.Name.Contains("Collect", StringComparison.OrdinalIgnoreCase))
                    targets.Add(Make("cvc-claim", $"cvc: {x.Name}", x, x, x.Path));
            }

        // The daily login programs (7/14-day, monthly 35-day, 90-day, the advent calendar; side menu, 2026-11-20; static analysis only, button names not yet
        // seen live): a day's Collect. A button named Collect/Claim, or a day item (its context class) with an active Collect/Claim/Ready/red-dot element
        // below it. Never a button that buys, unlocks, shares or costs (names: Buy, Purchase, Unlock, Gem, Price, Share, Premium, Skip, Restore).
        if (LoyaltyViews.Contains(t.View))
            for (var k = 0; k < nodes.Count; k++)
            {
                var x = nodes[k];
                if (x.Interactable is null || !x.ActiveInHierarchy || x.Screen is null) continue;
                var cls = x.Context?.Class ?? "";
                var item = cls.EndsWith(".LoyaltyDayItemContext", StringComparison.Ordinal) || cls.EndsWith(".Loyalty90DItemContext", StringComparison.Ordinal)
                    || cls.EndsWith(".MonthlyLoyaltyItemContext", StringComparison.Ordinal) || cls.EndsWith(".AdventCalendarSlotContext", StringComparison.Ordinal);
                var button = !item && LoyaltyCollectName(x.Name);
                if (!item && !button) continue;
                if (LoyaltyPaidName(x.Name) || LoyaltyPaidPath(x.Path)) continue;
                if (item && !SelfAndBelow(k).Any(y => y.ActiveInHierarchy && (LoyaltyCollectName(y.Name) || RedDot(y.Name)))) continue;
                if (item && SelfAndBelow(k).Any(y => y.ActiveInHierarchy && LoyaltyPaidName(y.Name))) continue;
                targets.Add(Make("loyalty-claim", $"loyalty: {x.Name}", x, x, x.Path, id: x.Index));
            }

        // The Referral Program (seen 2026-11-18, SocialActivityDialog): each free friend slot's "Get Referral Link" (SendLinkutton, the game's spelling). It
        // copies the account's link to the clipboard; that is all "Get a Referral Link" asks (Ehsan 2026-11-18).
        if (t.View == "SocialActivityDialog")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && x.Name == "SendLinkutton"))
                targets.Add(Make("referral-getlink", "referral: Get Referral Link", x, x, x.Path));

        // The Clan screen (seen 2026-11-16): its tabs (Tab1 Info, Tab2 Members, ...) and, on Members, the account's own row's Check In (the only one
        // shown: the other rows' are inactive). Ehsan: "you always miss the check-in; it is done once a day at the clan's reset".
        if (t.View == "AllianceOverlay")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.IsOn is not null && x.Name.StartsWith("Tab", StringComparison.Ordinal) && int.TryParse(x.Name[3..], out var n))
                    targets.Add(Make("clan-tab", $"clan: tab {n}", x, x, x.Name, id: n));
                else if (x.Name == "CheckInButton_h") targets.Add(Make("clan-checkin", "clan: Check In", x, x, x.Path));
            }

        // A champion's masteries: the fourth tab, the big Masteries button (a fixed spot on that tab), and Learn on a mastery's panel. Its GetMaxMasteryButton_h and
        // the screen's plus buttons buy scrolls: never targets.
        if (t.View == UiState.ChampionScreenView)
        {
            foreach (var x in nodes.Where(x => x.Name == "4" && x.IsOn is not null && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("mastery-tab", "champion: masteries tab", x, x, x.IsOn == true ? "on" : "off"));
            targets.Add(new UiTarget("mastery-open", "champion: Masteries", null, t.View, new ClientRect(t.ClientWidth * 0.80f, t.ClientHeight * 0.90f, t.ClientWidth * 0.14f, t.ClientHeight * 0.05f),
                true, true, true, false, t.View + "/(Masteries)", "a fixed spot on the masteries tab", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        }
        if (t.View == "MasteryInfoOverlay")
            foreach (var x in nodes.Where(x => x.Name == "LearnButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("mastery-learn", "mastery: Learn", x, x, null));

        // Starting a second tree: the game warns the third gets locked (seen 2026-11-02); its Unlock costs the mastery's own scrolls.
        if (t.View == "OpenLastAvailableTreeOverlay")
            foreach (var x in nodes.Where(x => x.Name == "LearnButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("mastery-unlock", "mastery: Unlock the second tree", x, x, null));

        // Masteries with gems (the champion page's option only: ApplyMasteriesAsync refuses them without it): the panel's "max" button and the buy screen's buttons.
        if (t.View == "MasteryInfoOverlay")
            foreach (var x in nodes.Where(x => x.Name == "GetMaxMasteryButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("mastery-getmax", "mastery: get the scrolls", x, x, null));

        // Rewards (a new account, 2026-11-03: "they are everywhere"): the village's side menu (its tab and its reward buttons), Progression Rewards' Claims,
        // the Plarium Points milestones ready to collect, the events' cards and their web pages (no elements: Claim All and the X at their fixed spots).
        if (t.View == VillageHudView)
        {
            foreach (var x in nodes.Where(x => x.Name == "Button" && x.Path.Contains("/HiddenMenu/", StringComparison.Ordinal) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("menu-open", "village: the side menu", x, x, null));
            foreach (var x in nodes.Where(x => x.Name is "MilestoneReward" or "PlariumProgram_h" or "MonthlyGifts_h" or "AdventCalendar_h" or "Loyalty14DayProgram_h"
                or "Loyalty7DayProgram_h" or "LoyaltyProgramsAggregator_h"
                && x.Path.Contains("/HiddenMenu/", StringComparison.Ordinal) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
                targets.Add(Make("menu-item", $"side menu: {x.Name}", x, x, x.Name));
            // The open menu's out-of-panel click catcher (bot round 19; HiddenMenuContext.OnOutOfPanelClick -> Hide): HiddenMenu/UiCollider_h is active only while
            // the menu is out and covers the village behind it. The first tap on anything else (the Events button, 2026-11-25: 8 visits of 8) is swallowed by it and
            // only closes the menu; its right part (clear of the panel) is the way to close it. Esc would open the game's exit box instead.
            foreach (var x in nodes.Where(x => x.Name == "UiCollider_h" && x.Path.EndsWith("/HiddenMenu/UiCollider_h", StringComparison.Ordinal) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
            {
                var r = x.Screen!.Value;
                targets.Add(Make("menu-close", "village: outside the side menu", x, x, null) with { Rect = new ClientRect(r.X + r.Width * 0.7f, r.Y + r.Height * 0.4f, r.Width * 0.2f, r.Height * 0.2f) });
            }
            // Its red dot in the note (2026-11-17, Ehsan: "just the one has red dot and claim if there is anything to claim").
            for (var i = 0; i < nodes.Count; i++)
            {
                var x = nodes[i];
                if (x.Name != "EventsButton" || x.Interactable is null || !x.ActiveInHierarchy || x.Screen is null) continue;
                var dot = SelfAndBelow(i).Any(y => y.ActiveInHierarchy && RedDot(y.Name));
                targets.Add(Make("event-card", "village: Events", x, x, dot ? "open dot" : "open", id: -1));
                break;
            }
            // The Tournaments button (a web page: its cards cannot be read; 2026-11-17): its dot in the note.
            for (var i = 0; i < nodes.Count; i++)
            {
                var x = nodes[i];
                if (x.Name != "TournamentsButton_h" || x.Interactable is null || !x.ActiveInHierarchy || x.Screen is null) continue;
                var dot = SelfAndBelow(i).Any(y => y.ActiveInHierarchy && RedDot(y.Name));
                targets.Add(Make("event-card", "village: Tournaments", x, x, dot ? "open dot" : "open", id: -2));
                break;
            }
        }
        // A challenge's own window (Ehsan's claims, recorded 2026-11-03): the card's Claim opens it, its Claim (BTN_2) takes the reward.
        if (t.View == "ChallengeQuestOverlay")
            foreach (var x in nodes.Where(x => x.Name == "BTN_2" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("challenge-confirm", "challenge: Claim", x, x, null));
        if (t.View == "MilestoneRewardOverlay")
            foreach (var x in nodes.Where(x => x.Name == "BTN_3_M40_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
                targets.Add(Make("reward-claim", "progression rewards: Claim", x, x, x.Path));
        if (t.View == "PlariumProgramDialog")
        {
            // Ready: its own ReadyToCollect_h shows (paths repeat from milestone to milestone: the element's own children are looked at).
            for (var k = 0; k < nodes.Count; k++)
                if (nodes[k] is { Name: "MilestoneReward", ActiveInHierarchy: true, Screen: not null } x && x.Interactable is not null
                    && SelfAndBelow(k).Any(r => r.Name == "ReadyToCollect_h" && r.ActiveInHierarchy))
                    targets.Add(Make("reward-claim", "plarium points: Collect", x, x, x.Path, id: k));
            foreach (var x in nodes.Where(x => x.Name is "PlariumPointsButton" or "PlariumPlatformTicketsButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
                targets.Add(Make("reward-tab", $"plarium points: {x.Name}", x, x, x.Path));
        }
        if (t.View == "SoloEventsDialog")
        {
            var cards = nodes.Where(x => x.Name == "Background_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).OrderBy(x => x.Screen!.Value.Y).ToList();
            // A card's red dot (Indicator_h, a sibling of its Background_h under the SoloEventItemContext; seen 2026-11-17 on Gear Hunters): "dot" in its note.
            for (var k = 0; k < cards.Count; k++)
            {
                var at = -1;
                for (var q = 0; q < nodes.Count; q++) if (ReferenceEquals(nodes[q], cards[k])) { at = q; break; }
                var item = at;
                while (item > 0 && nodes[item].Context?.Class.EndsWith("SoloEventItemContext", StringComparison.Ordinal) != true) item--;
                var dot = item >= 0 && nodes[item].Context?.Class.EndsWith("SoloEventItemContext", StringComparison.Ordinal) == true
                    && SelfAndBelow(item).Any(y => y.ActiveInHierarchy && RedDot(y.Name));
                targets.Add(Make("event-card", $"events: card {k + 1}", cards[k], cards[k], dot ? "dot" : null, id: k));
            }
        }
        // An event's own screen (bot round 2, 2026-11-25; the game opens it from the Events button when one event is started): its Claim All button,
        // found by name (UniversalEventRewardModule.OnClaimAllClick); never one that buys, unlocks or costs. Names not seen live yet.
        if (EventViews.IsNative(t.View))
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null && EventViews.IsClaimAll(x.Name, x.Path)))
                targets.Add(Make("event-claimall", $"{t.View}: {x.Name}", x, x, x.Path));
        // Tabs of an event's own screen with a red dot (bot round 17): opened to find the rewards behind them (the Rewards and Ratings tabs of a co-op event).
        if (EventViews.IsNative(t.View) || EventViews.IsCooperation(t.View))
            for (var i = 0; i < nodes.Count; i++)
            {
                var x = nodes[i];
                if (x.Interactable is null || !x.ActiveInHierarchy || x.Screen is null) continue;
                if (EventRewards.IsDottedTab(x.Name, x.IsOn, SelfAndBelow(i).Any(y => y.ActiveInHierarchy && RedDot(y.Name))))
                    targets.Add(Make("event-tab", $"event: tab {x.Name}", x, x, "dot", id: i));
            }
        // Any web page's X (events, tournaments): Ehsan's taps closed it at about 95.7% across, 3% down (recorded 2026-11-03).
        if (t.View.EndsWith("WebView", StringComparison.Ordinal))
            targets.Add(new UiTarget("event-close", "web page: X (its spot)", null, t.View,
                new ClientRect(t.ClientWidth * 0.948f, t.ClientHeight * 0.015f, t.ClientWidth * 0.018f, t.ClientHeight * 0.03f), true, true, true, false, t.View, null,
                ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        if (t.View == "SoloEventInfoWebView")
        {
            targets.Add(new UiTarget("event-claimall", "event: Claim All (its spot)", null, t.View,
                new ClientRect(t.ClientWidth * 0.775f, t.ClientHeight * 0.45f, t.ClientWidth * 0.07f, t.ClientHeight * 0.05f), true, true, true, false, t.View, null,
                ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        }

        // The pass hub (a new account, 2026-11-03: Apprentice, Pioneer and a locked one): each pass's card opens its own pass screen.
        if (t.View == "BattlePassAggregatorDialog")
        {
            var cards = nodes.Where(x => x.Name == "Background" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).OrderBy(x => x.Screen!.Value.X).ToList();
            // The card's own item context says whether the pass is open to this account (bot round 19): a locked card carries "locked: reach account level N".
            string? NoteOf(UiNode bg) => passHub?.Where(p => bg.Path.StartsWith(nodes[p.Node].Path + "/", StringComparison.Ordinal)).Select(p => p.Note).FirstOrDefault();
            for (var k = 0; k < cards.Count; k++) targets.Add(Make("pass-card", $"pass hub: card {k + 1}", cards[k], cards[k], NoteOf(cards[k]), id: k));
        }

        // The game's tutorial (WizardView, a new account, 2026-11-03): its Next, or where its arrow points (ArrowHolder is the arrow's tip). Its elements read
        // as clipped and not interactable, the game takes the tap itself: targets made by hand, like the result screens'.
        if (t.View == "WizardView")
        {
            foreach (var x in nodes.Where(x => x.Name == "NextLabel_h" && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(new UiTarget("wizard-next", "tutorial: Next", null, t.View, x.Screen, true, true, true, false, x.Path, null,
                    ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
            foreach (var x in nodes.Where(x => x.Name == "ArrowHolder" && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(new UiTarget("wizard-arrow", "tutorial: where its arrow points", null, t.View,
                    new ClientRect(x.Screen!.Value.X - 6, x.Screen.Value.Y - 6, 12, 12), true, true, true, false, x.Path, null, ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        }

        // The "no clan" screen's Quick Join (Ehsan 2026-11-06: "auto join clan"; names to confirm live): an interactable element of the dialog whose name or
        // binding says quick / auto join, never one that creates a clan or costs anything.
        if (t.View.EndsWith("AllianceLessDialog", StringComparison.Ordinal))
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                && System.Text.RegularExpressions.Regex.IsMatch(x.Name + " " + (x.BindingPath ?? ""), @"(Quick|Fast|Auto|Random)\w*Join|Join\w*(Quick|Fast|Auto|Random)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                && !System.Text.RegularExpressions.Regex.IsMatch(x.Name + " " + (x.BindingPath ?? ""), @"Create|Gem|Buy|Price", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Take(1))
                targets.Add(Make("clan-quickjoin", "no clan: Quick Join", x, x, x.Name));

        // Live Arena's badge above the village's Battle button: only while it is open (Ehsan 2026-11-03: "the bot should use that to see when it is live"). Read, never clicked.
        if (t.View == VillageHudView)
            foreach (var x in nodes.Where(x => x.Name == "LiveArenaAvailable_h" && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("live-badge", "village: Live Arena is open", x, x, null));

        // The Guardian Ring: its building's spot, the first Sparring Pit figure (its plus; the slot's buttons below cost gems and are never targets), and Confirm.
        if (t.View == VillageHudView)
            targets.Add(new UiTarget("village-academy", "village: Guardian Ring (the building's spot)", null, t.View, new ClientRect(t.ClientWidth * 0.61f, t.ClientHeight * 0.44f, t.ClientWidth * 0.04f, t.ClientHeight * 0.06f),
                true, true, true, false, "VillageHUD/(Guardian Ring)", "a fixed spot on the default village view", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        if (t.View == "AcademyDialog")
            targets.Add(new UiTarget("pit-slot", "sparring pit: the first slot", null, t.View, new ClientRect(t.ClientWidth * 0.27f, t.ClientHeight * 0.36f, t.ClientWidth * 0.03f, t.ClientHeight * 0.06f),
                true, true, true, false, "AcademyDialog/(first slot)", "a fixed spot", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));
        // A Sparring Pit slot whose training bar is full ("Level Ready", the Guardian Ring's red dot; Ehsan 2026-11-17): its "Upgrade to Lvl. N" button
        // (LevelUpButton_h). Only that one: the gem buttons below it (the slot's Upgrade, Unlock) are never targets.
        if (t.View == "AcademyDialog")
            foreach (var x in nodes.Where(x => x.Name == "LevelUpButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
                targets.Add(Make("pit-levelup", "sparring pit: Level Up", x, x, null));
        if (t.View == "TrainingCampHeroSelectionOverlay")
            foreach (var x in nodes.Where(x => x.Name == "BTN_2" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("pit-confirm", "sparring pit: Confirm", x, x, null));

        // The tower's Normal / Hard dropdown (seen 2026-11-02): its button, and its items while it is open.
        if (t.View == "DoomTowerHUD")
            foreach (var x in nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null))
            {
                if (x.Name == "Dropdown") targets.Add(Make("dt-difficulty", "doom tower: difficulty", x, x, null));
                else if (x.Name.StartsWith("Item ", StringComparison.Ordinal) && x.IsOn is not null) targets.Add(Make("dt-difficulty-item", $"doom tower: {x.Name}", x, x, x.IsOn == true ? "selected" : null));
            }

        // A stalled arena round: pause, Skip Battle, its Skip (never Quit Series).
        if (t.View == BattleHudView)
            foreach (var x in nodes.Where(x => x.Name == "PauseButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("battle-pause", "battle: Pause", x, x, null));
        if (t.View == "BattlePauseDialog")
            foreach (var x in nodes.Where(x => x.Name == "GiveUpButton_h" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("battle-giveup", "battle: Skip Battle", x, x, null));
        if (t.View == "BattlePauseDialog")
            foreach (var x in nodes.Where(x => x.Name == "ResumeButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("battle-resume", "battle: Resume", x, x, null));
        // The inbox's "the most is 10: claiming loses the rest" (bot round 32): its OK claims and loses the part over the cap; pressed only for an entry about to expire.
        if (t.View == "MissingResourceOverlay")
            foreach (var x in nodes.Where(x => InboxLoss.IsOkButton(x.Name) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("inbox-accept-loss", "missing resource: OK (claim, losing the rest)", x, x, null));
        // The Tavern's "this Champion can be used to Fuse another Champion" warning (2026-12-07): only its Cancel (never Sacrifice, named Confirm).
        if (t.View == PlayTargets.FuseWarningView)
            foreach (var x in nodes.Where(x => x.Name == "Cancel" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("fuse-cancel", "fuse warning: Cancel", x, x, null));
        if (t.View == UiState.MessageBoxView)
            foreach (var x in nodes.Where(x => x.Name == "1" && x.Context?.Class.EndsWith(".MessageBoxButtonContext", StringComparison.Ordinal) == true && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("battle-giveup-yes", "message box: second button", x, x, null));

        // The Tavern's Brew screen (seen 2026-11-17, KaelStormVex): its button on the Upgrade Level tab, the rank tabs (GradeItemContext, in order: 1★ ..
        // 6★), the four brews (in the game's affinity order: Magic, Force, Spirit, Void), each champion of the rank (its avatar's id), Upgrade and the X.
        if (t.View == TavernView)
            foreach (var x in nodes.Where(x => x.Name == "InstantBrewLevelUpButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("brew-open", "tavern: Brew", x, x, null));
        if (t.View == "InstantBrewLevelUpOverlay")
        {
            var grades = nodes.Where(x => x.Context?.Class.EndsWith(".GradeItemContext", StringComparison.Ordinal) == true && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null)
                .OrderBy(x => x.Screen!.Value.X).ToList();
            for (var k = 0; k < grades.Count; k++) targets.Add(Make("brew-grade", $"brew: {k + 1}★ tab", grades[k], grades[k], null, id: k + 1));
            var brews = nodes.Where(x => x.Context?.Class.EndsWith(".InstantBrewLevelUpBrewItemContext", StringComparison.Ordinal) == true && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null)
                .OrderBy(x => x.Screen!.Value.X).ToList();
            string[] affinities = ["Magic", "Force", "Spirit", "Void"];
            for (var k = 0; k < brews.Count && k < affinities.Length; k++) targets.Add(Make("brew-item", $"brew: {affinities[k]}", brews[k], brews[k], affinities[k], id: k));
            foreach (var x in nodes.Where(x => x.ActiveInHierarchy && x.Screen is not null && x.Interactable is not null))
            {
                if (x.Name == "UpgradeButton") targets.Add(Make("brew-upgrade", "brew: Upgrade", x, x, null));
                else if (x.Name == "CloseButton") targets.Add(Make("brew-close", "brew: close", x, x, null));
            }
        }

        // The Tavern's Upgrade Level tab, the main slot's X and Upgrade.
        if (t.View == TavernView)
            foreach (var x in nodes.Where(x => x.ActiveInHierarchy && x.Screen is not null && x.Interactable is not null))
            {
                if (x.Name == "0_LevelUpTabButton") targets.Add(Make("tavern-level-tab", "tavern: Upgrade Level tab", x, x, x.IsOn == true ? "on" : "off"));
                // The Ascend tab (2026-11-17): its MAX (the ascension the owned potions pay for) and Ascend; never the potions' "+" (they buy) nor the Potion Mixer.
                else if (x.Name == "3_AscendTabButton") targets.Add(Make("ascend-tab", "tavern: Ascend tab", x, x, x.IsOn == true ? "on" : "off"));
                else if (x.Name == "MaxButton" && x.Path.Contains("3_AscendTab_h", StringComparison.Ordinal)) targets.Add(Make("ascend-max", "ascend: MAX", x, x, null));
                else if (x.Name == "AscendButton") targets.Add(Make("ascend-go", "ascend: Ascend", x, x, null));
                else if (x.Name == "DeselectButton_h") targets.Add(Make("tavern-deselect", "tavern: empty the main slot", x, x, null));
                // The champion list's filter (2026-12-07, manual rank-ups of Vault champions): its panel holds the vault boxes (team-filter-vault) and an Apply.
                else if (x.Name == "HeroFilterButton_h") targets.Add(Make("tavern-filter", "tavern: champion filter", x, x, null));
                else if (x.Name == "ApplyButton" && x.Path.Contains("Filter", StringComparison.OrdinalIgnoreCase)) targets.Add(Make("tavern-filter-apply", "tavern: filter Apply", x, x, null));
                else if (x.Name == "LevelUpButton") targets.Add(Make("tavern-levelup", "tavern: Upgrade", x, x, null));
                // The Rank Up tab's own button (manual rank-ups of grades 3 and 4, 2026-12-07; the name is the Upgrade Level tab's pattern, to confirm live).
                else if (x.Name is "RankUpButton" or "RankUpButton_h" && x.Path.Contains("RankUp", StringComparison.OrdinalIgnoreCase)
                    && !x.Path.Contains("Fast", StringComparison.OrdinalIgnoreCase))
                    targets.Add(Make("tavern-rankup-go", "tavern: Rank Up", x, x, null));
            }
        if (t.View == TavernView && !targets.Any(x => x.Kind == "tavern-rankup-go") && targets.Any(x => x.Kind == "tavern-rankup-tab" && x.Note == "on"))
            notes.Add("tavern rank-up buttons: " + string.Join("; ", nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                && x.Path.Contains("RankUp", StringComparison.OrdinalIgnoreCase)).Select(x => x.Path)));

        // The tower's top boss: a fixed spot on the map as it opens with every floor beaten (a 3D scene, seen 2026-10-31).
        if (t.View == "DoomTowerHUD")
            targets.Add(new UiTarget("dt-final-boss", "doom tower: the Final Boss (its spot)", null, t.View, new ClientRect(t.ClientWidth * 0.48f, t.ClientHeight * 0.45f, t.ClientWidth * 0.035f, t.ClientHeight * 0.08f),
                true, true, true, false, "DoomTowerHUD/(Final Boss)", "a fixed spot on the map", ClientWidth: t.ClientWidth, ClientHeight: t.ClientHeight));

        // The Portal's single summon (seen 2026-10-31: "SingleSummon", next to "MultiSummon_h", never clicked).
        if (t.View == "PortalDialog" && !targets.Any(x => x.Kind == "portal-summon1"))
            foreach (var x in nodes.Where(x => x.Name == "SingleSummon" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("portal-summon1", "portal: Summon x1", x, x, "SingleSummon"));

        // The village's Portal is a 3D building with no UI element to click (seen 2026-10-31): on the default village view it stands at the
        // upper left (its purple swirl at about 23% across, 34% down). The target is that spot; the click is checked by the Portal's
        // shards opening, and anything else that opens is closed.
        // The Market (seen 2026-10-31): a 3D building, a fixed spot on the default village view, as the Portal.
        if (t.View == VillageHudView)
        {
            var (mw, mh) = (t.ClientWidth, t.ClientHeight);
            // The Mine's gem bubble (seen 2026-11-01, a tap collects) at its old fixed spot (bot round 29: only a fallback when the Mine's own context is not read:
            // "village-gems" is the bubble the game's GemMineBuildingContext sits on) and the Shop button (only ever to reach its free offers).
            targets.Add(new UiTarget("village-gems-spot", "village: the Mine's gems (their spot)", null, t.View, new ClientRect(mw * 0.08f, mh * 0.52f, mw * 0.03f, mh * 0.05f),
                true, true, true, false, "VillageHUD/(gem bubble)", "a fixed spot on the default village view", ClientWidth: mw, ClientHeight: mh));
            foreach (var x in nodes.Where(x => x.Name == "ShopButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("village-shop", "village: Shop", x, x, null));
            targets.Add(new UiTarget("village-market", "village: Market (the building's spot)", null, t.View, new ClientRect(mw * 0.335f, mh * 0.67f, mw * 0.04f, mh * 0.07f),
                true, true, true, false, "VillageHUD/(Market building)", "a fixed spot on the default village view", ClientWidth: mw, ClientHeight: mh));
        }
        if (t.View == VillageHudView && !targets.Any(x => x.Kind == "village-portal"))
        {
            var (w, h) = (t.ClientWidth, t.ClientHeight);
            if (w > 0 && h > 0)
                targets.Add(new UiTarget("village-portal", "village: Portal (the building's spot)", null, t.View, new ClientRect(w * 0.215f, h * 0.30f, w * 0.035f, h * 0.07f),
                    true, true, true, false, "VillageHUD/(Portal building)", "a fixed spot on the default village view", ClientWidth: w, ClientHeight: h));
        }

        // The village's Quests button (seen 2026-10-31: "QuestButton", no binding, bottom bar) and the quests dialog's tabs (toggles, in order).
        if (t.View == VillageHudView)
            foreach (var x in nodes.Where(x => x.Name == "QuestButton" && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("village-quests", "village: Quests", x, x, null));
        if (nodes.Any(x => x.Context?.Class == QuestsDialog))
        {
            var toggles = nodes.Where(x => x.IsOn is not null && x.ActiveInHierarchy && x.Screen is not null && x.Path.Contains("Tab", StringComparison.OrdinalIgnoreCase)).ToList();
            for (var k = 0; k < toggles.Count; k++)
                targets.Add(Make("quest-tab", $"quests: tab {k} ({toggles[k].Name})", toggles[k], toggles[k], toggles[k].IsOn == true ? "on" : "off", id: k));
        }

        // The arena dialog's tabs (toggles in the ArenaDialog view, in their order): tab 0 is the battle tab.
        if (t.View == ArenaDialogView)
        {
            var toggles = nodes.Where(x => x.IsOn is not null && x.ActiveInHierarchy && x.Path.Contains("Tab", StringComparison.OrdinalIgnoreCase)).ToList();
            for (var k = 0; k < toggles.Count; k++)
                targets.Add(Make("arena-tab", $"arena: tab {k}", toggles[k], toggles[k], toggles[k].IsOn == true ? "on" : "off", id: k));
        }

        // The Classic Arena's Defence tab (2026-11-16, killer8465: one champion of four, defence power 2,694, so no opponent was ever under "up to my
        // power"): each slot (HeroInfo bound to Hero1..Hero4), filled when its Filled_h shows; a click opens the defence picker.
        // Tag Team Arena's left tabs by name (Battle, BattleLog, Defence, ...; seen 2026-11-17), id 0 Battle, 2 Defence.
        if (t.View == TagDialogView)
        {
            string[] tagTabs = ["Battle", "BattleLog", "Defence"];
            foreach (var x in nodes.Where(x => tagTabs.Contains(x.Name) && x.Interactable is not null && x.ActiveInHierarchy && x.Screen is { } sc && sc.X < 50))
                targets.Add(Make("tag-tab", $"tag arena: {x.Name} tab", x, x, null, id: Array.IndexOf(tagTabs, x.Name)));
        }
        if (t.View is ArenaDialogView or TagDialogView)
            for (var i = 0; i < nodes.Count; i++)
            {
                var x = nodes[i];
                if (x.Name != "HeroInfo" || !x.ActiveInHierarchy || x.BindingPath is not { } hb || !hb.StartsWith("Hero", StringComparison.Ordinal)
                    || !int.TryParse(hb.AsSpan(4), out var slot)) continue;
                var below = SelfAndBelow(i).ToList();
                var filledNode = below.FirstOrDefault(y => y.Name == "Filled_h" && y.ActiveInHierarchy && y.Screen is not null);
                var button = filledNode ?? below.FirstOrDefault(y => y.Name == "Panel" && y.ActiveInHierarchy && y.Screen is not null);
                if (button is null) continue;
                targets.Add(Make("arena-defence-slot", $"arena defence: slot {slot}", x, button, filledNode is not null ? "filled" : "empty", id: slot));
            }
        // The no-aura confirmation's one button that is not its close (the close is a way back already).
        if (t.View == NoAuraView)
        {
            var buttons = nodes.Where(x => x.Interactable is not null && x.ActiveInHierarchy && x.Screen is not null
                && !System.Text.RegularExpressions.Regex.IsMatch(x.Name, "close|cancel|back|^x$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
            if (buttons.Count == 1) targets.Add(Make("noaura-confirm", $"no aura: {buttons[0].Name}", buttons[0], buttons[0], null));
        }
        if (t.View is ArenaDefencePickView or TagDefencePickView)
            foreach (var x in nodes.Where(x => (t.View == ArenaDefencePickView ? x.Name == "BTN_2" : x.Name == "SaveButton") && x.ActiveInHierarchy && x.Screen is not null).Take(1))
                targets.Add(Make("defence-save", "arena defence: Save", x, x, null));

        // Every red dot (the game's indicators: Indicator_h, RewardIndicator_h, UpdatedIndicator_h, HasItemsIndicator_h, HasNewHeroIndicator_h, ...).
        // In the village scene (the "Village" view) a building's dot sits under its BuildingUI, bound to the building's name (2026-11-17: Academy is the Guardian
        // Ring, Market, Capitol, Portal, AltarOfSouls): named by that binding.
        string? Building(int i)
        {
            var depth = nodes[i].Depth;
            for (var k = i - 1; k >= 0; k--)
                if (nodes[k].Depth < depth)
                {
                    if (nodes[k].Name == "BuildingUI" && nodes[k].BindingPath is { Length: > 0 } b) return b;
                    depth = nodes[k].Depth;
                }
            return null;
        }
        var redDots = nodes.Select((x, i) => (x, i)).Where(p => p.x.ActiveInHierarchy && RedDot(p.x.Name))
            .Select(p =>
            {
                var parts = p.x.Path.Split('/');
                var button = t.View == "Village" && Building(p.i) is { } b ? b : parts.Length >= 2 ? parts[^2] : "";
                return new RedDotRead(t.View, button, p.x.Name, p.x.Path);
            }).DistinctBy(d => d.Path).ToList();

        // The gem Mine (bot round 29): the building's own context says whether gems wait and how many (read from the game), and its bubble is the tap target.
        RaidActions.Autoplay.GemMineState? gemMine = null;
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Context?.Class != GemMineBuilding) continue;
            gemMine = ReadGemMine(g, nodes[i].Context!.Address, notes);
            // The bubble: the building's own button (or the node itself), where it is on screen now.
            if (SelfAndBelow(i).FirstOrDefault(c => c.Interactable is not null && c.ActiveInHierarchy && c.Screen is not null) is { } bubble)
                targets.Add(Make("village-gems", "village: the Mine's gem bubble", nodes[i], bubble, gemMine.Describe()));
            break;
        }
        // Bot round 38 (live 26 Nov 18:19: "collected 2 gems from the Mine (state not read)"): no node carries the building's context (the BuildingUI 'GemMine' view has none),
        // but the village's own context (VillageView, VillageContext) holds it: VillageContext._gemMine (0x78 in the 11.95 dump). Read the state from there.
        if (gemMine is null)
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].Context?.Class != VillageContextClass) continue;
                var mineCx = Try(() => g.Ref(nodes[i].Context!.Address, VillageContextClass, "_gemMine"), 0UL, notes, "VillageContext._gemMine");
                if (mineCx != 0) gemMine = ReadGemMine(g, mineCx, notes);
                break;
            }
        // Live 26 Nov 14:06 and 14:20 (both "state not read"): no node carries a GemMineBuildingContext. The village scene binds the Mine as BuildingUI 'GemMine' with no
        // context of its own (2 Nov dump: its child GemsCounter_h is the clickable bubble), so the bubble is found by that binding and the fixed spot stays a last resort.
        if (!targets.Any(x => x.Kind == "village-gems"))
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].Name != "BuildingUI" || nodes[i].BindingPath != "GemMine") continue;
                if (SelfAndBelow(i).FirstOrDefault(c => c.Interactable is not null && c.ActiveInHierarchy && c.Screen is not null) is { } bubble)
                    targets.Add(Make("village-gems", "village: the Mine's gem bubble (by the building's binding)", nodes[i], bubble, gemMine?.Describe() ?? "state not read"));
                break;
            }

        if (rows is not null || free is not null || tab is not null) arena = new ArenaBoardRead(rows ?? [], free, freeText, loading, tab);
        return new PlayScan(targets, arena, auto, result, hud, inbox, notes.Distinct().ToList(), crypts, stages, team?.Distinct().ToList(), pve, ccLevels, picks, ccDifficulty,
            rankUps, selectedShard, clanDamage,
            [.. quests.Select(q => q.Tab == "?" ? q with { Tab = questTab is { } k && k >= 0 && k < QuestTabs.Length ? QuestTabs[k] : "Daily" } : q)],
            tagRows is not null || tagFree is not null ? new ArenaBoardRead(tagRows ?? [], tagFree, tagFreeText, null, null) : null, TeamSlots: teamSlots, TowerStage: towerStage,
            RedDots: redDots, GemMine: gemMine);
    }

    /// <summary>The end of a Shop tab target's name when the tab shows a red dot.</summary>
    public const string ShopDotSuffix = " (dot)";

    /// <summary>The overlays of the daily login programs (7/14-day, monthly, 90-day, advent calendar, the aggregator that lists them).</summary>
    public static readonly IReadOnlySet<string> LoyaltyViews = new HashSet<string>
    {
        "DailyRewardProgramOverlay", "MonthlyLoyaltyOverlay", "Loyalty90DOverlay", "LoyaltyOverlay", "AdventCalendar25DaysOverlay", "LoyaltyProgramsAggregatorOverlay",
    };

    public static bool LoyaltyCollectName(string name) =>
        name.Contains("Collect", StringComparison.OrdinalIgnoreCase) || name.Contains("Claim", StringComparison.OrdinalIgnoreCase) || name.Contains("ReadyTo", StringComparison.Ordinal);

    /// <summary>Names of elements that cost or share: never pressed.</summary>
    public static bool LoyaltyPaidName(string name) =>
        LoyaltyPaid().IsMatch(name);

    public static bool LoyaltyPaidPath(string path) =>
        LoyaltyPaid().IsMatch(path);

    [GeneratedRegex(@"Buy|Purchase|Unlock|Gem|Price|Share|Premium|Skip|Restore|Paid|Pay", RegexOptions.IgnoreCase)] private static partial Regex LoyaltyPaid();

    /// <summary>An element that is a red dot: the game's indicator images (not a wizard's pointer, not the menu's controller).</summary>
    // The Events button's dot is "HasNewEventsOrRewards_h", no "Indicator" in it (2026-11-20: in 88 looks the bot never saw it, and Ehsan saw three event
    // cards with dots): a "HasNew..." node is a dot too.
    public static bool RedDot(string name) =>
        (name.Contains("Indicator", StringComparison.Ordinal) || name.StartsWith("HasNew", StringComparison.Ordinal))
        && !name.Contains("Wizard", StringComparison.Ordinal) && !name.Contains("Controller", StringComparison.Ordinal)
        && !name.Contains("Progress", StringComparison.Ordinal) && !name.Contains("Loading", StringComparison.Ordinal);

    /// <summary>An inbox entry that holds Classic Arena tokens (not Tag/Live arena tokens or auto-battle tickets), by its text and icon.</summary>
    public static bool IsArenaTokens(InboxEntry e)
    {
        var text = $"{e.Title} {e.Message} {e.Icon}";
        return TokenWord().IsMatch(text) && !OtherTokens().IsMatch(text);
    }

    /// <summary>An inbox entry that holds arena tokens of any arena (Classic, Tag Team): by its text and icon.</summary>
    public static bool IsAnyTokens(InboxEntry e) => TokenWord().IsMatch($"{e.Title} {e.Message} {e.Icon}");

    /// <summary>An inbox entry that holds Tag Team Arena tokens (by its text and icon; to confirm live).</summary>
    public static bool IsTagTokens(InboxEntry e) => TagTokens().IsMatch($"{e.Title} {e.Message} {e.Icon}");

    [GeneratedRegex(@"Arena3x3Token|tag\s*team\s*(arena\s*)?token|3\s*x\s*3.*token", RegexOptions.IgnoreCase)] private static partial Regex TagTokens();

    /// <summary>An inbox entry that holds Live Arena tokens (by its text and icon; to confirm live: the inbox is logged when none matches).</summary>
    public static bool IsLiveTokens(InboxEntry e) => LiveTokens().IsMatch($"{e.Title} {e.Message} {e.Icon}");

    [GeneratedRegex(@"LiveArenaToken|live\s*arena\s*token", RegexOptions.IgnoreCase)] private static partial Regex LiveTokens();

    /// <summary>An inbox entry that holds energy (by its text and icon; to confirm live).</summary>
    public static bool IsEnergy(InboxEntry e) => EnergyWord().IsMatch($"{e.Title} {e.Message} {e.Icon}");

    [GeneratedRegex(@"energy", RegexOptions.IgnoreCase)] private static partial Regex EnergyWord();
    [GeneratedRegex(@"token", RegexOptions.IgnoreCase)] private static partial Regex TokenWord();
    [GeneratedRegex(@"tag|3\s*x\s*3|live|auto|multi|ticket", RegexOptions.IgnoreCase)] private static partial Regex OtherTokens();

    private const string HeroSlot = "SharedModel.Battle.Core.Setup.HeroSlotSetup";
    /// <summary>TeamSetup.HeroSlotSetups at a raw offset (dump 11.95.0; TeamSetup is raid-extractor's type key, so not in ui-offsets.json).</summary>
    public const int TeamHeroesOffset = 0x28;

    /// <summary>ArenaOpponent.TeamSetup's heroes. Failures only add a note; null team when nothing could be read.</summary>
    internal static (List<OpponentHero>? Team, int? CombatPower) ReadOpponentTeam(IGameObjects g, ulong opponent, List<string> notes)
    {
        var setup = Try(() => g.Ref(opponent, Opponent, "TeamSetup"), 0UL, notes, "ArenaOpponent.TeamSetup");
        if (setup == 0) return (null, null);
        var list = Try(() => g.RefAt(setup, TeamHeroesOffset), 0UL, notes, "TeamSetup.HeroSlotSetups");
        if (list == 0) return (null, null);
        var heroes = new List<OpponentHero>();
        foreach (var h in Try<IReadOnlyList<ulong>>(() => g.RefList(list, 12), [], notes, "TeamSetup.HeroSlotSetups list"))
            heroes.Add(new OpponentHero(Try(() => g.Int(h, HeroSlot, "Slot"), -1, notes, "HeroSlotSetup.Slot"), Try(() => g.Int(h, HeroSlot, "HeroTypeId"), 0, notes, "HeroSlotSetup.HeroTypeId"),
                Try(() => g.Int(h, HeroSlot, "Level"), 0, notes, "HeroSlotSetup.Level"), Try(() => g.Int(h, HeroSlot, "Grade"), 0, notes, "HeroSlotSetup.Grade"),
                Try(() => g.NullableInt(h, HeroSlot, "DoubleAscendGrade"), null, notes, "HeroSlotSetup.DoubleAscendGrade"),
                Try(() => g.Int(h, HeroSlot, "EmpowerLevel"), 0, notes, "HeroSlotSetup.EmpowerLevel"), ReadBuild(g, h, notes)));
        return (heroes, Try(() => (int?)g.IntAt(setup, 0x10), null, notes, "TeamSetup.CombatPower"));
    }

    /// <summary>TeamSetup.LeaderSlotIndex (0x58; the leader is the slot LeaderSlotIndex + 1) of the opponent's team.</summary>
    internal static int? ReadLeaderSlot(IGameObjects g, ulong opponent, List<string> notes)
    {
        var setup = Try(() => g.Ref(opponent, Opponent, "TeamSetup"), 0UL, notes, "ArenaOpponent.TeamSetup");
        return setup == 0 ? null : Try(() => (int?)g.IntAt(setup, 0x58), null, notes, "TeamSetup.LeaderSlotIndex");
    }

    private const int SlotSkillSetups = 0x70, SlotArtifactSetups = 0x78, SlotArtifactSets = 0x80, SlotMasteries = 0x88, SlotAcademy = 0xA0, SlotBlessing = 0xB8, SlotRelic = 0xC0, SlotPower = 0xD0, SlotModifiers = 0x60;

    /// <summary>Adds a BattleStats object (Fixed fields 0x10..0x58 for StatKindId 1..10) into the sums.</summary>
    private static void AddStats(IGameObjects g, ulong stats, double[] into)
    {
        if (stats == 0) return;
        for (var k = 1; k <= 10; k++) into[k] += g.LongAt(stats, 0x10 + (k - 1) * 8) / 4294967296.0;
    }

    private static void AddBonus(IGameObjects g, ulong bonus, double[] percent, double[] flat)
    {
        if (bonus == 0) return;
        var kind = g.IntAt(bonus, 0x10);
        if (kind is < 1 or > 10) return;
        (((g.IntAt(bonus, 0x20) & 0xFF) != 0) ? flat : percent)[kind] += g.LongAt(bonus, 0x18) / 4294967296.0;
    }

    private static List<(int Id, int Level)> SkillSetups(IGameObjects g, ulong list) =>
        list == 0 ? [] : [.. g.RefList(list, 32).Select(s => (g.IntAt(s, 0x10), g.IntAt(s, 0x14)))];

    /// <summary>One HeroSlotSetup's build (dump 11.95.0 raw offsets; see <see cref="HeroBuildRead"/>); null when it could not be read at all.</summary>
    internal static HeroBuildRead? ReadBuild(IGameObjects g, ulong h, List<string> notes)
    {
        try
        {
            var percent = new double[11]; var flat = new double[11];
            var arts = g.RefAtOrNull(h, SlotArtifactSetups);
            var artList = arts == 0 ? [] : g.RefList(arts, 16);
            foreach (var a in artList) { AddStats(g, g.RefAtOrNull(a, 0x38), percent); AddStats(g, g.RefAtOrNull(a, 0x40), flat); }
            // The Percent / Flat arrays above are the BattleStats halves: PercentBonus is a fraction, FlatBonus absolute (BattleStats.UpdateWithBonuses).
            var extra = new List<(int, int)>();
            var sets = g.RefAtOrNull(h, SlotArtifactSets);
            var setList = sets == 0 ? [] : g.RefList(sets, 16);
            foreach (var s in setList)
            {
                var sk = g.RefAtOrNull(s, 0x10);
                if (sk != 0) extra.Add((g.IntAt(sk, 0x10), 1));
                AddBonus(g, g.RefAtOrNull(s, 0x18), percent, flat);
                var many = g.RefAtOrNull(s, 0x20);
                if (many != 0) foreach (var b in g.RefList(many, 16)) AddBonus(g, b, percent, flat);
            }
            var relic = g.RefAtOrNull(h, SlotRelic);
            if (relic != 0)
            {
                AddStats(g, g.RefAtOrNull(relic, 0x28), percent); AddStats(g, g.RefAtOrNull(relic, 0x30), flat);
                var lvl = g.IntAt(relic, 0x10);
                extra.AddRange(SkillSetups(g, g.RefAtOrNull(relic, 0x18)).Select(x => (x.Id, x.Level > 0 ? x.Level : lvl)));
                extra.AddRange(SkillSetups(g, g.RefAtOrNull(relic, 0x20)));
            }
            var blessing = g.RefAtOrNull(h, SlotBlessing);
            if (blessing != 0)
            {
                AddStats(g, g.RefAtOrNull(blessing, 0x28), percent); AddStats(g, g.RefAtOrNull(blessing, 0x30), flat);
                var bs = g.RefAtOrNull(blessing, 0x18);
                if (bs != 0) extra.Add((g.IntAt(bs, 0x10), Math.Max(1, g.IntAt(bs, 0x14))));
            }
            var academy = g.RefAtOrNull(h, SlotAcademy);
            if (academy != 0) { AddStats(g, g.RefAtOrNull(academy, 0x10), percent); AddStats(g, g.RefAtOrNull(academy, 0x18), flat); }
            var mod = g.RefAtOrNull(h, SlotModifiers);
            if (mod != 0) { AddStats(g, g.RefAtOrNull(mod, 0x10), percent); AddStats(g, g.RefAtOrNull(mod, 0x18), flat); }
            var mast = g.RefAtOrNull(h, SlotMasteries);
            var masteries = mast == 0 ? [] : g.IntListAt(mast, 64).ToList();
            var own = SkillSetups(g, g.RefAtOrNull(h, SlotSkillSetups));
            double? power = null;
            try { power = g.NullableDoubleAt(h, SlotPower); } catch (Exception e) when (e is KeyNotFoundException or RaidExtractor.ReadCheckException) { notes.Add($"HeroSlotSetup.Power: {e.Message}"); }
            return new HeroBuildRead(artList.Count, setList.Count, masteries.Count, own.Count, blessing != 0, relic != 0, academy != 0, power, percent, flat, masteries, own, extra);
        }
        catch (Exception e) when (e is KeyNotFoundException or RaidExtractor.ReadCheckException or InvalidOperationException or NotSupportedException)
        {
            notes.Add($"HeroSlotSetup build: {e.Message}");
            return null;
        }
    }

    /// <summary>A read that older offsets may lack, or that fails on a stale object: the fallback, with a note (shown by autoplay-explore).</summary>
    private static T Try<T>(Func<T> read, T fallback, List<string> notes, string what)
    {
        try { return read(); }
        catch (Exception e) when (e is KeyNotFoundException or RaidExtractor.ReadCheckException or InvalidOperationException)
        {
            notes.Add($"{what}: {e.Message}");
            return fallback;
        }
    }

    private static int? IntValue(IGameObjects g, ulong p) => p == 0 ? null : g.Int(p, IntProperty, "_value");
    private static bool? BoolValue(IGameObjects g, ulong p) => p == 0 ? null : g.Bool(p, BoolProperty, "_value");
    private static string? StringValue(IGameObjects g, ulong p) => p == 0 ? null : g.String(p, StringProperty, "_value");

    [System.Text.RegularExpressions.GeneratedRegex(@"^(Replay|Repeat|Restart|Again)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ResultReplayName();

    [System.Text.RegularExpressions.GeneratedRegex(@"^Next", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ResultNextName();

    // The Campaign's is RepickButton (2026-11-06: BattleFinishStoryDialog: Lobby, WorldMap, Heroes, QuickSave, Replay, Repick, Next).
    [System.Text.RegularExpressions.GeneratedRegex(@"Team|Edit|Repick", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ResultTeamName();
}
