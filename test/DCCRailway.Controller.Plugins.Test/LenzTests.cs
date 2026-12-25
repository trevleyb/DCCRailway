using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Lenz;
using DCCRailway.Controller.Lenz.Api;
using Serilog.Core;

namespace DCCRailway.Controller.Plugins.Test;

/// <summary>The Lenz XpressNet plugin against a scripted LZV100 (XpressNet 3.6) with the track powered, through an LI-USB.</summary>
[TestFixture]
public class LenzTests {
    private FakeLink _link = null!;
    private LenzConnection _connection = null!;
    private readonly List<RailwayEvent> _events = [];

    private static byte[] Framed(XpressNetMessage m) => XpressNetFramer.Encode(m, header: true);

    private static void Station(FakeLink link, byte[] bytes) {
        var sent = new XpressNetFramer(true).Push(bytes).Single().ToString();
        if (sent == XpressNet.VersionRequest.ToString()) link.Say(Framed(XpressNetMessage.Of(0x60, 0x21, 0x36, 0x00)));
        else if (sent == XpressNet.StatusRequest.ToString()) link.Say(Framed(XpressNetMessage.Of(0x60, 0x22, 0x00)));
        else link.Say([0xFF, 0xFE, 0x01, 0x04, 0x05]); // the LI-USB: sent
    }

    [SetUp]
    public void SetUp() {
        _events.Clear();
        _link = new FakeLink { Answer = Station };
        _connection = new LenzConnection(new ConnectionConfig { Id = "xn", Plugin = LenzFactory.Name, StopOnDisconnect = true }, Logger.None,
            _ => Task.FromResult<Stream>(_link), header: true, TimeSpan.FromSeconds(1));
        _connection.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
    }

    [TearDown]
    public async Task TearDown() {
        await _connection.DisposeAsync();
        await _link.DisposeAsync();
    }

    private T[] Events<T>() { lock (_events) return [.. _events.OfType<T>()]; }

    private string[] Sent() => [.. new XpressNetFramer(true).Push(_link.Written).Select(m => m.ToString())];

    private async Task ConnectAsync() {
        await _connection.ConnectAsync();
        Assert.That(_connection.State, Is.EqualTo(ConnectionState.Connected));
        _link.ClearWritten();
    }

    [Test]
    public void Messages_carry_their_length_and_xor() {
        Assert.Multiple(() => {
            Assert.That(XpressNet.Power(true).ToString(), Is.EqualTo("21 81 A0"));
            Assert.That(XpressNet.Power(false).ToString(), Is.EqualTo("21 80 A1"));
            Assert.That(XpressNet.Speed(3, false, 0, true).ToString(), Is.EqualTo("E4 13 00 03 80 74"));
            Assert.That(XpressNet.Speed(1234, true, 50, false).ToString(), Is.EqualTo("E4 13 C4 D2 33 D2"));
        });
    }

    [Test]
    public void An_accessory_is_its_group_of_four_and_its_output() {
        Assert.Multiple(() => {
            Assert.That(XpressNet.Accessory(1, thrown: false, on: true).ToString(), Is.EqualTo("52 00 88 DA"));
            Assert.That(XpressNet.Accessory(6, thrown: true, on: true).ToString(), Is.EqualTo("52 01 8B D8"));
        });
    }

    [Test]
    public void The_framer_needs_the_header_and_drops_a_message_whose_xor_is_wrong() {
        var framer = new XpressNetFramer(true);
        var good = Framed(XpressNetMessage.Of(0x60, 0x01));
        var bad = (byte[])good.Clone();
        bad[^1] ^= 1;
        var found = framer.Push([0x12, .. bad, .. good[..3]]).Concat(framer.Push(good[3..])).Select(m => m.ToString()).ToList();
        Assert.That(found, Is.EqualTo(new[] { "61 01 60" }));
    }

    [Test]
    public void Without_the_header_the_framer_finds_its_way_back_to_whole_messages() {
        var framer = new XpressNetFramer(false);
        // A stray byte claims a longer message, so the framer waits for more; the next message shows it wrong.
        var found = framer.Push([0x33, .. XpressNetMessage.Of(0x60, 0x00).Bytes]).Select(m => m.ToString()).ToList();
        found.AddRange(framer.Push(XpressNetMessage.Of(0x60, 0x01).Bytes).Select(m => m.ToString()));
        Assert.That(found, Is.EqualTo(new[] { "61 00 61", "61 01 60" }));
    }

    [Test]
    public async Task Opening_reads_the_version_and_the_track_power() {
        await _connection.ConnectAsync();
        Assert.Multiple(() => {
            Assert.That(Events<ConnectionVersionRead>().Single().Version, Is.EqualTo("XpressNet 3.6: an LZ100 or LZV100"));
            Assert.That(_connection.Power, Is.True);
            Assert.That(_link.Written.Take(2), Is.EqualTo(new byte[] { 0xFF, 0xFE }), "LI-USB header");
        });
    }

    [Test]
    public async Task Power_broadcasts_are_followed() {
        await ConnectAsync();
        _link.Say(Framed(XpressNetMessage.Of(0x60, 0x00)));
        await FakeLink.UntilAsync(() => _connection.Power == false, "power off");
        Assert.That(Events<PowerChanged>().Select(p => p.On), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public async Task Functions_send_their_whole_group_with_the_ones_already_on() {
        await ConnectAsync();
        var loco = new DCCAddress(3, DCCAddressType.Short);
        await _connection.SetFunctionAsync(loco, 0, true);
        await _connection.SetFunctionAsync(loco, 2, true);
        await _connection.SetFunctionAsync(loco, 14, true);
        await _connection.SetFunctionAsync(loco, 28, true);
        Assert.That(Sent(), Is.EqualTo(new[] {
            XpressNetMessage.Of(0xE0, 0x20, 0, 3, 0x10).ToString(), XpressNetMessage.Of(0xE0, 0x20, 0, 3, 0x12).ToString(),
            XpressNetMessage.Of(0xE0, 0x23, 0, 3, 0x02).ToString(), XpressNetMessage.Of(0xE0, 0x28, 0, 3, 0x80).ToString()
        }));
    }

    [Test]
    public async Task A_turnout_switches_its_output_on_then_off() {
        await ConnectAsync();
        await _connection.SetTurnoutAsync(6, DCCTurnoutState.Thrown);
        Assert.Multiple(() => {
            Assert.That(Sent(), Is.EqualTo(new[] { XpressNet.Accessory(6, true, true).ToString(), XpressNet.Accessory(6, true, false).ToString() }));
            Assert.That(Events<TurnoutChanged>().Single().State, Is.EqualTo(DCCTurnoutState.Thrown));
        });
    }

    [Test]
    public async Task Feedback_module_inputs_become_sensors_and_turnout_feedback_does_not() {
        await ConnectAsync();
        // module 2, upper nibble, inputs 1 and 3 on; then a turnout's feedback (type 01) for address group 5
        _link.Say(Framed(XpressNetMessage.Of(0x40, 0x02, 0x55, 0x05, 0x21)));
        await FakeLink.UntilAsync(() => _connection.Sensors.Count == 4, "four inputs");
        Assert.That(_connection.Sensors, Is.EquivalentTo(new Dictionary<int, bool> { [21] = true, [22] = false, [23] = true, [24] = false }));
    }

    [Test]
    public async Task Disconnecting_stops_each_loco_driven() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(1234), 20, DCCDirection.Forward);
        _link.ClearWritten();
        await _connection.DisconnectAsync();
        Assert.That(Sent(), Is.EqualTo(new[] { XpressNet.Stop(1234, true).ToString() }));
    }

    [Test]
    public void Settings_say_which_interface_and_whether_it_has_the_header() {
        var usb = new LenzSettings { Port = "/dev/ttyUSB0" };
        var li101 = usb with { Interface = LenzSettings.Li101, Baud = 19200 };
        var lan = usb with { Link = LinkSettings.Network, Host = "10.0.0.5" };
        Assert.Multiple(() => {
            Assert.That((usb.HasHeader, li101.HasHeader, lan.HasHeader), Is.EqualTo((true, false, true)));
            Assert.That(li101.Summary, Is.EqualTo("XpressNet through the LI101F on /dev/ttyUSB0 at 19200 baud"));
            Assert.That(lan.Summary, Is.EqualTo("XpressNet through the LI-USB-Ethernet at 10.0.0.5:5550"));
            Assert.That((usb with { Interface = "LI100" }).Problems(), Is.EqualTo(new[] { "unknown XpressNet interface 'LI100' (LI-USB or LI101F)" }));
        });
    }
}
