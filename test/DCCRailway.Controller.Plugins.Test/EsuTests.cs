using System.Text;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Esu;
using Serilog.Core;

namespace DCCRailway.Controller.Plugins.Test;

/// <summary>
/// The ESU ECoS plugin against a scripted ECoS: track on, one S88 module (object 100, 16 ports, ports 1 and 3 occupied), and
/// loco 3 already in its list as object 1000; a new loco is added as 1001.
/// </summary>
[TestFixture]
public class EsuTests {
    private FakeLink _link = null!;
    private EsuConnection _connection = null!;
    private readonly List<RailwayEvent> _events = [];
    private readonly List<string> _commands = [];

    private static string Block(string command, string body = "", string end = "0 (OK)") =>
        $"<REPLY {command}>\r\n{body}<END {end}>\r\n";

    private void Station(FakeLink link, byte[] bytes) {
        foreach (var command in Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            lock (_commands) _commands.Add(command);
            link.Say(command switch {
                "get(1, info)" => Block(command, "1 ECoS\r\n1 ProtocolVersion[0.5]\r\n1 ApplicationVersion[4.2.13]\r\n"),
                "get(1, status)" => Block(command, "1 status[GO]\r\n"),
                "queryObjects(26, ports)" => Block(command, "100 ports[16]\r\n"),
                "get(100, state)" => Block(command, "100 state[0x0005]\r\n"),
                "queryObjects(10, addr)" => Block(command, "1000 addr[3]\r\n"),
                var c when c.StartsWith("create(10, addr[1234]", StringComparison.Ordinal) => Block(command, "10 id[1001]\r\n"),
                "set(11, switch[DCC2000r])" => Block(command, end: "11 (NERROR_UNKNOWNID)"),
                _ => Block(command)
            });
        }
    }

    [SetUp]
    public void SetUp() {
        _events.Clear();
        _commands.Clear();
        _link = new FakeLink { Answer = Station };
        _connection = new EsuConnection(new ConnectionConfig { Id = "ecos", Plugin = EsuFactory.Name, StopOnDisconnect = true }, Logger.None,
            _ => Task.FromResult<Stream>(_link), TimeSpan.FromSeconds(1));
        _connection.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
    }

    [TearDown]
    public async Task TearDown() {
        await _connection.DisposeAsync();
        await _link.DisposeAsync();
    }

    private T[] Events<T>() { lock (_events) return [.. _events.OfType<T>()]; }

    private string[] Commands() { lock (_commands) return [.. _commands]; }

    private async Task ConnectAsync() {
        await _connection.ConnectAsync();
        Assert.That(_connection.State, Is.EqualTo(ConnectionState.Connected));
        lock (_commands) _commands.Clear();
    }

    [Test]
    public void The_framer_makes_blocks_and_reads_their_options() {
        var framer = new EcosFramer();
        var text = "noise\r\n<EVENT 100>\r\n100 state[0x0002]\r\n<END 0 (OK)>\r\n<REPLY set(1, go)>\r\n<END 25 (NERROR_NOCONTROL)>\r\n";
        var found = framer.Push(Encoding.ASCII.GetBytes(text)).ToList();
        Assert.Multiple(() => {
            Assert.That(found, Has.Count.EqualTo(2));
            Assert.That((found[0].IsEvent, found[0].Head, found[0].Value(100, "state")), Is.EqualTo((true, "100", "0x0002")));
            Assert.That((found[1].IsEvent, found[1].Head, found[1].Ok, found[1].Text), Is.EqualTo((false, "set(1, go)", false, "NERROR_NOCONTROL")));
        });
    }

    [Test]
    public async Task Opening_reads_the_ecos_its_power_and_its_feedback_modules() {
        await _connection.ConnectAsync();
        Assert.Multiple(() => {
            Assert.That(Events<ConnectionVersionRead>().Single().Version, Is.EqualTo("ECoS 4.2.13"));
            Assert.That(_connection.Power, Is.True);
            Assert.That(_connection.Sensors.Where(s => s.Value).Select(s => s.Key), Is.EqualTo(new[] { 1, 3 }));
            Assert.That(_connection.Sensors, Has.Count.EqualTo(16));
            Assert.That(Commands(), Does.Contain("request(1, view)").And.Contain("request(100, view)"));
        });
    }

    [Test]
    public async Task Events_follow_the_power_and_the_feedback() {
        await ConnectAsync();
        _link.Say("<EVENT 1>\r\n1 status[STOP]\r\n<END 0 (OK)>\r\n<EVENT 100>\r\n100 state[0x0004]\r\n<END 0 (OK)>\r\n");
        await FakeLink.UntilAsync(() => _connection.GetSensor(1) == false, "sensor 1 clear");
        Assert.Multiple(() => {
            Assert.That(_connection.Power, Is.False);
            Assert.That(_connection.GetSensor(3), Is.True);
        });
    }

    [Test]
    public async Task A_loco_in_the_list_is_taken_under_control_and_driven() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(3, DCCAddressType.Short), 40, DCCDirection.Reverse);
        await _connection.SetSpeedAsync(new DCCAddress(3, DCCAddressType.Short), 30, DCCDirection.Reverse);
        await _connection.SetFunctionAsync(new DCCAddress(3, DCCAddressType.Short), 0, true);
        Assert.That(Commands(), Is.EqualTo(new[] {
            "queryObjects(10, addr)", "request(1000, control, force)", "set(1000, dir[1])", "set(1000, speed[40])",
            "set(1000, speed[30])", "set(1000, func[0, 1])"
        }));
    }

    [Test]
    public async Task A_loco_not_in_the_list_is_added_at_128_steps() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(1234), 0, DCCDirection.Forward);
        Assert.That(Commands().Take(3), Is.EqualTo(new[] {
            "queryObjects(10, addr)", "create(10, addr[1234], protocol[DCC128], name[\"Loco 1234\"], append)", "request(1001, control, force)"
        }));
    }

    [Test]
    public async Task Turnouts_and_lights_go_through_the_switching_manager() {
        await ConnectAsync();
        await _connection.SetTurnoutAsync(12, DCCTurnoutState.Thrown);
        await _connection.SetTurnoutAsync(12, DCCTurnoutState.Closed);
        await _connection.SetLightAsync(30, true);
        Assert.Multiple(() => {
            Assert.That(Commands(), Is.EqualTo(new[] { "set(11, switch[DCC12r])", "set(11, switch[DCC12g])", "set(11, switch[DCC30r])" }));
            Assert.That(Events<TurnoutChanged>().Select(t => t.State), Is.EqualTo(new[] { DCCTurnoutState.Thrown, DCCTurnoutState.Closed }));
        });
    }

    [Test]
    public async Task An_error_reply_is_refused_in_the_ecos_words() {
        await ConnectAsync();
        Assert.Multiple(() => {
            Assert.That(() => _connection.SetTurnoutAsync(2000, DCCTurnoutState.Thrown), Throws.TypeOf<PluginRefusedException>()
                .With.Message.EqualTo("the ECoS refused set(11, switch[DCC2000r]): NERROR_UNKNOWNID (11)"));
            Assert.That(Events<TurnoutChanged>(), Is.Empty);
            Assert.That(() => _connection.SetTurnoutAsync(2049, DCCTurnoutState.Thrown), Throws.TypeOf<ArgumentOutOfRangeException>());
        });
    }

    [Test]
    public async Task Disconnecting_stops_and_releases_each_loco() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(3, DCCAddressType.Short), 10, DCCDirection.Forward);
        lock (_commands) _commands.Clear();
        await _connection.DisconnectAsync();
        Assert.That(Commands(), Is.EqualTo(new[] { "set(1000, stop)", "release(1000, control)" }));
    }
}
