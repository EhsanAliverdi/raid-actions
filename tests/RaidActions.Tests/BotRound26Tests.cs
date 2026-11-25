using RaidActions.App.Input;

namespace RaidActions.Tests;

/// <summary>Bot round 26: finding a gear piece in the picker's list faster, and the per-piece timing line.</summary>
public class BotRound26Tests
{
    [Fact]
    public void A_blind_turn_is_about_four_fifths_of_the_viewport()
    {
        // 300 px viewport at 23.3 px a notch: 10 notches (233 px), the rows overlap by a fifth. Was 6 (140 px).
        Assert.Equal(10, PickerScroll.BlindNotches(300f, PickerScroll.DefaultPerNotch));
        Assert.Equal(4, PickerScroll.BlindNotches(50f, 23.3f));
        Assert.Equal(24, PickerScroll.BlindNotches(5000f, 23.3f));
    }

    [Fact]
    public void A_seen_target_is_brought_to_the_middle_in_one_turn()
    {
        Assert.Equal(13, PickerScroll.KnownNotches(300f, 23.3f));
        Assert.Equal(1, PickerScroll.KnownNotches(3f, 23.3f));
        Assert.Equal(60, PickerScroll.KnownNotches(99999f, 23.3f));
    }

    [Fact]
    public void A_notch_measure_outside_a_sane_range_is_not_kept()
    {
        Assert.True(PickerScroll.PlausiblePerNotch(23.3f));
        Assert.False(PickerScroll.PlausiblePerNotch(0.5f));
        Assert.False(PickerScroll.PlausiblePerNotch(400f));
    }

    [Theory]
    [InlineData(80, false, 10, 90)]    // went down 80 notches, now turning to go up: back over all of it and one turn beyond
    [InlineData(-60, true, 10, 70)]    // went up, now down
    [InlineData(0, false, 10, 0)]      // nothing moved: ordinary turns
    [InlineData(8, false, 10, 0)]      // less than a turn: ordinary turns
    [InlineData(80, true, 10, 0)]      // not heading back: ordinary turns
    [InlineData(900, false, 10, 200)]  // capped
    public void At_the_end_of_the_list_one_jump_goes_back_over_what_was_seen(int net, bool goingDown, int blind, int expected) =>
        Assert.Equal(expected, PickerScroll.JumpBackNotches(net, goingDown, blind));

    /// <summary>A virtualized list of rows: a piece is "seen" only while its row is inside the viewport (the same rule the game's list has).</summary>
    private static int Turns(int rows, int pieceRow, int startRow, bool jumpBack, int blindNotches)
    {
        const float perNotch = 23.3f, rowH = 50f, viewH = 300f;
        var contentH = rows * rowH;
        var maxOffset = Math.Max(0, contentH - viewH);
        var offset = startRow * rowH;
        var down = true; var net = 0; var last = 0; var same = 0; float? lastOffset = null;
        for (var turn = 0; turn < 200; turn++)
        {
            var top = pieceRow * rowH;
            if (top >= offset && top + rowH <= offset + viewH) return turn;
            if (lastOffset is { } lo && Math.Abs(offset - lo) < 1) same++; else { same = 0; if (turn > 0) net += last; }
            lastOffset = offset;
            var notches = blindNotches;
            if (same >= 2)
            {
                down = !down; same = 0;
                if (jumpBack && PickerScroll.JumpBackNotches(net, down, blindNotches) is > 0 and var j) notches = j;
            }
            last = down ? notches : -notches;
            offset = Math.Clamp(offset + last * perNotch, 0, maxOffset);
        }
        return 200;
    }

    [Fact]
    public void A_piece_above_the_start_is_found_in_far_fewer_turns()
    {
        // 60 rows (about 3,000 px), the list starts at row 45 and the piece is at row 5: the old search went to the end, then back a viewport at a time
        // (with a 6-notch turn); now one jump covers the way back and the turns are longer.
        var old = Turns(60, 5, 45, jumpBack: false, blindNotches: 6);
        var now = Turns(60, 5, 45, jumpBack: true, blindNotches: 10);
        Assert.True(now * 10 <= old * 6, $"old {old} turns, now {now}");
    }

    [Fact]
    public void A_piece_below_the_start_needs_fewer_turns_with_the_bigger_blind_turn()
    {
        var old = Turns(200, 120, 0, jumpBack: false, blindNotches: 6);
        var now = Turns(200, 120, 0, jumpBack: true, blindNotches: 10);
        Assert.True(now < old, $"old {old} turns, now {now}");
    }

    [Fact]
    public void The_timing_line_names_each_phase_and_the_scroll_work()
    {
        var t = new PieceTimer(11) { ArtifactId = 1489, Slot = "Chest", FilterSet = true };
        t.Add("champion", 100); t.Add("slot", 2300); t.Add("filter", 9000); t.Add("find", 5200);
        t.Turn(10); t.Turn(10); t.Turn(13); t.Read(); t.Read(); t.Read(); t.Read();
        t.Add("select", 1100); t.Add("equip", 2200);
        Assert.Equal("step 11 timing: #1489 Chest 19.9 s: champion 0.1, slot 2.3, filter 9.0, find 5.2 (3 turns, 33 notches, 4 reads), select 1.1, equip 2.2", t.Summary());
    }

    [Fact]
    public void A_phase_is_added_up_when_it_runs_twice_and_no_filter_is_said_so()
    {
        var t = new PieceTimer(3) { ArtifactId = 7, Slot = "Ring" };
        t.Add("select", 400); t.Add("select", 700); t.Add("filter", 50);
        Assert.Equal(1100, t.Ms("select"));
        Assert.Contains("filter 0.1 (none set)", t.Summary());
        Assert.Contains("select 1.1", t.Summary());
    }
}
