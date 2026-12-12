using System.Collections.Concurrent;
using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Turnouts;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class TurnoutTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private const DCCTurnoutState Closed = DCCTurnoutState.Closed;
    private const DCCTurnoutState Thrown = DCCTurnoutState.Thrown;
    private const DCCTurnoutState Unknown = DCCTurnoutState.Unknown;

    private sealed class Harness : IDisposable {
        public CountingTimeProvider Time { get; } = new();
        public List<RailwayEvent> Events { get; } = [];
        public TurnoutTracker Tracker { get; }

        public Harness(params TurnoutConfig[] turnouts) {
            Tracker = new TurnoutTracker(turnouts, id => id == "fb" ? ("simA", 9) : throw new KeyNotFoundException(id), Time, Events.Add);
        }

        public void Command(int address, DCCTurnoutState state) => Tracker.OnTurnoutChanged(new TurnoutChanged("simA", address, state));
        public void Sensor(int number, bool active) => Tracker.OnSensorChanged(new SensorChanged("simA", number, active));
        public DCCTurnoutState[] Positions => Events.OfType<TurnoutPositionChanged>().Select(p => p.State).ToArray();
        public DCCTurnoutState Position => Positions.LastOrDefault(Unknown);
        /// <summary>Sets the sensor and lets it hold for the default settle time (an uncommanded change settles).</summary>
        public void SettledSensor(int number, bool active) {
            Sensor(number, active);
            Time.Advance(TimeSpan.FromMilliseconds(500));
        }
        public void Dispose() => Tracker.Dispose();
    }

    private static TurnoutConfig Plain() => new("t1", "simA", 5);
    private static TurnoutConfig WithFeedback(bool invert = false) => new("t1", "simA", 5, Feedback: "fb", FeedbackInvert: invert);

    [Test]
    public void NoFeedback_CommandSetsPosition() {
        using var h = new Harness(Plain());

        h.Command(5, Thrown);
        h.Command(5, Closed);

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown, Closed }));
        Assert.That(h.Events.OfType<TurnoutPositionChanged>().Select(p => (p.TurnoutId, p.Source, p.EntityId)),
            Is.All.EqualTo(("t1", TurnoutSource.Command, "t1")));
    }

    [Test]
    public void NoFeedback_CommandForAnotherAddressOrConnection_Ignored() {
        using var h = new Harness(Plain());

        h.Command(6, Thrown);
        h.Tracker.OnTurnoutChanged(new TurnoutChanged("simB", 5, Thrown));

        Assert.That(h.Events, Is.Empty);
    }

    [Test]
    public async Task Feedback_CommandIsUnknownUntilSensorAgrees() {
        using var h = new Harness(WithFeedback());
        h.SettledSensor(9, false); // known closed

        h.Command(5, Thrown);
        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown }), "closed from the sensor, then unknown while travelling");

        h.Sensor(9, true);
        Assert.That(h.Position, Is.EqualTo(Unknown), "agreeing is not trusted until it has settled");
        await WaitUntil(() => h.Time.TimersCreated == 3, "settle timer armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown, Thrown }));
        var last = h.Events.OfType<TurnoutPositionChanged>().Last();
        Assert.That(last.Source, Is.EqualTo(TurnoutSource.Feedback));
    }

    [Test]
    public void Feedback_AtRestInCommandedPosition_StaysKnown() {
        using var h = new Harness(WithFeedback());
        h.SettledSensor(9, true);

        h.Command(5, Thrown); // already thrown and at rest: the sensor will not change

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown }));
        Assert.That(h.Time.TimersCreated, Is.EqualTo(1), "only the settle of the first report; no travel timer");
    }

    [Test]
    public void Feedback_Invert_ActiveMeansClosed() {
        using var h = new Harness(WithFeedback(invert: true));

        h.SettledSensor(9, true);
        h.SettledSensor(9, false);

        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown, Thrown }));
    }

    [Test]
    public async Task Feedback_BounceDuringTravel_StaysUnknownUntilSettled() {
        using var h = new Harness(WithFeedback());
        h.SettledSensor(9, false);
        h.Command(5, Thrown);

        h.Sensor(9, true);
        h.Sensor(9, false); // bounces back within the travel time
        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 4, "settle timer armed for each agreeing report");
        Assert.That(h.Position, Is.EqualTo(Unknown));

        h.Time.Advance(TimeSpan.FromMilliseconds(500));

        // closed (before the command), unknown, thrown: never closed after the command, never thrown early
        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown, Thrown }));
    }

    [Test]
    public async Task Feedback_SettleTimerRearmsOnBounce() {
        using var h = new Harness(WithFeedback());
        h.Command(5, Thrown);

        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 2, "first settle timer armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(300));
        h.Sensor(9, false);
        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 3, "settle timer re-armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.That(h.Position, Is.EqualTo(Unknown), "400 ms after the last agreeing report");

        h.Time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.That(h.Position, Is.EqualTo(Thrown));
    }

    [Test]
    public async Task Feedback_SettleTimeIsPerTurnout() {
        using var h = new Harness(new TurnoutConfig("t1", "simA", 5, Feedback: "fb", FeedbackSettleMs: 50));
        h.Command(5, Thrown);
        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 2, "settle timer armed");

        h.Time.Advance(TimeSpan.FromMilliseconds(50));

        Assert.That(h.Position, Is.EqualTo(Thrown));
    }

    [Test]
    public async Task Feedback_AgreesJustBeforeTimeout_SettleStillDecides() {
        using var h = new Harness(WithFeedback());
        h.Command(5, Thrown);
        await WaitUntil(() => h.Time.TimersCreated == 1, "travel timer armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(9800));
        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 2, "settle timer armed");

        h.Time.Advance(TimeSpan.FromMilliseconds(200)); // the 10 s travel time is up
        Assert.That(h.Position, Is.EqualTo(Unknown), "agreeing for 200 ms is not settled");
        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty, "the sensor agrees: no mismatch");

        h.Time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.That(h.Position, Is.EqualTo(Thrown), "the settle completes");
        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty);
    }

    [Test]
    public async Task Feedback_BounceJustAfterTimeout_NeverClosed() {
        using var h = new Harness(WithFeedback());
        h.Command(5, Thrown);
        await WaitUntil(() => h.Time.TimersCreated == 1, "travel timer armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(9800));
        h.Sensor(9, true);
        h.Time.Advance(TimeSpan.FromMilliseconds(250)); // 10.05 s
        h.Sensor(9, false); // bounce
        h.Time.Advance(TimeSpan.FromMilliseconds(50));
        h.Sensor(9, true);
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.That(h.Positions, Does.Not.Contain(Closed));
        Assert.That(h.Position, Is.EqualTo(Thrown));
        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty);
    }

    [Test]
    public void Feedback_CommandReversedMidTravel_StaysUnknown() {
        using var h = new Harness(WithFeedback());
        h.Sensor(9, false);
        h.Time.Advance(TimeSpan.FromMilliseconds(500)); // settled closed
        Assert.That(h.Position, Is.EqualTo(Closed));

        h.Command(5, Thrown); // starts moving; the sensor still reads closed
        h.Time.Advance(TimeSpan.FromSeconds(1));
        h.Command(5, Closed); // reversed before the sensor changed

        Assert.That(h.Position, Is.EqualTo(Unknown), "the points may be anywhere: not closed until the sensor says so");
        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown }));
    }

    [Test]
    public void Feedback_ChangeWithoutCommand_GoesUnknownThenSettles() {
        using var h = new Harness(WithFeedback());

        h.Sensor(9, true);
        Assert.That(h.Positions, Is.Empty, "not trusted until settled");
        h.Time.Advance(TimeSpan.FromMilliseconds(500));
        h.Sensor(9, false);
        Assert.That(h.Position, Is.EqualTo(Unknown));
        h.Time.Advance(TimeSpan.FromMilliseconds(499));
        Assert.That(h.Position, Is.EqualTo(Unknown));
        h.Time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown, Unknown, Closed }));
        Assert.That(h.Events.OfType<TurnoutPositionChanged>().Select(p => p.Source), Is.All.EqualTo(TurnoutSource.Feedback));
    }

    [Test]
    public void Feedback_UncommandedBounce_NeverFlipsDirectly() {
        using var h = new Harness(WithFeedback());
        h.Sensor(9, true);
        h.Time.Advance(TimeSpan.FromMilliseconds(500));

        h.Sensor(9, false);
        h.Time.Advance(TimeSpan.FromMilliseconds(100));
        h.Sensor(9, true); // bounced back before settling
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown, Unknown, Thrown }));
    }

    [Test]
    public void Feedback_SensorOfOtherTurnout_Ignored() {
        using var h = new Harness(WithFeedback());
        h.Sensor(10, true);
        Assert.That(h.Events, Is.Empty);
    }

    [Test]
    public void Feedback_AiuPinOnTurnoutConnection_Resolves() {
        // cab 2 pin 3 = sensor 18
        using var h = new Harness(new TurnoutConfig("t1", "simA", 5, Feedback: "2:3"));

        h.SettledSensor(18, true);

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown }));
    }

    [Test]
    public async Task Feedback_StillDisagreesAfter10s_PublishesMismatch() {
        using var h = new Harness(WithFeedback());
        h.SettledSensor(9, false);
        h.Command(5, Thrown);
        await WaitUntil(() => h.Time.TimersCreated == 2, "travel timer armed");

        h.Time.Advance(TurnoutTracker.FeedbackTimeout - TimeSpan.FromMilliseconds(1));
        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty, "not before 10 s");
        h.Time.Advance(TimeSpan.FromMilliseconds(1));

        var mismatch = h.Events.OfType<TurnoutFeedbackMismatch>().Single();
        Assert.That((mismatch.TurnoutId, mismatch.Commanded, mismatch.Reported), Is.EqualTo(("t1", Thrown, Closed)));
        Assert.That(h.Position, Is.EqualTo(Unknown));

        h.Sensor(9, true); // a late arrival is an uncommanded change: unknown until it settles
        Assert.That(h.Position, Is.EqualTo(Unknown));
        h.Time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(h.Position, Is.EqualTo(Thrown));
    }

    [Test]
    public async Task Feedback_AgreesInTime_NoMismatch() {
        using var h = new Harness(WithFeedback());
        h.Command(5, Thrown);
        await WaitUntil(() => h.Time.TimersCreated == 1, "travel timer armed");
        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 2, "settle timer armed");

        h.Time.Advance(TurnoutTracker.FeedbackTimeout * 2);

        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty);
        Assert.That(h.Position, Is.EqualTo(Thrown));
    }

    [Test]
    public async Task Feedback_NewCommandRestartsTheTravelTime() {
        using var h = new Harness(WithFeedback());
        h.Command(5, Thrown);
        h.Time.Advance(TimeSpan.FromSeconds(6));
        h.Command(5, Closed);
        await WaitUntil(() => h.Time.TimersCreated == 2, "second travel timer armed");

        h.Time.Advance(TimeSpan.FromSeconds(6));
        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty, "the first command's timer must not fire");
        h.Time.Advance(TimeSpan.FromSeconds(4));

        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>().Select(m => m.Commanded), Is.EqualTo(new[] { Closed }));
    }

    [Test]
    public void ForgetConnection_FeedbackTurnoutBecomesUnknown_PlainTurnoutKeepsPosition() {
        using var h = new Harness(WithFeedback(), new TurnoutConfig("t2", "simA", 6));
        h.SettledSensor(9, true);
        h.Command(6, Thrown);

        h.Tracker.ForgetConnection("SIMA");

        var positions = h.Events.OfType<TurnoutPositionChanged>().Select(p => (p.TurnoutId, p.State)).ToArray();
        Assert.That(positions, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Thrown), ("t1", Unknown) }));

        h.SettledSensor(9, false); // re-read after reconnecting
        Assert.That(h.Position, Is.EqualTo(Closed));
    }

    [Test]
    public void ForgetConnection_CancelsTravel_NoMismatch() {
        using var h = new Harness(WithFeedback());
        h.Command(5, Thrown);

        h.Tracker.ForgetConnection("simA");
        h.Time.Advance(TimeSpan.FromMinutes(1));

        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty);
    }

    [Test]
    public void EventFormatter_ShowsPositionAndMismatch() {
        Assert.That(DCCRailway.Cli.Shell.EventFormatter.Describe(new TurnoutPositionChanged("t1", Thrown, TurnoutSource.Feedback)),
            Is.EqualTo("turnout t1 position thrown (feedback)"));
        Assert.That(DCCRailway.Cli.Shell.EventFormatter.Describe(new TurnoutFeedbackMismatch("t1", Thrown, Closed)),
            Is.EqualTo("turnout t1 feedback mismatch: commanded thrown, sensor reports normal"));
    }

    // ---- service ----

    private static RailwayService NewService(RailwayConfig config, TimeProvider? time = null) {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return new RailwayService(config, r, Logger.None, time ?? new CountingTimeProvider());
    }

    private static ConnectionConfig Sim() => new() { Name = "simA", Plugin = "Simulator" };

    [Test]
    public async Task Startup_SetsEveryTurnoutExceptNone() {
        var config = new RailwayConfig {
            Connections = [Sim()],
            Turnouts = [new TurnoutConfig("t-normal", "simA", 1, "normal"), new TurnoutConfig("t-thrown", "simA", 2, "THROWN"),
                        new TurnoutConfig("t-none", "simA", 3, "none")]
        };
        await using var svc = NewService(config);

        await svc.StartAsync();

        await WaitUntil(() => svc.State.TurnoutPosition("t-normal") == Closed && svc.State.TurnoutPosition("t-thrown") == Thrown,
            "startup positions known");
        Assert.That(svc.State.TurnoutPosition("t-none"), Is.EqualTo(Unknown));
        Assert.That(svc.State.Turnout("simA", 3), Is.Null, "no command was sent for 'none'");
    }

    [Test]
    public async Task Startup_Failure_PublishesCommandFailedAndContinues() {
        var config = new RailwayConfig {
            Connections = [Sim(), new ConnectionConfig { Name = "broken", Plugin = "NoSuchPlugin" }],
            Turnouts = [new TurnoutConfig("bad", "broken", 1, "normal"), new TurnoutConfig("good", "simA", 1, "thrown")]
        };
        await using var svc = NewService(config);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        await svc.StartAsync();

        await WaitUntil(() => svc.State.TurnoutPosition("good") == Thrown, "other connection still set");
        lock (events) Assert.That(events.OfType<CommandFailed>().Select(f => (f.Connection, f.Command)), Is.EqualTo(new[] { ("broken", "turnout bad startup") }));
    }

    [Test]
    public async Task Service_Feedback_FromSimulatorSensor() {
        // Feedback pin 1:1 = sensor 0, not otherwise configured: the start read still picks it up.
        var config = new RailwayConfig {
            Connections = [Sim()],
            Turnouts = [new TurnoutConfig("t1", "simA", 5, "normal", Feedback: "1:1")]
        };
        var time = new CountingTimeProvider();
        await using var svc = NewService(config, time);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        await svc.StartAsync();
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Unknown), "read and commanded, but not yet settled");
        await WaitUntil(() => time.TimersCreated == 2, "settle (from the read) and travel (from the startup set) timers armed");
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Closed),
            "the read just before the startup set already agreed with it: settled, not held for the whole travel time");

        await svc.SetTurnoutAsync("t1", Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.Turnout("simA", 5) == Thrown, "command reported");
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Unknown));

        var armed = time.TimersCreated;
        svc.Connections["simA"].GetService<ISimulatorControl>().SetSensor(0, true);
        await WaitUntil(() => time.TimersCreated > armed, "settle timer armed");
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Unknown));
        time.Advance(TimeSpan.FromMilliseconds(500));

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == Thrown, "feedback agrees");
        lock (events) Assert.That(events.OfType<TurnoutPositionChanged>().Select(p => p.State), Is.EqualTo(new[] { Closed, Unknown, Thrown }));
    }

    [Test]
    public async Task Service_ConnectionFault_FeedbackTurnoutGoesUnknown_ThenRecovers() {
        var config = new RailwayConfig {
            Connections = [Sim()],
            Turnouts = [new TurnoutConfig("t1", "simA", 5, "none", Feedback: "1:1")]
        };
        var time = new CountingTimeProvider();
        await using var svc = NewService(config, time);
        await svc.StartAsync();
        await WaitUntil(() => time.TimersCreated == 1, "settle armed by the start read");
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Closed));

        svc.Connections["simA"].GetService<ISimulatorControl>().InjectFault("unplugged");

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == Unknown, "unknown after fault");
        // The simulator reconnects on the real clock, then re-reads its sensors; the re-read value settles.
        await WaitUntil(() => time.TimersCreated == 2, "settle armed by the re-read", TimeSpan.FromSeconds(10));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Unknown));
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Closed), "known after reconnect");
    }

    private static RailwayService NewFakeService(string conn, CountingTimeProvider connectionTime, bool downAtStart,
                                                 params TurnoutConfig[] turnouts) {
        SensorFakeFactory.Times[conn] = connectionTime;
        if (downAtStart) SensorFakeFactory.ConnectionSetup[conn] = c => c.FailOpens = 1;
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SensorFakeFactory));
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = conn, Plugin = "SensorFake" }],
            Turnouts = turnouts
        };
        return new RailwayService(config, r, Logger.None, new CountingTimeProvider());
    }

    [Test]
    public async Task Startup_ConnectionDownAtStart_SetOnFirstConnectedOnly() {
        var conn = $"hw{Guid.NewGuid():N}";
        var time = new CountingTimeProvider();
        await using var svc = NewFakeService(conn, time, downAtStart: true,
            new TurnoutConfig("ta", conn, 1, "normal"), new TurnoutConfig("tb", conn, 2, "thrown"), new TurnoutConfig("tc", conn, 3, "none"));
        await svc.StartAsync();
        var fake = SensorFakeFactory.Made[conn].Connection;
        var turnouts = SensorFakeFactory.Turnouts[conn];
        Assert.That(fake.State, Is.EqualTo(ConnectionState.Faulted));
        Assert.That(turnouts.Commands, Is.Empty, "nothing can be sent while down");

        await WaitUntil(() => time.TimersCreated >= 1, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => turnouts.Commands.Length == 2, "startup set on the first Connected");
        Assert.That(turnouts.Commands, Is.EqualTo(new[] { (1, Closed), (2, Thrown) }));
        Assert.That(svc.State.TurnoutPosition("ta"), Is.EqualTo(Closed));

        var armed = time.TimersCreated;
        fake.Fault(new IOException("unplugged"));
        await WaitUntil(() => time.TimersCreated > armed, "reconnect delay armed again");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => svc.State.Connection(conn) == ConnectionState.Connected, "reconnected");
        await Task.Delay(100);

        Assert.That(turnouts.Commands, Has.Length.EqualTo(2), "a reconnect does not repeat the startup set");
    }

    [Test]
    public async Task Startup_ConnectedDuringStart_SetBeforeStartAsyncReturns() {
        var conn = $"hw{Guid.NewGuid():N}";
        await using var svc = NewFakeService(conn, new CountingTimeProvider(), downAtStart: false,
            new TurnoutConfig("ta", conn, 1, "thrown"));

        await svc.StartAsync();

        Assert.That(SensorFakeFactory.Turnouts[conn].Commands, Is.EqualTo(new[] { (1, Thrown) }));
        Assert.That(svc.State.TurnoutPosition("ta"), Is.EqualTo(Thrown));
    }

    /// <summary>
    /// A connection down at start comes up later, and its first Connected starts the startup set. An edit swaps the ids of two
    /// of its turnouts (through a spare id) while the set's first send is in flight. The edit cancels the set between sends:
    /// the send in flight reaches the points it was for, nothing is sent after it, and no startup position reaches the other
    /// turnout's points. The turnout not yet set stays unknown.
    /// </summary>
    [Test]
    public async Task Startup_LateFirstConnected_EditSwapsIdsMidSet_NothingReachesTheOtherPoints() {
        var conn = $"gate{Guid.NewGuid():N}";
        var connectionTime = new CountingTimeProvider();
        GateFakeFactory.Times[conn] = connectionTime;
        var plugins = new ConnectionPluginRegistry(Logger.None);
        plugins.Register(typeof(GateFakeFactory));
        await using var svc = new RailwayService(new RailwayConfig {
            Connections = [new ConnectionConfig { Name = conn, Plugin = "GateFake" }],
            Turnouts = [new TurnoutConfig("ta", conn, 1, "normal"), new TurnoutConfig("tb", conn, 2, "thrown")]
        }, plugins, Logger.None, new CountingTimeProvider());
        await svc.StartAsync().WaitAsync(Wait);
        var fake = GateFakeFactory.Made[conn];
        Assert.That(fake.Connection.State, Is.EqualTo(ConnectionState.Faulted), "down at start");

        fake.Turnouts.HoldNext();
        await WaitUntil(() => connectionTime.TimersCreated >= 1, "reconnect delay armed");
        connectionTime.Advance(ConnectionBase.Backoff[0]);
        await fake.Turnouts.Entered.WaitAsync(Wait); // the startup set's first send (ta, address 1) is in flight

        var outcome = ConfigEdits.Apply(svc.Config, [
            new ConfigEdit.Rename(ConfigKind.Turnouts, "ta", "tmp"), new ConfigEdit.Rename(ConfigKind.Turnouts, "tb", "ta"),
            new ConfigEdit.Rename(ConfigKind.Turnouts, "tmp", "tb")
        ]);
        await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait);
        fake.Turnouts.Release();
        await svc.WhenStartupSetsDoneAsync().WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(fake.Turnouts.Commands, Is.EqualTo(new[] { (1, Closed) }),
                "only the send in flight, to its own points: old tb's Thrown never reaches address 1, and nothing more is sent");
            Assert.That(svc.State.TurnoutPosition("tb"), Is.EqualTo(Closed), "address 1 (now tb) has what was sent to it");
            Assert.That(svc.State.TurnoutPosition("ta"), Is.EqualTo(Unknown), "address 2 (now ta) was never set: unknown");
        });
    }

    private static async Task WaitUntil(Func<bool> condition, string because, TimeSpan? timeout = null) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > (timeout ?? Wait)) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }
}

/// <summary>
/// Turnout commands as a command station carries them out; after <see cref="HoldNext"/>, the next send waits for
/// <see cref="Release"/> before it is carried out.
/// </summary>
public sealed class GatedTurnouts(FakeConnection connection) : ITurnoutService {
    private readonly ConcurrentQueue<(int Address, DCCTurnoutState State)> _commands = new();
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _hold;

    /// <summary>The commands carried out, in order.</summary>
    public (int Address, DCCTurnoutState State)[] Commands => _commands.ToArray();

    /// <summary>Completes when the held send has begun.</summary>
    public Task Entered => _entered.Task;

    public void HoldNext() => Volatile.Write(ref _hold, 1);

    public void Release() => _released.TrySetResult();

    public async Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        if (Interlocked.Exchange(ref _hold, 0) == 1) {
            _entered.TrySetResult();
            await _released.Task.ConfigureAwait(false);
        }
        _commands.Enqueue((address, state));
        connection.Publish(new TurnoutChanged(connection.Name, address, state));
    }
}

/// <summary>A <see cref="FakeConnection"/> whose first open fails, offering <see cref="GatedTurnouts"/>; tests find it by name.</summary>
[ConnectionPlugin("GateFake", Services = [typeof(ITurnoutService)])]
public sealed class GateFakeFactory : IConnectionFactory {
    internal static readonly ConcurrentDictionary<string, (FakeConnection Connection, GatedTurnouts Turnouts)> Made = new();
    internal static readonly ConcurrentDictionary<string, TimeProvider> Times = new();

    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) {
        var conn = new FakeConnection(Times.GetValueOrDefault(config.Name), config.Name) { FailOpens = 1 };
        var turnouts = new GatedTurnouts(conn);
        conn.Register<ITurnoutService>(turnouts);
        Made[config.Name] = (conn, turnouts);
        return conn;
    }
}
