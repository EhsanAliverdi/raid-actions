using RaidActions.Execution;
using RaidActions.Execution.Fake;
using RaidActions.Game.Memory;
using RaidActions.Verification;

namespace RaidActions.Tests;

/// <summary>Bot round 10: gear changes judged on the champion screen's own slots (one account read per champion instead of one per piece).</summary>
public class BotRound10Tests : IDisposable
{
    private const string HeroDetails = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroDetails.HeroDetailsContext";
    private const string HeroEquipment = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroDetails.Equipment.HeroEquipmentContext";
    private const string EquippedItems = "Client.ViewModel.Contextes.HeroesInfoDialog.HeroDetails.HeroEquippedItemsContext";
    private const string SlotClass = "Client.ViewModel.Contextes.EquipmentArtifactSlotContext";

    private static IReadOnlyDictionary<string, int> Slots(params (string Slot, int Id)[] s) => s.ToDictionary(x => x.Slot, x => x.Id);

    private static readonly IReadOnlyDictionary<string, int> Worn = Slots(("Weapon", 11), ("Helmet", 12), ("Shield", 13), ("Gloves", 0), ("Chest", 15), ("Boots", 0));

    private static ChampionScreenState Screen(int hero, IReadOnlyDictionary<string, int>? slots) => new(hero, hero, hero, null, 0, 0, slots);

    // ---- the check on the screen's slots

    [Fact]
    public void A_piece_taken_off_shows_as_an_empty_slot_with_the_others_unchanged()
    {
        var now = new Dictionary<string, int>(Worn) { ["Helmet"] = 0 };
        Assert.Equal(SlotCheck.Match, GearScreenCheck.Compare(Screen(7, now), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
    }

    [Fact]
    public void A_slot_not_updated_yet_is_pending_not_a_mismatch()
    {
        Assert.Equal(SlotCheck.Pending, GearScreenCheck.Compare(Screen(7, Worn), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
    }

    [Fact]
    public void Another_slot_changing_stops_the_run()
    {
        var now = new Dictionary<string, int>(Worn) { ["Helmet"] = 0, ["Shield"] = 0 };
        Assert.Equal(SlotCheck.Mismatch, GearScreenCheck.Compare(Screen(7, now), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
    }

    [Fact]
    public void The_wrong_piece_in_the_slot_or_another_champion_is_a_mismatch()
    {
        var wrong = new Dictionary<string, int>(Worn) { ["Helmet"] = 99 };
        Assert.Equal(SlotCheck.Mismatch, GearScreenCheck.Compare(Screen(7, wrong), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
        var now = new Dictionary<string, int>(Worn) { ["Helmet"] = 0 };
        Assert.Equal(SlotCheck.Mismatch, GearScreenCheck.Compare(Screen(8, now), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
    }

    [Fact]
    public void Slots_that_cannot_be_read_leave_the_account_to_decide()
    {
        Assert.Equal(SlotCheck.Unknown, GearScreenCheck.Compare(Screen(7, null), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
        Assert.Equal(SlotCheck.Unknown, GearScreenCheck.Compare(null, 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
        var missing = new Dictionary<string, int>(Worn);
        missing.Remove("Boots");
        Assert.Equal(SlotCheck.Unknown, GearScreenCheck.Compare(Screen(7, missing), 7, Worn, new Dictionary<string, int> { ["Helmet"] = 0 }));
        Assert.Null(GearScreenCheck.Snapshot(Screen(7, null), ["Helmet"]));
        Assert.Null(GearScreenCheck.Snapshot(Screen(7, missing), ["Boots"]));
        Assert.NotNull(GearScreenCheck.Snapshot(Screen(7, missing), ["Helmet"]));
    }

    [Fact]
    public void An_equip_shows_the_new_piece_in_the_slot_and_the_old_one_is_gone_with_it()
    {
        var now = new Dictionary<string, int>(Worn) { ["Gloves"] = 200 };
        Assert.Equal(SlotCheck.Match, GearScreenCheck.Compare(Screen(7, now), 7, Worn, new Dictionary<string, int> { ["Gloves"] = 200 }));
        Assert.Equal(SlotCheck.Pending, GearScreenCheck.Compare(Screen(7, Worn), 7, Worn, new Dictionary<string, int> { ["Gloves"] = 200 }));
        var swapped = new Dictionary<string, int>(Worn) { ["Weapon"] = 200 };
        Assert.Equal(SlotCheck.Mismatch, GearScreenCheck.Compare(Screen(7, swapped), 7, Worn, new Dictionary<string, int> { ["Gloves"] = 200 }));
    }

    // ---- the reader

    private sealed class Graph : IGameObjects
    {
        private readonly Dictionary<ulong, (string Class, Dictionary<string, object?> F)> _o = [];
        private ulong _next = 0x1000;
        public ulong Add(string cls, Dictionary<string, object?> f) { _o[_next += 0x100] = (cls, f); return _next; }
        public ulong Root(string name, string expectedType) => 0;
        public string ClassName(ulong obj) => _o[obj].Class;
        public ulong Ref(ulong obj, string type, string member) => _o[obj].F.TryGetValue(member, out var v) && v is ulong p ? p : 0;
        public int Int(ulong obj, string type, string member) => (int)_o[obj].F[member]!;
        public bool Bool(ulong obj, string type, string member) => (bool)_o[obj].F[member]!;
        public string? String(ulong obj, string type, string member) => null;
        public IReadOnlyList<string> ClassChain(ulong obj) => [_o[obj].Class];
        public int? NullableInt(ulong obj, string type, string member) => (int?)_o[obj].F[member];
        public IReadOnlyList<ulong> RefList(ulong list, int max) => [];
        public string? EnumName(string enumType, int value) => null;
    }

    private static ulong Slot(Graph g, bool empty, int? artifact)
    {
        var avatar = artifact is null ? 0UL : g.Add("Client.ViewModel.Contextes.Generic.ArtifactAvatarContext", new()
        {
            ["Artifact"] = g.Add("SharedModel.Meta.Artifacts.Artifact", new() { ["Id"] = artifact }),
        });
        return g.Add(SlotClass, new()
        {
            ["_isEmpty"] = g.Add("Client.MVVM.Base.ViewModel.Properties.BoolProperty", new() { ["_value"] = empty }),
            ["_artifact"] = avatar == 0 ? null : avatar,
        });
    }

    [Fact]
    public void The_reader_gives_each_slot_the_piece_it_shows_and_zero_when_empty()
    {
        var g = new Graph();
        var items = g.Add(EquippedItems, new()
        {
            ["_helmetSlot"] = Slot(g, false, 12), ["_weaponSlot"] = Slot(g, false, 11), ["_glovesSlot"] = Slot(g, true, 55 /* stale avatar after Clear */),
            ["_bootsSlot"] = Slot(g, true, null),
        });
        var equipment = g.Add(HeroEquipment, new() { ["_Artifacts_k__BackingField"] = items });
        var details = g.Add(HeroDetails, new() { ["Equipment"] = equipment });
        var read = (Dictionary<string, int>?)typeof(UiStateReader).GetMethod("ReadSlots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(new UiStateReader(g), [details]);
        Assert.Equal(new Dictionary<string, int> { ["Helmet"] = 12, ["Weapon"] = 11, ["Gloves"] = 0, ["Boots"] = 0 }, read);
    }

    [Fact]
    public void A_champion_screen_without_the_slot_offsets_reads_as_no_slots()
    {
        var g = new Graph();
        var details = g.Add(HeroDetails, new());
        var read = typeof(UiStateReader).GetMethod("ReadSlots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(new UiStateReader(g), [details]);
        Assert.Null(read);
        Assert.Null(Screen(7, null).SlotPiece("Helmet"));
        Assert.Equal(12, Screen(7, Worn).SlotPiece("Helmet"));
    }

    // ---- the runner: one account read per champion

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "raid-actions-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class ScreenDriver(FakeGame inner, Func<int, bool> verified) : IGameDriver, IScreenVerifiedDriver
    {
        public string Name => inner.Name;
        public bool SendsInput => inner.SendsInput;
        public Task<DriverResult> PerformAsync(UiAction action, CancellationToken ct) => inner.PerformAsync(action, ct);
        public string? SaveScreenshot(string folder, string name) => inner.SaveScreenshot(folder, name);
        public bool ScreenVerified(int step) => verified(step);
    }

    private sealed class Inline : IProgress<RunEvent>
    {
        public readonly List<RunEvent> Events = [];
        public void Report(RunEvent value) => Events.Add(value);
    }

    private async Task<(RunResult Result, int AccountReads, List<RunEvent> Events)> Run(Func<FakeGame, IGameDriver> driver)
    {
        var folders = new RunFolders(Path.Combine(_dir, "snapshots"), Path.Combine(_dir, "logs"), Path.Combine(_dir, "screens"));
        var game = new FakeGame(TestData.Export());
        var loaded = TestData.Load(TestData.PlanJson());
        var read = await game.ReadAsync(default);
        var check = AccountCheck.Check(loaded.Plan, read, TestData.MadeFrom());
        var script = ActionPlanner.Build(loaded.Plan, check, RunMode.Real);
        var before = game.Reads;
        var progress = new Inline();
        using var log = new RunLog(folders.Logs, loaded.Plan.PlanId, DateTimeOffset.Now);
        var result = await new Runner(driver(game), game, NoPacer.Instance, folders).RunAsync(loaded, read, script, log, new PauseGate(), progress, default);
        return (result, game.Reads - before, progress.Events);
    }

    [Fact]
    public async Task The_account_is_read_after_a_champions_last_step_not_after_each_piece()
    {
        // Plan: steps 1 and 2 onto champion 1, step 3 onto champion 3.
        var plain = await Run(g => g);
        var screen = await Run(g => new ScreenDriver(g, _ => true));
        Assert.Equal(RunOutcome.Completed, plain.Result.Outcome);
        Assert.Equal(RunOutcome.Completed, screen.Result.Outcome);
        Assert.Equal([1, 2, 3], screen.Result.DoneSteps);
        Assert.Equal(plain.AccountReads - 1, screen.AccountReads);   // step 1's read waits for step 2 (the same champion's last)
        Assert.Contains(screen.Events, e => e.Step == 1 && e.Kind == ActionKind.VerifyStep && e.State == "ok" && e.Detail!.Contains("champion screen"));
        Assert.DoesNotContain(screen.Events, e => e.Step is 2 or 3 && e.Kind == ActionKind.VerifyStep && e.State == "ok" && e.Detail!.Contains("champion screen"));
    }

    [Fact]
    public async Task A_step_the_screen_did_not_verify_is_read_in_the_account_as_before()
    {
        var plain = await Run(g => g);
        var some = await Run(g => new ScreenDriver(g, step => step == 99));
        Assert.Equal(plain.AccountReads, some.AccountReads);
    }

    [Fact]
    public async Task A_wrong_piece_on_a_screen_verified_step_is_still_caught_by_the_champions_last_read()
    {
        var run = await Run(g =>
        {
            g.MisEquip = (1, 3);   // step 1's piece lands on another champion; the screen "agreed"
            return new ScreenDriver(g, _ => true);
        });
        Assert.Equal(RunOutcome.Failed, run.Result.Outcome);
        Assert.NotNull(run.Result.FailedStep);
    }
}
