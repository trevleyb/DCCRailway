using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.NCE.Connections;

namespace DCCRailway.Service.Test.Nce;

/// <summary>What one line from the packet analyser says: a loco or accessory heard, once per change.</summary>
[TestFixture]
public class PacketHearingTests {
    private static PacketHearing Hearing() => new("pa");

    private static LocoHeard Loco(IReadOnlyList<RailwayEvent> heard) {
        Assert.That(heard, Has.Count.EqualTo(1), "one event");
        return (LocoHeard)heard[0];
    }

    private static AccessoryHeard Accessory(IReadOnlyList<RailwayEvent> heard) {
        Assert.That(heard, Has.Count.EqualTo(1), "one event");
        return (AccessoryHeard)heard[0];
    }

    [Test]
    public void A_128_step_speed_is_a_loco_heard() {
        var loco = Loco(Hearing().Hear("03 3F 90 AC"));

        Assert.That((loco.Connection, loco.Address.Address, loco.Address.AddressType, loco.Speed, loco.Direction, loco.Functions.Count),
            Is.EqualTo(("pa", 3, DCCAddressType.Short, (int?)15, (DCCDirection?)DCCDirection.Forward, 0)));
    }

    [Test]
    public void A_long_address_is_heard() {
        var loco = Loco(Hearing().Hear("C1 2C 3F 90 42"));

        Assert.That((loco.Address.Address, loco.Address.AddressType, loco.Speed, loco.Direction),
            Is.EqualTo((300, DCCAddressType.Long, (int?)15, (DCCDirection?)DCCDirection.Reverse)));
    }

    [Test]
    public void A_28_step_speed_is_scaled() {
        var loco = Loco(Hearing().Hear("03 64 67"));

        Assert.That((loco.Speed, loco.Direction), Is.EqualTo(((int?)23, (DCCDirection?)DCCDirection.Forward)));
    }

    [Test]
    public void An_estop_is_speed_0_in_the_last_direction() {
        var hearing = Hearing();
        hearing.Hear("03 3F 10 2C");

        var loco = Loco(hearing.Hear("03 3F 01 3D"));

        Assert.That((loco.Speed, loco.Direction), Is.EqualTo(((int?)0, (DCCDirection?)DCCDirection.Reverse)));
    }

    [Test]
    public void F0_on_is_read_from_the_packet() {
        var loco = Loco(Hearing().Hear("03 90 93"));

        Assert.That(loco.Functions, Is.EquivalentTo(new Dictionary<int, bool> { [0] = true, [1] = false, [2] = false, [3] = false, [4] = false }));
        Assert.That((loco.Speed, loco.Direction), Is.EqualTo(((int?)null, (DCCDirection?)null)));
    }

    [Test]
    public void F5_to_F8() {
        var loco = Loco(Hearing().Hear("03 B1 B2"));

        Assert.That(loco.Functions, Is.EquivalentTo(new Dictionary<int, bool> { [5] = true, [6] = false, [7] = false, [8] = false }));
    }

    [Test]
    public void F13_to_F20() {
        var loco = Loco(Hearing().Hear("03 DE 05 D8"));

        Assert.That(loco.Functions.Where(f => f.Value).Select(f => f.Key), Is.EquivalentTo(new[] { 13, 15 }));
        Assert.That(loco.Functions.Keys, Is.EquivalentTo(Enumerable.Range(13, 8)));
    }

    [Test]
    public void An_accessory_output_comes_from_the_pair_bits() {
        var hearing = Hearing();

        var outputs = new[] { "81 F8 79", "81 FA 7B", "81 FC 7D", "81 FE 7F" }.Select(l => Accessory(hearing.Hear(l))).ToList();

        Assert.That(outputs.Select(o => o.Address), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(outputs.Select(o => o.State), Is.All.EqualTo(DCCTurnoutState.Thrown));
    }

    [Test]
    public void The_activate_bit_must_be_set() {
        Assert.That(Hearing().Hear("81 F0 71"), Is.Empty);
    }

    [Test]
    public void Board_two_and_closed() {
        var output = Accessory(Hearing().Hear("82 F9 7B"));

        Assert.That((output.Connection, output.Address, output.State), Is.EqualTo(("pa", 5, DCCTurnoutState.Closed)));
    }

    [Test]
    public void A_repeat_is_heard_once() {
        var hearing = Hearing();

        var heard = Enumerable.Range(0, 1000).SelectMany(_ => hearing.Hear("03 3F 90 AC")).ToList();

        Assert.That(heard, Has.Count.EqualTo(1));
    }

    [Test]
    public void A_change_after_a_repeat_is_heard() {
        var hearing = Hearing();

        var heard = new[] { "03 3F 90 AC", "03 3F 90 AC", "03 3F 95 A9" }.SelectMany(hearing.Hear).ToList();

        Assert.That(heard.Cast<LocoHeard>().Select(l => l.Speed), Is.EqualTo(new int?[] { 15, 20 }));
    }

    [Test] // the library alone calls the second a duplicate: both read "A0001R"
    public void Outputs_of_one_board_are_not_duplicates() {
        var hearing = Hearing();

        var heard = new[] { "81 F8 79", "81 FA 7B" }.SelectMany(hearing.Hear).ToList();

        Assert.That(heard.Cast<AccessoryHeard>().Select(a => a.Address), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void Garbage_and_idle_say_nothing() {
        var hearing = Hearing();

        Assert.That(new[] { "garbage", "", "FF 00 FF", "03 3F 90" }.SelectMany(hearing.Hear), Is.Empty);
    }

    [Test] // final review: a wrong port sending no line ends grew the buffer for ever
    public void Text_with_no_line_end_is_not_kept_without_limit() {
        var hearing = Hearing();
        for (var i = 0; i < 100; i++) hearing.Take(new string('x', 1000));

        Assert.That(hearing.Waiting, Is.LessThanOrEqualTo(PacketHearing.MaxLine));
        Assert.That(Loco(hearing.Take("\r\n03 3F 90 AC\r\n")).Speed, Is.EqualTo(15), "a good line after it is heard");
    }

    [Test]
    public void A_line_split_across_reads_is_joined() {
        var hearing = Hearing();

        var first = hearing.Take("03 3F 9");
        var second = hearing.Take("0 AC\r\n");

        Assert.That(first, Is.Empty);
        Assert.That(Loco(second).Speed, Is.EqualTo(15));
    }

    [Test]
    public void Reset_forgets() {
        var hearing = Hearing();
        hearing.Hear("03 3F 90 AC");

        hearing.Reset();

        Assert.That(hearing.Hear("03 3F 90 AC"), Has.Count.EqualTo(1));
    }
}
