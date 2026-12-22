using DCCRailway.Controller.Actions;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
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

    private static NceConnection NewConnection(FakeAdapter fake, CountingTimeProvider? time = null) =>
        new(Config(), Logger.None, () => new NcePowerCab(Logger.None), () => fake, time ?? new CountingTimeProvider());

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    /// <summary>A decoder that answers CV 1 with 3 and every other CV with 6.</summary>
    private static byte[]? Decoder(byte[] sent) => sent[0] == 0xA9 ? [sent[2] == 1 ? (byte)3 : (byte)6, (byte)'!'] : [(byte)'!'];

    /// <param name="powerOn">The power the app last set; null: never set (as after a restart).</param>
    private static async Task<(FakeAdapter Fake, NceConnection Conn)> Connected(bool? powerOn, CountingTimeProvider? time = null) {
        var fake = new FakeAdapter { Reply = Decoder };
        var conn = NewConnection(fake, time);
        await conn.ConnectAsync();
        if (powerOn is { } on) await conn.GetService<IPowerService>().SetPowerAsync(on).WaitAsync(Wait);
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

    // ---- deferred minors of the 8A review

    [TestCase((byte)'!')]
    [TestCase((byte)'0')]
    [TestCase((byte)'3')]
    public async Task A_value_that_looks_like_a_reply_code_is_read_as_the_value(byte value) {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        fake.Reply = sent => sent[0] == 0xA9 ? [value, (byte)'!'] : [(byte)'!'];

        var results = await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, value, null) }));
    }

    [Test] // deferred minor of the 8A review: a read slower than the connection's answer time faulted the connection
    public async Task A_programming_track_slower_than_the_answer_time_does_not_fault_the_connection() {
        var fake = new FakeAdapter { Reply = Decoder };
        await using var conn = new NceConnection(Config() with { Adapter = Config().Adapter! with { TimeoutMs = 100 } }, Logger.None,
            () => new NcePowerCab(Logger.None), () => fake, new CountingTimeProvider());
        await conn.ConnectAsync();
        await conn.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait);
        fake.SendDelay = TimeSpan.FromMilliseconds(800); // past 100 ms and the queue's 500 ms margin

        var results = await Programming(conn).ReadCvsAsync([1], null).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, 3, null) }));
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
    }

    /// <summary>Runs <paramref name="act"/> when the first CV's result comes, while the session is still running.</summary>
    private sealed class OnFirst(Action act) : IProgress<CvResult> {
        private int _seen;
        public void Report(CvResult value) {
            if (Interlocked.Increment(ref _seen) == 1) act();
        }
    }

    [Test] // the finishing pass's review: a Stop all during a long read waited for every CV still to read
    public async Task A_stop_during_a_session_ends_it_once_the_cv_being_read_answers() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        Task? stop = null;

        var results = await Programming(conn).ReadCvsAsync([1, 29, 8], new OnFirst(() =>
            stop = conn.GetService<IThrottleService>().EmergencyStopAsync(new DCCAddress(3, DCCAddressType.Short)))).WaitAsync(Wait);
        await stop!.WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] {
            new CvResult(1, 3, null), new CvResult(29, null, NceConnection.Stopped), new CvResult(8, null, NceConnection.Stopped)
        }));
        var sent = fake.SentSnapshot;
        Assert.That(sent.Count(s => s[0] == 0xA9), Is.EqualTo(1), "no CV is read after the stop");
        Assert.That(sent[^1], Is.EqualTo(new byte[] { 0x9F }), "a stop alone puts the main back, as the session found it");
        Assert.That(NceConnection.Stopped, Is.EqualTo("not sent: the trains were stopped or the power turned off while programming"));
    }

    [Test] // the finishing pass's review: leaving the programming track turned the main back on after a power off
    public async Task A_power_off_during_a_session_ends_it_and_the_main_stays_off() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        var events = Record(conn);
        Task? off = null;

        var results = await Programming(conn).ReadCvsAsync([1, 29], new OnFirst(() =>
            off = conn.GetService<IPowerService>().SetPowerAsync(false))).WaitAsync(Wait);
        await off!.WaitAsync(Wait);

        Assert.That(results[1], Is.EqualTo(new CvResult(29, null, NceConnection.Stopped)));
        Assert.That(fake.SentSnapshot, Has.None.EqualTo(new byte[] { 0x9F }), "the main is not turned back on");
        lock (events) Assert.That(events.OfType<PowerChanged>().Last().On, Is.False);
    }

    /// <summary>
    /// A serial port to the code under test (so the answer time is set on it), whose bytes go to a <see cref="FakeAdapter"/>:
    /// it re-implements <see cref="IAdapter"/>, which is all a command uses. Notes the port's timeout as each command is sent.
    /// </summary>
    private sealed class FakeSerialPort(FakeAdapter bytes) : DCCRailway.Controller.Adapters.SerialAdapter(Logger.None), IAdapter {
        public readonly List<(byte Op, int Timeout)> TimeoutAtSend = [];
        public override List<DCCRailway.Controller.Adapters.Helpers.SerialAdapterSettings> ValidPorts => [];
        public override DCCRailway.Controller.Adapters.Helpers.SerialAdapterSettings? ValidSetting => null;
        public override void ConfigureValidSettings() { }
        bool IAdapter.IsConnected => bytes.IsConnected;
        void IAdapter.Connect() => bytes.Connect();
        void IAdapter.Disconnect() => bytes.Disconnect();
        void IAdapter.Dispose() { }
        void IAdapter.SendData(string data, ICommand? command) => ((IAdapter)this).SendData(System.Text.Encoding.ASCII.GetBytes(data), command);
        void IAdapter.SendData(byte[] data, ICommand? command) {
            lock (TimeoutAtSend) TimeoutAtSend.Add((data[0], Timeout));
            bytes.SendData(data, command);
        }
        byte[]? IAdapter.RecvData(ICommand? command) => bytes.RecvData(command);
    }

    private static async Task<(FakeAdapter Bytes, FakeSerialPort Port, NceConnection Conn)> OnASerialPort() {
        var bytes = new FakeAdapter { Reply = Decoder };
        var port = new FakeSerialPort(bytes) { Timeout = 2000 };
        var conn = new NceConnection(Config(), Logger.None, () => new NcePowerCab(Logger.None), () => port, new CountingTimeProvider());
        await conn.ConnectAsync();
        await conn.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait);
        lock (port.TimeoutAtSend) port.TimeoutAtSend.Clear();
        return (bytes, port, conn);
    }

    [Test] // the finishing pass's review: no test drove the serial port's branch (FakeAdapter is no SerialAdapter)
    public async Task On_a_serial_port_the_programming_track_waits_its_answer_time_and_the_ports_own_is_put_back() {
        var (_, port, conn) = await OnASerialPort();
        await using var _ = conn;

        await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);
        await conn.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait);

        var answerTime = (int)NceConnection.ProgrammingAnswerTime.TotalMilliseconds;
        lock (port.TimeoutAtSend) Assert.That(port.TimeoutAtSend, Is.EqualTo(new[] {
            ((byte)0x9E, answerTime), ((byte)0xA9, answerTime), ((byte)0x9F, answerTime), (port.TimeoutAtSend[^1].Op, 2000)
        }), "enter, read and leave wait the answer time; the next command, the port's own");
        Assert.That(port.Timeout, Is.EqualTo(2000));
    }

    [Test]
    public async Task On_a_serial_port_a_read_that_fails_puts_the_ports_own_timeout_back() {
        var (bytes, port, conn) = await OnASerialPort();
        await using var _ = conn;
        bytes.ThrowOnRecvFactory = () => new TimeoutException("no answer");
        bytes.ThrowOnRecvWhen = sent => sent[0] == 0xA9;

        await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(port.Timeout, Is.EqualTo(2000));
    }

    [Test] // it said "is a loco on the programming track?", which misleads when the command station cannot do it at all
    public async Task A_read_the_command_station_refuses_says_so() {
        var (fake, conn) = await Connected(powerOn: true);
        await using var _ = conn;
        fake.Reply = sent => sent[0] == 0xA9 ? [(byte)'0'] : [(byte)'!'];

        var results = await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(results, Is.EqualTo(new[] { new CvResult(1, null, NceConnection.Refused) }));
        Assert.That(NceConnection.Refused, Is.EqualTo("the command station refused it: it is not in programming mode, or its firmware cannot read CVs"));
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
    public async Task With_the_power_not_known_the_session_puts_the_main_back() {
        var (fake, conn) = await Connected(powerOn: null);
        await using var _ = conn;

        await Programming(conn).ReadCvsAsync([1], null).WaitAsync(Wait);

        Assert.That(fake.SentSnapshot, Is.EqualTo(new[] { new byte[] { 0x9E }, [0xA9, 0x00, 0x01], [0x9F] }),
            "a PowerCab's main is on unless someone turned it off: the session must not leave the layout dead");
    }

    [Test]
    public async Task A_session_cut_off_by_a_fault_puts_the_main_back_when_the_connection_returns() {
        var time = new CountingTimeProvider();
        var (fake, conn) = await Connected(powerOn: true, time);
        await using var _ = conn;
        var power = Record(conn);
        fake.ThrowOnRecvFactory = () => new IOException("Fake adapter: no reply in time.");
        fake.ThrowOnRecvWhen = sent => sent[0] == 0xA9 && sent[2] == 29;

        await Programming(conn).ReadCvsAsync([1, 29], null).WaitAsync(Wait);
        fake.ThrowOnRecvFactory = null;
        await WaitUntil(() => conn.State == ConnectionState.Faulted || fake.Connects >= 2, "faulted");
        await WaitUntil(() => time.TimersCreated >= 1, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => conn.State == ConnectionState.Connected, "reconnected");

        Assert.That(fake.SentSnapshot[^1], Is.EqualTo(new byte[] { 0x9F }), "the main is put back as soon as the command station is there again");
        lock (power) Assert.That(power.OfType<PowerChanged>().Last().On, Is.True);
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
