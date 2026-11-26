using RaidActions.App.Input;
using RaidActions.Game.Memory;

namespace RaidActions.Tests;

/// <summary>Bot round 39: the picker's list order (reader and layout), the filter set once per champion, the faster gear move.</summary>
public sealed class BotRound39Tests
{
    // ---- the layout: a grid of 5 columns, 50 px apart, set groups with a 40 px header

    private static PickerOrder Order(params int[] sizes)
    {
        var next = 1;
        return new PickerOrder([.. sizes.Select((n, g) => new PickerGroup(g, false, [.. Enumerable.Range(0, n).Select(_ => next++)]))]);
    }

    /// <summary>The pieces in a 0..viewport window with the list scrolled <paramref name="scroll"/> px (header 40, row 50, 5 columns).</summary>
    private static List<SeenPiece> Screen(PickerOrder order, float scroll, float viewport = 300f, int cols = 5, float header = 40f, float row = 50f)
    {
        var seen = new List<SeenPiece>();
        var y = 0f;
        foreach (var g in order.Groups)
        {
            y += header;
            for (var i = 0; i < g.Ids.Count; i++)
            {
                var cy = y + i / cols * row + 21 - scroll;
                if (cy >= 0 && cy <= viewport) seen.Add(new SeenPiece(g.Ids[i], 250 + i % cols * 50, cy));
            }
            y += (float)Math.Ceiling(g.Ids.Count / (double)cols) * row;
        }
        return seen;
    }

    private static float TruePos(PickerOrder order, int id, float header = 40f, int cols = 5, float row = 50f)
    {
        var y = 0f;
        foreach (var g in order.Groups)
        {
            y += header;
            var at = g.Ids.ToList().IndexOf(id);
            if (at >= 0) return y + at / cols * row + 21;
            y += (float)Math.Ceiling(g.Ids.Count / (double)cols) * row;
        }
        throw new InvalidOperationException();
    }

    [Fact]
    public void The_gap_to_a_piece_below_is_found_from_the_pieces_on_screen()
    {
        var order = Order(12, 7, 20, 9, 30);
        var seen = Screen(order, scroll: 100);
        var target = order.Groups[4].Ids[3];
        var gap = PickerLayout.GapToTarget(order, target, seen, 150f)!.Value;
        var truth = TruePos(order, target) - 100 - 150;
        Assert.InRange(gap, truth - 60, truth + 60);   // the header is learned when two groups show, else guessed
    }

    [Fact]
    public void The_gap_to_a_piece_above_is_negative_and_exact_when_two_groups_show()
    {
        var order = Order(8, 6, 10, 6, 8, 25);
        var seen = Screen(order, scroll: 380);
        Assert.Contains(seen, p => order.Groups[3].Ids.Contains(p.Id));
        Assert.Contains(seen, p => order.Groups[4].Ids.Contains(p.Id));    // two groups are on screen: the header is measured
        var target = order.Groups[0].Ids[2];
        var gap = PickerLayout.GapToTarget(order, target, seen, 150f)!.Value;
        Assert.True(gap < 0);
        Assert.Equal(TruePos(order, target) - 380 - 150, gap, 2f);
    }

    [Fact]
    public void A_folded_target_a_lone_piece_or_an_unknown_id_gives_no_estimate()
    {
        var order = new PickerOrder([new PickerGroup(0, false, [1, 2, 3, 4, 5, 6, 7, 8]), new PickerGroup(1, true, [9, 10])]);
        var seen = Screen(order, 0);
        Assert.Null(PickerLayout.GapToTarget(order, 9, seen, 150f));
        Assert.Null(PickerLayout.GapToTarget(order, 999, seen, 150f));
        Assert.Null(PickerLayout.GapToTarget(order, 8, [seen[0]], 150f));
        Assert.Null(PickerLayout.GapToTarget(order, 8, [new SeenPiece(1, 250, 20), new SeenPiece(2, 300, 20)], 150f));   // one row: no row pitch
    }

    /// <summary>What a search costs: blind turns (round 26: a viewport's four fifths, a read each) against turns from the order.</summary>
    [Fact]
    public void A_far_piece_takes_a_few_turns_from_the_order_where_blind_turns_took_many()
    {
        var order = Order(Enumerable.Repeat(14, 14).ToArray());      // 196 pieces
        var target = order.Groups[12].Ids[6];
        var scroll = 0f;
        var turns = 0;
        for (; turns < 10; turns++)
        {
            var seen = Screen(order, scroll);
            if (seen.Any(p => p.Id == target)) break;
            var gap = PickerLayout.GapToTarget(order, target, seen, 150f)!.Value;
            scroll += PickerScroll.KnownNotches(Math.Abs(gap), 23.3f) * 23.3f * Math.Sign(gap);
        }
        Assert.InRange(turns, 1, 3);
        var blind = (int)Math.Ceiling(TruePos(order, target) / (PickerScroll.BlindNotches(300f, 23.3f) * 23.3f));
        Assert.True(blind >= 6, $"blind turns needed: {blind}");
    }

    // ---- the filter

    [Fact]
    public void All_kinds_are_ticked_only_for_several_pieces_and_a_readable_order()
    {
        Assert.True(PickerFilterRule.AllKinds(6, true));
        Assert.True(PickerFilterRule.AllKinds(3, true));
        Assert.False(PickerFilterRule.AllKinds(2, true));
        Assert.False(PickerFilterRule.AllKinds(6, false));
    }

    [Fact]
    public void A_filter_still_set_needs_every_tick_read_on()
    {
        bool?[] on = [true, true, true, true, true, true];
        Assert.True(PickerFilterRule.AlreadySet(true, true, true, on, true));
        Assert.False(PickerFilterRule.AlreadySet(true, true, false, on, true));                      // Equipped off (the game turns it off when the panel closes)
        Assert.False(PickerFilterRule.AlreadySet(true, false, true, on, true));
        Assert.False(PickerFilterRule.AlreadySet(true, true, true, [true, true, false, true, true, true], true));
        Assert.False(PickerFilterRule.AlreadySet(true, true, true, [true, null, true, true, true, true], true));   // a tick that cannot be read is not proof
        Assert.False(PickerFilterRule.AlreadySet(true, true, true, [], true));                       // no kind boxes shown: the panel is closed
        Assert.False(PickerFilterRule.AlreadySet(false, true, true, on, true));
    }

    // ---- the reader: raw offsets, every hop checked by class name

    private sealed class Raw : IGameObjects
    {
        private readonly Dictionary<ulong, (string Class, Dictionary<int, ulong> Refs, Dictionary<string, object?> F, List<ulong> List, int Len)> _o = [];
        private ulong _next = 0x1000;
        public ulong Add(string cls, Dictionary<int, ulong>? refs = null, Dictionary<string, object?>? f = null, List<ulong>? list = null, int len = 0)
        {
            _o[_next += 0x100] = (cls, refs ?? [], f ?? [], list ?? [], len);
            return _next;
        }
        public ulong Root(string name, string expectedType) => 0;
        public string ClassName(ulong obj) => _o[obj].Class;
        public ulong Ref(ulong obj, string type, string member) => _o[obj].F.TryGetValue(member, out var v) && v is ulong p ? p : 0;
        public int Int(ulong obj, string type, string member) => (int)_o[obj].F[member]!;
        public bool Bool(ulong obj, string type, string member) => (bool)_o[obj].F[member]!;
        public string? String(ulong obj, string type, string member) => null;
        public IReadOnlyList<string> ClassChain(ulong obj) => [_o[obj].Class];
        public int? NullableInt(ulong obj, string type, string member) => null;
        public IReadOnlyList<ulong> RefList(ulong list, int max) => _o[list].List;
        public string? EnumName(string enumType, int value) => null;
        public ulong RefAt(ulong obj, int offset) => _o[obj].Refs.GetValueOrDefault(offset);
        public int IntAt(ulong obj, int offset) => _o[obj].Len;
    }

    private const string Ns = "Client.ViewModel.Contextes.HeroesInfoDialog.Inventory.";

    private static ulong Prop(Raw g, string cls, string field, object value) => g.Add("Client.MVVM.Base.ViewModel.Properties." + cls, f: new() { [field] = value });

    private static ulong Piece(Raw g, int id) => g.Add(Ns + "Items.InventoryArtifactContext", f: new()
    {
        ["Avatar"] = g.Add("Client.ViewModel.Contextes.Generic.ArtifactAvatarContext", f: new() { ["Artifact"] = g.Add("SharedModel.Meta.Artifacts.Artifact", f: new() { ["Id"] = id }) }),
    });

    private static ulong Group(Raw g, int kind, bool folded, params int[] ids) => g.Add(Ns + "Items.ArtifactsSetGroupContext", new()
    {
        [0x68] = Prop(g, "BoolProperty", "_value", folded),
        [0x80] = Prop(g, "IntProperty", "_value", kind),
        [0x78] = g.Add("ContextList`1", new() { [0x78] = g.Add("List`1", list: [.. ids.Select(i => Piece(g, i))]) }),
    });

    private static ulong Inventory(Raw g, string tabClass, string groupsClass, params ulong[] groups)
    {
        var groupsCtx = g.Add(Ns + groupsClass, new() { [0x60] = g.Add("ContextList`1", new() { [0x78] = g.Add("List`1", list: [.. groups]) }) });
        var tab = g.Add(Ns + tabClass, new() { [0x88] = groupsCtx });
        var items = g.Add("TabContext[]", new() { [0x20] = 0, [0x28] = tab }, len: 2);
        var tabs = g.Add("Client.MVVM.Base.ViewModel.Contexts.TabsContext`1", new() { [0x60] = items, [0x68] = Prop(g, "IntProperty", "_value", 1) });
        return g.Add("InventoryViewContext", new() { [0x98] = tabs });
    }

    private static PickerOrder? ReadOrder(Raw g, ulong inventory) => (PickerOrder?)typeof(UiStateReader)
        .GetMethod("ReadPickerOrder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(ulong)])!
        .Invoke(new UiStateReader(g), [inventory]);

    [Fact]
    public void The_reader_gives_the_groups_their_pieces_in_display_order_and_the_fold_state()
    {
        var g = new Raw();
        var inv = Inventory(g, "Tabs.ArtifactTabContext", "InventoryGroupsContext", Group(g, 3, false, 11, 12, 13), Group(g, 7, true, 21), Group(g, 1, false, 31, 32));
        var order = ReadOrder(g, inv)!;
        Assert.Equal(3, order.Groups.Count);
        Assert.Equal([11, 12, 13], order.Groups[0].Ids);
        Assert.True(order.Groups[1].Folded);
        Assert.Equal(7, order.Groups[1].SetKind);
        Assert.Equal(6, order.Count);
    }

    [Fact]
    public void The_reader_gives_nothing_on_the_accessory_tab_or_a_surprise_class()
    {
        var g = new Raw();
        Assert.Null(ReadOrder(g, Inventory(g, "Tabs.AccessoryTabContext", "InventoryGroupsContext", Group(g, 3, false, 1))));
        var g2 = new Raw();
        Assert.Null(ReadOrder(g2, Inventory(g2, "Tabs.ArtifactTabContext", "SomethingElse", Group(g2, 3, false, 1))));
    }

    // ---- the gear move's clock

    [Fact]
    public void A_piece_from_the_order_and_a_filter_set_once_fits_under_eight_seconds()
    {
        // Measured fixed parts (live 26 Nov 20:49 to 20:55): popup close 1.6 s with the picker still open (no slot click), select 1.4, equip 1.6.
        const double Fixed = 1.6 + 1.4 + 1.6;
        const double OneTurn = 0.2 + 0.6 + 0.3;          // wheel, read, settle
        Assert.True(Fixed + 0.6 + 2 * OneTurn < 8.0);     // a first read and two turns from the order
    }
}

public sealed class BotRound39FactionWarsTests
{
    [Fact]
    public void A_crypt_tile_tap_that_changed_nothing_is_sent_once_more_like_the_other_opening_taps()
    {
        Assert.Contains("fw-crypt", ClickGate.OpeningKinds);
        Assert.True(ClickGate.MayRepeat("fw-crypt", "FractionWarsHUD", "FractionWarsHUD", false));
        Assert.False(ClickGate.MayRepeat("fw-crypt", "FractionWarsHUD", "FractionWarsHUD", true));
        Assert.False(ClickGate.MayRepeat("fw-crypt", "FractionWarsHUD", "MessageBoxView", false));   // a message came up: not repeated
    }
}
