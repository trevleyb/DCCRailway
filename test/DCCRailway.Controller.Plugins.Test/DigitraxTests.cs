using System.Text;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Digitrax;
using Serilog.Core;

namespace DCCRailway.Controller.Plugins.Test;

/// <summary>
/// The Digitrax LocoNet plugin against a scripted command station: slot 0 says the track has power, loco 1234 gets slot 5
/// (free, 28 steps), loco 7 finds none free.
/// </summary>
[TestFixture]
public class DigitraxTests {
    private FakeLink _link = null!;
    private DigitraxConnection _connection = null!;
    private readonly List<RailwayEvent> _events = [];

    private static LocoNetMessage SlotRead(int slot, byte stat1, int address, byte dirf = 0, byte trk = 0x07, byte snd = 0) =>
        LocoNetMessage.Of(0xE7, 0x0E, (byte)slot, stat1, (byte)(address & 0x7F), 0, dirf, trk, 0, (byte)(address >> 7), snd, 0, 0);

    private static string Hex(LocoNetMessage m) => m.ToString();

    [SetUp]
    public void SetUp() {
        _events.Clear();
        _link = new FakeLink { Answer = Station };
        _connection = Make(_link, lbServer: false);
    }

    private DigitraxConnection Make(FakeLink link, bool lbServer, bool stop = false) {
        var c = new DigitraxConnection(new ConnectionConfig { Id = "ln", Plugin = DigitraxFactory.Name, StopOnDisconnect = stop }, Logger.None,
            _ => Task.FromResult<Stream>(link), lbServer, TimeSpan.FromSeconds(1));
        c.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        return c;
    }

    private static void Station(FakeLink link, byte[] bytes) {
        var sent = new LocoNetMessage(bytes);
        if (sent.Opcode == LocoNet.RequestSlot && sent[1] == 0) link.Say(SlotRead(0, 0, 0).Bytes);
        else if (Hex(sent) == Hex(LocoNet.Address(1234))) link.Say(SlotRead(5, 0x00, 1234).Bytes);
        else if (Hex(sent) == Hex(LocoNet.NullMove(5))) link.Say(SlotRead(5, 0x30, 1234).Bytes);
        else if (Hex(sent) == Hex(LocoNet.Address(7))) link.Say(LocoNetMessage.Of(LocoNet.LongAck, 0x3F, 0).Bytes);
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

    /// <summary>What was written, cut into messages.</summary>
    private string[] Sent() => [.. new LocoNetFramer().Push(_link.Written).Select(Hex)];

    [Test]
    public void A_message_ends_in_the_checksum_that_makes_every_byte_xor_to_ff() {
        var m = LocoNet.Power(true);
        Assert.That(Hex(m), Is.EqualTo("83 7C"));
        Assert.That(Hex(LocoNet.Switch(1, closed: true, on: true)), Is.EqualTo("B0 00 30 7F"));
    }

    [Test]
    public void The_framer_finds_messages_in_pieces_and_drops_one_with_a_bad_checksum() {
        var framer = new LocoNetFramer();
        var good = LocoNet.Switch(12, closed: false, on: true).Bytes;
        var bad = (byte[])good.Clone();
        bad[^1] ^= 0x01;
        var found = framer.Push([0x05, .. bad, .. good[..2]]).ToList();
        found.AddRange(framer.Push(good[2..]));
        Assert.That(found.Select(Hex), Is.EqualTo(new[] { Hex(new LocoNetMessage(good)) }));
    }

    [Test]
    public async Task Opening_reads_slot_zero_for_the_track_power() {
        await _connection.ConnectAsync();
        Assert.Multiple(() => {
            Assert.That(_connection.Power, Is.True);
            Assert.That(Events<PowerChanged>().Single().On, Is.True);
            Assert.That(Sent(), Is.EqualTo(new[] { Hex(LocoNet.ReadSlot(0)) }));
        });
    }

    [Test]
    public async Task A_loco_gets_a_slot_marked_in_use_at_128_steps_and_keeps_it() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(1234), 50, DCCDirection.Forward);
        await _connection.SetSpeedAsync(new DCCAddress(1234), 0, DCCDirection.Forward);
        Assert.Multiple(() => {
            Assert.That(Sent(), Is.EqualTo(new[] {
                Hex(LocoNet.Address(1234)), Hex(LocoNet.NullMove(5)), Hex(LocoNet.Status1(5, 0x33)),
                Hex(LocoNet.DirF(5, 0x20)), Hex(LocoNet.Speed(5, 50)), Hex(LocoNet.Speed(5, 0))
            }));
            Assert.That(Hex(LocoNet.Speed(5, 50)), Does.StartWith("A0 05 33"), "speed 50 is LocoNet's 51");
            Assert.That(_connection.Slots, Is.EquivalentTo(new Dictionary<int, int> { [1234] = 5 }));
        });
    }

    [Test]
    public async Task Reversing_clears_the_direction_bit_before_the_speed() {
        await ConnectAsync();
        await _connection.SetSpeedAsync(new DCCAddress(1234), 10, DCCDirection.Forward);
        _link.ClearWritten();
        await _connection.SetSpeedAsync(new DCCAddress(1234), 10, DCCDirection.Reverse);
        Assert.That(Sent(), Is.EqualTo(new[] { Hex(LocoNet.DirF(5, 0x00)), Hex(LocoNet.Speed(5, 10)) }));
    }

    [Test]
    public async Task No_slot_free_is_refused() {
        await ConnectAsync();
        Assert.That(() => _connection.SetSpeedAsync(new DCCAddress(7, DCCAddressType.Short), 10, DCCDirection.Forward),
            Throws.TypeOf<PluginRefusedException>().With.Message.EqualTo("LocoNet has no slot free for loco 7"));
    }

    [Test]
    public async Task Functions_go_in_the_slot_up_to_f8_and_as_dcc_packets_above() {
        await ConnectAsync();
        var loco = new DCCAddress(1234);
        await _connection.SetFunctionAsync(loco, 0, true);
        _link.ClearWritten();
        await _connection.SetFunctionAsync(loco, 2, true);
        await _connection.SetFunctionAsync(loco, 6, true);
        await _connection.SetFunctionAsync(loco, 10, true);
        await _connection.SetFunctionAsync(loco, 21, true);
        Assert.That(Sent(), Is.EqualTo(new[] {
            Hex(LocoNet.DirF(5, 0x12)), Hex(LocoNet.Sound(5, 0x02)),
            Hex(LocoNet.Packet([0xC4, 0xD2, 0xA2])), Hex(LocoNet.Packet([0xC4, 0xD2, 0xDF, 0x01]))
        }));
    }

    [Test]
    public void A_dcc_packet_keeps_each_bytes_top_bit_in_dhi() =>
        Assert.That(Hex(LocoNet.Packet([0xC4, 0xD2, 0xA2])), Does.StartWith("ED 0B 7F 33 27 44 52 22 00 00"));

    [Test]
    public void A_signal_packet_is_the_extended_accessory_one() =>
        Assert.That(LocoNet.AspectPacket(1, 0), Is.EqualTo(new byte[] { 0x81, 0x71, 0x00 }));

    [Test]
    public async Task A_turnout_is_its_output_on_then_off() {
        await ConnectAsync();
        await _connection.SetTurnoutAsync(12, DCCTurnoutState.Closed);
        await _connection.SetTurnoutAsync(12, DCCTurnoutState.Thrown);
        Assert.Multiple(() => {
            Assert.That(Sent(), Is.EqualTo(new[] {
                Hex(LocoNet.Switch(12, true, true)), Hex(LocoNet.Switch(12, true, false)),
                Hex(LocoNet.Switch(12, false, true)), Hex(LocoNet.Switch(12, false, false))
            }));
            Assert.That(Events<TurnoutChanged>().Select(t => t.State), Is.EqualTo(new[] { DCCTurnoutState.Closed, DCCTurnoutState.Thrown }));
        });
    }

    [Test]
    public async Task Input_reports_are_numbered_from_1_as_LocoNet_numbers_them() {
        await ConnectAsync();
        _link.Say(LocoNetMessage.Of(LocoNet.InputReport, 0x00, 0x10).Bytes);  // input 1, high
        _link.Say(LocoNetMessage.Of(LocoNet.InputReport, 0x00, 0x30).Bytes);  // input 2, high
        _link.Say(LocoNetMessage.Of(LocoNet.InputReport, 0x01, 0x20).Bytes);  // input 4, low
        await FakeLink.UntilAsync(() => _connection.Sensors.Count == 3, "three inputs");
        Assert.That(Events<SensorChanged>().Select(s => (s.Number, s.Active)), Is.EqualTo(new[] { (1, true), (2, true), (4, false) }));
    }

    [Test]
    public async Task Another_throttles_switch_request_is_heard() {
        await ConnectAsync();
        _link.Say(LocoNet.Switch(40, closed: false, on: true).Bytes);
        await FakeLink.UntilAsync(() => Events<TurnoutChanged>().Length == 1, "heard");
        var heard = Events<TurnoutChanged>()[0];
        Assert.That((heard.Address, heard.State, heard.Heard), Is.EqualTo((40, DCCTurnoutState.Thrown, true)));
    }

    [Test]
    public async Task Closing_stops_and_hands_back_its_slots() {
        await using var link = new FakeLink { Answer = Station };
        await using var connection = Make(link, lbServer: false, stop: true);
        await connection.ConnectAsync();
        await connection.SetSpeedAsync(new DCCAddress(1234), 10, DCCDirection.Forward);
        link.ClearWritten();
        await connection.DisconnectAsync();
        Assert.That(new LocoNetFramer().Push(link.Written).Select(Hex),
            Is.EqualTo(new[] { Hex(LocoNet.Speed(5, 0, emergency: true)), Hex(LocoNet.Status1(5, 0x13)) }));
    }

    [Test]
    public async Task Through_an_LbServer_messages_are_lines_of_hex() {
        await using var link = new FakeLink {
            Answer = (l, bytes) => {
                var line = Encoding.ASCII.GetString(bytes);
                if (line.StartsWith("SEND BB 00 00", StringComparison.Ordinal)) l.Say($"SENT OK\r\nRECEIVE {SlotRead(0, 0, 0, trk: 0)}\r\n");
            }
        };
        await using var connection = Make(link, lbServer: true);
        await connection.ConnectAsync();
        await connection.SetPowerAsync(true);
        Assert.Multiple(() => {
            Assert.That(connection.Power, Is.False);
            Assert.That(link.WrittenText, Is.EqualTo($"SEND {LocoNet.ReadSlot(0)}\r\nSEND 83 7C\r\n"));
        });
    }
}
