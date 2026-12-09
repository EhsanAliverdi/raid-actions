namespace RaidActions.Game.Memory;

/// <summary>Read access to the game's objects by the names in the offsets (live: RaidExtractor.Core; tests: an object graph).</summary>
public interface IGameObjects
{
    /// <summary>A static root instance, checked to be <paramref name="expectedType"/>.</summary>
    ulong Root(string name, string expectedType);

    /// <summary>The object's full class name (namespace.name).</summary>
    string ClassName(ulong obj);

    /// <summary>A reference field; 0 when null.</summary>
    ulong Ref(ulong obj, string type, string member);

    int Int(ulong obj, string type, string member);

    bool Bool(ulong obj, string type, string member);

    /// <summary>A string field; null when the field is null.</summary>
    string? String(ulong obj, string type, string member);

    /// <summary>The object's class and its base classes, most derived first (full names).</summary>
    IReadOnlyList<string> ClassChain(ulong obj);

    int? NullableInt(ulong obj, string type, string member);

    /// <summary>The non-null elements of a List&lt;T&gt; of references.</summary>
    IReadOnlyList<ulong> RefList(ulong list, int max);

    /// <summary>The reference at a raw offset (a field whose name is not known; check the object's class before trusting it). 0 when none.</summary>
    ulong RefAt(ulong obj, int offset) => 0;

    /// <summary>Like <see cref="RefAt"/>, but a null reference reads as 0 instead of failing (an empty list is often null).</summary>
    ulong RefAtOrNull(ulong obj, int offset) => RefAt(obj, offset);

    /// <summary>A 32-bit integer at a raw offset (a collection's count).</summary>
    int IntAt(ulong obj, int offset) => throw new NotSupportedException("Raw integer reads are not available here.");

    /// <summary>The game's name for an enum value, or null when it is not a member.</summary>
    string? EnumName(string enumType, int value);

    /// <summary>A 64-bit integer field (arena opponents' user ids).</summary>
    long Long(ulong obj, string type, string member) => throw new NotSupportedException("64-bit reads are not available here.");

    /// <summary>The element count of a List (its _size at 0x18); raw read for lists of types without a known key.</summary>
    int ListCount(ulong list) => IntAt(list, 0x18);

    /// <summary>A 64-bit integer at a raw offset (a Fixed is 32.32 in one).</summary>
    long LongAt(ulong obj, int offset) => throw new NotSupportedException("Raw 64-bit reads are not available here.");

    /// <summary>A Nullable    long Long(ulong obj, string type, string member) => throw new NotSupportedException("64-bit reads are not available here.");lt;double    long Long(ulong obj, string type, string member) => throw new NotSupportedException("64-bit reads are not available here.");gt; at a raw offset (hasValue byte, then the value at +8); null when unset.</summary>
    double? NullableDoubleAt(ulong obj, int offset) => throw new NotSupportedException("Raw double reads are not available here.");

    /// <summary>The ints of a List    long Long(ulong obj, string type, string member) => throw new NotSupportedException("64-bit reads are not available here.");lt;int    long Long(ulong obj, string type, string member) => throw new NotSupportedException("64-bit reads are not available here.");gt; reached through a raw reference.</summary>
    IReadOnlyList<int> IntListAt(ulong list, int max) => throw new NotSupportedException("Raw int lists are not available here.");
}

/// <param name="Key">The game's ViewKey value; <see cref="Name"/> its name.</param>
/// <param name="State">ViewState: NotCreatedYet, Active, ClosePending, CreationFailed.</param>
public sealed record OpenView(int Key, string Name, string State, bool Visible)
{
    public bool IsActive => State == "Active";
    public override string ToString() => $"{Name} ({Key}) {State}{(Visible ? "" : ", hidden")}";
}

/// <summary>
/// The champion screen (HeroesInfoOverlay): the champion it shows, the champion of the details (gear) panel, the artifact
/// selected in the inventory picker, and the details tab.
/// </summary>
public sealed record ChampionScreenState(int? HeroId, int? SelectedHeroId, int? DetailsHeroId, int? InventoryArtifactId, int? DetailsTab, int? ViewState,
    IReadOnlyDictionary<string, int>? Slots = null)
{
    /// <summary>
    /// Bot round 10: the champion screen's own gear slots (HeroEquippedItemsContext; slot name as in the plan: Weapon, Helmet, Shield, Gloves, Chest, Boots, Ring,
    /// Cloak, Banner) to the artifact id the slot shows, 0 for an empty slot. A slot whose state could not be read is left out; null when none could be read.
    /// </summary>
    public int? SlotPiece(string slot) => Slots is not null && Slots.TryGetValue(slot, out var id) ? id : null;

    /// <summary>The champion the screen shows, only when every part of it agrees.</summary>
    public int? Champion => HeroId is { } h && (SelectedHeroId is null || SelectedHeroId == h) && (DetailsHeroId is null || DetailsHeroId == h) ? h : null;

    // Equality by the slots' contents (2026-11-25 live: the record compared the two reads' dictionaries by reference, so LiveGame's "two reads agree" check never
    // passed on the champion screen and every gear run stopped with "the UI changed between reads").
    public bool Equals(ChampionScreenState? o) => o is not null && HeroId == o.HeroId && SelectedHeroId == o.SelectedHeroId && DetailsHeroId == o.DetailsHeroId
        && InventoryArtifactId == o.InventoryArtifactId && DetailsTab == o.DetailsTab && ViewState == o.ViewState && SameSlots(Slots, o.Slots);

    public override int GetHashCode() => HashCode.Combine(HeroId, SelectedHeroId, DetailsHeroId, InventoryArtifactId, DetailsTab, ViewState, Slots?.Count ?? -1);

    private static bool SameSlots(IReadOnlyDictionary<string, int>? a, IReadOnlyDictionary<string, int>? b) =>
        a is null || b is null ? a is null && b is null : a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
}

/// <summary>The game's UI as read from memory: the open views (in the view master's order), whether the UI is blocked, the champion screen.</summary>
/// <summary>
/// The confirmation the game shows when Equip replaces a worn piece (SwapArtifactsOverlay): the piece worn now, the piece to equip,
/// and the dialog's title and warning text, all from its context (SwapArtifactsOverlayContext).
/// </summary>
public sealed record SwapDialogState(int? EquippedArtifactId, int? ArtifactToEquipId, string? Title, string? Warning);

/// <summary>
/// The picker's sell mode (InventoryViewContext._sellArtifacts, a SellArtifactsContext): how many pieces are ticked for sale
/// (_sellArtifactsCount) and which (the artifact ids of _markedForSell; -1 for an item that is not an artifact).
/// </summary>
public sealed record SellState(int? Count, IReadOnlyList<int> Marked)
{
    public bool Is(IEnumerable<int> ids)
    {
        var want = ids.ToHashSet();
        return Count == want.Count && Marked.Count == want.Count && Marked.ToHashSet().SetEquals(want);
    }

    public override string ToString() => $"{Count?.ToString() ?? "?"} ticked [{string.Join(", ", Marked)}]";
}

/// <summary>A message box (MessageBoxContext): its title and main message.</summary>
public sealed record MessageBoxInfo(string? Title, string? Message);

public sealed record UiState(IReadOnlyList<OpenView> Views, int BlockingEvents, ChampionScreenState? ChampionScreen, SwapDialogState? Swap = null,
    SellState? Sell = null, MessageBoxInfo? MessageBox = null)
{
    public const string ChampionScreenView = "HeroesInfoOverlay";
    public const string SwapView = "SwapArtifactsOverlay";
    /// <summary>The swap confirmation when the champion's slot is empty (a piece taken off another champion; 2026-11-09).</summary>
    public const string EquipWarningView = "ArtifactEquipWarningOverlay";
    public const string UndressView = "UndressArtifactOverlay";
    public const string MessageBoxView = "MessageBox";
    /// <summary>The artifact upgrade screen (Upgrade from a piece's popup).</summary>
    public const string PowerUpView = "ArtifactPowerUpOverlay";

    /// <summary>
    /// Views of a battle being loaded, fought, paused or left (explicit: many other view names contain "Battle", such as the always-open
    /// BattleTextNotificationsView or the BattlePass dialogs). Background (auto) battles fought while in menus have no such view.
    /// </summary>
    public static readonly IReadOnlySet<string> BattleRunningViews = new HashSet<string>
    {
        "Battle", "BattleHUD", "BattleLoadingDialog", "BattlePauseDialog", "BattleValidationDialog", "BattleDisconnectOverlay",
        "BattleLeavingOverlay", "LiveBattlePauseOverlay", "BattleResultBetweenRoundsOverlayArena3x3",
    };

    /// <summary>A battle's result screen (the battle is over, but the game is still in the battle flow).</summary>
    public static bool IsBattleResultView(string name) =>
        name.StartsWith("BattleFinish", StringComparison.Ordinal) || name is "LiveArenaBattleFinishOverlay" or "Arena3x3QuickBattleFinishDialog" or "Arena3x3QuickBattleFinishRewardDialog";

    public static bool IsBattleView(string name) => BattleRunningViews.Contains(name) || IsBattleResultView(name);

    public IEnumerable<OpenView> Active => Views.Where(v => v.IsActive);

    /// <summary>A battle is loading, running, paused, or showing its result: no gear changes.</summary>
    public bool InBattle => Active.Any(v => IsBattleView(v.Name));

    public bool UiBlocked => BlockingEvents > 0;

    /// <summary>A battle is being fought: its views are open and no result screen is up (the battle's views stay under its result).</summary>
    public bool BattleRunning => Active.Any(v => BattleRunningViews.Contains(v.Name)) && !Active.Any(v => IsBattleResultView(v.Name));

    /// <summary>
    /// The view on top: a visible message box (modal, always drawn above the rest; 2026-11-04 "Unfinished battle" came before an offer in the view
    /// master's order, so the bot clicked the offer's X under it), else the last visible active view. The battle's AlwaysVisibleMessageBox counts as
    /// on top too (2026-12-09 22:31 BlackLord, Doom Tower: the connection error box came under a BattleValidationDialog in the view order; the bot
    /// never saw it, Retry was never pressed, and the battle could not end).
    /// </summary>
    public OpenView? Top => Active.LastOrDefault(v => v.Visible && v.Name is MessageBoxView or AlwaysVisibleMessageBoxView) ?? Active.LastOrDefault(v => v.Visible);

    public const string AlwaysVisibleMessageBoxView = "AlwaysVisibleMessageBox";

    public bool ChampionScreenOpen => Active.Any(v => v.Name == ChampionScreenView);
}
