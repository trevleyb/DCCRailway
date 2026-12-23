using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>Each accessory kind's table columns and details, as the prototype's §2 and §2b show them.</summary>
[TestFixture]
public class AccessoryRowsTests {
    [Test]
    public void Headings_per_kind() {
        Assert.Multiple(() => {
            Assert.That(AccessoryRows.Headings(StateKind.Turnout), Is.EqualTo(new[] { "Name", "Area", "Wired to", "Feedback", "Routes", "Now", "" }));
            Assert.That(AccessoryRows.Headings(StateKind.Light), Is.EqualTo(new[] { "Name", "Area", "Wired to", "Group", "Used by", "Now", "" }));
            Assert.That(AccessoryRows.Headings(StateKind.Sensor), Is.EqualTo(new[] { "Name", "Area", "Wired to", "Sensor no.", "Used by", "Now", "" }));
            Assert.That(AccessoryRows.Headings(StateKind.Signal), Is.EqualTo(new[] { "Name", "Area", "Wired to", "Mast", "Protects", "Now", "" }));
            Assert.That(AccessoryRows.Headings(StateKind.Block), Is.EqualTo(new[] { "Name", "Area", "Detector", "Length", "Train", "Now", "" }));
            Assert.That(AccessoryRows.Headings(StateKind.Turntable), Is.EqualTo(new[] { "Name", "Area", "Wired to", "Bays", "Bridge", "Now", "" }));
        });
    }

    [Test]
    public void Turnout_cells_follow_the_prototype() {
        var cells = AccessoryRows.Of(Layout(), new BoardItem(StateKind.Turnout, "t1", "Main crossover", "Main line"));
        Assert.That(cells, Is.EqualTo(new AccessoryRows.Cells("t1 Main crossover", "Main line", "sim, accessory 1", "C-occ", "A to B, A to C")));
    }

    [Test]
    public void A_turnout_with_no_feedback_or_routes_has_dashes() {
        var cells = AccessoryRows.Of(Layout(), new BoardItem(StateKind.Turnout, "t3", null, null));
        Assert.That(cells, Is.EqualTo(new AccessoryRows.Cells("t3", null, "sim, accessory 3", null, null)));
    }

    [Test]
    public void Sensor_wired_to_names_the_input_or_the_aiu() {
        var s = Layout();
        Assert.Multiple(() => {
            Assert.That(AccessoryRows.Of(s, new BoardItem(StateKind.Sensor, "C-occ", null, null)),
                Is.EqualTo(new AccessoryRows.Cells("C-occ", null, "sim, input 3", "3", "Block C, t1 feedback")));
            Assert.That(AccessoryRows.Of(s, new BoardItem(StateKind.Sensor, "B-occ", null, null)).Wired, Is.EqualTo("cab, AIU cab 4, input 8"));
        });
    }

    [Test]
    public void Block_length_is_metres_to_one_place_and_the_train_is_its_tag() {
        var s = Layout();
        Assert.Multiple(() => {
            Assert.That(AccessoryRows.Of(s, new BoardItem(StateKind.Block, "C", "Block C", null)),
                Is.EqualTo(new AccessoryRows.Cells("C Block C", null, "C-occ", "1.2 m", "4204")));
            Assert.That(AccessoryRows.Of(s, new BoardItem(StateKind.Block, "D", null, null)), Is.EqualTo(new AccessoryRows.Cells("D", null, null, null, null)));
        });
    }

    [Test]
    public void Signal_cells_name_the_heads_and_the_first_heads_wiring() {
        var cells = AccessoryRows.Of(Layout(), new BoardItem(StateKind.Signal, "M1", null, null));
        Assert.That(cells, Is.EqualTo(new AccessoryRows.Cells("M1", null, "sim, accessory 30", "2 heads, US", null)));
    }

    [Test]
    public void Turnout_details_say_how_it_moves_and_starts() {
        var facts = AccessoryRows.Facts(Layout(), new BoardItem(StateKind.Turnout, "t1", "Main crossover", "Main line"), StateWords.Default);
        Assert.That(facts, Is.EqualTo(new (string, string?)[] {
            ("Moves", "Accessory 1 on sim"), ("Position reported by", "C-occ"), ("When the layout starts", "Set to thrown"), ("Used by", "2 routes")
        }));
    }

    [Test]
    public void A_turnout_with_no_feedback_is_shown_as_last_commanded() {
        var facts = AccessoryRows.Facts(Layout(), new BoardItem(StateKind.Turnout, "t3", null, null), StateWords.Default);
        Assert.That(facts, Is.EqualTo(new (string, string?)[] {
            ("Moves", "Accessory 3 on sim"), ("Position reported by", "Nothing yet. Shown as last commanded."), ("When the layout starts", "Set to closed"), ("Used by", null)
        }));
    }

    [Test]
    public void Turnout_details_start_in_the_styles_words() {
        var heritage = StateWords.Of(Styles.Find(null, "heritage"));
        var facts = AccessoryRows.Facts(Layout(), new BoardItem(StateKind.Turnout, "t1", null, null), heritage);
        Assert.That(facts[2], Is.EqualTo(("When the layout starts", (string?)"Set to reverse")));
    }

    [Test]
    public void Sensor_details_read_the_aiu_input() {
        var facts = AccessoryRows.Facts(Layout(), new BoardItem(StateKind.Sensor, "B-occ", null, null), StateWords.Default);
        Assert.That(facts, Is.EqualTo(new (string, string?)[] { ("Reads", "Input 8 of the AIU at cab 4"), ("Changed", null), ("Used by", null) }));
    }

    private static RailwaySnapshot Layout() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        TurnoutConfig[] turnouts = [
            new TurnoutConfig("t1", "sim", 1, "thrown", "C-occ") { Name = "Main crossover", Area = "Main line" },
            new TurnoutConfig("t3", "sim", 3)
        ];
        SensorConfig[] sensors = [new SensorConfig("C-occ", "sim", 3, null), new SensorConfig("B-occ", "cab", null, "4:8")];
        BlockConfig[] blocks = [new BlockConfig("C", ["C-occ"]) { Name = "Block C", Length = 1.2 }, new BlockConfig("D", [])];
        MastConfig[] signals = [new MastConfig("M1", "US", [new HeadConfig("upper", "dcc", "sim", 30, null, null), new HeadConfig("lower", "dcc", "sim", 31, null, null)])];
        RouteConfig[] routes = [
            new RouteConfig("r1", [new RouteTurnout("t1", "closed")]) { Name = "A to B" },
            new RouteConfig("r2", [new RouteTurnout("t1", "thrown")]) { Name = "A to C" }
        ];
        var config = new ConfigSnapshot("test", null, RailwayConfig.DefaultRouteStepMs, connections, [], turnouts, [], sensors, blocks, [], signals, routes);
        return new RailwaySnapshot(config, [new ConnectionSnapshot("sim", "Simulator", ConnectionState.Connected, true, null)], [],
            [new TurnoutSnapshot("t1", "sim", 1, null, DCCTurnoutState.Closed), new TurnoutSnapshot("t3", "sim", 3, null, DCCTurnoutState.Closed)],
            [], [], [new BlockSnapshot("C", ["C-occ"], true) { Tag = "4204" }, new BlockSnapshot("D", [], null)], [], [], 1);
    }
}
