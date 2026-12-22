using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>Finding the cabs and AIUs on an NCE cab bus from the command station's cab pages (read only).</summary>
[TestFixture]
public class NceCabBusTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A command station's memory: each cab's page at 0x8800 + cab × 0x100 as serial reads it (flags at 101), and the USB
    /// board's own view of a cab (flags at 70, loco at 32: JMRI's <c>UsbCmdStationMemory</c>), reached by its pointer.
    /// </summary>
    private sealed class CommandStation {
        public readonly Dictionary<int, byte> Memory = new();
        public readonly Dictionary<int, byte> UsbMemory = new(); // cab × 0x100 + offset
        public byte[] Version = [7, 3, 3];
        public readonly Dictionary<int, byte[]> Aiu = new();
        public Func<byte[], byte[]?>? Override;
        private int _pointer;

        public static int Page(int cab) => 0x8800 + cab * 0x100;

        public void Cab(int cab, byte flags1, params byte[] loco) {
            Memory[Page(cab) + 101] = flags1;
            UsbMemory[cab * 0x100 + 70] = flags1;
            for (var i = 0; i < loco.Length; i++) Memory[Page(cab) + 32 + i] = UsbMemory[cab * 0x100 + 32 + i] = loco[i];
        }

        private byte At(int address) => Memory.GetValueOrDefault(address);

        public byte[]? Reply(byte[] sent) {
            if (Override?.Invoke(sent) is { } overridden) return overridden;
            switch (sent[0]) {
                case 0xAA: return Version;
                case 0xB3: _pointer = sent[1] * 0x100 + sent[2]; return [(byte)'!'];
                case 0xB5: {
                    var data = Enumerable.Range(0, sent[1]).Select(i => UsbMemory.GetValueOrDefault(_pointer + i)).ToArray();
                    _pointer += sent[1];
                    return data;
                }
                case 0x9D: return [At(sent[1] * 256 + sent[2])];
                case 0x8F: return Enumerable.Range(0, 16).Select(i => At(sent[1] * 256 + sent[2] + i)).ToArray();
                case 0x9B: return Aiu.GetValueOrDefault(sent[1], [0xFF, 0xFF]);
                default: return [(byte)'!'];
            }
        }
    }

    private static async Task<(FakeAdapter Fake, NceConnection Conn)> Connected(CommandStation cs, string adapter = NceSettings.UsbSerial) {
        var fake = new FakeAdapter { Reply = cs.Reply };
        var config = new ConnectionConfig { Name = "cab", Plugin = "NCEPowerCab", Adapter = new AdapterConfig { Type = adapter, Port = "/dev/null" } };
        var conn = new NceConnection(config, Logger.None, () => new NcePowerCab(Logger.None), () => fake, new CountingTimeProvider());
        await conn.ConnectAsync();
        lock (fake.Sent) fake.Sent.Clear();
        return (fake, conn);
    }

    [Test]
    public async Task Usb_on_a_powercab_165_lists_its_cabs_and_aius() {
        var cs = new CommandStation();
        cs.Cab(2, 0x02, 40, 0xC4, 0xD2, 0x04, 0, 0);
        cs.Cab(3, 0x82);
        cs.Cab(8, 0x83);
        cs.Aiu[8] = [0xFF, 0xFA];
        var (_, conn) = await Connected(cs);
        await using var _ = conn;

        var reply = await conn.ReadCabBusAsync().WaitAsync(Wait);

        Assert.That(reply.Link, Is.EqualTo("USB interface 7.3.3"));
        Assert.That(reply.Devices, Has.Count.EqualTo(3));
        var cab = reply.Devices[0];
        Assert.That((cab.Address, cab.Kind, cab.ThisComputer, cab.Loco, cab.AiuInputsOn),
            Is.EqualTo((2, NceDeviceKinds.CabWithDisplay, false, new NceCabLoco(1234, true, 40, true), (IReadOnlyList<int>?)null)));
        Assert.That((reply.Devices[1].Address, reply.Devices[1].Kind, reply.Devices[1].ThisComputer), Is.EqualTo((3, NceDeviceKinds.Computer, true)));
        Assert.That((reply.Devices[2].Address, reply.Devices[2].Kind, reply.Devices[2].AiuInputsOn), Is.EqualTo((8, NceDeviceKinds.Aiu, new[] { 1, 3 })));
    }

    [Test] // Trevor, 2026-12-23: "Find devices on the cab bus" found nothing on his PowerCab; JMRI's Show Cabs finds them
    public async Task Usb_reads_cabs_2_to_10_with_their_flags_at_70_as_jmri_does() {
        var cs = new CommandStation();
        var (fake, conn) = await Connected(cs);
        await using var _ = conn;

        await conn.ReadCabBusAsync().WaitAsync(Wait);

        var pointers = fake.SentSnapshot.Where(s => s[0] == 0xB3).ToList();
        Assert.That(pointers.Select(p => (p[1], p[2])), Is.EqualTo(Enumerable.Range(2, 9).Select(c => ((byte)c, (byte)70))));
    }

    [Test]
    public async Task Serial_reads_the_command_station_memory() {
        var cs = new CommandStation { Version = [6, 2, 1] };
        cs.Cab(2, 0x03, 10, 0x00, 0x07, 0x04, 0, 0); // a cab without a display
        var (fake, conn) = await Connected(cs, NceSettings.Serial);
        await using var _ = conn;

        var reply = await conn.ReadCabBusAsync().WaitAsync(Wait);

        Assert.That(reply.Link, Is.EqualTo("serial, version 6.2.1"));
        Assert.That(reply.Devices.Single().Loco, Is.EqualTo(new NceCabLoco(7, false, 10, true)));
        var sent = fake.SentSnapshot;
        Assert.That(sent, Has.Some.EqualTo(new byte[] { 0x9D, 0x8A, 0x65 }), "cab 2's flags at 0x8A65");
        Assert.That(sent, Has.Some.EqualTo(new byte[] { 0x8F, 0x8A, 0x20 }), "cab 2's loco from 0x8A20");
        Assert.That(sent.Where(s => s[0] is 0xB3 or 0xB5), Is.Empty);
    }

    [TestCase((byte)0)]
    [TestCase((byte)4)] // Trevor's PowerCab 1.65 reports USB board 7.3.4, 2026-12-22
    [TestCase((byte)5)]
    public async Task A_board_version_alone_does_not_stop_the_scan(byte third) {
        var cs = new CommandStation { Version = [7, 3, third] };
        var (fake, conn) = await Connected(cs);
        await using var _ = conn;

        var reply = await conn.ReadCabBusAsync().WaitAsync(Wait);

        Assert.That(reply.Link, Is.EqualTo(third == 4 ? "USB interface 7.3.4: a Power Cab 1.65 or later" : $"USB interface 7.3.{third}"));
        Assert.That(fake.SentSnapshot.Select(s => s[0]), Does.Contain((byte)0xB3));
    }

    [Test]
    public async Task A_refused_memory_read_is_said() {
        var cs = new CommandStation { Override = sent => sent[0] == 0xB3 ? [(byte)'0'] : null };
        var (_, conn) = await Connected(cs);
        await using var _ = conn;

        var ex = Assert.ThrowsAsync<PluginRefusedException>(() => conn.ReadCabBusAsync().WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("the USB interface 7.3.3 refused to read the cab bus: an NCE USB interface does that when its jumpers " +
                                            "are set for 1.28 firmware, or when the command station does not allow it"));
    }

    [Test]
    public async Task A_short_address_in_reverse_decodes() {
        var cs = new CommandStation();
        cs.Cab(5, 0x02, 0, 0x00, 3, 0x00, 0, 0);
        var (_, conn) = await Connected(cs);
        await using var _ = conn;

        var reply = await conn.ReadCabBusAsync().WaitAsync(Wait);

        Assert.That(reply.Devices.Single().Loco, Is.EqualTo(new NceCabLoco(3, false, 0, false)));
    }

    [Test]
    public async Task Addresses_never_heard_are_left_out() {
        var cs = new CommandStation();
        cs.Cab(6, 0x01); // a type but never answered (bit 1 clear)
        var (_, conn) = await Connected(cs);
        await using var _ = conn;

        Assert.That((await conn.ReadCabBusAsync().WaitAsync(Wait)).Devices, Is.Empty);
    }

    [Test]
    public async Task A_cut_short_answer_fails_the_scan_plainly() {
        var cs = new CommandStation();
        cs.Cab(2, 0x02, 40, 0xC4, 0xD2, 0x04, 0, 0);
        var pointedAtLoco = false;
        cs.Override = sent => {
            if (sent[0] == 0xB3) pointedAtLoco = sent[2] == 32;
            return sent[0] == 0xB5 && sent[1] == 4 && pointedAtLoco ? [40, 0xC4] : null;
        };
        var (fake, conn) = await Connected(cs);
        await using var _ = conn;

        var ex = Assert.ThrowsAsync<PluginRefusedException>(() => conn.ReadCabBusAsync().WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("the command station's answer for cab 2 was cut short: try again"));
        await conn.GetService<IThrottleService>().SetSpeedAsync(new DCCAddress(3, DCCAddressType.Short), 10, DCCDirection.Forward).WaitAsync(Wait);
        Assert.That(fake.SentSnapshot.Last()[0], Is.EqualTo(0xA2), "the connection still works");
    }

    [Test]
    public async Task A_scan_lets_other_commands_through() {
        var cs = new CommandStation();
        var (fake, conn) = await Connected(cs);
        await using var _ = conn;
        fake.SendDelay = TimeSpan.FromMilliseconds(5);

        var scan = conn.ReadCabBusAsync();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (fake.SentSnapshot.Count(s => s[0] == 0xB3) < 3) {
            if (scan.IsCompleted || sw.Elapsed > Wait) Assert.Fail($"the scan did not get going: {scan.Exception?.InnerException?.Message}");
            await Task.Delay(5);
        }
        await conn.GetService<IThrottleService>().SetSpeedAsync(new DCCAddress(3, DCCAddressType.Short), 10, DCCDirection.Forward).WaitAsync(Wait);
        await scan.WaitAsync(Wait);

        var sent = fake.SentSnapshot.Select(s => s[0]).ToList();
        Assert.That(sent.IndexOf(0xA2), Is.LessThan(sent.LastIndexOf(0xB3)), "the speed went out before the scan's last read");
    }

    [Test]
    public async Task A_read_with_no_answer_is_said_and_leaves_the_connection_running() {
        var cs = new CommandStation();
        var (fake, conn) = await Connected(cs);
        await using var _ = conn;
        fake.ThrowOnRecvWhen = sent => sent[0] == 0xB5;
        fake.ThrowOnRecvFactory = () => new TimeoutException("no answer within 2000 ms");

        var ex = Assert.ThrowsAsync<PluginRefusedException>(() => conn.ReadCabBusAsync().WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("the command station did not answer for cab 2 (no answer within 2000 ms): try again"));
        Assert.That(conn.State, Is.EqualTo(DCCRailway.Controller.Connections.ConnectionState.Connected), "a scan's read does not fault the connection");
    }

    [Test] // Trevor, 2026-12-22: "it doesn't show the version correctly" (his Power Cab is 1.65; its USB interface reports 7.3.4)
    public async Task A_power_cab_165_is_named_by_its_version() {
        var (_, conn) = await Connected(new CommandStation { Version = [7, 3, 4] });
        await using var _c = conn;

        var answer = await conn.CheckAsync().WaitAsync(Wait);

        Assert.That(answer, Is.EqualTo("the command station answered (USB interface 7.3.4: a Power Cab 1.65 or later)"));
    }

    [Test] // the scan marked "this computer" only for USB 7.3.3; on Trevor's 7.3.4 none was
    public async Task The_one_computer_on_a_usb_scan_is_this_one() {
        var cs = new CommandStation { Version = [7, 3, 4] };
        cs.Cab(2, 0x02, 40, 0xC4, 0xD2, 0x04, 0, 0);
        cs.Cab(5, 0x82);
        var (_, conn) = await Connected(cs);
        await using var _c = conn;

        var reply = await conn.ReadCabBusAsync().WaitAsync(Wait);

        Assert.That(reply.Devices.Select(d => (d.Address, d.ThisComputer)), Is.EqualTo(new[] { (2, false), (5, true) }));
    }

    [Test]
    public async Task Two_computers_on_a_usb_scan_are_not_told_apart() {
        var cs = new CommandStation { Version = [7, 3, 4] };
        cs.Cab(3, 0x82);
        cs.Cab(5, 0x82);
        var (_, conn) = await Connected(cs);
        await using var _c = conn;

        var reply = await conn.ReadCabBusAsync().WaitAsync(Wait);

        Assert.That(reply.Devices.Select(d => d.ThisComputer), Is.All.False);
    }

    [Test] // Trevor, 2026-12-22: "Test these settings" said working while the PowerCab answered nothing
    public async Task The_check_asks_the_command_station_for_its_version() {
        var (fake, conn) = await Connected(new CommandStation());
        await using var _ = conn;

        var answer = await conn.CheckAsync().WaitAsync(Wait);

        Assert.That(answer, Is.EqualTo("the command station answered (USB interface 7.3.3)"));
        Assert.That(fake.SentSnapshot.Select(s => s[0]), Is.EqualTo(new byte[] { 0xAA }));
    }

    [Test]
    public async Task A_check_with_no_answer_says_so_and_does_not_fault() {
        var (fake, conn) = await Connected(new CommandStation());
        await using var _ = conn;
        fake.ThrowOnRecvFactory = () => new TimeoutException("No reply from the command station within 2000 ms");

        var ex = Assert.ThrowsAsync<PluginRefusedException>(() => conn.CheckAsync().WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("the command station did not answer (No reply from the command station within 2000 ms)"));
        Assert.That(conn.State, Is.EqualTo(DCCRailway.Controller.Connections.ConnectionState.Connected));
    }

    [Test]
    public async Task A_cut_short_version_is_said() {
        var cs = new CommandStation { Version = [7, 3] };
        var (_, conn) = await Connected(cs);
        await using var _ = conn;

        var ex = Assert.ThrowsAsync<PluginRefusedException>(() => conn.ReadCabBusAsync().WaitAsync(Wait));

        Assert.That(ex!.Message, Does.StartWith("the command station did not answer the version request"));
    }

    [Test]
    public async Task A_second_scan_of_the_same_connection_is_refused_while_one_runs() {
        var cs = new CommandStation();
        var (fake, conn) = await Connected(cs);
        await using var _ = conn;
        fake.SendDelay = TimeSpan.FromMilliseconds(5);

        var first = conn.ReadCabBusAsync();
        var ex = Assert.ThrowsAsync<PluginRefusedException>(() => conn.ReadCabBusAsync().WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("a cab bus scan is already running"));
        Assert.That((await first.WaitAsync(Wait)).Devices, Is.Empty, "the first scan finishes as it would alone");
    }
}
