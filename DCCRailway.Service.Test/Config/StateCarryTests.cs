using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Blocks;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Signals;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Turnouts;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Carrying running state from one layout build to the next (export, carry, rekey, prime, reconfigure).</summary>
[TestFixture]
public class StateCarryTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private const DCCTurnoutState Closed = DCCTurnoutState.Closed;
    private const DCCTurnoutState Thrown = DCCTurnoutState.Thrown;
    private const DCCTurnoutState Unknown = DCCTurnoutState.Unknown;

    // ---- turnouts ----

    private static (string Connection, int Number) Sensors(string id) => id == "fb" ? ("simA", 9) : throw new KeyNotFoundException(id);

    private static TurnoutTracker Tracker(IEnumerable<TurnoutConfig> turnouts, List<RailwayEvent> events, TimeProvider? time = null,
                                          IReadOnlyDictionary<string, DCCTurnoutState>? carried = null) =>
        new(turnouts, Sensors, time ?? new CountingTimeProvider(), events.Add, carried);

    /// <summary>The identity of hand-built turnout lists (<see cref="TextIdentity"/>).</summary>
    private static IdentityMap Ids(TurnoutConfig[] previous, TurnoutConfig[] next, params RenameRecord[] renames) =>
        TextIdentity.Of(new RailwayConfig { Turnouts = previous }, new RailwayConfig { Turnouts = next }, renames);

    /// <summary>The old tracker's export, carried to a new tracker built from <paramref name="next"/>.</summary>
    private static (TurnoutTracker Tracker, List<RailwayEvent> Events) Rebuilt(TurnoutTracker old, TurnoutConfig[] previous,
                                                                               TurnoutConfig[] next, params RenameRecord[] renames) {
        var carried = TurnoutTracker.Carry(old.Export(), previous, Sensors, next, Sensors, Ids(previous, next, renames));
        var events = new List<RailwayEvent>();
        return (Tracker(next, events, carried: carried), events);
    }

    [Test]
    public void Turnout_SameAddress_KeepsPosition() {
        TurnoutConfig[] before = [new("t1", "simA", 5), new("t2", "simA", 6)];
        using var old = Tracker(before, []);
        old.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));
        old.OnTurnoutChanged(new TurnoutChanged("simA", 6, Closed));
        Assert.That(old.Export(), Is.EquivalentTo(new Dictionary<string, DCCTurnoutState> { ["t1"] = Thrown, ["t2"] = Closed }));

        // t2 renamed (same connection, in another case, and address): its position moves with it.
        TurnoutConfig[] after = [new("t1", "simA", 5), new("t2-new", "SIMA", 6)];
        var (tracker, events) = Rebuilt(old, before, after, new RenameRecord(ConfigKind.Turnouts, "t2", "t2-new"));
        using var _ = tracker;

        Assert.That(tracker.Export(), Is.EquivalentTo(new Dictionary<string, DCCTurnoutState> { ["t1"] = Thrown, ["t2-new"] = Closed }));
        tracker.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));
        Assert.That(events, Is.Empty, "the carried position is the known one: a repeat command changes nothing");
    }

    [Test]
    public void Turnout_AddressChanged_IsUnknown() {
        TurnoutConfig[] before = [new("t1", "simA", 5), new("t2", "simA", 6), new("t3", "simA", 7)];
        using var old = Tracker(before, []);
        foreach (var address in new[] { 5, 6, 7 }) old.OnTurnoutChanged(new TurnoutChanged("simA", address, Thrown));

        // t1 re-addressed, t2 moved to another connection, t3 given feedback.
        TurnoutConfig[] after = [new("t1", "simA", 15), new("t2", "simB", 6), new("t3", "simA", 7, Feedback: "fb")];
        var (tracker, events) = Rebuilt(old, before, after);
        using var _ = tracker;

        Assert.That(tracker.Export(), Is.EquivalentTo(new Dictionary<string, DCCTurnoutState> {
            ["t1"] = Unknown, ["t2"] = Unknown, ["t3"] = Unknown
        }));
        tracker.OnTurnoutChanged(new TurnoutChanged("simA", 15, Thrown));
        Assert.That(events.OfType<TurnoutPositionChanged>().Select(p => (p.TurnoutId, p.State)), Is.EqualTo(new[] { ("t1", Thrown) }),
            "the re-addressed turnout is driven by its new address");
    }

    [Test]
    public void Turnout_InTravel_IsUnknown() {
        TurnoutConfig[] turnouts = [new("t1", "simA", 5, Feedback: "fb"), new("t2", "simA", 6, Feedback: "fb")];
        var time = new CountingTimeProvider();
        using var old = Tracker(turnouts, [], time);
        old.OnSensorChanged(new SensorChanged("simA", 9, false));
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(old.Export().Values, Is.All.EqualTo(Closed), "both settled closed");

        old.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));            // t1 in travel
        old.OnSensorChanged(new SensorChanged("simA", 9, true));               // t1 settling in travel; t2 settling, uncommanded
        var exported = old.Export();
        Assert.That(exported["t1"], Is.EqualTo(Unknown), "in travel");
        Assert.That(exported["t2"], Is.EqualTo(Unknown), "settling");

        var (tracker, _) = Rebuilt(old, turnouts, turnouts);
        using var __ = tracker;
        Assert.That(tracker.Export().Values, Is.All.EqualTo(Unknown));
    }

    /// <summary>The position a new build gives t1 (feedback "fb", sensor 9) from the stored sensor value, once settled. The
    /// builds share <paramref name="time"/> with <paramref name="old"/>, as the service's do.</summary>
    private static DCCTurnoutState Primed(TurnoutTracker old, CountingTimeProvider time, bool stored, int builds = 1) {
        TurnoutConfig[] turnouts = [new("t1", "simA", 5, Feedback: "fb")];
        TurnoutTracker? built = null;
        for (var i = 0; i < builds; i++) {
            var from = built ?? old;
            from.Dispose();     // as an apply does: the old tracker stops before its state is read
            built = Tracker(turnouts, [], time, TurnoutTracker.Carry(from.Export(), turnouts, Sensors, turnouts, Sensors, Ids(turnouts, turnouts)));
            built.Prime((connection, number) => (connection, number) == ("sima", 9) ? stored : null, from.Pending());
        }
        using var _ = built;
        Assert.That(built!.Export()["t1"], Is.EqualTo(Unknown), "never known before the settle time");
        time.Advance(TimeSpan.FromMilliseconds(500));
        return built.Export()["t1"];
    }

    private static TurnoutTracker FeedbackTracker(CountingTimeProvider time) {
        var tracker = Tracker([new("t1", "simA", 5, Feedback: "fb")], [], time);
        tracker.OnSensorChanged(new SensorChanged("simA", 9, false));
        return tracker;
    }

    [Test]
    public void Turnout_Prime_Settling_SettlesFromStoredSensor() {
        var restingTime = new CountingTimeProvider();
        using var resting = FeedbackTracker(restingTime);                      // no command: settling closed
        Assert.That(Primed(resting, restingTime, stored: false), Is.EqualTo(Closed));

        var time = new CountingTimeProvider();
        using var arrived = FeedbackTracker(time);
        time.Advance(TimeSpan.FromMilliseconds(500));
        arrived.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));
        arrived.OnSensorChanged(new SensorChanged("simA", 9, true));           // reported since the command: settling thrown
        Assert.That(Primed(arrived, time, stored: true), Is.EqualTo(Thrown));
    }

    /// <summary>The sensor may still read the position the points left: an edit (or several) never settles it from that.</summary>
    [TestCase(1)]
    [TestCase(2)]
    public void Turnout_Prime_InTravel_StaysUnknown(int builds) {
        var time = new CountingTimeProvider();
        using var old = FeedbackTracker(time);
        time.Advance(TimeSpan.FromMilliseconds(500));
        old.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));

        Assert.That(Primed(old, time, stored: false, builds), Is.EqualTo(Unknown));
    }

    /// <summary>After a mismatch the position stays unknown until the sensor reports again: an edit is no reason to trust it.</summary>
    [Test]
    public void Turnout_Prime_AfterMismatch_StaysUnknown() {
        var time = new CountingTimeProvider();
        using var old = FeedbackTracker(time);
        time.Advance(TimeSpan.FromMilliseconds(500));
        old.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));
        time.Advance(TurnoutTracker.FeedbackTimeout);

        Assert.That(Primed(old, time, stored: false), Is.EqualTo(Unknown));
    }

    /// <summary>The travel time ending with the sensor agreeing (unchanged since the command, after a reversal) establishes the
    /// position, as without any edit: moved to another input, the turnout settles from that input like any at-rest turnout.</summary>
    [Test]
    public void Turnout_AgreedAtTravelTimeout_Established() {
        var time = new CountingTimeProvider();
        using var old = FeedbackTracker(time);
        time.Advance(TimeSpan.FromMilliseconds(500));
        old.OnTurnoutChanged(new TurnoutChanged("simA", 5, Thrown));
        old.OnTurnoutChanged(new TurnoutChanged("simA", 5, Closed));   // reversed before the sensor moved
        time.Advance(TurnoutTracker.FeedbackTimeout);
        Assert.That(old.Export()["t1"], Is.EqualTo(Closed));
        old.Dispose();
        Assert.That(old.Pending(), Is.Empty, "nothing left unconfirmed");

        TurnoutConfig[] turnouts = [new("t1", "simA", 5, Feedback: "fb")];
        (string, int) Moved(string _) => ("simA", 10);
        using var built = new TurnoutTracker(turnouts, Moved, time, _ => { },
            TurnoutTracker.Carry(old.Export(), turnouts, Sensors, turnouts, Moved, Ids(turnouts, turnouts)));
        built.Prime((_, number) => number == 10 ? false : null, old.Pending());
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(built.Export()["t1"], Is.EqualTo(Closed));
    }

    /// <summary>The same feedback sensor under new ids (its own and its connection's) keeps the position; a sensor moved to
    /// another input doesn't, even with its id unchanged.</summary>
    [Test]
    public void Turnout_FeedbackComparedByInput() {
        TurnoutConfig[] before = [new("t1", "simA", 5, Feedback: "fb")];
        var exported = new Dictionary<string, DCCTurnoutState> { ["t1"] = Thrown };
        RenameRecord[] renames = [new(ConfigKind.Sensors, "fb", "fb2"), new(ConfigKind.Connections, "simA", "simA2")];

        TurnoutConfig[] after = [new("t1", "simA2", 5, Feedback: "fb2")];
        var renamed = TurnoutTracker.Carry(exported, before, Sensors, after, _ => ("simA2", 9), Ids(before, after, renames));
        var moved = TurnoutTracker.Carry(exported, before, Sensors, before, _ => ("simA", 10), Ids(before, before));

        Assert.That((renamed["t1"], moved["t1"]), Is.EqualTo((Thrown, Unknown)));
    }

    // ---- blocks ----

    [Test]
    public void Block_Prime_FromStoredSensors() {
        var state = new StateStore();
        state.Apply(new SensorChanged("nce", 1, true));
        state.Apply(new SensorChanged("nce", 2, false));
        state.Apply(new SensorChanged("nce", 3, false));
        state.Apply(new BlockChanged("same", false));       // stored and still clear: nothing to publish
        state.Apply(new BlockChanged("gone-unknown", true)); // its sensor 4 has no stored value: now unknown
        var locations = new Dictionary<string, (string, int)> { ["s1"] = ("NCE", 1), ["s2"] = ("nce", 2), ["s3"] = ("nce", 3), ["s4"] = ("nce", 4) };
        var tracker = new BlockTracker([
            new BlockConfig("occupied", ["s1", "s2"]),
            new BlockConfig("same", ["s3"]),
            new BlockConfig("gone-unknown", ["s4"]),
            new BlockConfig("new-unknown", ["s4", "s2"])
        ], id => locations[id]);

        var changes = Changes(tracker.Prime(state));

        Assert.That(changes, Is.EquivalentTo(new[] { ("occupied", (bool?)true), ("gone-unknown", null) }));
        // Live sensor changes carry on from the primed values.
        Assert.That(Changes(tracker.Apply(new SensorChanged("nce", 4, false))),
            Is.EquivalentTo(new[] { ("gone-unknown", (bool?)false), ("new-unknown", false) }));
        Assert.That(Changes(tracker.Apply(new SensorChanged("nce", 1, false))), Is.EqualTo(new[] { ("occupied", (bool?)false) }));
    }

    private static (string Block, bool? Occupied)[] Changes(IEnumerable<BlockChanged> changes) =>
        changes.Select(c => (c.BlockId, c.Occupied)).ToArray();

    // ---- state store ----

    [Test]
    public void StateStore_Rekey_MovesAndForget_Drops() {
        var state = new StateStore();
        state.Apply(new SignalChanged("m1", "Clear"));
        state.Apply(new BlockChanged("b1", true));
        state.Apply(new TurnoutPositionChanged("t1", Thrown, TurnoutSource.Command));
        state.Apply(new BlockChanged("stale", false));

        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = "nce", Plugin = "Simulator" }],
            Turnouts = [new TurnoutConfig("t1", "nce", 5)],
            Blocks = [new BlockConfig("b1", []), new BlockConfig("stale", []), new BlockConfig("none", [])],
            Signals = [Mast("m1", null)]
        };

        state.Rekey(ConfigEdits.Apply(config, [
            new ConfigEdit.Rename(ConfigKind.Signals, "m1", "m2"),
            new ConfigEdit.Rename(ConfigKind.Blocks, "b1", "b2"), new ConfigEdit.Rename(ConfigKind.Blocks, "b2", "b3"),
            new ConfigEdit.Rename(ConfigKind.Turnouts, "t1", "t2"),
            new ConfigEdit.Remove(ConfigKind.Blocks, "stale"),
            new ConfigEdit.Rename(ConfigKind.Blocks, "none", "stale"),   // nothing known about it: the removed block's entry goes
            new ConfigEdit.Rename(ConfigKind.Connections, "nce", "nce2")
        ]).Identity);

        Assert.That((state.Mast("m1"), state.Mast("m2")), Is.EqualTo(((string?)null, "Clear")));
        Assert.That((state.Block("b1"), state.Block("b2"), state.Block("b3")), Is.EqualTo(((bool?)null, (bool?)null, (bool?)true)));
        Assert.That((state.TurnoutPosition("t1"), state.TurnoutPosition("t2")), Is.EqualTo((Unknown, Thrown)));
        Assert.That(state.Block("stale"), Is.Null);

        state.Forget(ConfigKind.Signals, "m2");
        state.Forget(ConfigKind.Blocks, "b3");
        state.Forget(ConfigKind.Turnouts, "t2");
        state.Forget(ConfigKind.Locos, "anything");                         // no id-keyed state: nothing happens
        Assert.That((state.Mast("m2"), state.Block("b3"), state.TurnoutPosition("t2")), Is.EqualTo(((string?)null, (bool?)null, Unknown)));
    }

    // ---- masts ----

    private const string TestBook =
        "book \"Test\"\n" +
        "stop \"Stop\"\n" +
        "aspects\n" +
        "  Clear    = top green\n" +
        "  Approach = top yellow\n" +
        "  Stop     = top red\n" +
        "\n" +
        "pattern block-signal(next: block, nextSignal: signal)\n" +
        "  when next is occupied     -> Stop\n" +
        "  when nextSignal is Stop   -> Approach\n" +
        "  otherwise                 -> Clear\n" +
        "\n" +
        "pattern end(next: block)\n" +
        "  when next is occupied -> Stop\n" +
        "  otherwise             -> Clear\n";

    // Its stop aspect has another name, and it has no Approach.
    private const string OtherBook =
        "book \"Other\"\n" +
        "stop \"Halt\"\n" +
        "aspects\n" +
        "  Proceed = top green\n" +
        "  Halt    = top red\n" +
        "\n" +
        "pattern end(next: block)\n" +
        "  when next is clear -> Proceed\n";

    private static MastConfig Mast(string id, string? pattern, params (string Slot, string Id)[] bindings) {
        Dictionary<string, string>? rules = null;
        if (pattern != null) {
            rules = new Dictionary<string, string> { [MastConfig.PatternKey] = pattern };
            foreach (var (slot, bound) in bindings) rules[slot] = bound;
        }
        var lamps = new Dictionary<string, int> { ["red"] = 1, ["yellow"] = 2, ["green"] = 3 };
        return new MastConfig(id, "Test", [new HeadConfig("top", $"rec-{id}", "sim", null, null, lamps)], rules);
    }

    // A ← C (A reads C), C on B2, D on B3, X a mast without rules.
    private static RailwayConfig Line() => new() {
        Connections = [new ConnectionConfig { Name = "sim", Plugin = "Simulator" }],
        Signals = [
            Mast("A", "block-signal", ("next", "B1"), ("nextSignal", "C")),
            Mast("C", "end", ("next", "B2")),
            Mast("D", "end", ("next", "B3")),
            Mast("X", null)
        ]
    };

    /// <summary>The same masts as new instances (as a reload gives): equal by contents, not by reference.</summary>
    private static IReadOnlyList<MastConfig> Copy(IEnumerable<MastConfig> masts) => masts.Select(m => m with {
        Heads = m.Heads.Select(h => h with { Lamps = h.Lamps!.ToDictionary(), Aspects = h.Aspects?.ToDictionary() }).ToList(),
        Rules = m.Rules?.ToDictionary()
    }).ToList();

    /// <summary>Records what it is sent, also in <paramref name="log"/> (every driver's sends, in order, as mast:aspect).</summary>
    private sealed class RecordingDriver(string mast, List<string> log) : ISignalDriver {
        private readonly List<string> _applied = [];
        public IReadOnlyList<string> Applied { get { lock (_applied) return _applied.ToArray(); } }
        public bool Disposed { get; private set; }

        public Task ApplyAsync(string aspect, HeadAppearance appearance, CancellationToken ct) {
            lock (_applied) _applied.Add(aspect);
            lock (log) log.Add($"{mast}:{aspect}");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A state store, a mast controller whose heads record what they are sent, and (per build) a rule engine.</summary>
    private sealed class Layout : IAsyncDisposable {
        private readonly List<(string Mast, RecordingDriver Driver)> _drivers = [];
        private readonly List<string> _log = [];
        public StateStore State { get; } = new();
        public Inputs Inputs { get; } = new();
        public RuleLibrary Library { get; private set; }
        public SignalMastController Controller { get; }
        public SignalRuleEngine? Engine { get; private set; }

        public Layout(RailwayConfig config) {
            Library = Books(TestBook);
            var registry = new SignalDriverRegistry();
            // Each mast's head has its own driver name (rec-<mast id as first configured>), so a driver knows its mast.
            foreach (var mast in new[] { "A", "C", "D", "X" }) {
                registry.Register($"rec-{mast}", (_, _, _) => {
                    var driver = new RecordingDriver(mast, _log);
                    lock (_drivers) _drivers.Add((mast, driver));
                    return driver;
                });
            }
            var connection = new FakeConnection(name: "sim");
            Controller = new SignalMastController(Systems, config.Signals, registry, _ => connection, TimeProvider.System,
                State.Apply, Logger.None);
        }

        private static RuleLibrary Books(string testBook) {
            var load = RuleLibrary.FromTexts([("test.rules", testBook), ("other.rules", OtherBook)]);
            Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
            return load.Library;
        }

        public IEnumerable<SignalSystemConfig> Systems => Library.Books.Select(b => b.ToSignalSystem());
        public RecordingDriver[] Drivers { get { lock (_drivers) return _drivers.Select(d => d.Driver).ToArray(); } }
        /// <summary>Every send, in order, as mast:aspect.</summary>
        public string[] Sends { get { lock (_log) return _log.ToArray(); } }
        public RecordingDriver[] DriversOf(string mast) { lock (_drivers) return _drivers.Where(d => d.Mast == mast).Select(d => d.Driver).ToArray(); }

        public async Task StartAsync(RailwayConfig config, IReadOnlyDictionary<string, CarriedMast>? carried = null) {
            Engine = new SignalRuleEngine(config, Library, Inputs,
                (mast, aspect, _, held, ct) => Controller.SetAspectAsync(mast, aspect, ct, held), Logger.None, carried);
            await Engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
            await Engine.WhenIdleAsync().WaitAsync(Wait);
        }

        /// <summary>What Task 5's apply will do: export, carry, rekey, reconfigure, then a new engine.</summary>
        public async Task RebuildAsync(RailwayConfig previous, RailwayConfig next, IdentityMap identity, string? testBook = null) {
            var exported = Engine!.ExportMasts();
            await Engine.DisposeAsync();
            var oldSystems = Systems.ToList();
            if (testBook != null) Library = Books(testBook);
            State.Rekey(identity);
            await Controller.ReconfigureAsync(Systems, next.Signals, identity).WaitAsync(Wait);
            await StartAsync(next, SignalRuleEngine.Carry(exported, previous.Signals, oldSystems, next.Signals, Systems, identity));
        }

        public async ValueTask DisposeAsync() {
            if (Engine != null) await Engine.DisposeAsync();
            await Controller.DisposeAsync();
        }
    }

    private sealed class Inputs : IRuleInputs {
        public Dictionary<string, bool?> Blocks { get; } = new();
        public bool? Block(string blockId) => Blocks.GetValueOrDefault(blockId);
        public DCCTurnoutState Turnout(string turnoutId) => Unknown;
    }

    private static async Task<Layout> StartedLine(RailwayConfig config) {
        var layout = new Layout(config);
        layout.Inputs.Blocks["B1"] = false;
        layout.Inputs.Blocks["B2"] = false;
        layout.Inputs.Blocks["B3"] = false;
        await layout.StartAsync(config);
        return layout;
    }

    [Test]
    public async Task Mast_Unchanged_NotResent() {
        var config = Line();
        await using var layout = new Layout(config);
        await layout.Controller.SetAspectAsync("D", "Approach", CancellationToken.None).WaitAsync(Wait);
        var driver = layout.Drivers.Single();
        Assert.That(driver.Applied, Is.EqualTo(new[] { "Approach" }));

        var copy = Copy(config.Signals);
        await layout.Controller.ReconfigureAsync(layout.Systems, copy, TextIdentity.Of(config, config with { Signals = copy })).WaitAsync(Wait);

        Assert.That(driver.Applied, Has.Count.EqualTo(1), "nothing is resent");
        Assert.That(driver.Disposed, Is.False, "the driver (and its flashing) carries on");
        await layout.Controller.SetAspectAsync("D", "Clear", CancellationToken.None).WaitAsync(Wait);
        Assert.That(layout.Drivers, Is.EqualTo(new[] { driver }), "the next set uses the same driver");
        Assert.That(driver.Applied, Is.EqualTo(new[] { "Approach", "Clear" }));
    }

    [Test]
    public async Task Mast_ChangedOrRemoved_DriverStopped() {
        var config = Line();
        await using var layout = new Layout(config);
        await layout.Controller.SetAspectAsync("C", "Stop", CancellationToken.None).WaitAsync(Wait);
        await layout.Controller.SetAspectAsync("D", "Stop", CancellationToken.None).WaitAsync(Wait);
        var (c, d) = (layout.Drivers[0], layout.Drivers[1]);

        // C's head moves to another lamp map; D is removed.
        var changedC = config.Signals[1] with {
            Heads = [config.Signals[1].Heads[0] with { Lamps = new Dictionary<string, int> { ["red"] = 11, ["yellow"] = 12, ["green"] = 13 } }]
        };
        MastConfig[] next = [config.Signals[0], changedC];
        await layout.Controller.ReconfigureAsync(layout.Systems, next, TextIdentity.Of(config, config with { Signals = next })).WaitAsync(Wait);

        Assert.That((c.Disposed, d.Disposed), Is.EqualTo((true, true)));
        Assert.That(layout.Sends, Is.EqualTo(new[] { "C:Stop", "D:Stop" }), "nothing is sent by the reconfigure");
        Assert.ThrowsAsync<UnknownEntityException>(() => layout.Controller.SetAspectAsync("D", "Stop", CancellationToken.None));
        await layout.Controller.SetAspectAsync("C", "Stop", CancellationToken.None).WaitAsync(Wait);
        Assert.That(layout.Drivers[2].Applied, Is.EqualTo(new[] { "Stop" }), "a changed mast gets a new driver and is sent on its next set");
    }

    [Test]
    public async Task Mast_Renamed_NotResent_StateMoved() {
        var config = Line();
        await using var layout = await StartedLine(config);
        var before = layout.Sends.Length;
        var driversBefore = layout.Drivers;
        Assert.That(layout.State.Mast("C"), Is.EqualTo("Clear"));
        var explainA = layout.Engine!.Explain("A");

        var outcome = ConfigEdits.Apply(config, [new ConfigEdit.Rename(ConfigKind.Signals, "C", "C2")]);
        await layout.RebuildAsync(config, outcome.Next, outcome.Identity);

        Assert.That(layout.Sends, Has.Length.EqualTo(before), "nothing is resent");
        Assert.That(driversBefore.Any(d => d.Disposed), Is.False);
        Assert.That((layout.State.Mast("C"), layout.State.Mast("C2")), Is.EqualTo(((string?)null, "Clear")), "the store's aspect moved");
        var c2 = layout.Engine!.Explain("C2");
        Assert.That((c2.Aspect, c2.InStep, c2.Held), Is.EqualTo(("Clear", true, false)));
        var a = layout.Engine.Explain("A");
        Assert.That((a.Aspect, a.InStep), Is.EqualTo((explainA.Aspect, true)));
        Assert.That(a.Slots["nextSignal"], Is.EqualTo("C2 = Clear"), "A reads the renamed mast");

        await layout.Controller.SetAspectAsync("C2", "Stop", CancellationToken.None).WaitAsync(Wait);
        Assert.That(layout.Drivers, Has.Length.EqualTo(driversBefore.Length), "the renamed mast keeps its driver");
    }

    [Test]
    public async Task Mast_RulesOnlyChange_KeepsDriver() {
        var config = Line();
        await using var layout = new Layout(config);
        await layout.Controller.SetAspectAsync("D", "Approach", CancellationToken.None).WaitAsync(Wait);
        var driver = layout.Drivers.Single();

        // D bound to another block: its heads and system are the same.
        MastConfig[] next = [config.Signals[0], config.Signals[1], Mast("D", "end", ("next", "B1")), config.Signals[3]];
        await layout.Controller.ReconfigureAsync(layout.Systems, next, TextIdentity.Of(config, config with { Signals = next })).WaitAsync(Wait);

        Assert.That(driver.Disposed, Is.False, "the driver (and its flashing) carries on");
        await layout.Controller.SetAspectAsync("D", "Clear", CancellationToken.None).WaitAsync(Wait);
        Assert.That(layout.Drivers, Is.EqualTo(new[] { driver }), "the next set uses the same driver");
    }

    [Test]
    public async Task Engine_CarriedHeld_StaysHeld() {
        var config = Line();
        await using var layout = await StartedLine(config);
        await layout.Engine!.HoldAsync("D", "Approach", CancellationToken.None).WaitAsync(Wait);
        await layout.Engine.HoldAsync("C", "Stop", CancellationToken.None).WaitAsync(Wait);
        await layout.Engine.WhenIdleAsync().WaitAsync(Wait);
        var before = layout.Sends.Length;
        var driversBefore = layout.Drivers;

        // D's rules changed (bound to another block), C unchanged.
        var next = config with { Signals = [config.Signals[0], config.Signals[1], Mast("D", "end", ("next", "B1")), config.Signals[3]] };
        await layout.RebuildAsync(config, next, TextIdentity.Of(config, next));

        Assert.That(layout.Sends, Has.Length.EqualTo(before), "held masts are not resent");
        Assert.That(driversBefore.Any(d => d.Disposed), Is.False, "a rules-only change keeps the driver");
        var d = layout.Engine!.Explain("D");
        Assert.That((d.Aspect, d.Held, d.InStep), Is.EqualTo(("Approach", true, true)), "the changed mast stays held");
        var c = layout.Engine.Explain("C");
        Assert.That((c.Aspect, c.Held, c.InStep), Is.EqualTo(("Stop", true, true)));

        await layout.Engine.ReleaseAsync("D", CancellationToken.None).WaitAsync(Wait);
        Assert.That(layout.Engine.Explain("D").Aspect, Is.EqualTo("Clear"), "released, it follows its new rules");
    }

    [Test]
    public async Task Engine_HeadChanged_SameAspect_Resent() {
        var config = Line();
        await using var layout = await StartedLine(config);
        await layout.Engine!.HoldAsync("D", "Approach", CancellationToken.None).WaitAsync(Wait);
        await layout.Engine.WhenIdleAsync().WaitAsync(Wait);
        var (oldC, oldD) = (layout.DriversOf("C").Single(), layout.DriversOf("D").Single());
        var before = layout.Sends.Length;

        // C (Clear) and held D (Approach) get new lamp addresses: same aspects, new hardware.
        MastConfig Readdressed(MastConfig m) =>
            m with { Heads = [m.Heads[0] with { Lamps = new Dictionary<string, int> { ["red"] = 11, ["yellow"] = 12, ["green"] = 13 } }] };
        var next = config with { Signals = [config.Signals[0], Readdressed(config.Signals[1]), Readdressed(config.Signals[2]), config.Signals[3]] };
        await layout.RebuildAsync(config, next, TextIdentity.Of(config, next));

        Assert.That((oldC.Disposed, oldD.Disposed), Is.EqualTo((true, true)));
        // Both are resent. A reads C as stop until C is back in step (an out-of-step mast reads as stop), then Clear again.
        Assert.That(layout.Sends.Skip(before), Is.EquivalentTo(new[] { "C:Clear", "D:Approach", "A:Approach", "A:Clear" }));
        Assert.That(layout.DriversOf("C").Last().Applied, Is.EqualTo(new[] { "Clear" }));
        var d = layout.Engine!.Explain("D");
        Assert.That((d.Aspect, d.Held, d.InStep), Is.EqualTo(("Approach", true, true)));
    }

    [Test]
    public async Task Engine_SystemDefinitionChanged_Resent() {
        var config = Line();
        await using var layout = await StartedLine(config);
        var oldDrivers = layout.Drivers;
        var before = layout.Sends.Length;

        // The Test book's Clear now flashes: every mast on it shows something new for the same aspect.
        await layout.RebuildAsync(config, Line(), TextIdentity.Of(config, Line()), TestBook.Replace("Clear    = top green", "Clear    = top flashing green"));

        Assert.That(oldDrivers.All(d => d.Disposed), Is.True, "every driver on the changed system is replaced");
        // A reads C as stop until C is resent (an out-of-step mast reads as stop), so it shows Approach for one pass.
        Assert.That(layout.Sends.Skip(before), Is.EquivalentTo(new[] { "A:Approach", "C:Clear", "D:Clear", "A:Clear" }));
        Assert.That(layout.Engine!.All().All(e => e.InStep), Is.True);
    }

    [Test]
    public async Task Engine_SystemChanged_HeldAspectNotInBook_DropsHold_Resent() {
        var config = Line();
        await using var layout = await StartedLine(config);
        await layout.Engine!.HoldAsync("D", "Approach", CancellationToken.None).WaitAsync(Wait);
        await layout.Engine.WhenIdleAsync().WaitAsync(Wait);
        var oldD = layout.DriversOf("D").Single();
        var before = layout.Sends.Length;

        // D moves to the Other book, which has no Approach: the hold is dropped, its driver replaced, and D is sent.
        var next = config with {
            Signals = [config.Signals[0], config.Signals[1], Mast("D", "end", ("next", "B3")) with { System = "Other" }, config.Signals[3]]
        };
        await layout.RebuildAsync(config, next, TextIdentity.Of(config, next));

        Assert.That(oldD.Disposed, Is.True);
        var d = layout.Engine!.Explain("D");
        Assert.That((d.Aspect, d.Held, d.InStep), Is.EqualTo(("Proceed", false, true)));
        Assert.That(layout.Sends.Skip(before), Is.EqualTo(new[] { "D:Proceed" }));
    }

    [Test]
    public async Task Engine_ChangedRules_ReevaluatesOnly_ThatMast() {
        var config = Line();
        await using var layout = await StartedLine(config);
        layout.Inputs.Blocks["B4"] = true;
        var explained = layout.Engine!.All().ToDictionary(e => e.Mast);
        var before = layout.Sends.Length;

        // D now watches B4 (occupied).
        var next = config with { Signals = [config.Signals[0], config.Signals[1], Mast("D", "end", ("next", "B4")), config.Signals[3]] };
        await layout.RebuildAsync(config, next, TextIdentity.Of(config, next));

        Assert.That(layout.Sends.Skip(before), Is.EqualTo(new[] { "D:Stop" }), "only D is sent");
        Assert.That(layout.DriversOf("D").Single().Disposed, Is.False, "a rules-only change keeps the driver");
        var d = layout.Engine!.Explain("D");
        Assert.That((d.Aspect, d.InStep, d.Slots["next"]), Is.EqualTo(("Stop", true, "B4 = occupied")));
        foreach (var other in new[] { "A", "C", "X" }) {
            var now = layout.Engine.Explain(other);
            var was = explained[other];
            Assert.That((now.Aspect, now.Held, now.InStep, now.Reason, now.Error), Is.EqualTo((was.Aspect, was.Held, was.InStep, was.Reason, was.Error)),
                $"{other} is unchanged");
            Assert.That(now.Slots, Is.EquivalentTo(was.Slots), $"{other}'s slots are unchanged");
        }
    }
}
