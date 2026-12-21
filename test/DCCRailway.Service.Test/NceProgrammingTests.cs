using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>CV reading and writing on the NCE programming track and on the main, at the byte level.</summary>
[TestFixture]
public class NceProgrammingTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private const string NoAnswer = "the decoder did not answer: is a loco on the programming track?";

    private static ConnectionConfig Config() => new() {
        Name = "cab", Plugin = "NCEPowerCab",
        Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/null", TimeoutMs = 2000 }
    };

    private static NceConnection NewConnection(FakeAdapter fake) =>
        new(Config(), Logger.None, () => new NcePowerCab(Logger.None), () => fake, new CountingTimeProvider());

    /// <summary>A decoder that answers CV 1 with 3 and every other CV with 6.</summary>
    private static byte[]? Decoder(byte[] sent) => sent[0] == 0xA9 ? [sent[2] == 1 ? (byte)3 : (byte)6, (byte)'!'] : [(byte)'!'];

    private static async Task<(FakeAdapter Fake, NceConnection Conn)> Connected(bool powerOn) {
        var fake = new FakeAdapter { Reply = Decoder };
        var conn = NewConnection(fake);
        await conn.ConnectAsync();
        if (powerOn) await conn.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait);
        lock (fake.Sent) fake.Sent.Clear();
        return (fake, conn);
    }

    private static List<RailwayEvent> Record(NceConnection conn) {
        var events = new List<RailwayEvent>();
        conn.EventRaised += (_, e) => {
            lock (events) events.Add(e);
        };
        return events;
    }

    private static IProgrammingService Programming(NceConnection conn) => conn.GetService<IProgrammingService>();

    [Test]
    public async Task A_read_session_enters_reads_each_cv_and_leaves() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;

        var results = await Programming(conn).ReadCvsAsync([1, 29], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, 3, null), new CvResult(29, 6, null) }));
        Assert.That(fake.SentSnapshot, Is.EqualTo(new[] {
            new byte[] { 0x9E }, [0xA9, 0x00, 0x01], [0xA9, 0x00, 0x1D], [0x9F]
        }));
    }

    [Test]
    public async Task A_read_with_no_decoder_answering_gives_the_cvs_error_not_an_exception() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        fake.Reply = sent => sent[0] == 0xA9 ? [(byte)'3'] : [(byte)'!'];
        var events = Record(conn);

        var results = await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, null, NoAnswer) }));
        lock (events) Assert.That(events.OfType<CommandFailed>(), Is.Empty);
    }

    [Test]
    public async Task A_write_sends_the_value_and_reads_the_single_bang_as_success() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;

        var results = await Programming(conn).WriteCvsAsync([new CvValue(3, 5)], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(3, 5, null) }));
        Assert.That(fake.SentSnapshot, Has.Some.EqualTo(new byte[] { 0xA8, 0x00, 0x03, 0x05 }));
    }

    [Test]
    public async Task A_write_the_decoder_does_not_acknowledge_gives_the_cvs_error() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        fake.Reply = sent => sent[0] == 0xA8 ? [(byte)'0'] : [(byte)'!'];

        var results = await Programming(conn).WriteCvsAsync([new CvValue(3, 5)], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(3, null, "the decoder did not acknowledge the write") }));
    }

    [Test]
    public async Task With_the_power_off_the_session_does_not_turn_it_on() {
        var (fake, conn) = await Connected(powerOn: false);
        await using var _ = conn;

        await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(fake.SentSnapshot, Is.EqualTo(new[] { new byte[] { 0x9E }, [0xA9, 0x00, 0x01] }));
    }

    [Test]
    public async Task Entering_and_leaving_raise_the_power_events() {
        var (_, conn) = await Connected(powerOn: true);
        await using var __ = conn;
        var events = Record(conn);

        await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        lock (events) Assert.That(events.OfType<PowerChanged>().Select(p => p.On), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public async Task Each_cv_is_reported_as_it_comes() {
        var (_, conn) = await Connected(powerOn: true);
        await using var __ = conn;
        var heard = new List<CvResult>();
        var progress = new Collect(heard);

        await Programming(conn).ReadCvsAsync([1, 29], progress).WaitAsync(Wait);

        lock (heard) Assert.That(heard.Select(r => r.Cv), Is.EqualTo(new[] { 1, 29 }));
    }

    [Test]
    public async Task A_session_that_fails_halfway_still_puts_the_power_back() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        fake.Reply = sent => sent[0] == 0xA9 && sent[2] == 29 ? [0x00] : Decoder(sent);

        var results = await Programming(conn).ReadCvsAsync([1, 29, 30], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, 3, null), new CvResult(29, null, NoAnswer), new CvResult(30, 6, null) }));
        Assert.That(fake.SentSnapshot[^1], Is.EqualTo(new byte[] { 0x9F }));
    }

    [Test]
    public async Task An_adapter_failure_ends_the_session_and_gives_the_rest_its_error() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        fake.ThrowOnRecvFactory = () => new IOException("Fake adapter: port unplugged.");
        fake.ThrowOnRecvWhen = sent => sent[0] == 0xA9 && sent[2] == 29;

        var results = await Programming(conn).ReadCvsAsync([1, 29, 30], null).WaitAsync(Wait);

        Assert.That(results[0], Is.EqualTo(new CvResult(1, 3, null)));
        Assert.That(results.Skip(1).Select(r => (r.Cv, r.Value)), Is.EqualTo(new[] { (29, (byte?)null), (30, (byte?)null) }));
        Assert.That(results.Skip(1).Select(r => r.Error), Has.All.Not.Null);
        Assert.That(fake.SentSnapshot, Has.None.EqualTo(new byte[] { 0xA9, 0x00, 0x1E }));
    }

    [Test]
    public async Task A_write_on_the_main_is_an_ops_write() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        var loco = new DCCAddress(1234, DCCAddressType.Long);

        var results = await Programming(conn).WriteCvsOnMainAsync(loco, [new CvValue(3, 10)], null).WaitAsync(Wait);

        Assert.That(loco.AddressBytes, Is.EqualTo(new byte[] { 0xC4, 0xD2 }));
        Assert.That(results, Is.EqualTo(new[] { new CvResult(3, 10, null) }));
        Assert.That(fake.SentSnapshot, Is.EqualTo(new[] { new byte[] { 0xAE, 0xC4, 0xD2, 0x00, 0x03, 0x0A } }));
    }

    /// <summary>Synchronous progress (Progress&lt;T&gt; posts to the thread pool, so its order is not guaranteed).</summary>
    private sealed class Collect(List<CvResult> into) : IProgress<CvResult> {
        public void Report(CvResult value) {
            lock (into) into.Add(value);
        }
    }
}
