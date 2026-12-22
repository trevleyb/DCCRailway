using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>An event as a line of the live log: what happened in plain words, with names, and what caused it.</summary>
[TestFixture]
public class LogLinesTests {
    private static readonly ConfigSnapshot Demo = new("demo", "sim", RailwayConfig.DefaultRouteStepMs,
        [], [new LocoConfig("gp9", 3204, null) { Name = "Geep" }, new LocoConfig("rs3", 7, "cab")],
        [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2) { Name = "Yard entry" }],
        [new LightConfig("l1", "sim", 10)],
        [new SensorConfig("A-occ", "sim", 5, null)],
        [new BlockConfig("A", ["A-occ"]) { Name = "Block A" }], [], [], [new RouteConfig("A-to-B", [])]);

    private static LogLine Line(RailwayEvent e) => LogLines.Describe(7, e, Demo);

    [Test]
    public void A_turnout_set_by_a_route_reads_in_words() =>
        Assert.That(Line(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command) { Cause = new EventCause("route", "A-to-B") }),
            Has.Property("What").EqualTo("Turnout t1 thrown").And.Property("Cause").EqualTo("by route A-to-B").And.Property("Seq").EqualTo(7));

    [Test]
    public void A_turnout_uses_its_name_and_says_normal_or_not_known() {
        Assert.That(Line(new TurnoutPositionChanged("t2", DCCTurnoutState.Closed, TurnoutSource.Feedback)).What, Is.EqualTo("Turnout t2 Yard entry normal"));
        Assert.That(Line(new TurnoutPositionChanged("t2", DCCTurnoutState.Unknown, TurnoutSource.Feedback)).What, Is.EqualTo("Turnout t2 Yard entry not known"));
    }

    [Test]
    public void A_sensor_from_the_layout_says_so() {
        var line = Line(new SensorChanged("sim", 5, true) { Cause = new EventCause(EventCause.Hardware) });
        Assert.That((line.What, line.Cause, line.Connection), Is.EqualTo(("Sensor A-occ active", "from the layout", "sim")));
        Assert.That(Line(new SensorChanged("sim", 9, false)).What, Is.EqualTo("Sensor sim:9 clear"), "a sensor the config does not name");
    }

    [Test]
    public void A_client_without_an_id_is_a_client() {
        Assert.That(Line(new LightChanged("sim", 10, true) { Cause = new EventCause(EventCause.Client) }).Cause, Is.EqualTo("by a client"));
        Assert.That(Line(new LightChanged("sim", 10, true) { Cause = new EventCause(EventCause.Client, "web app") }).Cause, Is.EqualTo("by the web app"));
        Assert.That(Line(new LightChanged("sim", 10, true) { Cause = new EventCause(EventCause.Client, "dcc") }).Cause, Is.EqualTo("by dcc"));
        Assert.That(Line(new LightChanged("sim", 10, false) { Cause = new EventCause(EventCause.Startup) }).Cause, Is.EqualTo("at start-up"));
        Assert.That(Line(new LightChanged("sim", 10, false)).Cause, Is.Null);
    }

    [Test]
    public void Each_kind_of_event_reads_in_words() {
        Assert.Multiple(() => {
            Assert.That(Line(new LightChanged("sim", 10, true)).What, Is.EqualTo("Light l1 on"));
            Assert.That(Line(new LightChanged("sim", 11, false)).What, Is.EqualTo("Light sim:11 off"));
            Assert.That(Line(new BlockChanged("A", true)).What, Is.EqualTo("Block A Block A occupied"));
            Assert.That(Line(new BlockChanged("A", false)).What, Is.EqualTo("Block A Block A clear"));
            Assert.That(Line(new BlockChanged("A", null)).What, Is.EqualTo("Block A Block A not known"));
            Assert.That(Line(new SignalChanged("before-A", "Clear")).What, Is.EqualTo("Signal before-A shows Clear"));
            Assert.That(Line(new SignalChanged("before-A", "Stop") { Held = true }).What, Is.EqualTo("Signal before-A shows Stop, held"));
            Assert.That(Line(new RouteStateChanged("A-to-B", RouteState.Active)).What, Is.EqualTo("Route A-to-B set"));
            Assert.That(Line(new RouteStateChanged("A-to-B", RouteState.Setting)).What, Is.EqualTo("Route A-to-B setting"));
            Assert.That(Line(new RouteStateChanged("A-to-B", RouteState.Inactive)).What, Is.EqualTo("Route A-to-B not set"));
            Assert.That(Line(new TurntableChanged("tt", 3)).What, Is.EqualTo("Turntable tt at bay 3"));
            Assert.That(Line(new TurntableChanged("tt", null)).What, Is.EqualTo("Turntable tt position not known"));
            Assert.That(Line(new PowerChanged("sim", true)).What, Is.EqualTo("Power on"));
            Assert.That(Line(new PowerChanged("sim", false)).What, Is.EqualTo("Power off"));
            Assert.That(Line(new ConnectionStateChanged("sim", ConnectionState.Connected, null)).What, Is.EqualTo("Connection sim connected"));
            Assert.That(Line(new ConnectionStateChanged("sim", ConnectionState.Faulted, "port busy")).What, Is.EqualTo("Connection sim lost: port busy"));
            Assert.That(Line(new ConnectionStateChanged("sim", ConnectionState.Disconnected, null)).What, Is.EqualTo("Connection sim lost"));
            Assert.That(Line(new ConnectionVersionRead("sim", "serial, version 6.2.1")).What, Is.EqualTo("Connection sim: command station serial, version 6.2.1"));
            Assert.That(Line(new CommandFailed("sim", "SetTurnout", "no answer")).What, Is.EqualTo("Command failed: SetTurnout: no answer"));
            Assert.That(Line(new ConfigChanged(new HashSet<string>(), [])).What, Is.EqualTo("The layout's config changed"));
            Assert.That(Line(new ServiceRestarted()).What, Is.EqualTo("ServiceRestarted"));
        });
    }

    [Test]
    public void A_loco_is_found_by_its_address_on_its_connection() {
        Assert.That(Line(new LocoStateChanged("sim", new DCCAddress(3204, DCCAddressType.Long), 40, DCCDirection.Forward, new Dictionary<int, bool>(),
            LocoStateSource.Commanded)).What, Is.EqualTo("Loco gp9 Geep speed 40 forward"), "on the default throttle connection");
        Assert.That(Line(new LocoStateChanged("cab", new DCCAddress(7, DCCAddressType.Short), 0, DCCDirection.Reverse, new Dictionary<int, bool>(),
            LocoStateSource.Reported)).What, Is.EqualTo("Loco rs3 speed 0 reverse"));
        Assert.That(Line(new LocoStateChanged("sim", new DCCAddress(7, DCCAddressType.Short), 10, DCCDirection.Forward, new Dictionary<int, bool>(),
            LocoStateSource.Reported)).What, Is.EqualTo("Loco 7 speed 10 forward"), "7 is on the cab, not sim");
    }

    [Test]
    public void The_line_keeps_the_time_and_leaves_no_connection_for_a_service_event() {
        var at = new DateTimeOffset(2026, 12, 17, 9, 30, 5, TimeSpan.Zero);
        var line = Line(new BlockChanged("A", true) { At = at });
        Assert.That((line.At, line.Connection), Is.EqualTo((at, (string?)null)));
    }
    // ---- decoder programming

    [Test]
    public void A_cv_read_or_written_reads_in_words() {
        Assert.Multiple(() => {
            Assert.That(Line(new CvProgress("sim", CvProgress.Programming, false, 29, 6, null, 1, 2)).What, Is.EqualTo("CV 29 read: 6"));
            Assert.That(Line(new CvProgress("sim", CvProgress.Programming, true, 3, 5, null, 1, 1)).What, Is.EqualTo("CV 3 written: 5"));
            Assert.That(Line(new CvProgress("sim", CvProgress.Main, true, 3, 9, null, 1, 1)).What, Is.EqualTo("CV 3 written on the main: 9"));
            Assert.That(Line(new CvProgress("sim", CvProgress.Programming, false, 1, null, "no decoder on the programming track", 1, 1)).What,
                Is.EqualTo("CV 1 not read: no decoder on the programming track"));
            Assert.That(Line(new CvProgress("sim", CvProgress.Programming, true, 1, null, "the decoder did not acknowledge the write", 1, 1)).What,
                Is.EqualTo("CV 1 not written: the decoder did not acknowledge the write"));
        });
    }

    // ---- throttle sessions

    private static ThrottleSessionChanged Session(IReadOnlyList<string> locos, bool open, string? reason) =>
        new("0123456789abcdef0123456789abcdef", "Trevor's phone", locos, open) { Reason = reason };

    [Test]
    public void A_throttle_session_reads_in_words() {
        Assert.Multiple(() => {
            Assert.That(Line(Session([], true, ThrottleSessionChanged.Opened)).What, Is.EqualTo("Throttle Trevor's phone opened"));
            Assert.That(Line(Session(["gp9", "rs3"], true, null)).What, Is.EqualTo("Throttle Trevor's phone holds gp9 Geep, rs3"), "a loco's label, as a loco line has it");
            Assert.That(Line(Session(["gone"], true, null)).What, Is.EqualTo("Throttle Trevor's phone holds gone"), "an id the config no longer has");
            Assert.That(Line(Session([], true, null)).What, Is.EqualTo("Throttle Trevor's phone holds no loco"));
            Assert.That(Line(Session([], false, ThrottleSessionChanged.Ended)).What, Is.EqualTo("Throttle Trevor's phone ended"));
            Assert.That(Line(Session(["gp9"], false, ThrottleSessionChanged.Lapsed)).What, Is.EqualTo("Throttle Trevor's phone stopped answering"));
            Assert.That(Line(Session(["gp9"], false, ThrottleSessionChanged.Switched)).What, Is.EqualTo("Throttle Trevor's phone ended: layout switched"));
        });
    }

    [Test]
    public void A_change_a_throttle_session_caused_says_which_throttle() =>
        Assert.That(Line(new LocoStateChanged("sim", new DCCAddress(3204, DCCAddressType.Long), 0, DCCDirection.Forward, new Dictionary<int, bool>(),
                LocoStateSource.Commanded) { Cause = new EventCause(EventCause.Session, "Trevor's phone") }).Cause,
            Is.EqualTo("by throttle Trevor's phone"));
}
