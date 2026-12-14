using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test;

[TestFixture]
public class BoardTests {
    private static BoardItem Item(string id, string? area) => new(StateKind.Turnout, id, null, area);

    private static IEnumerable<string> Sorted(params string[] ids) => ids.Order(Comparer<string>.Create(Board.CompareNatural));

    [Test]
    public void Ids_sort_naturally() =>
        Assert.That(Sorted("t10", "t2", "T1", "1001", "132"), Is.EqualTo(new[] { "132", "1001", "T1", "t2", "t10" }));

    [Test]
    public void Ids_differing_only_in_case_are_ordered_and_antisymmetric() {
        Assert.That(Board.CompareNatural("T1", "t1"), Is.Not.Zero);
        Assert.That(Math.Sign(Board.CompareNatural("T1", "t1")), Is.EqualTo(-Math.Sign(Board.CompareNatural("t1", "T1"))));
        Assert.That(Board.CompareNatural("t1", "t1"), Is.Zero);
        Assert.That(Sorted("t1", "T1"), Is.EqualTo(Sorted("T1", "t1")));
    }

    [Test]
    public void Leading_zeros_and_huge_digit_runs_are_ordered_totally() {
        Assert.That(Math.Sign(Board.CompareNatural("t02", "t2")), Is.EqualTo(-Math.Sign(Board.CompareNatural("t2", "t02"))));
        Assert.That(Board.CompareNatural("t02", "t2"), Is.Not.Zero);
        Assert.That(Board.CompareNatural("t02", "t3"), Is.LessThan(0));
        Assert.That(Board.CompareNatural("t2", "t03"), Is.LessThan(0));
        const string big = "99999999999999999999999999";
        Assert.That(Board.CompareNatural("t" + big, "t" + big + "0"), Is.LessThan(0));
        Assert.That(Board.CompareNatural("t" + big + "1", "t" + big + "2"), Is.LessThan(0));
        Assert.That(Board.CompareNatural("t9", "t" + big), Is.LessThan(0));
        Assert.That(Sorted("t10", "t02", "t2", "t1"), Is.EqualTo(new[] { "t1", "t02", "t2", "t10" }));
    }

    [Test]
    public void Order_is_transitive_over_a_mixed_set() {
        string[] ids = ["", "a", "A", "a1", "A01", "a01", "a1b", "a1B", "a10", "a2", "1", "01", "001", "-1", "a-1", "a 1", "ab", "AB"];
        foreach (var x in ids) foreach (var y in ids) {
            Assert.That(Math.Sign(Board.CompareNatural(x, y)), Is.EqualTo(-Math.Sign(Board.CompareNatural(y, x))), $"{x} vs {y}");
            foreach (var z in ids) {
                if (Board.CompareNatural(x, y) <= 0 && Board.CompareNatural(y, z) <= 0)
                    Assert.That(Board.CompareNatural(x, z), Is.LessThanOrEqualTo(0), $"{x} {y} {z}");
            }
        }
    }

    [Test]
    public void Areas_typed_differently_are_one_area() {
        var groups = Board.Group([Item("a", "chelsea yard"), Item("b", "Chelsea Yard"), Item("c", "Chelsea Yard "), Item("d", null), Item("e", "Balmain")]);
        Assert.That(groups.Select(g => g.Title), Is.EqualTo(new[] { "Balmain", "chelsea yard", "No area" }));
        Assert.That(groups[1].Items.Select(i => i.Id), Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(groups[2].Area, Is.Null);
    }

    [Test]
    public void No_area_comes_last_whatever_the_other_titles_are() {
        var groups = Board.Group([Item("d", null), Item("a", "Zebra Yard"), Item("b", "Aardvark"), Item("c", "Nz")]);
        Assert.That(groups.Select(g => g.Title), Is.EqualTo(new[] { "Aardvark", "Nz", "Zebra Yard", "No area" }));
        Assert.That(groups[^1].Area, Is.Null);
    }

    [Test]
    public void Blank_areas_are_no_area_and_items_sort_by_id_within_a_group() {
        var groups = Board.Group([Item("t10", "  "), Item("t2", ""), Item("t1", null)]);
        Assert.That(groups, Has.Count.EqualTo(1));
        Assert.That(groups[0].Title, Is.EqualTo("No area"));
        Assert.That(groups[0].Items.Select(i => i.Id), Is.EqualTo(new[] { "t1", "t2", "t10" }));
    }

    [Test]
    public void Groups_sort_by_title_naturally() =>
        Assert.That(Board.Group([Item("a", "Yard 10"), Item("b", "Yard 2")]).Select(g => g.Title), Is.EqualTo(new[] { "Yard 2", "Yard 10" }));

    [TestCase("west", true)]
    [TestCase("chelsea 132", true)]
    [TestCase("balmain", false)]
    [TestCase("", true)]
    [TestCase("   ", true)]
    [TestCase(null, true)]
    [TestCase("WEST yard", true)]
    [TestCase("west nowhere", false)]
    public void Search_matches_id_name_and_area(string? search, bool expected) =>
        Assert.That(Board.Matches(new BoardItem(StateKind.Turnout, "132", "Track 3 West", "Chelsea Yard"), search), Is.EqualTo(expected));

    [Test]
    public void Search_copes_with_a_missing_name_and_area() =>
        Assert.That(Board.Matches(new BoardItem(StateKind.Connection, "sim", null, null), "sim"), Is.True);

    private static RailwaySnapshot Layout() {
        var s = FakeControl.SnapshotOf(connections: [new Controller.Connections.Config.ConnectionConfig { Id = "sim", Plugin = "sim" }],
            locos: [new LocoConfig("l1", 3, null) { Name = "Big Boy" }],
            turnouts: [new TurnoutConfig("t1", "sim", 1) { Name = "West", Area = "Yard" }, new TurnoutConfig("t2", "sim", 2)],
            lights: [new LightConfig("lamp", "sim", 5) { Area = "Yard" }]);
        var config = s.Config with {
            Sensors = [new SensorConfig("s1", "sim", 1, null) { Area = "Hill" }],
            Blocks = [new BlockConfig("b1", ["s1"]) { Name = "Main", Area = "Hill" }],
            Signals = [new MastConfig("m1", "sys", []) { Area = "Hill" }],
            Routes = [new RouteConfig("r1", []) { Name = "Loop", Area = "Yard" }]
        };
        return s with { Config = config };
    }

    [Test]
    public void Items_are_one_per_configured_item_with_name_and_area() {
        var s = Layout();
        Assert.That(Board.Items(s, StateKind.Turnout), Is.EqualTo(new[] {
            new BoardItem(StateKind.Turnout, "t1", "West", "Yard"), new BoardItem(StateKind.Turnout, "t2", null, null)
        }));
        Assert.That(Board.Items(s, StateKind.Connection).Single(), Is.EqualTo(new BoardItem(StateKind.Connection, "sim", null, null)));
        Assert.That(Board.Items(s, StateKind.Loco).Single(), Is.EqualTo(new BoardItem(StateKind.Loco, "l1", "Big Boy", null)));
        Assert.That(Board.Items(s, StateKind.Block).Single(), Is.EqualTo(new BoardItem(StateKind.Block, "b1", "Main", "Hill")));
        Assert.That(Board.Items(s, StateKind.Route).Single().Area, Is.EqualTo("Yard"));
        Assert.That(Board.Items(s, StateKind.Signal).Single().Area, Is.EqualTo("Hill"));
        Assert.That(Board.Items(s, StateKind.Sensor).Single().Area, Is.EqualTo("Hill"));
        Assert.That(Board.Items(s, StateKind.Light).Single().Area, Is.EqualTo("Yard"));
        Assert.That(Board.Items(s, StateKind.Config), Is.Empty);
    }

    [Test]
    public void Areas_lists_each_area_of_every_kind_once() =>
        Assert.That(Board.Areas(Layout()), Is.EqualTo(new[] { "Hill", "Yard" }));

    [Test]
    public void Areas_leaves_out_an_area_only_a_sensor_has() {
        var s = Layout();
        s = s with { Config = s.Config with { Sensors = [.. s.Config.Sensors, new SensorConfig("s2", "sim", 2, null) { Area = "Quarry" }] } };

        Assert.That(Board.Areas(s), Is.EqualTo(new[] { "Hill", "Yard" }), "the board shows no sensors, so picking Quarry would show nothing");
    }

    // ---- NeedsAttention

    private static bool Needs(RailwaySnapshot s, StateKind k, string id) => Board.NeedsAttention(s, new BoardItem(k, id, null, null));

    private static RailwaySnapshot Calm() => Layout() with {
        Connections = [new ConnectionSnapshot("sim", "sim", ConnectionState.Connected, true, null)],
        Locos = [new LocoSnapshot("l1", "sim", 3, null, null, null)],
        Turnouts = [new TurnoutSnapshot("t1", "sim", 1, DCCTurnoutState.Thrown, DCCTurnoutState.Thrown)],
        Lights = [new LightSnapshot("lamp", "sim", 5, true)],
        Sensors = [new SensorSnapshot("s1", "sim", "1", "occupancy", true, false)],
        Blocks = [new BlockSnapshot("b1", ["s1"], true)],
        Signals = [new SignalSnapshot("m1", "sys", "green", false, true)],
        Routes = [new RouteSnapshot("r1", "Loop", RouteState.Active)]
    };

    [Test]
    public void Normal_running_needs_no_attention() {
        var s = Calm();
        foreach (var k in new[] { StateKind.Connection, StateKind.Turnout, StateKind.Light, StateKind.Sensor, StateKind.Block, StateKind.Signal, StateKind.Route })
            Assert.That(Needs(s, k, k switch { StateKind.Connection => "sim", StateKind.Turnout => "t1", StateKind.Light => "lamp", StateKind.Sensor => "s1", StateKind.Block => "b1", StateKind.Signal => "m1", _ => "r1" }), Is.False, k.ToString());
    }

    [Test]
    public void Locos_never_need_attention() {
        var s = Calm();
        Assert.That(Needs(s, StateKind.Loco, "l1"), Is.False);
        Assert.That(Needs(s with { Locos = [new LocoSnapshot("l1", null, 3, 0, null, null)] }, StateKind.Loco, "l1"), Is.False);
    }

    [Test]
    public void Item_without_a_snapshot_entry_does_not_need_attention() {
        var s = Calm();
        foreach (var k in new[] { StateKind.Connection, StateKind.Turnout, StateKind.Light, StateKind.Sensor, StateKind.Block, StateKind.Signal, StateKind.Route, StateKind.Loco })
            Assert.That(Needs(s, k, "nothing"), Is.False, k.ToString());
    }

    [Test]
    public void Turnout_attention_rules() {
        var s = Calm();
        Assert.That(Needs(s with { Turnouts = [new("t1", "sim", 1, null, DCCTurnoutState.Unknown)] }, StateKind.Turnout, "t1"), Is.True, "unknown position");
        Assert.That(Needs(s with { Turnouts = [new("t1", "sim", 1, DCCTurnoutState.Thrown, DCCTurnoutState.Closed)] }, StateKind.Turnout, "t1"), Is.True, "not where sent");
        Assert.That(Needs(s with { Turnouts = [new("t1", "sim", 1, null, DCCTurnoutState.Closed)] }, StateKind.Turnout, "t1"), Is.False, "never commanded");
        Assert.That(Needs(s with { Turnouts = [new("t1", "sim", 1, DCCTurnoutState.Unknown, DCCTurnoutState.Thrown)] }, StateKind.Turnout, "t1"), Is.False, "unknown command is not a mismatch");
        Assert.That(Needs(s with { Turnouts = [new("t1", "sim", 1, DCCTurnoutState.Unknown, DCCTurnoutState.Unknown)] }, StateKind.Turnout, "t1"), Is.True, "unknown position");
        Assert.That(Needs(s with { Turnouts = [new("t1", "sim", 1, DCCTurnoutState.Closed, DCCTurnoutState.Closed)] }, StateKind.Turnout, "t1"), Is.False);
    }

    [Test]
    public void Light_attention_rules() {
        Assert.That(Needs(Calm() with { Lights = [new("lamp", "sim", 5, null)] }, StateKind.Light, "lamp"), Is.True);
        Assert.That(Needs(Calm() with { Lights = [new("lamp", "sim", 5, false)] }, StateKind.Light, "lamp"), Is.False);
    }

    [Test]
    public void Block_attention_rules() {
        Assert.That(Needs(Calm() with { Blocks = [new("b1", ["s1"], null)] }, StateKind.Block, "b1"), Is.True);
        Assert.That(Needs(Calm() with { Blocks = [new("b1", ["s1"], false)] }, StateKind.Block, "b1"), Is.False);
    }

    [Test]
    public void Sensor_attention_rules() {
        Assert.That(Needs(Calm() with { Sensors = [new("s1", "sim", "1", "occupancy", null, false)] }, StateKind.Sensor, "s1"), Is.True, "unknown");
        Assert.That(Needs(Calm() with { Sensors = [new("s1", "sim", "1", "occupancy", true, true)] }, StateKind.Sensor, "s1"), Is.True, "invalid");
        Assert.That(Needs(Calm() with { Sensors = [new("s1", "sim", "1", "occupancy", false, false)] }, StateKind.Sensor, "s1"), Is.False);
    }

    [Test]
    public void Signal_attention_rules() {
        Assert.That(Needs(Calm() with { Signals = [new("m1", "sys", null, false, true)] }, StateKind.Signal, "m1"), Is.True, "no aspect");
        Assert.That(Needs(Calm() with { Signals = [new("m1", "sys", "red", true, true)] }, StateKind.Signal, "m1"), Is.True, "held");
        Assert.That(Needs(Calm() with { Signals = [new("m1", "sys", "red", false, false)] }, StateKind.Signal, "m1"), Is.True, "not in step");
    }

    [Test]
    public void Connection_attention_rules() {
        Assert.That(Needs(Calm() with { Connections = [new("sim", "sim", ConnectionState.Disconnected, true, null)] }, StateKind.Connection, "sim"), Is.True, "disconnected");
        Assert.That(Needs(Calm() with { Connections = [new("sim", "sim", ConnectionState.Faulted, true, "x")] }, StateKind.Connection, "sim"), Is.True, "faulted");
        Assert.That(Needs(Calm() with { Connections = [new("sim", "sim", ConnectionState.Connected, false, null)] }, StateKind.Connection, "sim"), Is.True, "power off");
        Assert.That(Needs(Calm() with { Connections = [new("sim", "sim", ConnectionState.Connected, null, null)] }, StateKind.Connection, "sim"), Is.True, "power not known");
    }

    [Test]
    public void A_connection_is_matched_ignoring_case() {
        var s = Calm() with { Connections = [new("SIM", "sim", ConnectionState.Faulted, true, "x")] };

        Assert.That(Needs(s, StateKind.Connection, "sim"), Is.True, "the snapshot spells it SIM, the config sim: the same connection, as the chips take it");
    }

    [Test]
    public void Route_attention_rules() {
        Assert.That(Needs(Calm() with { Routes = [new("r1", "Loop", RouteState.Setting)] }, StateKind.Route, "r1"), Is.True);
        Assert.That(Needs(Calm() with { Routes = [new("r1", "Loop", RouteState.Inactive)] }, StateKind.Route, "r1"), Is.False);
    }
}
