using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Marklin;
using Serilog.Core;

namespace DCCRailway.Controller.Plugins.Test;

/// <summary>The Märklin Central Station plugin against a scripted CS2 (software 4.2) that echoes each command as a response.</summary>
[TestFixture]
public class MarklinTests {
    private FakeLink _link = null!;
    private MarklinConnection _connection = null!;
    private readonly List<RailwayEvent> _events = [];

    private static void Station(FakeLink link, byte[] bytes) {
        foreach (var sent in new MarklinFramer().Push(bytes)) {
            if (sent.Command == CanCommands.Ping) {
                link.Say(new MarklinFrame(CanCommands.Ping, true, 0x1234, [0x00, 0x00, 0x00, 0x10, 0x00, 0x05, 0x00, 0x10]).Bytes); // a Gleisbox
                link.Say(new MarklinFrame(CanCommands.Ping, true, 0x4711, [0x43, 0x53, 0x32, 0x01, 0x04, 0x02, 0xFF, 0xFF]).Bytes);
            } else {
                link.Say((sent with { Response = true }).Bytes);
            }
        }
    }

    [SetUp]
    public void SetUp() {
        _events.Clear();
        _link = new FakeLink { Answer = Station };
        _connection = Make(motorola: false);
    }

    private MarklinConnection Make(bool motorola) {
        var c = new MarklinConnection(new ConnectionConfig { Id = "cs", Plugin = MarklinFactory.Name, StopOnDisconnect = true }, Logger.None,
            _ => Task.FromResult<Stream>(_link), motorola, TimeSpan.FromSeconds(1));
        c.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        return c;
    }

    [TearDown]
    public async Task TearDown() {
        await _connection.DisposeAsync();
        await _link.DisposeAsync();
    }

    private T[] Events<T>() { lock (_events) return [.. _events.OfType<T>()]; }

    private string[] Sent() => [.. new MarklinFramer().Push(_link.Written).Select(f => f.ToString())];

    private async Task ConnectAsync() {
        await _connection.ConnectAsync();
        Assert.That(_connection.State, Is.EqualTo(ConnectionState.Connected));
        _link.ClearWritten();
    }

    [Test]
    public void A_frame_is_thirteen_bytes_with_the_command_and_hash_in_its_id() {
        var bytes = CanCommands.Power(true).Bytes;
        Assert.Multiple(() => {
            Assert.That(bytes, Has.Length.EqualTo(13));
            Assert.That(bytes[..5], Is.EqualTo(new byte[] { 0x00, 0x00, (byte)(CanCommands.OurHash >> 8), (byte)CanCommands.OurHash, 5 }));
            Assert.That(bytes[5..10], Is.EqualTo(new byte[] { 0, 0, 0, 0, 1 }));
            Assert.That(CanCommands.OurHash & 0x0380, Is.EqualTo(0x0300), "a hash always has bits 8 and 9 set and bit 7 clear");
        });
    }

    [Test]
    public void Speed_is_out_of_1000_and_locos_are_dcc() {
        Assert.Multiple(() => {
            Assert.That(CanCommands.Speed(CanCommands.DccLoco(3), 126).ToString(), Is.EqualTo("04 00 00 C0 03 03 E8"));
            Assert.That(CanCommands.Speed(CanCommands.DccLoco(3), 63).ToString(), Is.EqualTo("04 00 00 C0 03 01 F4"));
        });
    }

    [Test]
    public async Task Opening_reads_the_central_stations_version_not_another_devices() {
        await _connection.ConnectAsync();
        Assert.That(Events<ConnectionVersionRead>().Single().Version, Is.EqualTo("Märklin Central Station, software 4.2"));
    }

    [Test]
    public async Task Power_is_known_from_the_go_or_stop_the_station_repeats() {
        await ConnectAsync();
        Assert.That(_connection.Power, Is.Null);
        await _connection.SetPowerAsync(true);
        await FakeLink.UntilAsync(() => _connection.Power == true, "power on");
        _link.Say((CanCommands.Power(false) with { Response = true, Hash = 0x4711 }).Bytes); // someone pressed stop
        await FakeLink.UntilAsync(() => _connection.Power == false, "power off");
        Assert.That(Events<PowerChanged>().Select(p => p.On), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public async Task The_direction_goes_only_when_it_changes_and_before_the_speed() {
        await ConnectAsync();
        var loco = new DCCAddress(3, DCCAddressType.Short);
        await _connection.SetSpeedAsync(loco, 63, DCCDirection.Forward);
        await _connection.SetSpeedAsync(loco, 0, DCCDirection.Forward);
        await _connection.SetSpeedAsync(loco, 10, DCCDirection.Reverse);
        Assert.That(Sent(), Is.EqualTo(new[] {
            "05 00 00 C0 03 01", "04 00 00 C0 03 01 F4", "04 00 00 C0 03 00 00", "05 00 00 C0 03 02", "04 00 00 C0 03 00 4F"
        }));
    }

    [Test]
    public async Task A_turnout_is_switched_with_current_then_without() {
        await ConnectAsync();
        await _connection.SetTurnoutAsync(1, DCCTurnoutState.Thrown);
        Assert.Multiple(() => {
            Assert.That(Sent(), Is.EqualTo(new[] { "0B 00 00 38 00 00 01", "0B 00 00 38 00 00 00" }));
            Assert.That(Events<TurnoutChanged>().Single().State, Is.EqualTo(DCCTurnoutState.Thrown));
        });
    }

    [Test]
    public async Task Motorola_accessories_have_their_own_uids_and_range() {
        await _connection.DisposeAsync();
        _connection = Make(motorola: true);
        await ConnectAsync();
        await _connection.SetTurnoutAsync(5, DCCTurnoutState.Closed);
        Assert.Multiple(() => {
            Assert.That(Sent()[0], Is.EqualTo("0B 00 00 30 04 01 01"));
            Assert.That(() => _connection.SetTurnoutAsync(321, DCCTurnoutState.Closed), Throws.TypeOf<ArgumentOutOfRangeException>());
        });
    }

    [Test]
    public async Task S88_events_are_sensors_numbered_by_contact_or_link_device() {
        await ConnectAsync();
        _link.Say(new MarklinFrame(CanCommands.S88Event, true, 0x4711, [0x00, 0x00, 0x00, 0x07, 0x00, 0x01, 0x00, 0x10]).Bytes);
        _link.Say(new MarklinFrame(CanCommands.S88Event, true, 0x4711, [0x00, 0x02, 0x00, 0x05, 0x01, 0x00, 0x00, 0x10]).Bytes);
        await FakeLink.UntilAsync(() => _connection.Sensors.Count == 2, "two contacts");
        Assert.That(_connection.Sensors, Is.EquivalentTo(new Dictionary<int, bool> { [7] = true, [2005] = false }));
    }

    [Test]
    public async Task Disconnecting_stops_each_loco_driven() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(1234), 20, DCCDirection.Forward);
        _link.ClearWritten();
        await _connection.DisconnectAsync();
        Assert.That(Sent(), Is.EqualTo(new[] { "00 00 00 C4 D2 03" }));
    }
}
