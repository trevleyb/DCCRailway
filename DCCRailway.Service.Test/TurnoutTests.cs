using System.Diagnostics;
using DCCRailway.Common.Types;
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
        h.Sensor(9, false); // known closed

        h.Command(5, Thrown);
        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown }), "closed from the sensor, then unknown while travelling");

        h.Sensor(9, true);
        Assert.That(h.Position, Is.EqualTo(Unknown), "agreeing is not trusted until it has settled");
        await WaitUntil(() => h.Time.TimersCreated == 2, "settle timer armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Unknown, Thrown }));
        var last = h.Events.OfType<TurnoutPositionChanged>().Last();
        Assert.That(last.Source, Is.EqualTo(TurnoutSource.Feedback));
    }

    [Test]
    public void Feedback_SensorAlreadyAgrees_PositionKnownAtOnce() {
        using var h = new Harness(WithFeedback());
        h.Sensor(9, true);

        h.Command(5, Thrown); // already thrown: the sensor will not change

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown }));
        Assert.That(h.Time.TimersCreated, Is.Zero);
    }

    [Test]
    public void Feedback_Invert_ActiveMeansClosed() {
        using var h = new Harness(WithFeedback(invert: true));

        h.Sensor(9, true);
        h.Sensor(9, false);

        Assert.That(h.Positions, Is.EqualTo(new[] { Closed, Thrown }));
    }

    [Test]
    public async Task Feedback_BounceDuringTravel_StaysUnknownUntilSettled() {
        using var h = new Harness(WithFeedback());
        h.Sensor(9, false);
        h.Command(5, Thrown);

        h.Sensor(9, true);
        h.Sensor(9, false); // bounces back within the travel time
        h.Sensor(9, true);
        await WaitUntil(() => h.Time.TimersCreated == 3, "settle timer armed for each agreeing report");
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
    public void Feedback_ChangeWithoutCommand_UpdatesAtOnce() {
        using var h = new Harness(WithFeedback());

        h.Sensor(9, true);
        h.Sensor(9, false);

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown, Closed }));
        Assert.That(h.Events.OfType<TurnoutPositionChanged>().Select(p => p.Source), Is.All.EqualTo(TurnoutSource.Feedback));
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

        h.Sensor(18, true);

        Assert.That(h.Positions, Is.EqualTo(new[] { Thrown }));
    }

    [Test]
    public async Task Feedback_StillDisagreesAfter10s_PublishesMismatch() {
        using var h = new Harness(WithFeedback());
        h.Sensor(9, false);
        h.Command(5, Thrown);
        await WaitUntil(() => h.Time.TimersCreated == 1, "travel timer armed");

        h.Time.Advance(TurnoutTracker.FeedbackTimeout - TimeSpan.FromMilliseconds(1));
        Assert.That(h.Events.OfType<TurnoutFeedbackMismatch>(), Is.Empty, "not before 10 s");
        h.Time.Advance(TimeSpan.FromMilliseconds(1));

        var mismatch = h.Events.OfType<TurnoutFeedbackMismatch>().Single();
        Assert.That((mismatch.TurnoutId, mismatch.Commanded, mismatch.Reported), Is.EqualTo(("t1", Thrown, Closed)));
        Assert.That(h.Position, Is.EqualTo(Unknown));

        h.Sensor(9, true); // a late arrival sets the position at once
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
        h.Sensor(9, true);
        h.Command(6, Thrown);

        h.Tracker.ForgetConnection("SIMA");

        var positions = h.Events.OfType<TurnoutPositionChanged>().Select(p => (p.TurnoutId, p.State)).ToArray();
        Assert.That(positions, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Thrown), ("t1", Unknown) }));

        h.Sensor(9, false); // re-read after reconnecting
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
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Closed), "sensor read before the startup set, which it already agrees with");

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
        await using var svc = NewService(config);
        await svc.StartAsync();
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Closed));

        svc.Connections["simA"].GetService<ISimulatorControl>().InjectFault("unplugged");

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == Unknown, "unknown after fault");
        // The simulator reconnects on the real clock, then re-reads its sensors.
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == Closed, "known after reconnect", TimeSpan.FromSeconds(10));
    }

    private static async Task WaitUntil(Func<bool> condition, string because, TimeSpan? timeout = null) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > (timeout ?? Wait)) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }
}
