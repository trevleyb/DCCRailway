using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.DccEx;
using DCCRailway.Controller.DccEx.Api;
using Serilog.Core;

namespace DCCRailway.Controller.Plugins.Test;

/// <summary>The DCC-EX plugin against a scripted command station that answers its status as a DCC-EX 5.4 on a Mega.</summary>
[TestFixture]
public class DccExTests {
    private const string Status = "<p0><iDCC-EX V-5.4.0 / MEGA / STANDARD_MOTOR_SHIELD / 7>";

    private FakeLink _link = null!;
    private DccExConnection _connection = null!;
    private readonly List<RailwayEvent> _events = [];

    [SetUp]
    public void SetUp() {
        _events.Clear();
        _link = new FakeLink { Answer = (link, bytes) => { if (System.Text.Encoding.ASCII.GetString(bytes) == "<s>") link.Say(Status); } };
        _connection = new DccExConnection(new ConnectionConfig { Id = "ex", Plugin = DccExFactory.Name }, Logger.None,
            _ => Task.FromResult<Stream>(_link), TimeSpan.FromSeconds(1));
        _connection.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
    }

    [TearDown]
    public async Task TearDown() {
        await _connection.DisposeAsync();
        await _link.DisposeAsync();
    }

    private T[] Events<T>() { lock (_events) return [.. _events.OfType<T>()]; }

    private async Task ConnectAsync() {
        await _connection.ConnectAsync();
        Assert.That(_connection.State, Is.EqualTo(ConnectionState.Connected));
        _link.ClearWritten();
    }

    [Test]
    public async Task Opening_asks_its_status_reads_its_version_and_asks_every_sensor() {
        await _connection.ConnectAsync();
        Assert.Multiple(() => {
            Assert.That(_connection.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(_link.WrittenText, Is.EqualTo("<s><Q>"));
            Assert.That(Events<ConnectionVersionRead>().Single().Version, Is.EqualTo("DCC-EX V-5.4.0 on a MEGA"));
        });
    }

    [Test]
    public async Task A_station_still_starting_is_asked_again_until_it_answers() {
        var asked = 0;
        _link.Answer = (link, bytes) => {
            if (System.Text.Encoding.ASCII.GetString(bytes) == "<s>" && ++asked >= 3) link.Say(Status);
        };
        await _connection.ConnectAsync();
        Assert.That((_connection.State, asked), Is.EqualTo((ConnectionState.Connected, 3)));
    }

    [Test]
    public async Task The_power_the_station_reports_is_raised_once_per_change() {
        await ConnectAsync();
        _link.Say("<p1><p1>");
        await FakeLink.UntilAsync(() => _connection.Power == true, "power on");
        _link.Say("<p0>");
        await FakeLink.UntilAsync(() => _connection.Power == false, "power off");
        Assert.That(Events<PowerChanged>().Select(p => p.On), Is.EqualTo(new[] { false, true, false }), "off at the start, from its status");
    }

    [Test]
    public async Task Each_service_sends_its_command() {
        await ConnectAsync();
        await _connection.SetPowerAsync(true);
        await _connection.SetSpeedAsync(new DCCAddress(1234), 50, DCCDirection.Forward);
        await _connection.SetSpeedAsync(new DCCAddress(3, DCCAddressType.Short), 0, DCCDirection.Reverse);
        await _connection.SetFunctionAsync(new DCCAddress(3, DCCAddressType.Short), 2, true);
        await _connection.EmergencyStopAsync(new DCCAddress(3, DCCAddressType.Short));
        await _connection.SetTurnoutAsync(12, DCCTurnoutState.Thrown);
        await _connection.SetTurnoutAsync(12, DCCTurnoutState.Closed);
        await _connection.SetLightAsync(250, true);
        await _connection.SetAspectAsync(301, 2);
        Assert.Multiple(() => {
            Assert.That(_link.WrittenText, Is.EqualTo("<1><t 1234 50 1><t 3 0 0><F 3 2 1><t 3 -1 1><a 12 1><a 12 0><a 250 1><A 301 2>"));
            Assert.That(Events<TurnoutChanged>().Select(t => t.State), Is.EqualTo(new[] { DCCTurnoutState.Thrown, DCCTurnoutState.Closed }));
            Assert.That(Events<LightChanged>().Single().On, Is.True);
            Assert.That(Events<SignalAspectSent>().Single().Aspect, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task An_accessory_outside_1_to_2044_is_refused_before_anything_is_sent() {
        await ConnectAsync();
        Assert.That(() => _connection.SetTurnoutAsync(2045, DCCTurnoutState.Thrown), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(_link.Written, Is.Empty);
    }

    [Test]
    public async Task Sensors_follow_what_the_station_reports() {
        await ConnectAsync();
        _link.Say("<Q 5><q 6>");
        await FakeLink.UntilAsync(() => _connection.Sensors.Count == 2, "two sensors");
        _link.Say("<q 5>");
        await FakeLink.UntilAsync(() => _connection.GetSensor(5) == false, "sensor 5 off");
        Assert.Multiple(() => {
            Assert.That(_connection.GetSensor(6), Is.False);
            Assert.That(_connection.GetSensor(7), Is.Null);
            Assert.That(Events<SensorChanged>().Select(s => (s.Number, s.Active)), Is.EqualTo(new[] { (5, true), (6, false), (5, false) }));
        });
    }

    [Test]
    public async Task A_sensors_definition_list_is_not_taken_for_its_state() {
        await ConnectAsync();
        _link.Say("<Q 5 22 1><Q 9>");
        await FakeLink.UntilAsync(() => _connection.GetSensor(9) == true, "sensor 9");
        Assert.That(_connection.GetSensor(5), Is.Null);
    }

    [Test]
    public async Task Programming_track_reads_and_writes_answer_with_the_value_or_say_why_not() {
        await ConnectAsync();
        _link.Answer = (link, bytes) => {
            switch (System.Text.Encoding.ASCII.GetString(bytes)) {
                case "<R 1>": link.Say("<v 1 3>"); break;
                case "<R 8>": link.Say("<v 8 -1>"); break;
                case "<W 3 10>": link.Say("<r 3 10>"); break;
            }
        };
        var heard = new List<CvResult>();
        var read = await _connection.ReadCvsAsync([1, 8], new Progress<CvResult>(heard.Add));
        var written = await _connection.WriteCvsAsync([new CvValue(3, 10)], null);
        Assert.Multiple(() => {
            Assert.That(read, Is.EqualTo(new[] { new CvResult(1, 3, null), new CvResult(8, null, "the decoder did not answer") }));
            Assert.That(written, Is.EqualTo(new[] { new CvResult(3, 10, null) }));
        });
    }

    [Test]
    public async Task Writes_on_the_main_are_sent_without_an_answer() {
        await ConnectAsync();
        var results = await _connection.WriteCvsOnMainAsync(new DCCAddress(1234), [new CvValue(3, 5)], null);
        Assert.Multiple(() => {
            Assert.That(results, Is.EqualTo(new[] { new CvResult(3, 5, null) }));
            Assert.That(_link.WrittenText, Is.EqualTo("<w 1234 3 5>"));
        });
    }

    [Test]
    public async Task The_link_ending_faults_the_connection_and_a_command_then_is_refused() {
        await ConnectAsync();
        _link.Hangup();
        await FakeLink.UntilAsync(() => _connection.State != ConnectionState.Connected, "faulted");
        Assert.That(() => _connection.SetPowerAsync(true), Throws.Exception);
    }

    [Test]
    public async Task Disconnecting_with_stop_on_disconnect_stops_every_loco() {
        await using var connection = new DccExConnection(new ConnectionConfig { Id = "ex", Plugin = DccExFactory.Name, StopOnDisconnect = true },
            Logger.None, _ => Task.FromResult<Stream>(_link), TimeSpan.FromSeconds(1));
        await connection.ConnectAsync();
        _link.ClearWritten();
        await connection.DisconnectAsync();
        Assert.That((_link.WrittenText, _link.Disposed), Is.EqualTo(("<!>", true)));
    }

    [Test]
    public void Text_outside_angle_brackets_is_skipped_and_a_message_may_come_in_pieces() {
        var framer = new DccExFramer();
        var first = framer.Push("WiFi ready\r\n<p"u8).ToList();
        var rest = framer.Push("1><H 3 1>"u8).ToList();
        Assert.That((first.Count, rest.Select(m => m.ToString())), Is.EqualTo((0, new[] { "<p1>", "<H3 1>" })));
    }

    [Test]
    public void Settings_default_to_its_speed_and_network_port_and_say_what_is_missing() {
        var s = DccExSettings.Read(new ConnectionConfig { Id = "ex", Plugin = DccExFactory.Name });
        var network = s with { Link = LinkSettings.Network };
        Assert.Multiple(() => {
            Assert.That((s.Baud, s.NetworkPort, s.Link), Is.EqualTo((115200, 2560, LinkSettings.Serial)));
            Assert.That(s.Problems(), Is.EqualTo(new[] { "choose the port the DCC-EX is on" }));
            Assert.That(network.Problems(), Is.EqualTo(new[] { "give the DCC-EX's network address" }));
            Assert.That((network with { Host = "10.0.0.9" }).Summary, Is.EqualTo("DCC-EX at 10.0.0.9:2560"));
            Assert.That((network with { Host = "10.0.0.9" }).Holds, Is.Null);
            Assert.That((s with { Port = "/dev/ttyACM0" }).Holds, Is.EqualTo("/dev/ttyACM0"));
        });
    }

    [Test]
    public void Settings_are_read_from_the_connections_settings() {
        var json = JsonSerializer.SerializeToElement(new { link = "Network", host = "dccex.local", networkPort = 2560 });
        var s = DccExSettings.Read(new ConnectionConfig { Id = "ex", Plugin = DccExFactory.Name, Settings = json });
        Assert.That((s.IsNetwork, s.Host, s.Baud), Is.EqualTo((true, "dccex.local", 115200)));
    }

    [Test]
    public void The_plugin_registers_under_its_name_with_its_services() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(DccExFactory));
        var plugin = registry.Plugins.Single();
        Assert.That((plugin.Name, plugin.Services.Count, plugin.SettingsType), Is.EqualTo(("DCCEX", 7, typeof(DccExSettings))));
    }
}
