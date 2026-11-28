namespace RaidActions.Game.Memory;

/// <summary>
/// Reads the game's UI state (read-only), every hop checked by class name:
/// AppViewModel (static) → _overlayManager → _viewMaster (RaidViewMaster) → _views (List&lt;ViewMeta&gt;); the champion screen's
/// view → BaseView.Context (HeroesInfoOverlayContext) → _heroId, _selectedHeroContext._heroId, _heroDetailsContext (_heroId,
/// _inventoryArtifactId, _activeTabIndex), _viewState. Offsets: config/ui-offsets.json (+ ui-offsets.manual.json).
/// </summary>
public sealed class UiStateReader(IGameObjects g)
{
    private const string AppViewModel = "Client.ViewModel.AppViewModel";
    private const string OverlayManagerBase = "Client.ViewModel.OverlayManagerBase";
    private const string RaidViewMaster = "Client.RaidApp.RaidViewMaster";
    private const string ViewMeta = "Client.RaidApp.ViewMeta";
    private const string BaseView = "Client.MVVM.Base.View.BaseView";
    private const string BlockUi = "Client.ViewModel.BlockUi";
    private const string HeroesInfo = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroesInfoOverlayContext";
    private const string HeroDetails = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroDetails.HeroDetailsContext";
    private const string SelectedHero = "Client.ViewModel.Contextes.HeroesInfoDialog.SelectedHero.SelectedHeroContext";
    private const string IntProperty = "Client.MVVM.Base.ViewModel.Properties.IntProperty";
    private const string StringProperty = "Client.MVVM.Base.ViewModel.Properties.StringProperty";
    private const string SwapContext = "Client.ViewModel.Contextes.HeroesInfoDialog.Inventory.Overlays.SwapArtifactsOverlayContext";
    private const string ArtifactAvatar = "Client.ViewModel.Contextes.Generic.ArtifactAvatarContext";
    private const string Artifact = "SharedModel.Meta.Artifacts.Artifact";
    private const string InventoryView = "Client.ViewModel.Contextes.HeroesInfoDialog.Inventory.InventoryViewContext";
    private const string SellArtifacts = "Client.ViewModel.Contextes.HeroesInfoDialog.Inventory.SellArtifactsContext";
    private const string InventoryArtifact = "Client.ViewModel.Contextes.HeroesInfoDialog.Inventory.Items.InventoryArtifactContext";
    private const string HeroEquipment = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroDetails.Equipment.HeroEquipmentContext";
    private const string HeroEquippedItems = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroDetails.HeroEquippedItemsContext";
    private const string EquipmentSlot = "Client.ViewModel.Contextes.EquipmentArtifactSlotContext";
    private const string BoolProperty = "Client.MVVM.Base.ViewModel.Properties.BoolProperty";
    private const string MessageBoxContext = "Client.ViewModel.Contextes.Generic.MessageBox.MessageBoxContext";
    public const string ViewKeyEnum = "Client.ViewModel.DTO.ViewKey";
    private const string ViewStateEnum = "Client.RaidApp.ViewState";
    private const string VisibilityEnum = "Client.RaidApp.ViewVisibility";
    private const int MaxViews = 256;

    /// <summary>One read. Throws <see cref="UiReadException"/> when the object graph is not what the offsets describe.</summary>
    public UiState Read()
    {
        var app = g.Root("AppViewModel", AppViewModel);
        var overlays = Expect(g.Ref(app, AppViewModel, "_overlayManager"), "Client.ViewModel.OverlayManager", "AppViewModel._overlayManager");
        var master = Expect(g.Ref(overlays, OverlayManagerBase, "_viewMaster"), RaidViewMaster, "OverlayManager._viewMaster");
        var list = g.Ref(master, RaidViewMaster, "_views");
        if (list == 0) throw new UiReadException("RaidViewMaster._views is null.");

        var views = new List<OpenView>();
        ChampionScreenState? champion = null;
        SwapDialogState? swap = null;
        SellState? sell = null;
        MessageBoxInfo? box = null;
        foreach (var meta in g.RefList(list, MaxViews))
        {
            Expect(meta, ViewMeta, "RaidViewMaster._views[]");
            var key = g.Int(meta, ViewMeta, "Key");
            var name = g.EnumName(ViewKeyEnum, key) ?? $"#{key}";
            var state = g.EnumName(ViewStateEnum, g.Int(meta, ViewMeta, "State")) ?? throw new UiReadException($"{name}: unknown ViewState.");
            var visible = (g.EnumName(VisibilityEnum, g.Int(meta, ViewMeta, "Visibility")) ?? throw new UiReadException($"{name}: unknown visibility.")) == "Visible";
            var view = new OpenView(key, name, state, visible);
            views.Add(view);
            if (name == UiState.ChampionScreenView && view.IsActive && g.Ref(meta, ViewMeta, "View") is var v and not 0)
            {
                champion = ReadChampionScreen(g.Ref(v, BaseView, "Context"));
                sell = Optional(() => ReadSell(g.Ref(v, BaseView, "Context")));
            }
            if (name == UiState.SwapView && view.IsActive && g.Ref(meta, ViewMeta, "View") is var sv and not 0 && g.Ref(sv, BaseView, "Context") is var sc and not 0)
                swap = ReadSwap(Expect(sc, SwapContext, "SwapArtifactsOverlay view's Context"));
            if (name is UiState.MessageBoxView or "AlwaysVisibleMessageBox" && view.IsActive && g.Ref(meta, ViewMeta, "View") is var mv and not 0 && g.Ref(mv, BaseView, "Context") is var mc and not 0)
                box = Optional(() => g.ClassName(mc) == MessageBoxContext
                    ? new MessageBoxInfo(StringValue(g.Ref(mc, MessageBoxContext, "_titleText")), StringValue(g.Ref(mc, MessageBoxContext, "_mainMessage")))
                    : null);
        }

        var block = g.Ref(app, AppViewModel, "_blockUi");
        var blocking = block == 0 ? 0 : g.Int(Expect(block, BlockUi, "AppViewModel._blockUi"), BlockUi, "_blockingEventsCounter");
        return new UiState(views, blocking, champion, swap, sell, box);
    }

    private ChampionScreenState? ReadChampionScreen(ulong ctx)
    {
        if (ctx == 0) return null; // view created, context not bound yet
        Expect(ctx, HeroesInfo, "HeroesInfoOverlay view's Context");
        var details = Expect(g.Ref(ctx, HeroesInfo, "_heroDetailsContext"), HeroDetails, "_heroDetailsContext");
        var selected = Expect(g.Ref(ctx, HeroesInfo, "_selectedHeroContext"), SelectedHero, "_selectedHeroContext");
        return new ChampionScreenState(
            g.NullableInt(ctx, HeroesInfo, "_heroId"),
            g.NullableInt(selected, SelectedHero, "_heroId"),
            g.NullableInt(details, HeroDetails, "_heroId"),
            g.NullableInt(details, HeroDetails, "_inventoryArtifactId"),
            IntValue(g.Ref(details, HeroDetails, "_activeTabIndex")),
            IntValue(g.Ref(ctx, HeroesInfo, "_viewState")),
            Optional(() => ReadSlots(details)));
    }

    // Bot round 39: the picker's list order. Offsets read from the 11.95 dump (generic classes carry none there: counted from the base's end):
    // InventoryViewContext._tabsContext 0x98; TabsContext<T>: base SimpleContext ends 0x50, OnItemsChanged 0x50, TabChanged 0x58, Items 0x60, _tabIndex 0x68;
    // ArtifactTabContext._groupsContext 0x88; InventoryGroupsContext._setGroups 0x60; group: IconUrl 0x50, Name 0x58, IsCompact 0x60, Folded 0x68, AllFolded 0x70,
    // InventoryItems 0x78, ArtifactsSetGroupContext._setKindId 0x80; ContextList base ends 0x78, ContextList<T>._list 0x78 (a List<T>).
    private const int TabsContextOffset = 0x98, TabsItemsOffset = 0x60, TabsIndexOffset = 0x68, GroupsContextOffset = 0x88, SetGroupsOffset = 0x60;
    private const int GroupFoldedOffset = 0x68, GroupItemsOffset = 0x78, GroupKindOffset = 0x80, ContextListItemsOffset = 0x78;
    private const string ArtifactTabSuffix = ".Tabs.ArtifactTabContext";

    /// <summary>
    /// The gear picker's list in the game's display order (current tab's set groups, each with its piece ids and fold state), or null when the
    /// picker is not open on the armour tab or any hop is not what it should be (an optional read: the caller then searches by scrolling).
    /// </summary>
    /// <summary>Why the last <see cref="ReadPickerOrder()"/> gave nothing (a hop number, or the exception), for the log: the 27 Nov logs had no list
    /// order on any account since round 39, so every piece was found by blind scrolling.</summary>
    public static string? PickerWhy { get; private set; }

    private static PickerOrder? Why(string why) { PickerWhy = why; return null; }

    public PickerOrder? ReadPickerOrder()
    {
        PickerWhy = null;
        try { return ReadPickerOrderCore(); }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { PickerWhy = $"{e.GetType().Name}: {e.Message}"; return null; }
    }

    private PickerOrder? ReadPickerOrderCore()
    {
        var app = g.Root("AppViewModel", AppViewModel);
        var overlays = Expect(g.Ref(app, AppViewModel, "_overlayManager"), "Client.ViewModel.OverlayManager", "AppViewModel._overlayManager");
        var master = Expect(g.Ref(overlays, OverlayManagerBase, "_viewMaster"), RaidViewMaster, "OverlayManager._viewMaster");
        var list = g.Ref(master, RaidViewMaster, "_views");
        if (list == 0) return Why("hop 1");
        foreach (var meta in g.RefList(list, MaxViews))
        {
            var name = g.EnumName(ViewKeyEnum, g.Int(meta, ViewMeta, "Key"));
            if (name != UiState.ChampionScreenView) continue;
            if (g.EnumName(ViewStateEnum, g.Int(meta, ViewMeta, "State")) != "Active") continue;
            var v = g.Ref(meta, ViewMeta, "View");
            var ctx = v == 0 ? 0 : g.Ref(v, BaseView, "Context");
            if (ctx == 0) return Why("hop 2");
            var inventory = g.Ref(Expect(ctx, HeroesInfo, "Context"), HeroesInfo, "_inventoryContext");
            return inventory == 0 ? Why("no inventory context") : ReadPickerOrder(Expect(inventory, InventoryView, "_inventoryContext"));
        }
        return Why("hop 3");
    }

    private PickerOrder? ReadPickerOrder(ulong inventory)
    {
        var tabs = g.RefAtOrNull(inventory, TabsContextOffset);
        if (tabs == 0 || !g.ClassName(tabs).Contains("TabsContext", StringComparison.Ordinal)) return Why("hop 4");
        var items = g.RefAtOrNull(tabs, TabsItemsOffset);
        var index = IntValue(g.RefAtOrNull(tabs, TabsIndexOffset));
        if (items == 0 || index is null or < 0 || index >= g.IntAt(items, 0x18)) return Why("hop 5");   // an array's length at 0x18, elements from 0x20
        var tab = g.RefAtOrNull(items, 0x20 + 8 * index.Value);
        if (tab == 0 || !g.ClassName(tab).EndsWith(ArtifactTabSuffix, StringComparison.Ordinal)) return Why("hop 6");
        var groups = g.RefAtOrNull(tab, GroupsContextOffset);
        if (groups == 0 || !g.ClassName(groups).EndsWith(".InventoryGroupsContext", StringComparison.Ordinal)) return Why("hop 7");
        var setGroups = g.RefAtOrNull(groups, SetGroupsOffset);
        var groupList = setGroups == 0 ? 0 : g.RefAtOrNull(setGroups, ContextListItemsOffset);
        if (groupList == 0) return Why("hop 8");
        var result = new List<PickerGroup>();
        foreach (var group in g.RefList(groupList, 400))
        {
            if (!g.ClassName(group).EndsWith(".ArtifactsSetGroupContext", StringComparison.Ordinal)) return Why("hop 9");
            var foldedProp = g.RefAtOrNull(group, GroupFoldedOffset);
            if (foldedProp == 0) return Why("hop 10");
            var folded = g.Bool(Expect(foldedProp, BoolProperty, "group Folded"), BoolProperty, "_value");
            var kind = IntValue(g.RefAtOrNull(group, GroupKindOffset)) ?? -1;
            var inner = g.RefAtOrNull(group, GroupItemsOffset);
            var itemList = inner == 0 ? 0 : g.RefAtOrNull(inner, ContextListItemsOffset);
            var ids = new List<int>();
            if (itemList != 0)
                foreach (var item in g.RefList(itemList, 4000))
                {
                    if (g.ClassName(item) != InventoryArtifact) return Why("hop 11");
                    var avatar = g.Ref(item, InventoryArtifact, "Avatar");
                    var artifact = avatar == 0 ? 0 : g.Ref(Expect(avatar, ArtifactAvatar, "item avatar"), ArtifactAvatar, "Artifact");
                    // 2026-11-28 (BlackLord gear-up: 14 of 16 reads ended here): an item not bound to a piece yet keeps its place (id 0), so the rows
                    // after it stay where the game draws them; it is never a target.
                    if (artifact == 0) { ids.Add(0); continue; }
                    ids.Add(g.Int(Expect(artifact, Artifact, "item artifact"), Artifact, "Id"));
                }
            result.Add(new PickerGroup(kind, folded, ids));
        }
        return result.Count == 0 ? null : new PickerOrder(result);
    }

    /// <summary>The plan's slot names and the fields of HeroEquippedItemsContext that hold them.</summary>
    public static readonly (string Slot, string Field)[] SlotFields =
    [
        ("Helmet", "_helmetSlot"), ("Chest", "_clothesSlot"), ("Gloves", "_glovesSlot"), ("Boots", "_bootsSlot"), ("Weapon", "_weaponSlot"),
        ("Shield", "_shieldSlot"), ("Ring", "_ringSlot"), ("Cloak", "_cloakSlot"), ("Banner", "_bannerSlot"),
    ];

    /// <summary>
    /// Bot round 10: what the champion screen's gear slots show (HeroDetailsContext.Equipment.Artifacts → each EquipmentArtifactSlotContext): _isEmpty, else the
    /// avatar's artifact id. The game's own data of the screen, read in microseconds: the check after a piece is taken off or put on (no account read).
    /// </summary>
    private Dictionary<string, int>? ReadSlots(ulong details)
    {
        var equipment = g.Ref(details, HeroDetails, "Equipment");
        if (equipment == 0) return null;
        var items = g.Ref(Expect(equipment, HeroEquipment, "HeroDetailsContext.Equipment"), HeroEquipment, "_Artifacts_k__BackingField");
        if (items == 0) return null;
        Expect(items, HeroEquippedItems, "HeroEquipmentContext.Artifacts");
        var slots = new Dictionary<string, int>();
        foreach (var (name, field) in SlotFields)
        {
            var slot = g.Ref(items, HeroEquippedItems, field);
            if (slot == 0) continue;
            Expect(slot, EquipmentSlot, $"HeroEquippedItemsContext.{field}");
            var empty = g.Ref(slot, EquipmentSlot, "_isEmpty");
            if (empty == 0) continue;
            if (g.Bool(Expect(empty, BoolProperty, "slot _isEmpty"), BoolProperty, "_value")) { slots[name] = 0; continue; }
            var avatar = g.Ref(slot, EquipmentSlot, "_artifact");
            if (avatar == 0) continue;
            if (ArtifactId(avatar) is { } id) slots[name] = id;
        }
        return slots.Count == 0 ? null : slots;
    }

    /// <summary>
    /// The picker's sell mode: HeroesInfoOverlayContext._inventoryContext (InventoryViewContext) → _sellArtifacts (SellArtifactsContext)
    /// → _sellArtifactsCount and _markedForSell (each an InventoryArtifactContext → Avatar → Artifact.Id).
    /// </summary>
    private SellState? ReadSell(ulong ctx)
    {
        if (ctx == 0) return null;
        var inventory = g.Ref(ctx, HeroesInfo, "_inventoryContext");
        if (inventory == 0) return null;
        var sell = Expect(g.Ref(Expect(inventory, InventoryView, "_inventoryContext"), InventoryView, "_sellArtifacts"), SellArtifacts, "_sellArtifacts");
        var count = IntValue(g.Ref(sell, SellArtifacts, "_sellArtifactsCount"));
        var marked = new List<int>();
        var list = g.Ref(sell, SellArtifacts, "_markedForSell");
        if (list != 0)
            foreach (var item in g.RefList(list, 2000))
            {
                if (g.ClassName(item) != InventoryArtifact) { marked.Add(-1); continue; }
                var avatar = g.Ref(item, InventoryArtifact, "Avatar");
                var artifact = avatar == 0 ? 0 : g.Ref(Expect(avatar, ArtifactAvatar, "marked item's avatar"), ArtifactAvatar, "Artifact");
                marked.Add(artifact == 0 ? -1 : g.Int(Expect(artifact, Artifact, "marked item's artifact"), Artifact, "Id"));
            }
        return new SellState(count, marked);
    }

    /// <summary>A part of the state that older offsets do not cover (re-run scripts/gen-ui-offsets.ps1): null instead of a failed read.</summary>
    private static T? Optional<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        // 2026-11-25 live: the champion screen's new slot read (bot round 10) threw outside these types and the whole UI state was lost ("The UI state could not
        // be read"): any failure of an optional read is a missing optional part, never the screen's.
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { return null; }
    }

    private SwapDialogState ReadSwap(ulong ctx) => new(
        ArtifactId(g.Ref(ctx, SwapContext, "_equippedArtifactContext")),
        ArtifactId(g.Ref(ctx, SwapContext, "_artifactToEquipContext")),
        StringValue(g.Ref(ctx, SwapContext, "_title")),
        StringValue(g.Ref(ctx, SwapContext, "_warning")));

    private int? ArtifactId(ulong avatar)
    {
        if (avatar == 0) return null;
        var artifact = g.Ref(Expect(avatar, ArtifactAvatar, "swap dialog avatar"), ArtifactAvatar, "Artifact");
        return artifact == 0 ? null : g.Int(Expect(artifact, Artifact, "swap dialog artifact"), Artifact, "Id");
    }

    private string? StringValue(ulong property) => property == 0 ? null : g.String(Expect(property, StringProperty, "StringProperty"), StringProperty, "_value");

    private int? IntValue(ulong property) => property == 0 ? null : g.Int(Expect(property, IntProperty, "IntProperty"), IntProperty, "_value");

    private ulong Expect(ulong obj, string fullName, string what)
    {
        if (obj == 0) throw new UiReadException($"{what} is null.");
        var actual = g.ClassName(obj);
        if (actual != fullName) throw new UiReadException($"{what} is a {actual}, expected {fullName}.");
        return obj;
    }
}

public sealed class UiReadException(string message) : Exception(message);
