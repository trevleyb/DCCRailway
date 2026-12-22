using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Exceptions;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE;
using DCCRailway.Controller.NCE.Connections;
using DCCRailway.Service.Test.Fakes;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DCCRailway.Service.Test;

[TestFixture]
public class NceConnectionTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private sealed class CapturingSink : ILogEventSink {
        private readonly List<LogEvent> _events = [];
        public void Emit(LogEvent logEvent) {
            lock (_events) _events.Add(logEvent);
        }
        public LogEvent[] Events {
            get { lock (_events) return _events.ToArray(); }
        }
    }

    private static ConnectionConfig Config(string name = "cab", IReadOnlyList<PollerConfig>? pollers = null,
                                           bool stopOnDisconnect = false, Dictionary<string, string>? options = null,
                                           int timeoutMs = 2000) =>
        new() {
            Name = name, Plugin = "NCEPowerCab",
            Adapter = new AdapterConfig { Type = "NCEUSBSerial", Port = "/dev/null", TimeoutMs = timeoutMs },
            Pollers = pollers ?? [], StopOnDisconnect = stopOnDisconnect,
            Options = options ?? new Dictionary<string, string>()
        };

    private static NceConnection NewConnection(FakeAdapter fake, ConnectionConfig? config = null, TimeProvider? time = null,
                                               ILogger? logger = null) {
        var log = logger ?? Logger.None;
        return new NceConnection(config ?? Config(), log, () => new NcePowerCab(log), () => fake, time ?? new CountingTimeProvider());
    }

    private static List<T> Record<T>(IConnection conn) where T : RailwayEvent {
        var events = new List<T>();
        conn.EventRaised += (_, e) => {
            if (e is T t) lock (events) events.Add(t);
        };
        return events;
    }

    private static T[] Snapshot<T>(List<T> events) {
        lock (events) return events.ToArray();
    }

    private static readonly DCCAddress Short3 = new(3, DCCAddressType.Short);
    private static readonly DCCAddress Short4 = new(4, DCCAddressType.Short);

    [Test]
    public async Task SetTurnout_SendsAccessoryThrownAndRaisesEvent() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        var events = Record<TurnoutChanged>(conn);

        await conn.GetService<ITurnoutService>().SetTurnoutAsync(12, DCCTurnoutState.Thrown).WaitAsync(Wait);

        var a = new DCCAddress(12, DCCAddressType.Accessory);
        Assert.Multiple(() => {
            Assert.That(fake.SentSnapshot.Single(), Is.EqualTo(new byte[] { 0xAD, a.HighAddress, a.LowAddress, 0x04, 0x00 }));
            var e = Snapshot(events).Single();
            Assert.That((e.Connection, e.Address, e.State), Is.EqualTo(("cab", 12, DCCTurnoutState.Thrown)));
        });
    }

    [Test]
    public async Task SetSpeed_RaisesCommandedLocoState() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        var events = Record<LocoStateChanged>(conn);

        await conn.GetService<IThrottleService>().SetSpeedAsync(Short3, 50, DCCDirection.Forward).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(fake.SentSnapshot.Single(), Is.EqualTo(new byte[] { 0xA2, Short3.HighAddress, Short3.LowAddress, 0x04, 50 }));
            var e = Snapshot(events).Single();
            Assert.That((e.Connection, e.Address.Address, e.Speed, e.Direction, e.Source),
                Is.EqualTo(("cab", 3, 50, DCCDirection.Forward, LocoStateSource.Commanded)));
            Assert.That(e.Functions, Has.Count.EqualTo(29));
        });
    }

    [Test]
    public async Task SetSpeed_OutOfRange_ThrowsBeforeSending() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        var throttle = conn.GetService<IThrottleService>();

        Assert.Multiple(() => {
            Assert.Throws<ArgumentOutOfRangeException>(() => throttle.SetSpeedAsync(Short3, 127, DCCDirection.Forward));
            Assert.Throws<ArgumentOutOfRangeException>(() => throttle.SetFunctionAsync(Short3, 29, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => conn.GetService<ISignalService>().SetAspectAsync(1, 16));
            Assert.That(fake.SentSnapshot, Is.Empty);
        });
    }

    [Test]
    public async Task ConcurrentCalls_NeverInterleaveBytes() {
        var fake = new FakeAdapter {
            SendDelay = TimeSpan.FromMilliseconds(1),
            Reply = sent => sent[0] == 0x9B ? [0x3F, 0xFF] : [(byte)'!']
        };
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 4, IntervalMs = 1 }]);
        await using var conn = NewConnection(fake, config, TimeProvider.System);
        await conn.ConnectAsync();
        var lights = conn.GetService<ILightService>();

        var calls = Enumerable.Range(1, 50).Select(i => Task.Run(() => lights.SetLightAsync(i, i % 2 == 0))).ToArray();
        await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(10));
        await WaitUntil(() => fake.SentSnapshot.Count(s => s[0] == 0x9B) >= 3, "AIU polls interleaved with commands");

        Assert.Multiple(() => {
            Assert.That(fake.Overlaps, Is.Zero, "a send started before the previous reply was read");
            Assert.That(fake.SentSnapshot.Count(s => s[0] == 0xAD), Is.EqualTo(50));
            Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
        });
    }

    [Test]
    public async Task UnpluggedAdapter_FaultsAndFailsFast() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        var failed = Record<CommandFailed>(conn);
        var lights = conn.GetService<ILightService>();
        fake.ThrowOnSend = true;

        Assert.ThrowsAsync<IOException>(() => lights.SetLightAsync(1, true).WaitAsync(Wait));
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));

        var sw = Stopwatch.StartNew();
        Assert.ThrowsAsync<ConnectionUnavailableException>(() => lights.SetLightAsync(2, true));
        Assert.Multiple(() => {
            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(500)));
            Assert.That(Snapshot(failed).Single().Command, Does.Contain("light 1"));
        });
    }

    [Test]
    public async Task AdapterException_FaultsConnection([Values] bool withInner) {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        var lights = conn.GetService<ILightService>();
        fake.ThrowOnSendFactory = () => withInner ? new AdapterException("x", "y", new IOException()) : new AdapterException("x", "y");

        Assert.ThrowsAsync<AdapterException>(() => lights.SetLightAsync(1, true).WaitAsync(Wait));

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
    }

    [Test]
    public async Task AiuPoll_AdapterIOException_FaultsConnection() {
        var fake = new FakeAdapter {
            Reply = sent => sent[0] == 0x9B ? [0x3F, 0xFF] : [(byte)'!'],
            ThrowOnRecvFactory = () => new IOException("read failed"),
            ThrowOnRecvWhen = sent => sent[0] == 0x9B
        };
        var time = new CountingTimeProvider();
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 4, IntervalMs = 250 }]);
        await using var conn = NewConnection(fake, config, time);
        await conn.ConnectAsync();

        await WaitUntil(() => time.TimersCreated >= 1, "poll armed");
        time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => conn.State == ConnectionState.Faulted, "poll read failure faults the connection");
    }

    [Test]
    public async Task AiuPoll_NoAnswer_LeavesTheConnectionConnected() {
        var fake = new FakeAdapter {
            Reply = _ => [(byte)'!'],
            ThrowOnRecvFactory = () => new TimeoutException("No reply from the command station within 2000 ms"),
            ThrowOnRecvWhen = sent => sent[0] == 0x9B
        };
        var time = new CountingTimeProvider();
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 4, IntervalMs = 250 }]);
        await using var conn = NewConnection(fake, config, time);
        var states = Record<ConnectionStateChanged>(conn);
        await conn.ConnectAsync();
        var before = Snapshot(states).Length;

        await WaitUntil(() => time.TimersCreated >= 1, "poll armed");
        time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => fake.SentSnapshot.Any(s => s[0] == 0x9B), "the AIU was read");
        await Task.Delay(200);

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected), "an AIU that does not answer is not the connection failing");
        Assert.That(Snapshot(states).Skip(before), Is.Empty);
    }

    [Test]
    public async Task CommandStationError_RaisesCommandFailed_StaysConnected() {
        var fake = new FakeAdapter { Reply = _ => [(byte)'0'] };
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        var failed = Record<CommandFailed>(conn);
        var turnouts = Record<TurnoutChanged>(conn);

        Assert.ThrowsAsync<NceCommandException>(() => conn.GetService<ITurnoutService>().SetTurnoutAsync(5, DCCTurnoutState.Closed).WaitAsync(Wait));

        Assert.Multiple(() => {
            Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(Snapshot(failed).Single().Connection, Is.EqualTo("cab"));
            Assert.That(Snapshot(turnouts), Is.Empty);
        });
    }

    [Test]
    public async Task Timeout_FaultsConnection() {
        var fake = new FakeAdapter {
            Reply = _ => {
                Thread.Sleep(800); // past the queue timeout: adapter timeout + 500 ms
                return [(byte)'!'];
            }
        };
        await using var conn = NewConnection(fake, Config(timeoutMs: 50));
        await conn.ConnectAsync();
        var failed = Record<CommandFailed>(conn);

        Assert.ThrowsAsync<TimeoutException>(() => conn.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait));

        Assert.Multiple(() => {
            Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
            Assert.That(Snapshot(failed), Has.Length.EqualTo(1));
        });
    }

    // ---- AIU poller -------------------------------------------------------------------------

    private static (AiuPoller Poller, List<RailwayEvent> Events) NewPoller(int cab, params byte[][] replies) {
        var queue = new Queue<byte[]>(replies);
        var events = new List<RailwayEvent>();
        var poller = new AiuPoller(cab, _ => Task.FromResult(queue.Dequeue()), events.Add, "cab", Logger.None);
        return (poller, events);
    }

    [Test]
    public async Task AiuPoller_FirstReadRaisesAllPins() {
        var (poller, events) = NewPoller(4, [0x3F, 0xEF]);

        await poller.PollAsync(CancellationToken.None);

        var e = events.Cast<SensorChanged>().ToArray();
        Assert.Multiple(() => {
            Assert.That(e.Select(x => x.Number), Is.EqualTo(Enumerable.Range(48, 14)), "pins 1-14 of cab 4, active and inactive");
            Assert.That(e.Where(x => x.Active).Select(x => x.Number), Is.EqualTo(new[] { 52 }));
            Assert.That(e.Select(x => x.Connection), Is.All.EqualTo("cab"));
        });
    }

    [Test]
    public async Task AiuPoller_RaisesOnlyChanges() {
        var (poller, events) = NewPoller(4, [0x3F, 0xEF], [0x3F, 0xEF], [0x3F, 0xFF]);

        for (var i = 0; i < 3; i++) await poller.PollAsync(CancellationToken.None);

        Assert.That(events.Cast<SensorChanged>().Skip(AiuPoller.Pins).Select(e => (e.Number, e.Active)),
            Is.EqualTo(new[] { (52, false) }), "after the first read's 14, only the change");
    }

    [Test] // Trevor's PowerCab, 2026-12-22: every input of "cab 6" read on; likely no AIU at that cab number
    public async Task AiuPoller_AllInputsOnAtFirstIsWarnedAbout() {
        var sink = new ListSink();
        var logger = new Serilog.LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var poller = new AiuPoller(6, _ => Task.FromResult(new byte[] { 0x00, 0x00 }), _ => { }, "cab", logger);

        await poller.PollAsync(CancellationToken.None);
        await poller.PollAsync(CancellationToken.None);

        Assert.That(sink.Warnings, Is.EqualTo(new[] {
            "AIU cab 6 on \"cab\": all 14 inputs read on; if nothing is wired to them, there may be no AIU at cab 6 (Find devices on the cab bus lists the cab numbers that answer)"
        }));
    }

    private sealed class ListSink : Serilog.Core.ILogEventSink {
        private readonly List<string> _warnings = [];
        public string[] Warnings { get { lock (_warnings) return _warnings.ToArray(); } }
        public void Emit(Serilog.Events.LogEvent e) {
            if (e.Level == Serilog.Events.LogEventLevel.Warning) lock (_warnings) _warnings.Add(e.RenderMessage());
        }
    }

    [Test]
    public async Task AiuPoller_AfterABadReply_PollsEveryFiveSeconds() {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var reads = 0;
        var answer = false;
        var poller = new AiuPoller(4, _ => {
            reads++;
            return answer ? Task.FromResult(new byte[] { 0x3F, 0xFF }) : Task.FromException<byte[]>(new TimeoutException("no reply"));
        }, _ => { }, "cab", Logger.None, time);

        await poller.PollAsync(CancellationToken.None);
        await poller.PollAsync(CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(4.9));
        await poller.PollAsync(CancellationToken.None);
        Assert.That(reads, Is.EqualTo(1), "quiet for 5 s after no answer");

        time.Advance(TimeSpan.FromSeconds(0.1));
        answer = true;
        await poller.PollAsync(CancellationToken.None);
        await poller.PollAsync(CancellationToken.None);
        Assert.That(reads, Is.EqualTo(3), "after 5 s it reads again, and after a good reply every poll reads");
        Assert.That(AiuPoller.QuietAfterBadReply, Is.EqualTo(TimeSpan.FromSeconds(5)));
    }

    [Test]
    public async Task AiuPoller_BadReply_NoEventsNoFault() {
        var fake = new FakeAdapter { Reply = sent => sent[0] == 0x9B ? [0x3F] : [(byte)'!'] };
        var sink = new CapturingSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var time = new CountingTimeProvider();
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 4, IntervalMs = 250 }]);
        await using var conn = NewConnection(fake, config, time, logger);
        var sensors = Record<SensorChanged>(conn);
        var failed = Record<CommandFailed>(conn);
        await conn.ConnectAsync();

        for (var poll = 1; poll <= 3; poll++) {
            var n = poll;
            await WaitUntil(() => time.TimersCreated >= n, $"poll {n} armed");
            // After a bad reply the next read waits AiuPoller.QuietAfterBadReply (polls before it read nothing).
            time.Advance(poll == 1 ? TimeSpan.FromMilliseconds(250) : AiuPoller.QuietAfterBadReply);
            await WaitUntil(() => fake.SentSnapshot.Length >= n, $"poll {n} sent");
        }
        await WaitUntil(() => time.TimersCreated >= 4, "third poll finished");

        Assert.Multiple(() => {
            Assert.That(fake.SentSnapshot, Has.All.EqualTo(new byte[] { 0x9B, 4 }));
            Assert.That(Snapshot(sensors), Is.Empty);
            Assert.That(Snapshot(failed), Is.Empty);
            Assert.That(sink.Events.Count(e => e.Level == LogEventLevel.Warning), Is.EqualTo(1));
            Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
        });
    }

    [Test]
    public async Task AiuPoll_ThroughConnection_UpdatesSensorService() {
        var fake = new FakeAdapter { Reply = sent => sent[0] == 0x9B ? [0x37, 0xEF] : [(byte)'!'] };
        var time = new CountingTimeProvider();
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 4, IntervalMs = 250 }]);
        await using var conn = NewConnection(fake, config, time);
        var sensors = Record<SensorChanged>(conn);
        await conn.ConnectAsync();

        await WaitUntil(() => time.TimersCreated >= 1, "poll armed");
        time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => Snapshot(sensors).Length == 14, "every pin reported");

        var service = conn.GetService<ISensorService>();
        Assert.Multiple(() => {
            Assert.That(Snapshot(sensors).Where(s => s.Active).Select(s => s.Number), Is.EqualTo(new[] { 52, 59 }));
            Assert.That(service.Sensors, Has.Count.EqualTo(14));
            Assert.That(service.GetSensor(52), Is.True);
            Assert.That(service.GetSensor(48), Is.False);
            Assert.That(service.GetSensor(0), Is.Null);
        });
    }

    [Test]
    public async Task AiuPoll_AfterFaultAndReconnect_NoStaleSensorsUntilFirstPoll() {
        var fake = new FakeAdapter { Reply = sent => sent[0] == 0x9B ? [0x37, 0xEF] : [(byte)'!'] };
        var time = new CountingTimeProvider();
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 4, IntervalMs = 250 }]);
        await using var conn = NewConnection(fake, config, time);
        var sensors = Record<SensorChanged>(conn);
        var service = conn.GetService<ISensorService>();
        await conn.ConnectAsync();
        await WaitUntil(() => time.TimersCreated >= 1, "poll armed");
        time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => Snapshot(sensors).Length == 14, "first poll reported every pin");
        Assert.That(service.GetSensor(52), Is.True);

        // The next poll's read fails: the connection faults and starts reconnecting.
        fake.ThrowOnRecvWhen = sent => sent[0] == 0x9B;
        fake.ThrowOnRecvFactory = () => new IOException("read failed");
        await WaitUntil(() => time.TimersCreated >= 2, "second poll armed");
        time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => conn.State == ConnectionState.Faulted, "faulted");
        Assert.That(service.GetSensor(52), Is.Null, "forgotten as soon as the connection is lost");
        fake.ThrowOnRecvFactory = null;
        // Two poll delays, then the reconnect delay (armed synchronously by the fault, before the failed poll returns).
        await WaitUntil(() => time.TimersCreated >= 3, "reconnect delay armed");
        var armed = time.TimersCreated;
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => conn.State == ConnectionState.Connected, "reconnected");

        Assert.Multiple(() => {
            Assert.That(service.GetSensor(52), Is.Null, "no pre-fault value before the first fresh poll");
            Assert.That(service.GetSensor(48), Is.Null);
            Assert.That(service.Sensors, Is.Empty);
        });

        await WaitUntil(() => time.TimersCreated > armed, "poll armed after reconnect");
        time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => Snapshot(sensors).Length == 28, "first poll after reconnect reports every pin again");
        Assert.That(service.GetSensor(52), Is.True);
        Assert.That(service.GetSensor(48), Is.False);
    }

    [Test]
    public void AiuCabNotAllowed_Throws() {
        var config = Config(pollers: [new PollerConfig { Type = "AIU", Cab = 2 }],
            options: new Dictionary<string, string> { ["aiuAllowedCabs"] = "4-10" });

        var ex = Assert.Throws<ArgumentException>(() => NewConnection(new FakeAdapter(), config));
        Assert.That(ex!.Message, Does.StartWith("AIU cab 2 is not allowed on connection 'cab' (allowed: 4,5,6,7,8,9,10)"));
    }

    [Test]
    public void UnknownAdapterType_Throws() {
        var config = Config() with { Adapter = new AdapterConfig { Type = "Bogus", Port = "/dev/null" } };

        var ex = Assert.Throws<ArgumentException>(() => new NcePowerCabFactory().Create(config, Logger.None));
        Assert.That(ex!.Message, Does.Contain("Bogus").And.Contain("NCEUSBSerial").And.Contain("NCESerial"));
    }

    [Test]
    public void Factories_CreateConnectionsForKnownAdapters() {
        var serial = Config() with { Plugin = "NCEPowerPro", Adapter = new AdapterConfig { Type = "NCESerial", Port = "/dev/null" } };
        Assert.Multiple(() => {
            Assert.That(new NcePowerCabFactory().Create(Config(), Logger.None), Is.InstanceOf<NceConnection>());
            Assert.That(new NcePowerProFactory().Create(serial, Logger.None), Is.InstanceOf<NceConnection>());
        });
    }

    [Test]
    public async Task StopOnDisconnect_EStopsCommandedLocos() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake, Config(stopOnDisconnect: true));
        await conn.ConnectAsync();
        var throttle = conn.GetService<IThrottleService>();
        await throttle.SetSpeedAsync(Short3, 20, DCCDirection.Forward).WaitAsync(Wait);
        await throttle.SetSpeedAsync(Short4, 30, DCCDirection.Forward).WaitAsync(Wait);
        var before = fake.SentSnapshot.Length;

        await conn.DisconnectAsync().WaitAsync(Wait);

        var stops = fake.SentSnapshot.Skip(before).ToArray();
        Assert.That(stops, Is.EquivalentTo(new[] {
            new byte[] { 0xA2, Short3.HighAddress, Short3.LowAddress, 0x06, 0x00 },
            new byte[] { 0xA2, Short4.HighAddress, Short4.LowAddress, 0x06, 0x00 }
        }));
    }

    [Test]
    public async Task StopOnDisconnect_ShortAndLongSameNumberAreDistinct() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake, Config(stopOnDisconnect: true));
        await conn.ConnectAsync();
        var throttle = conn.GetService<IThrottleService>();
        var long3 = new DCCAddress(3, DCCAddressType.Long);
        await throttle.SetSpeedAsync(Short3, 20, DCCDirection.Forward).WaitAsync(Wait);
        await throttle.SetSpeedAsync(long3, 20, DCCDirection.Forward).WaitAsync(Wait);
        var before = fake.SentSnapshot.Length;

        await conn.DisconnectAsync().WaitAsync(Wait);

        Assert.That(fake.SentSnapshot.Skip(before).Count(s => s[0] == 0xA2 && s[3] == 0x06), Is.EqualTo(2));
    }

    [Test]
    public async Task Disconnect_ClosesAdapter() {
        var fake = new FakeAdapter();
        await using var conn = NewConnection(fake);
        await conn.ConnectAsync();
        await conn.DisconnectAsync();
        Assert.That(fake.IsConnected, Is.False);
    }
}
