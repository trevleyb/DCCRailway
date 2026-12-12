using System.Diagnostics;
using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Test.Rules;
using DCCRailway.Service.Turnouts;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// Applying a new config snapshot to the running service (<see cref="RailwayService.ApplyConfigAsync"/>) on the abcd
/// fixture (see <see cref="SignalRulesAcceptanceTests"/>): D-end and E-end are held at Clear, the rest follow their rules.
/// </summary>
[TestFixture]
public class ApplyConfigTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static RailwayConfig Abcd() => ConfigLoader.Load(FixturePath);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        r.Register(typeof(LampFakeFactory));
        r.Register(typeof(SensorFakeFactory));
        return r;
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    /// <summary>Starts the service, holds D-end and E-end at Clear and waits until the signals have settled.</summary>
    private static async Task<RailwayService> Started(RailwayConfig? config = null, CountingTimeProvider? time = null) {
        var svc = new RailwayService(config ?? Abcd(), Plugins(), Logger.None, time ?? new CountingTimeProvider());
        try {
            await svc.StartAsync().WaitAsync(Wait);
            await svc.SetSignalAsync("D-end", "Clear").WaitAsync(Wait);
            await svc.SetSignalAsync("E-end", "Clear").WaitAsync(Wait);
            await Settled(svc);
        } catch {
            await svc.DisposeAsync();
            throw;
        }
        return svc;
    }

    private static Task Settled(RailwayService svc) => svc.WhenSignalsIdleAsync().WaitAsync(Wait);

    /// <summary>The batch applied to the running config, as the config store does it: checked first.</summary>
    private static EditOutcome Edit(RailwayService svc, params ConfigEdit[] edits) {
        var outcome = ConfigEdits.Apply(svc.Config, edits);
        Assert.That(ConfigValidator.Check(outcome.Next, Plugins()).Errors, Is.Empty, "the edit passes the check");
        return outcome;
    }

    private static async Task Apply(RailwayService svc, EditOutcome outcome) {
        await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait);
        await Settled(svc);
    }

    private static List<RailwayEvent> Record(RailwayService svc) {
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        return events;
    }

    private static T[] Events<T>(List<RailwayEvent> events) {
        lock (events) return events.OfType<T>().ToArray();
    }

    /// <summary>What a connection reports for each command it carried out: anything here reached the (simulated) hardware.</summary>
    private static RailwayEvent[] Commands(List<RailwayEvent> events) {
        lock (events) return events.Where(e => e is TurnoutChanged or LightChanged or SignalAspectSent or LocoStateChanged or PowerChanged).ToArray();
    }

    private static (string? Aspect, bool Held, bool InStep) Shown(RailwayService svc, string mast) {
        var x = svc.ExplainSignal(mast);
        return (x.Aspect, x.Held, x.InStep);
    }

    /// <summary>A rule-driven mast X on <paramref name="connection"/> (lamps 201-206) reading block E and E-end.</summary>
    private static JsonElement MastX(string connection) => Json($$"""
        { "id": "X", "system": "test",
          "heads": [ { "name": "top", "driver": "lamp-outputs", "connection": "{{connection}}", "lamps": { "red": 201, "yellow": 202, "green": 203 } },
                     { "name": "bottom", "driver": "lamp-outputs", "connection": "{{connection}}", "lamps": { "red": 204, "yellow": 205, "green": 206 } } ],
          "rules": { "pattern": "block-signal", "next": "E", "nextSignal": "E-end" } }
        """);

    /// <summary>The item as JSON with <paramref name="note"/> added: everything else as it is.</summary>
    private static JsonElement WithNote<T>(T item, string note) {
        var node = JsonSerializer.SerializeToNode(item, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        node["note"] = note;
        return Json(node.ToJsonString());
    }

    /// <summary>A note never affects the railway: changing only notes keeps every connection open, sends nothing and changes no state.</summary>
    [Test]
    public async Task Apply_NoteOnlyEdits_NoReconnectNoSendNoStateChange() {
        await using var svc = await Started();
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Settled(svc);
        var connections = svc.Connections.ToDictionary(c => c.Key, c => c.Value);
        var masts = svc.Config.Signals.ToDictionary(m => m.Id, m => Shown(svc, m.Id));
        var events = Record(svc);
        var c = svc.Config;

        await Apply(svc, Edit(svc,
            new ConfigEdit.Update(ConfigKind.Connections, "sim", WithNote(c.Connections.Single(x => x.Id == "sim"), "the main bus")),
            new ConfigEdit.Update(ConfigKind.Signals, "A-end", WithNote(c.Signals.Single(x => x.Id == "A-end"), "by the junction")),
            new ConfigEdit.Update(ConfigKind.Signals, "D-end", WithNote(c.Signals.Single(x => x.Id == "D-end"), "held one")),
            new ConfigEdit.Update(ConfigKind.Turnouts, "t1", WithNote(c.Turnouts.Single(x => x.Id == "t1"), "the junction points")),
            new ConfigEdit.Update(ConfigKind.Blocks, "B", WithNote(c.Blocks.Single(x => x.Id == "B"), "platform")),
            new ConfigEdit.Update(ConfigKind.Sensors, "B-occ", WithNote(c.Sensors.Single(x => x.Id == "B-occ"), "track circuit"))));

        Assert.Multiple(() => {
            Assert.That(svc.Config.Turnouts.Single().Note, Is.EqualTo("the junction points"), "the note is in the running config");
            Assert.That(svc.Connections.ToDictionary(x => x.Key, x => x.Value), Is.EqualTo(connections), "no connection was reopened");
            Assert.That(Commands(events), Is.Empty, "nothing sent");
            Assert.That(Events<SignalChanged>(events), Is.Empty, "no mast changed");
            Assert.That(svc.Config.Signals.ToDictionary(m => m.Id, m => Shown(svc, m.Id)), Is.EqualTo(masts), "every mast shows what it did, held or not");
            Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Thrown), "the turnout keeps its known position");
        });
    }

    [Test]
    public async Task Apply_AddTurnout_IsUnknown_NoCommandSent() {
        await using var svc = await Started();
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed), "start-up set");
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts,
            Json("""{ "id": "t2", "connection": "sim", "address": 2, "startup": "thrown" }"""))));

        Assert.Multiple(() => {
            Assert.That(svc.State.TurnoutPosition("t2"), Is.EqualTo(DCCTurnoutState.Unknown));
            Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed), "an unchanged turnout keeps its position");
            Assert.That(Commands(events), Is.Empty, "nothing reached the hardware");
            Assert.That(Events<SignalChanged>(events), Is.Empty);
            Assert.That(svc.Config.Turnouts.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
        });
    }

    /// <summary>Review Focus 3: a renamed block that a mast's rules read. Every mast keeps its aspect and nothing is sent;
    /// the held mast stays held; the rewritten binding follows the block under its new id.</summary>
    [Test]
    public async Task Apply_RenameBlock_MastsKeepAspect_NoSend_HeldStaysHeld() {
        await using var svc = await Started();
        await svc.SetSimBlockAsync("B", true);
        await WaitUntil(() => svc.State.Block("B") == true, "B occupied");
        await Settled(svc);
        await svc.SetSignalAsync("B-end", "Approach").WaitAsync(Wait);
        await Settled(svc);
        string[] masts = ["before-A", "A-end", "B-end", "C-end", "D-end", "E-end"];
        var before = masts.ToDictionary(m => m, m => Shown(svc, m));
        Assert.That(before["A-end"].Aspect, Is.EqualTo("Stop"));
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B2")));

        Assert.Multiple(() => {
            Assert.That(masts.ToDictionary(m => m, m => Shown(svc, m)), Is.EqualTo(before), "every mast keeps its aspect");
            Assert.That(Shown(svc, "B-end"), Is.EqualTo(((string?)"Approach", true, true)), "the held mast stays held");
            Assert.That(Commands(events), Is.Empty, "nothing sent");
            Assert.That(Events<SignalChanged>(events), Is.Empty);
            Assert.That(Events<BlockChanged>(events), Is.Empty, "the renamed block's state moved with it");
            Assert.That(svc.State.Block("B2"), Is.True);
            Assert.That(svc.State.Block("B"), Is.Null);
            Assert.That(svc.ExplainSignal("A-end").Slots["next"], Does.StartWith("B2 ="));
        });

        await svc.SetSimBlockAsync("B2", false);
        await WaitUntil(() => svc.State.Block("B2") == false, "B2 clear");
        await Settled(svc);
        Assert.That(svc.ExplainSignal("A-end").Aspect, Is.EqualTo("Clear"), "the rewritten binding reads the block");
    }

    [Test]
    public async Task Apply_RemoveConnection_DisconnectsIt_OthersUntouched() {
        var config = Abcd();
        config = config with {
            Connections = [.. config.Connections, new ConnectionConfig { Name = "simX", Plugin = "Simulator" }],
            Sensors = [.. config.Sensors, new SensorConfig("X-occ", "simX", 7, null)],
            Blocks = [.. config.Blocks, new BlockConfig("X", ["X-occ"])]
        };
        await using var svc = await Started(config);
        var simX = svc.Connections["simX"];
        var sim = svc.Connections["sim"];
        var simB = svc.Connections["simB"];
        Assert.That(svc.State.Block("X"), Is.False);
        var events = Record(svc);

        await Apply(svc, Edit(svc,
            new ConfigEdit.Remove(ConfigKind.Blocks, "X"),
            new ConfigEdit.Remove(ConfigKind.Sensors, "X-occ"),
            new ConfigEdit.Remove(ConfigKind.Connections, "simX")));

        Assert.Multiple(() => {
            Assert.That(simX.State, Is.EqualTo(ConnectionState.Disconnected));
            Assert.That(svc.Connections.ContainsKey("simX"), Is.False);
            Assert.That(svc.State.Connection("simX"), Is.EqualTo(ConnectionState.Disconnected));
            Assert.That(svc.Connections["sim"], Is.SameAs(sim));
            Assert.That(svc.Connections["simB"], Is.SameAs(simB));
            Assert.That((sim.State, simB.State), Is.EqualTo((ConnectionState.Connected, ConnectionState.Connected)));
            Assert.That(Events<ConnectionStateChanged>(events).Select(c => c.Connection), Is.All.EqualTo("simX"));
            Assert.That(svc.State.Block("X"), Is.Null);
            Assert.That(Events<SignalChanged>(events), Is.Empty);
        });
    }

    [Test]
    public async Task Apply_ChangeConnection_StopOnDisconnect_StopsItsLocos() {
        var config = Abcd();
        config = config with {
            Connections = [.. config.Connections, new ConnectionConfig { Name = "simX", Plugin = "Simulator", StopOnDisconnect = true }],
            Locos = [new LocoConfig("L1", 3, "simX"), new LocoConfig("L2", 4, "sim")]
        };
        await using var svc = await Started(config);
        var old = svc.Connections["simX"];
        await svc.SetLocoSpeedAsync("L1", 40, DCCDirection.Forward).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("L2", 30, DCCDirection.Forward).WaitAsync(Wait);
        var address = new DCCAddress(3, DCCAddressType.Short);
        Assert.That(svc.State.Loco("simX", address)?.Speed, Is.EqualTo(40));
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Connections, "simX",
            Json("""{ "id": "simX", "plugin": "Simulator", "stopOnDisconnect": true, "options": { "throwDelayMs": "5" } }"""))));

        var renewed = svc.Connections["simX"];
        Assert.Multiple(() => {
            Assert.That(Events<LocoStateChanged>(events).Select(l => (l.EntityId, l.Speed)), Is.EqualTo(new[] { ((string?)"L1", 0) }),
                "its loco was stopped; the other connection's was not");
            Assert.That(svc.State.Loco("simX", address)?.Speed, Is.EqualTo(0));
            Assert.That(old.State, Is.EqualTo(ConnectionState.Disconnected));
            Assert.That(renewed, Is.Not.SameAs(old));
            Assert.That(renewed.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(svc.State.Connection("simX"), Is.EqualTo(ConnectionState.Connected));
        });
    }

    /// <summary>Review Focus 2: an edit while a feedback turnout's command is in flight. It is unknown afterwards (never
    /// reported as known), nothing is commanded, and its feedback then settles it as usual.</summary>
    [Test]
    public async Task Apply_WhileTurnoutInTravel_ResultIsUnknownThenFeedbackSettles() {
        var config = Abcd();
        config = config with {
            Sensors = [.. config.Sensors, new SensorConfig("t1-fb", "sim", 20, null)],
            Turnouts = [new TurnoutConfig("t1", "sim", 1, Startup: "none", Feedback: "t1-fb")]
        };
        var time = new CountingTimeProvider();
        await using var svc = await Started(config, time);
        time.Advance(TimeSpan.FromMilliseconds(500));      // the start-up sensor read settles: closed
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Unknown, "t1 in travel");
        await Settled(svc);
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "connection": "sim", "address": 2 }"""))));

        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));
        Assert.That(svc.ExplainSignal("A-end").Aspect, Is.EqualTo("Stop"), "a mast reading it reads unknown");
        time.Advance(TurnoutTracker.FeedbackTimeout);       // the old command's travel time runs out: nothing changes
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));

        svc.Connections["sim"].GetService<ISimulatorControl>().SetSensor(20, true);   // the points arrive
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown), "not before the settle time");
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Thrown, "t1 thrown by feedback");

        Assert.That(Events<TurnoutChanged>(events), Is.Empty, "no turnout was commanded");
        Assert.That(Events<TurnoutPositionChanged>(events).Select(p => p.State), Is.EqualTo(new[] { DCCTurnoutState.Thrown }));
    }

    /// <summary>Review Focus 2: an edit while a connection is Faulted. Nothing is sent to it (no mast clears), and its masts
    /// are sent once it is Connected again.</summary>
    [Test]
    public async Task Apply_WhileConnectionFaulted_NothingSentUntilConnected() {
        var config = Abcd();
        var lamps = $"lamps{Guid.NewGuid():N}";
        config = config with {
            Connections = [.. config.Connections, new ConnectionConfig { Name = lamps, Plugin = "LampFake" }],
            Signals = config.Signals.Select(m => m.Id != "A-end" ? m : m with { Heads = m.Heads.Select(h => h with { Connection = lamps }).ToArray() })
                .ToArray()
        };
        var lampTime = new CountingTimeProvider();
        LampFakeFactory.Times[lamps] = lampTime;
        await using var svc = await Started(config);
        var (fake, lights) = LampFakeFactory.Made[lamps];
        fake.Fault(new IOException("unplugged"));
        await WaitUntil(() => svc.State.Connection(lamps) == ConnectionState.Faulted, "faulted");
        await Settled(svc);
        Assert.That(svc.ExplainSignal("before-A").Aspect, Is.EqualTo("Approach"), "A-end is out of step: before-A reads its stop");
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Signals, MastX(lamps))));

        Assert.Multiple(() => {
            Assert.That(Enumerable.Range(201, 6).Select(lights.Light), Is.All.Null, "nothing reached the faulted connection");
            Assert.That(Shown(svc, "X"), Is.EqualTo(((string?)"Clear", false, false)));
            Assert.That(svc.State.Mast("X"), Is.Null);
            Assert.That(svc.ExplainSignal("A-end").InStep, Is.False);
            Assert.That(svc.ExplainSignal("before-A").Aspect, Is.EqualTo("Approach"), "no mast clears");
            Assert.That(Events<SignalChanged>(events), Is.Empty);
        });

        await WaitUntil(() => lampTime.TimersCreated >= 1, "reconnect delay armed");
        lampTime.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => svc.ExplainSignal("X").InStep && svc.ExplainSignal("A-end").InStep, "sent on Connected");
        await Settled(svc);

        Assert.Multiple(() => {
            Assert.That(Events<SignalChanged>(events).Where(s => s.MastId == "X").Select(s => s.Aspect), Is.EqualTo(new[] { "Clear" }));
            Assert.That((lights.Light(203), lights.Light(204)), Is.EqualTo(((bool?)true, (bool?)true)), "top green, bottom red");
            Assert.That(svc.ExplainSignal("before-A").Aspect, Is.EqualTo("Clear"));
        });
    }

    [Test]
    public async Task Apply_AddMastWithRules_EvaluatedAndSent() {
        await using var svc = await Started();
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Signals, MastX("sim"))));

        Assert.Multiple(() => {
            Assert.That(Shown(svc, "X"), Is.EqualTo(((string?)"Clear", false, true)));
            Assert.That(svc.State.Mast("X"), Is.EqualTo("Clear"));
            Assert.That((svc.State.Light("sim", 203), svc.State.Light("sim", 204)), Is.EqualTo(((bool?)true, (bool?)true)));
            Assert.That(Events<SignalChanged>(events).Select(s => s.MastId), Is.EqualTo(new[] { "X" }), "only the new mast is sent");
        });

        await svc.SetSimBlockAsync("E", true);
        await WaitUntil(() => svc.State.Block("E") == true, "E occupied");
        await Settled(svc);
        Assert.That(svc.ExplainSignal("X").Aspect, Is.EqualTo("Stop"), "its rules run");
    }

    [Test]
    public async Task Apply_RenameConnection_SameInstance_EntitiesCarry() {
        await using var svc = await Started();
        var simB = svc.Connections["simB"];
        await svc.SetSimBlockAsync("B", true);
        await WaitUntil(() => svc.State.Block("B") == true, "B occupied");
        await Settled(svc);
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Rename(ConfigKind.Connections, "simB", "simB2")));

        Assert.Multiple(() => {
            Assert.That(svc.Connections["simB2"], Is.SameAs(simB), "not reconnected");
            Assert.That(svc.Connections.ContainsKey("simB"), Is.False);
            Assert.That(svc.State.Connection("simB2"), Is.EqualTo(ConnectionState.Connected));
            Assert.That(svc.State.Sensor("simB2", 2), Is.True);
            Assert.That(svc.State.Block("B"), Is.True);
            Assert.That(Events<ConnectionStateChanged>(events), Is.Empty);
            Assert.That(Events<BlockChanged>(events), Is.Empty);
            Assert.That(Events<SignalChanged>(events), Is.Empty);
        });

        await svc.SetSimBlockAsync("B", false);
        await WaitUntil(() => svc.State.Block("B") == false, "B clear, through the renamed connection");
        await Settled(svc);
        Assert.That(Events<SensorChanged>(events).Select(s => s.Connection), Is.EqualTo(new[] { "simB2" }), "its events carry the new id");
        Assert.That(svc.ExplainSignal("A-end").Aspect, Is.EqualTo("Clear"));
    }

    [Test]
    public async Task ResetTurnouts_SetsStartupStates_OneConnectionOnly() {
        var config = Abcd();
        config = config with { Turnouts = [.. config.Turnouts, new TurnoutConfig("t2", "simB", 2, Startup: "thrown"), new TurnoutConfig("t3", "simB", 3, Startup: "none")] };
        await using var svc = await Started(config);
        Assert.That((svc.State.TurnoutPosition("t1"), svc.State.TurnoutPosition("t2")), Is.EqualTo((DCCTurnoutState.Closed, DCCTurnoutState.Thrown)));
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await svc.SetTurnoutAsync("t2", DCCTurnoutState.Closed).WaitAsync(Wait);
        await svc.SetTurnoutAsync("t3", DCCTurnoutState.Thrown).WaitAsync(Wait);
        var events = Record(svc);

        await svc.ResetTurnoutsAsync("SIMB", CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(Events<TurnoutChanged>(events).Select(t => (t.Connection, t.Address, t.State)),
                Is.EqualTo(new[] { ("simB", 2, DCCTurnoutState.Thrown) }), "only simB's turnouts with a start-up state");
            Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Thrown));
            Assert.That(svc.State.TurnoutPosition("t2"), Is.EqualTo(DCCTurnoutState.Thrown));
            Assert.That(svc.State.TurnoutPosition("t3"), Is.EqualTo(DCCTurnoutState.Thrown));
        });

        await svc.ResetTurnoutsAsync(null, CancellationToken.None).WaitAsync(Wait);
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed));
        Assert.ThrowsAsync<UnknownEntityException>(() => svc.ResetTurnoutsAsync("nope", CancellationToken.None));
    }

    [Test]
    public async Task Apply_PublishesConfigChanged() {
        await using var svc = await Started();
        var events = Record(svc);
        var outcome = Edit(svc,
            new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B2"),
            new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "connection": "sim", "address": 2 }""")));

        await Apply(svc, outcome);

        var changed = Events<ConfigChanged>(events);
        Assert.That(changed, Has.Length.EqualTo(1));
        Assert.That(changed[0].Kinds, Is.EquivalentTo(new[] { "blocks", "signals", "turnouts" }), "A-end's rules name B");
        Assert.That(changed[0].Renames, Is.EqualTo(outcome.Renames));
        Assert.That(svc.Config, Is.SameAs(outcome.Next));
    }

    /// <summary>The caller's token is cancelled while the apply connects a new connection, after the swap: the apply still
    /// finishes (the new engine starts and drives the new mast), and a hold afterwards completes.</summary>
    [Test]
    public async Task Apply_CancelledWhileConnecting_StillFinishes_HoldCompletes() {
        await using var svc = await Started();
        using var cts = new CancellationTokenSource();
        svc.EventRaised += (_, e) => {
            if (e is ConnectionStateChanged { Connection: "simX", State: ConnectionState.Connected }) cts.Cancel();
        };
        var outcome = Edit(svc,
            new ConfigEdit.Add(ConfigKind.Connections, Json("""{ "id": "simX", "plugin": "Simulator" }""")),
            new ConfigEdit.Add(ConfigKind.Signals, MastX("simX")));

        try {
            await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, cts.Token).WaitAsync(Wait);
        } catch (OperationCanceledException) {
            // either outcome is fine for the caller; what matters is the state left behind
        }
        await Settled(svc);

        Assert.That(cts.IsCancellationRequested, Is.True, "cancelled during the connect");
        Assert.That(svc.Connections["simX"].State, Is.EqualTo(ConnectionState.Connected));
        Assert.That(Shown(svc, "X"), Is.EqualTo(((string?)"Clear", false, true)), "the new engine started and sent X");
        await svc.SetSignalAsync("X", "Stop").WaitAsync(Wait);
        Assert.That(Shown(svc, "X"), Is.EqualTo(((string?)"Stop", true, true)));
        await svc.ReleaseSignalAsync("X").WaitAsync(Wait);
        Assert.That(Shown(svc, "X"), Is.EqualTo(((string?)"Clear", false, true)));
    }

    [Test]
    public async Task Apply_TwoAtOnce_RunOneAfterTheOther() {
        await using var svc = await Started();
        var first = Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "connection": "sim", "address": 2 }""")));
        var second = ConfigEdits.Apply(first.Next, [new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t3", "connection": "sim", "address": 3 }"""))]);

        await Task.WhenAll(svc.ApplyConfigAsync(first.Next, first.Renames, first.Identity, CancellationToken.None),
            svc.ApplyConfigAsync(second.Next, second.Renames, second.Identity, CancellationToken.None)).WaitAsync(Wait);
        await Settled(svc);

        Assert.That(svc.Config.Turnouts.Select(t => t.Id), Is.EquivalentTo(new[] { "t1", "t2", "t3" }).Or.EquivalentTo(new[] { "t1", "t2" }));
        Assert.That(svc.ExplainSignal("A-end").Aspect, Is.EqualTo("Clear"));
    }

    // ---- while a connection opens ------------------------------------------------------------

    private static ConfigEdit AddLampConnection(string id) =>
        new ConfigEdit.Add(ConfigKind.Connections, Json($$"""{ "id": "{{id}}", "plugin": "LampFake" }"""));

    /// <summary>A slow open (a network command station) must not freeze the signals: they follow the blocks and a hold
    /// completes while it is still opening. The new connection's own mast is sent once it is Connected.</summary>
    [Test]
    public async Task Apply_WhileNewConnectionOpens_SignalsFollow_HoldCompletes() {
        await using var svc = await Started();
        var slow = $"slow{Guid.NewGuid():N}";
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LampFakeFactory.Setup[slow] = c => c.HoldOpen = release.Task;
        var outcome = Edit(svc, AddLampConnection(slow), new ConfigEdit.Add(ConfigKind.Signals, MastX(slow)));

        var apply = svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None);
        try {
            await WaitUntil(() => LampFakeFactory.Made.TryGetValue(slow, out var made) && made.Connection.OpenCalls == 1, "opening");
            await svc.SetSimBlockAsync("B", true);
            await WaitUntil(() => svc.State.Mast("A-end") == "Stop", "A-end follows block B while the connection opens");
            await svc.SetSignalAsync("B-end", "Stop").WaitAsync(Wait);
            Assert.That(Shown(svc, "B-end"), Is.EqualTo(((string?)"Stop", true, true)));
            Assert.That(Shown(svc, "X").InStep, Is.False, "nothing reached the connection that is still opening");
            Assert.That(apply.IsCompleted, Is.False, "still opening");
        } finally {
            release.TrySetResult();
        }
        await apply.WaitAsync(Wait);

        Assert.That(Shown(svc, "X"), Is.EqualTo(((string?)"Clear", false, true)), "sent by the time the apply completes");
        Assert.That(LampFakeFactory.Made[slow].Lights.Light(203), Is.True);
    }

    /// <summary>A step that throws after the swap is reported, but the new engine still runs: signals aren't left frozen.</summary>
    [Test]
    public async Task Apply_ReconfigureThrows_EngineStillStarts() {
        await using var svc = await Started();
        var outcome = Edit(svc, new ConfigEdit.Add(ConfigKind.Locos, Json("""{ "id": "L9", "address": 9, "connection": "sim" }""")));
        svc.Reconfiguring = () => throw new InvalidOperationException("injected reconfigure failure");

        Assert.That(async () => await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait),
            Throws.InvalidOperationException.With.Message.Contains("injected reconfigure failure"));

        await svc.SetSimBlockAsync("B", true);
        await WaitUntil(() => svc.State.Mast("A-end") == "Stop", "A-end follows block B");
        await svc.SetSignalAsync("B-end", "Stop").WaitAsync(Wait);
        Assert.That(Shown(svc, "B-end"), Is.EqualTo(((string?)"Stop", true, true)));
    }

    /// <summary>An e-stop while a changed connection is closed and not yet made again: its failure is reported, not skipped.</summary>
    [Test]
    public async Task EStop_WhileConnectionIsReopened_ReportsItFailed() {
        var name = $"lamps{Guid.NewGuid():N}";
        var config = Abcd();
        config = config with {
            Connections = [.. config.Connections, new ConnectionConfig { Name = name, Plugin = "LampFake" }],
            Locos = [new LocoConfig("L1", 3, "sim")]
        };
        await using var svc = await Started(config);
        using var creating = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var events = Record(svc);
        var outcome = Edit(svc, new ConfigEdit.Update(ConfigKind.Connections, name,
            Json($$"""{ "id": "{{name}}", "plugin": "LampFake", "options": { "x": "1" } }""")));
        LampFakeFactory.Setup[name] = _ => {     // after the check, which makes one too
            creating.Set();
            release.Wait(Wait);
        };

        var apply = Task.Run(() => svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None));
        try {
            Assert.That(creating.Wait(Wait), Is.True, "closed, and being made again");
            await svc.EmergencyStopAllAsync(cutPower: false).WaitAsync(Wait);
        } finally {
            release.Set();
        }
        await apply.WaitAsync(Wait);

        Assert.That(Events<CommandFailed>(events).Where(f => f.Command == "estop").Select(f => f.Connection), Is.EqualTo(new[] { name }));
        Assert.That(Events<LocoStateChanged>(events).Select(l => l.EntityId), Does.Contain("L1"), "the other connections are stopped");
    }

    // ---- feedback and sensors ----------------------------------------------------------------

    private static readonly ConfigEdit AddLoco = new ConfigEdit.Add(ConfigKind.Locos, Json("""{ "id": "L9", "address": 9, "connection": "sim" }"""));

    /// <summary>The abcd layout with feedback on t1: sensor 20 on sim.</summary>
    private static RailwayConfig WithFeedback() {
        var config = Abcd();
        return config with {
            Sensors = [.. config.Sensors, new SensorConfig("t1-fb", "sim", 20, null)],
            Turnouts = [new TurnoutConfig("t1", "sim", 1, Startup: "normal", Feedback: "t1-fb")]
        };
    }

    private static async Task<RailwayService> StartedWithFeedback(CountingTimeProvider time) {
        var svc = await Started(WithFeedback(), time);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
        await Settled(svc);
        return svc;
    }

    /// <summary>An unrelated edit between the points arriving and the sensor settling: the position still settles.</summary>
    [Test]
    public async Task Apply_WhileFeedbackSettles_PositionStillSettles() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        svc.Connections["sim"].GetService<ISimulatorControl>().SetSensor(20, true);   // arrived; settling
        var events = Record(svc);

        await Apply(svc, Edit(svc, AddLoco));

        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown), "not before it has settled");
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Thrown, "t1 thrown by feedback");
        Assert.That(Events<TurnoutChanged>(events), Is.Empty, "nothing was commanded");
    }

    /// <summary>A new turnout whose feedback sensor is known already: it settles from the known value, and a reset agrees.</summary>
    [Test]
    public async Task Apply_AddTurnoutOnKnownFeedback_ResetTurnouts_NoMismatch() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        var events = Record(svc);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts,
            Json("""{ "id": "t2", "connection": "sim", "address": 2, "startup": "normal", "feedback": "t1-fb" }"""))));
        Assert.That(svc.State.TurnoutPosition("t2"), Is.EqualTo(DCCTurnoutState.Unknown), "a new turnout starts unknown");
        Assert.That(Commands(events), Is.Empty);
        await svc.ResetTurnoutsAsync(null, CancellationToken.None).WaitAsync(Wait);
        time.Advance(TurnoutTracker.FeedbackTimeout);

        await WaitUntil(() => svc.State.TurnoutPosition("t2") == DCCTurnoutState.Closed, "t2 closed by feedback");
        Assert.That(Events<TurnoutFeedbackMismatch>(events), Is.Empty);
    }

    /// <summary>Moving a turnout's feedback sensor to another input: what the old input said no longer counts.</summary>
    [Test]
    public async Task Apply_ReaddressFeedbackSensor_TurnoutUnknown_MastStops() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        Assert.That(svc.ExplainSignal("A-end").Aspect, Is.EqualTo("Clear"));

        await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Sensors, "t1-fb", Json("""{ "id": "t1-fb", "connection": "sim", "number": 55 }"""))));

        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));
        Assert.That(svc.State.Mast("A-end"), Is.EqualTo("Stop"));
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "the new input, read by the apply, settles it");
    }

    /// <summary>A sensor that is added, or given another input, is read once by the apply; nothing is sent to the hardware.</summary>
    [Test]
    public async Task Apply_AddOrReaddressSensor_IsRead_BlockKnownAtOnce() {
        await using var svc = await Started();
        var events = Record(svc);

        await Apply(svc, Edit(svc,
            new ConfigEdit.Add(ConfigKind.Sensors, Json("""{ "id": "N-occ", "connection": "sim", "number": 77 }""")),
            new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "N", "sensors": ["N-occ"] }"""))));
        Assert.That(svc.State.Block("N"), Is.False, "the new sensor was read");
        Assert.That(Commands(events), Is.Empty);

        await Apply(svc, Edit(svc,
            new ConfigEdit.Rename(ConfigKind.Connections, "sim", "simA"),
            new ConfigEdit.Update(ConfigKind.Sensors, "N-occ", Json("""{ "id": "N-occ", "connection": "simA", "number": 76 }"""))));
        Assert.That(svc.State.Sensor("simA", 76), Is.False, "the re-addressed sensor was read, on a connection renamed in the same edit");
        Assert.That(svc.State.Block("N"), Is.False);
        Assert.That(Commands(events), Is.Empty);
    }

    // ---- edits while a feedback turnout is in travel -----------------------------------------

    private static void SetSensor(RailwayService svc, int number, bool active) =>
        svc.Connections["sim"].GetService<ISimulatorControl>().SetSensor(number, active);

    private static ConfigEdit FeedbackInput(int number) =>
        new ConfigEdit.Update(ConfigKind.Sensors, "t1-fb", Json($$"""{ "id": "t1-fb", "connection": "sim", "number": {{number}} }"""));

    /// <summary>t1 at rest closed, then commanded thrown: its sensor (20) still reads closed.</summary>
    private static async Task<RailwayService> StartedInTravel(CountingTimeProvider time) {
        var svc = await StartedWithFeedback(time);
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Settled(svc);
        Assert.That(svc.State.Mast("A-end"), Is.EqualTo("Stop"), "in travel");
        return svc;
    }

    /// <summary>Lets any settle finish: t1 must still be unknown and the mast over it at stop.</summary>
    private static async Task AssertStaysUnknown(RailwayService svc, CountingTimeProvider time) {
        time.Advance(TimeSpan.FromMilliseconds(500));
        await Settled(svc);
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));
        Assert.That(svc.State.Mast("A-end"), Is.EqualTo("Stop"));
    }

    private static async Task AssertSettlesThrown(RailwayService svc, CountingTimeProvider time) {
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Thrown, "t1 thrown by feedback");
    }

    /// <summary>The apply reads the new input once; what it reads is no report of the move, also when the old input had just
    /// reported it (and was settling). A change on the new input is.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Apply_InTravel_FeedbackReaddressed_UnknownUntilNewInputChanges(bool arriving) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        if (arriving) SetSensor(svc, 20, true);

        await Apply(svc, Edit(svc, FeedbackInput(55)));
        Assert.That(svc.State.Sensor("sim", 55), Is.False, "the read still updates the sensor");
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, 55, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>After the re-address a command is the other way out: the new input agrees for the whole travel time.</summary>
    [Test]
    public async Task Apply_InTravel_FeedbackReaddressed_NewCommandResolves() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        await Apply(svc, Edit(svc, FeedbackInput(55)));
        await AssertStaysUnknown(svc, time);

        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
        time.Advance(TurnoutTracker.FeedbackTimeout);

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed: commanded, and its sensor agrees");
    }

    /// <summary>Removing a turnout in travel and adding it again (its id, or another id at its address; in one edit or with
    /// others between) doesn't make the sensor's old value its position.</summary>
    [TestCase("t2", false)]
    [TestCase("t2", true)]
    [TestCase("t3", false)]
    [TestCase("t3", true)]
    public async Task Apply_InTravel_RemovedAndAddedAgain_UnknownUntilSensorChanges(string id, bool oneEdit) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        static ConfigEdit Add(string id) => new ConfigEdit.Add(ConfigKind.Turnouts,
            Json($$"""{ "id": "{{id}}", "connection": "sim", "address": 2, "feedback": "t1-fb" }"""));
        ConfigEdit remove = new ConfigEdit.Remove(ConfigKind.Turnouts, "t2");
        await Apply(svc, Edit(svc, Add("t2")));
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t2") == DCCTurnoutState.Closed, "t2 closed by feedback");
        await svc.SetTurnoutAsync("t2", DCCTurnoutState.Thrown).WaitAsync(Wait);

        if (oneEdit) await Apply(svc, Edit(svc, remove, Add(id)));
        else {
            await Apply(svc, Edit(svc, remove));
            await Apply(svc, Edit(svc, AddLoco));
            await Apply(svc, Edit(svc, Add(id)));
        }
        time.Advance(TimeSpan.FromMilliseconds(500));
        await Settled(svc);
        Assert.That(svc.State.TurnoutPosition(id), Is.EqualTo(DCCTurnoutState.Unknown));

        SetSensor(svc, 20, true);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition(id) == DCCTurnoutState.Thrown, "thrown by feedback");
    }

    /// <summary>The sensor reported while the turnout was out of the config: that is news, so adding it again settles from it.</summary>
    [Test]
    public async Task Apply_InTravel_Removed_SensorChanges_AddedAgain_Settles() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        var config = svc.Config;
        var without = config with { Turnouts = [], Signals = config.Signals.Where(m => m.Id is not ("A-end" or "before-A")).ToList() };
        await svc.ApplyConfigAsync(without, [], TextIdentity.Of(svc.Config, without), CancellationToken.None).WaitAsync(Wait);
        SetSensor(svc, 20, true);

        await svc.ApplyConfigAsync(config, [], TextIdentity.Of(svc.Config, config), CancellationToken.None).WaitAsync(Wait);

        await AssertSettlesThrown(svc, time);
    }

    /// <summary>An edit that reopens the sensor's connection: the read on Connected is no report of the move either.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Apply_InTravel_ConnectionReopened_UnknownUntilSensorChanges(bool arriving) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        if (arriving) SetSensor(svc, 20, true);

        await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Connections, "sim",
            Json("""{ "id": "sim", "plugin": "Simulator", "options": { "throwDelayMs": "0" } }"""))));
        Assert.That(svc.State.Sensor("sim", 20), Is.False, "read after Connected");
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, 20, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>The sensor's connection removed and added again in one batch: a new connection under the same id. As a reopen,
    /// the read on Connected is no report of the move; the turnout's command stays with its points.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Apply_InTravel_ConnectionRemovedAndAddedAgain_UnknownUntilSensorChanges(bool arriving) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        if (arriving) SetSensor(svc, 20, true);
        var before = svc.Connections["sim"];

        await Apply(svc, Edit(svc, new ConfigEdit.Remove(ConfigKind.Connections, "sim"),
            new ConfigEdit.Add(ConfigKind.Connections, Json("""{ "id": "sim", "plugin": "Simulator" }"""))));
        Assert.That(svc.Connections["sim"], Is.Not.SameAs(before), "a new connection");
        Assert.That(svc.State.Sensor("sim", 20), Is.False, "read after Connected");
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, 20, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>The sensor's connection removed and another renamed into its id: t1 is on other hardware now, moved while in
    /// travel. What its new input reads is no report of the move; a change of it is.</summary>
    [Test]
    public async Task Apply_InTravel_ConnectionRemovedAndAnotherRenamedIntoItsId_UnknownUntilSensorChanges() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        var simB = svc.Connections["simB"];

        await Apply(svc, Edit(svc, new ConfigEdit.Remove(ConfigKind.Connections, "sim"), new ConfigEdit.Rename(ConfigKind.Connections, "simB", "sim")));
        Assert.That(svc.Connections["sim"], Is.SameAs(simB), "old simB kept running as sim");
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, 20, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>As on NCE: after the reopen nothing is read, then the first poll reports every input, changed or not. The
    /// value it starts from is no report of the move; the next change is.</summary>
    [Test]
    public async Task Apply_InTravel_ConnectionReopened_FirstPollIsNotAChange() {
        var hw = $"hw{Guid.NewGuid():N}";
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
            Sensors = [new SensorConfig("t1-fb", hw, 20, null)],
            Turnouts = [new TurnoutConfig("t1", hw, 1, Startup: "none", Feedback: "t1-fb")]
        };
        var time = new CountingTimeProvider();
        await using var svc = new RailwayService(config, Plugins(), Logger.None, time);
        await svc.StartAsync().WaitAsync(Wait);
        void Poll(bool active) => SensorFakeFactory.Made[hw].Connection.Publish(new SensorChanged(hw, 20, active));
        Poll(false);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);

        var outcome = Edit(svc, new ConfigEdit.Update(ConfigKind.Connections, hw,
            Json($$"""{ "id": "{{hw}}", "plugin": "SensorFake", "options": { "x": "1" } }""")));
        await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait);
        Poll(false);
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));

        Poll(true);
        await AssertSettlesThrown(svc, time);
    }

    // ---- unconfirmed turnouts: any combination of edits ---------------------------------------

    private static readonly ConfigEdit ReopenSim = new ConfigEdit.Update(ConfigKind.Connections, "sim",
        Json("""{ "id": "sim", "plugin": "Simulator", "options": { "throwDelayMs": "0" } }"""));

    private static ConfigEdit T1(int address, bool feedback) => new ConfigEdit.Update(ConfigKind.Turnouts, "t1",
        Json($$"""{ "id": "t1", "connection": "sim", "address": {{address}}{{(feedback ? """, "feedback": "t1-fb" """ : "")}} }"""));

    private static async Task AssertTurnoutStaysUnknown(RailwayService svc, CountingTimeProvider time, string id) {
        time.Advance(TimeSpan.FromMilliseconds(500));
        await Settled(svc);
        Assert.That(svc.State.TurnoutPosition(id), Is.EqualTo(DCCTurnoutState.Unknown));
    }

    /// <summary>The sensor's first report doesn't end the wait, only the settle does: a second edit inside the settle time still
    /// finds the turnout unconfirmed.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_Edit_SensorReports_SecondEditInSettleTime_StaysUnknown(bool reopen) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        await Apply(svc, Edit(svc, AddLoco));
        SetSensor(svc, 20, true);

        await Apply(svc, Edit(svc, reopen ? ReopenSim : FeedbackInput(55)));
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, reopen ? 20 : 55, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>The same two edits when the second leaves the sensor alone: what it reported still counts.</summary>
    [Test]
    public async Task Unconfirmed_Edit_SensorReports_UnrelatedSecondEdit_Settles() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        await Apply(svc, Edit(svc, AddLoco));
        SetSensor(svc, 20, true);
        await Apply(svc, Edit(svc, new ConfigEdit.Remove(ConfigKind.Locos, "L9")));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>The travel time runs out while the sensor is settling: that doesn't end the wait either.</summary>
    [Test]
    public async Task Unconfirmed_TravelTimeoutWhileSettling_FeedbackReaddressed_StaysUnknown() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        time.Advance(TurnoutTracker.FeedbackTimeout - TimeSpan.FromMilliseconds(100));
        SetSensor(svc, 20, true);
        time.Advance(TimeSpan.FromMilliseconds(200));

        await Apply(svc, Edit(svc, FeedbackInput(55)));

        await AssertStaysUnknown(svc, time);
    }

    /// <summary>The wait belongs to the points: moving t1 to another address leaves it for a turnout added at the old one. t1
    /// itself still watches the sensor those points move, so it waits too.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_TurnoutReaddressed_AnotherAddedAtOldAddress_StaysUnknown(bool oneEdit) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        ConfigEdit add = new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t5", "connection": "sim", "address": 1, "feedback": "t1-fb" }"""));

        if (oneEdit) await Apply(svc, Edit(svc, T1(9, true), add));
        else {
            await Apply(svc, Edit(svc, T1(9, true)));
            await Apply(svc, Edit(svc, add));
        }

        await AssertTurnoutStaysUnknown(svc, time, "t5");
        await AssertStaysUnknown(svc, time);
        SetSensor(svc, 20, true);
        await AssertSettlesThrown(svc, time);
        Assert.That(svc.State.TurnoutPosition("t5"), Is.EqualTo(DCCTurnoutState.Thrown));
    }

    private static async Task<RailwayService> StartedWithoutFeedback(CountingTimeProvider time) {
        var svc = await Started(WithFeedback() with { Turnouts = [new TurnoutConfig("t1", "sim", 1, Startup: "normal")] }, time);
        time.Advance(TurnoutTracker.FeedbackTimeout);      // the start-up set is long done
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Settled(svc);
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Thrown), "without feedback the command is the position");
        return svc;
    }

    /// <summary>Feedback added while the points may still be moving: the old position it reads isn't trusted.</summary>
    [Test]
    public async Task Unconfirmed_FeedbackAddedInTravelTime_UnknownUntilSensorChanges() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithoutFeedback(time);

        await Apply(svc, Edit(svc, T1(1, true)));
        await AssertStaysUnknown(svc, time);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, 20, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>Feedback added once the travel time is up: the points are at rest, so what the sensor reads is the position.</summary>
    [Test]
    public async Task Unconfirmed_FeedbackAddedAfterTravelTime_SettlesFromSensor() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithoutFeedback(time);
        time.Advance(TurnoutTracker.FeedbackTimeout);

        await Apply(svc, Edit(svc, T1(1, true)));
        time.Advance(TimeSpan.FromMilliseconds(500));

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "the sensor is the truth");
    }

    /// <summary>Points commanded by address before any turnout is configured for them are in travel just the same.</summary>
    [Test]
    public async Task Unconfirmed_RawCommand_ThenTurnoutAdded_StaysUnknown() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        await svc.SetTurnoutAsync("sim:7", DCCTurnoutState.Thrown).WaitAsync(Wait);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts,
            Json("""{ "id": "t7", "connection": "sim", "address": 7, "feedback": "t1-fb" }"""))));

        await AssertTurnoutStaysUnknown(svc, time, "t7");
    }

    /// <summary>A contact that blips to the new position and falls back while the points move: the same with an edit as without
    /// (in travel the old position is never taken, and the travel time still ends in a mismatch).</summary>
    [TestCase("none")]
    [TestCase("unrelated")]
    [TestCase("reopen")]
    public async Task Unconfirmed_SensorBlips_SameWithOrWithoutEdit(string edit) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        var events = Record(svc);
        if (edit != "none") await Apply(svc, Edit(svc, edit == "reopen" ? ReopenSim : AddLoco));

        SetSensor(svc, 20, true);
        SetSensor(svc, 20, false);
        await AssertStaysUnknown(svc, time);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await AssertStaysUnknown(svc, time);

        Assert.That(Events<TurnoutFeedbackMismatch>(events).Select(m => (m.Commanded, m.Reported)),
            Is.EqualTo(new[] { (DCCTurnoutState.Thrown, DCCTurnoutState.Closed) }));
    }

    /// <summary>As the blip above, but while the turnout is out of the config.</summary>
    [Test]
    public async Task Unconfirmed_SensorBlipsWhileRemoved_StaysUnknown() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        var config = svc.Config;
        var without = config with { Turnouts = [], Signals = config.Signals.Where(m => m.Id is not ("A-end" or "before-A")).ToList() };
        await svc.ApplyConfigAsync(without, [], TextIdentity.Of(svc.Config, without), CancellationToken.None).WaitAsync(Wait);
        SetSensor(svc, 20, true);
        SetSensor(svc, 20, false);
        await svc.ApplyConfigAsync(config, [], TextIdentity.Of(svc.Config, config), CancellationToken.None).WaitAsync(Wait);

        await AssertStaysUnknown(svc, time);
    }

    /// <summary>t1 on a fake connection whose reads and live events a test controls; never read yet. Its start-up set is off.</summary>
    private static async Task<(RailwayService Service, string Connection)> StartedOnFake(CountingTimeProvider time) {
        var hw = $"hw{Guid.NewGuid():N}";
        var svc = new RailwayService(new RailwayConfig {
            Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
            Sensors = [new SensorConfig("t1-fb", hw, 20, null)],
            Turnouts = [new TurnoutConfig("t1", hw, 1, Startup: "none", Feedback: "t1-fb")]
        }, Plugins(), Logger.None, time);
        await svc.StartAsync().WaitAsync(Wait);
        return (svc, hw);
    }

    /// <summary>The service's own fake connection's inputs (checking an edit makes connections of its own).</summary>
    private static FakeSensors Inputs(RailwayService svc, string hw) => (FakeSensors)svc.Connections[hw].GetService<ISensorService>();

    /// <summary>A live report from the fake connection; completes once the service has handled it. Events are raised on the
    /// connection's event thread, in order: a marker on an unconfigured input follows it.</summary>
    private static async Task Live(RailwayService svc, string hw, int number, bool active) {
        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<RailwayEvent> seen = (_, e) => {
            if (e is SensorChanged { Number: 999 }) handled.TrySetResult();
        };
        svc.EventRaised += seen;
        try {
            var conn = (FakeConnection)svc.Connections[hw];
            Inputs(svc, hw).Set(number, active);
            conn.Publish(new SensorChanged(hw, number, active));
            conn.Publish(new SensorChanged(hw, 999, true));
            await handled.Task.WaitAsync(Wait);
        } finally {
            svc.EventRaised -= seen;
        }
    }

    private static ConfigEdit FakeSensor(string hw, string id, int number, bool add) {
        var json = Json($$"""{ "id": "{{id}}", "connection": "{{hw}}", "number": {{number}} }""");
        return add ? new ConfigEdit.Add(ConfigKind.Sensors, json) : new ConfigEdit.Update(ConfigKind.Sensors, id, json);
    }

    /// <summary>The points arrive during the edit: its own read sees the new value before the live event comes. The read
    /// alone doesn't count. On the input already watched the event does, though it repeats the value read (it differs from
    /// the value before). On an input the edit moved the feedback to, nothing was known before the read, so a repeat of it
    /// is no news: the next change is.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_EditReadsTheMoveFirst(bool readdress) {
        var time = new CountingTimeProvider();
        var (svc, hw) = await StartedOnFake(time);
        await using var _ = svc;
        await Live(svc, hw, 20, false);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        var number = readdress ? 21 : 20;
        Inputs(svc, hw).Set(number, true);      // arrived; its event is still on the way

        await Apply(svc, Edit(svc, readdress ? FakeSensor(hw, "t1-fb", 21, add: false) : FakeSensor(hw, "other", 30, add: true)));
        Assert.That(svc.State.Sensor(hw, number), Is.True, "read by the edit");
        await AssertTurnoutStaysUnknown(svc, time, "t1");

        await Live(svc, hw, number, true);
        if (readdress) {
            await AssertTurnoutStaysUnknown(svc, time, "t1");
            await Live(svc, hw, number, false);
            await Live(svc, hw, number, true);
        }
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>An input nobody has read yet (an AIU cab before its first poll): a first report that agrees with the command
    /// confirms it, one that doesn't doesn't.</summary>
    [Test]
    public async Task Unconfirmed_FirstReportOfUnreadInput_AgreeingConfirms([Values] bool agrees) {
        var time = new CountingTimeProvider();
        var (svc, hw) = await StartedOnFake(time);
        await using var _ = svc;
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Apply(svc, Edit(svc, FakeSensor(hw, "other", 30, add: true)));

        await Live(svc, hw, 20, agrees);

        if (agrees) await AssertSettlesThrown(svc, time);
        else await AssertTurnoutStaysUnknown(svc, time, "t1");
    }

    /// <summary>The first poll after a reopen: told apart from the pre-move value only when the input was known before. An input
    /// that never was stays untrusted until it changes, also when the poll agrees with the command.</summary>
    [Test]
    public async Task Unconfirmed_FirstPollAfterReopen([Values] bool knownBefore) {
        var time = new CountingTimeProvider();
        var (svc, hw) = await StartedOnFake(time);
        await using var _ = svc;
        if (knownBefore) {
            await Live(svc, hw, 20, false);
            time.Advance(TimeSpan.FromMilliseconds(500));
        }
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Connections, hw,
            Json($$"""{ "id": "{{hw}}", "plugin": "SensorFake", "options": { "x": "1" } }"""))));

        await Live(svc, hw, 20, true);

        if (!knownBefore) {
            await AssertTurnoutStaysUnknown(svc, time, "t1");
            await Live(svc, hw, 20, false);
            await Live(svc, hw, 20, true);
        }
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>Feedback taken away in travel, the turnout commanded, feedback put back: the command cleared the old wait, so
    /// once its own travel time is up the sensor counts. Put back before that, it waits for the new command.</summary>
    [Test]
    public async Task Unconfirmed_FeedbackRemoved_Commanded_PutBack_NotStuck([Values] bool inTravelTime) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        await Apply(svc, Edit(svc, T1(1, false)));
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed));
        if (!inTravelTime) time.Advance(TurnoutTracker.FeedbackTimeout);

        await Apply(svc, Edit(svc, T1(1, true)));

        if (inTravelTime) {
            await AssertStaysUnknown(svc, time);           // the sensor hasn't moved since before the command
            await svc.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
            time.Advance(TurnoutTracker.FeedbackTimeout);
        } else time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
    }

    // ---- fix round 1: edits while a connection is down, and travel times that ended agreeing ---------------------------

    private sealed record FakeRig(RailwayService Service, string Hw, CountingTimeProvider Time, CountingTimeProvider ConnectionTime) : IAsyncDisposable {
        public FakeSensors Inputs => (FakeSensors)Service.Connections[Hw].GetService<ISensorService>();
        public ValueTask DisposeAsync() => Service.DisposeAsync();

        /// <summary>The connection faults; <paramref name="nce"/>: its readings are forgotten, as an AIU's are.</summary>
        public async Task<int> Fault(bool nce) {
            var created = ConnectionTime.TimersCreated;
            ((FakeConnection)Service.Connections[Hw]).Fault(new IOException("unplugged"));
            await WaitUntil(() => Service.State.Connection(Hw) == ConnectionState.Faulted, "faulted");
            if (nce) Inputs.Clear();
            return created;
        }

        public async Task Reconnect(int created) {
            await WaitUntil(() => ConnectionTime.TimersCreated > created, "reconnect delay armed");
            ConnectionTime.Advance(ConnectionBase.Backoff[0]);
            await WaitUntil(() => Service.State.Connection(Hw) == ConnectionState.Connected, "reconnected");
            await Task.Delay(50); // the read after Connected, if any
        }
    }

    /// <summary>A SensorFake connection with its own reconnect clock, the given sensors (input → value) set from the start.</summary>
    private static async Task<FakeRig> StartFake(Func<string, RailwayConfig> config, params (int Number, bool Value)[] values) {
        var time = new CountingTimeProvider();
        var connectionTime = new CountingTimeProvider();
        var hw = $"hw{Guid.NewGuid():N}";
        SensorFakeFactory.Times[hw] = connectionTime;
        SensorFakeFactory.Setup[hw] = s => { foreach (var (n, v) in values) s.Set(n, v); };
        var svc = new RailwayService(config(hw), Plugins(), Logger.None, time);
        await svc.StartAsync().WaitAsync(Wait);
        return new FakeRig(svc, hw, time, connectionTime);
    }

    /// <summary>An edit while the connection is down moves t1's feedback to an input that read Thrown since before the
    /// command. After the reconnect neither the read nor the first report (the value from before the command) counts.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_EditWhileDown_FeedbackMovedToInputKnownBefore_StaysUnknown(bool nce) {
        await using var rig = await StartFake(hw => new RailwayConfig {
            Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
            Sensors = [new SensorConfig("t1-fb", hw, 20, null), new SensorConfig("spare", hw, 21, null)],
            Turnouts = [new TurnoutConfig("t1", hw, 1, Startup: "none", Feedback: "t1-fb")]
        }, (20, false), (21, true));
        var (svc, hw, time) = (rig.Service, rig.Hw, rig.Time);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        var created = await rig.Fault(nce);

        await Apply(svc, Edit(svc, FakeSensor(hw, "spare", 22, add: false), FakeSensor(hw, "t1-fb", 21, add: false)));
        await rig.Reconnect(created);
        Assert.That(svc.State.Sensor(hw, 21), Is.EqualTo(nce ? null : true));
        await Live(svc, hw, 21, true);      // NCE: the first poll

        await AssertTurnoutStaysUnknown(svc, time, "t1");
        await Live(svc, hw, 21, false);
        await Live(svc, hw, 21, true);
        await AssertSettlesThrown(svc, time);
    }

    /// <summary>Points commanded by address; while the connection is down an edit adds a turnout there, with feedback on an
    /// input that read Thrown since before the command.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_RawCommand_TurnoutAddedWhileDown_StaysUnknown(bool nce) {
        await using var rig = await StartFake(hw => new RailwayConfig {
            Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
            Sensors = [new SensorConfig("s7", hw, 21, null)]
        }, (21, true));
        var (svc, hw, time) = (rig.Service, rig.Hw, rig.Time);
        await svc.SetTurnoutAsync($"{hw}:7", DCCTurnoutState.Thrown).WaitAsync(Wait);
        var created = await rig.Fault(nce);

        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts,
            Json($$"""{ "id": "t7", "connection": "{{hw}}", "address": 7, "startup": "none", "feedback": "s7" }"""))));
        await rig.Reconnect(created);
        await Live(svc, hw, 21, true);

        await AssertTurnoutStaysUnknown(svc, time, "t7");
    }

    /// <summary>
    /// Feedback on a second connection (an AIU, NCE-like) while the points are on the simulator. The feedback connection
    /// faults; the turnout is commanded before or after it is back, before its first poll; edits (which change nothing
    /// about its input) come while it is down and after. The result is the same as the same history without the edits.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_FeedbackOnSecondConnection_EditsAroundALoss_SameAsWithoutEdits(bool commandAfterReconnect) {
        var positions = new List<DCCTurnoutState>();
        foreach (var edits in new[] { false, true }) {
            await using var rig = await StartFake(hw => new RailwayConfig {
                Connections = [new ConnectionConfig { Name = "sim", Plugin = "Simulator" }, new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
                Sensors = [new SensorConfig("t1-fb", hw, 20, null)],
                Turnouts = [new TurnoutConfig("t1", "sim", 1, Startup: "none", Feedback: "t1-fb")]
            }, (20, false));
            var (svc, hw, time) = (rig.Service, rig.Hw, rig.Time);
            time.Advance(TimeSpan.FromMilliseconds(500));
            await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
            var created = await rig.Fault(nce: true);
            if (edits) await Apply(svc, Edit(svc, AddLoco));
            if (!commandAfterReconnect) await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
            await rig.Reconnect(created);
            if (commandAfterReconnect) await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
            if (edits) await Apply(svc, Edit(svc, new ConfigEdit.Remove(ConfigKind.Locos, "L9")));
            await Live(svc, hw, 20, true);      // the first poll
            time.Advance(TimeSpan.FromMilliseconds(500));
            await Settled(svc);
            positions.Add(svc.State.TurnoutPosition("t1"));
        }
        Assert.That(positions[1], Is.EqualTo(positions[0]), "with the edits as without");
    }

    /// <summary>A reversal before the sensor moved, then the travel time ends with the sensor agreeing: the position is
    /// established, as without any edit, and a later edit doesn't reopen it (it is read again like any at-rest turnout).</summary>
    [TestCase("reopen")]
    [TestCase("readdress")]
    public async Task Established_AtTravelTimeout_LaterEditSettlesAgain(string edit) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "closed at the travel timeout");
        time.Advance(TimeSpan.FromSeconds(60));

        await Apply(svc, Edit(svc, edit == "reopen" ? ReopenSim : FeedbackInput(55)));
        time.Advance(TimeSpan.FromMilliseconds(500));

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "settles again");
    }

    /// <summary>A mismatch, then <c>reset turnouts</c> with the sensor already in the start-up position: known at the
    /// travel timeout, and an edit that reopens the connection later settles it again.</summary>
    [Test]
    public async Task Established_ResetAfterMismatch_ReopenSettlesAgain() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await svc.ResetTurnoutsAsync(null, CancellationToken.None).WaitAsync(Wait);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "closed after the reset");
        time.Advance(TimeSpan.FromSeconds(60));

        await Apply(svc, Edit(svc, ReopenSim));
        time.Advance(TimeSpan.FromMilliseconds(500));

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "settles again");
    }

    /// <summary>An edit that changes nothing about t1's input, while its travel time is running out with the sensor agreeing
    /// (a reversal): it is established at the timeout, as without the edit.</summary>
    [Test]
    public async Task Established_AtTravelTimeout_AcrossAnUnrelatedEdit() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
        await Apply(svc, Edit(svc, AddLoco));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));

        time.Advance(TurnoutTracker.FeedbackTimeout);

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "closed at the travel timeout");
    }

    // ---- fix round 2: what an edit reads, edits while down, travel times cut short ------------------------------------

    private static ConfigEdit UnrelatedSensor(string hw) => FakeSensor(hw, "x", 40, add: true);

    /// <summary>The edit's own read sees the move (its live event is still on the way) and the travel time ends before the
    /// event: as without the edit, a mismatch, and t1 stays unknown.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_EditReadsTheMove_TravelTimeEnds_AsWithoutTheEdit(bool edit) {
        var time = new CountingTimeProvider();
        var (svc, hw) = await StartedOnFake(time);
        await using var _ = svc;
        await Live(svc, hw, 20, false);
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        Inputs(svc, hw).Set(20, true);      // arrived; its event is still on the way
        if (edit) await Apply(svc, Edit(svc, FakeSensor(hw, "other", 30, add: true)));
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await Settled(svc);
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown), "twin is Unknown (mismatch)");
    }

    /// <summary>An edit unrelated to t1 while its connection is down: as without the edit, the reconnect read (or the NCE
    /// first poll) settles it.</summary>
    [Test]
    public async Task Unconfirmed_UnrelatedEditWhileDown_AsWithoutTheEdit([Values] bool nce) {
        var results = new List<DCCTurnoutState>();
        foreach (var edit in new[] { false, true }) {
            await using var rig = await StartFake(hw => new RailwayConfig {
                Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
                Sensors = [new SensorConfig("t1-fb", hw, 20, null)],
                Turnouts = [new TurnoutConfig("t1", hw, 1, Startup: "none", Feedback: "t1-fb")]
            }, (20, false));
            var (svc, hw, time) = (rig.Service, rig.Hw, rig.Time);
            time.Advance(TimeSpan.FromMilliseconds(500));
            await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
            await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
            var created = await rig.Fault(nce);
            if (edit) await Apply(svc, Edit(svc, UnrelatedSensor(hw)));
            if (!nce) rig.Inputs.Set(20, true);   // moved while down
            await rig.Reconnect(created);
            if (nce) await Live(svc, hw, 20, true);  // first poll
            time.Advance(TimeSpan.FromMilliseconds(500));
            await Settled(svc);
            results.Add(svc.State.TurnoutPosition("t1"));
        }
        Assert.That(results[1], Is.EqualTo(results[0]));
    }

    /// <summary>Lost in travel, NCE reconnect, an unrelated edit before the first poll (within the travel
    /// time), first poll reports the old position. Twin: known from it, no mismatch.</summary>
    [Test]
    public async Task Unconfirmed_EditAfterReconnectBeforeFirstPoll_AsWithoutTheEdit() {
        var results = new List<(DCCTurnoutState, int)>();
        foreach (var edit in new[] { false, true }) {
            await using var rig = await StartFake(hw => new RailwayConfig {
                Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
                Sensors = [new SensorConfig("t1-fb", hw, 20, null)],
                Turnouts = [new TurnoutConfig("t1", hw, 1, Startup: "none", Feedback: "t1-fb")]
            }, (20, false));
            var (svc, hw, time) = (rig.Service, rig.Hw, rig.Time);
            var mismatches = 0;
            svc.EventRaised += (_, e) => { if (e is TurnoutFeedbackMismatch) Interlocked.Increment(ref mismatches); };
            time.Advance(TimeSpan.FromMilliseconds(500));
            await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed by feedback");
            await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
            var created = await rig.Fault(true);
            await rig.Reconnect(created);
            if (edit) await Apply(svc, Edit(svc, UnrelatedSensor(hw)));
            await Live(svc, hw, 20, false);  // first poll: not moved
            time.Advance(TimeSpan.FromMilliseconds(500));
            await Settled(svc);
            time.Advance(TurnoutTracker.FeedbackTimeout);
            await Settled(svc);
            results.Add((svc.State.TurnoutPosition("t1"), mismatches));
        }
        Assert.That(results[1], Is.EqualTo(results[0]));
    }

    // ---- fix round 3: travel times of commands given feedback later, settles shortened by an edit -------------------

    /// <summary>A turnout without feedback commanded, an edit gives it feedback within the travel time (the sensor reads the
    /// old position): the mismatch at the end of the travel time is still reported.</summary>
    [Test]
    public async Task Unconfirmed_FeedbackGivenInTravelTime_MismatchAtEnd() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithoutFeedback(time);
        var events = Record(svc);
        await Apply(svc, Edit(svc, T1(1, true)));
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await Settled(svc);
        var n = Events<TurnoutFeedbackMismatch>(events).Length;
        Assert.That(n, Is.EqualTo(1));
    }

    /// <summary>Points commanded by address alone; within the travel time an edit adds a turnout there with feedback on an
    /// input that reads the old position: the mismatch at the end of the travel time is reported.</summary>
    [Test]
    public async Task Unconfirmed_RawCommand_TurnoutWithFeedbackAddedInTravelTime_MismatchAtEnd() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithoutFeedback(time);
        var events = Record(svc);
        await svc.SetTurnoutAsync("sim:7", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Apply(svc, Edit(svc, new ConfigEdit.Add(ConfigKind.Turnouts,
            Json("""{ "id": "t7", "connection": "sim", "address": 7, "startup": "none", "feedback": "t1-fb" }"""))));
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await Settled(svc);
        Assert.That(Events<TurnoutFeedbackMismatch>(events).Select(m => m.TurnoutId), Is.EqualTo(new[] { "t7" }));
        Assert.That(svc.State.TurnoutPosition("t7"), Is.EqualTo(DCCTurnoutState.Unknown));
    }

    /// <summary>A settle running in travel, an edit shortens feedbackSettleMs, the sensor bounces back right after: as
    /// without the edit (in travel, bounced), t1 is never known.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Unconfirmed_SettleShortenedByEdit_EndsNoSooner(bool edit) {
        var time = new CountingTimeProvider();
        await using var svc = await StartedInTravel(time);
        SetSensor(svc, 20, true);
        await Settled(svc);
        time.Advance(TimeSpan.FromMilliseconds(100));
        if (edit) await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Turnouts, "t1",
            Json("""{ "id": "t1", "connection": "sim", "address": 1, "startup": "none", "feedback": "t1-fb", "feedbackSettleMs": 50 }"""))));
        time.Advance(TimeSpan.FromMilliseconds(1));
        var mid = svc.State.TurnoutPosition("t1");
        SetSensor(svc, 20, false);
        await Settled(svc);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await Settled(svc);
        Assert.That(mid, Is.EqualTo(DCCTurnoutState.Unknown));
    }

    /// <summary>NR2: t1 at rest Closed; an edit removes it; its points are commanded Closed by address, where they already
    /// are; an edit adds t1 back within the travel time. Without the edits the command finds t1 at rest and it stays
    /// Closed: so it does with them, and no mismatch is reported.</summary>
    [Test]
    public async Task NR2_RemoveCommandByAddressReAdd_Within10s_SettlesAsWithoutEdits() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        var events = Record(svc);
        var config = svc.Config;
        var without = config with { Turnouts = [], Signals = config.Signals.Where(m => m.Id is not ("A-end" or "before-A")).ToList() };
        await svc.ApplyConfigAsync(without, [], TextIdentity.Of(svc.Config, without), CancellationToken.None).WaitAsync(Wait);

        await svc.SetTurnoutAsync("sim:1", DCCTurnoutState.Closed).WaitAsync(Wait);
        time.Advance(TimeSpan.FromSeconds(1));
        await svc.ApplyConfigAsync(config, [], TextIdentity.Of(svc.Config, config), CancellationToken.None).WaitAsync(Wait);

        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Closed, "t1 closed, as without the edits");
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await Settled(svc);
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed));
        Assert.That(Events<TurnoutFeedbackMismatch>(events), Is.Empty);
    }

    /// <summary>
    /// The turnout guard model's seed 2442, distilled. t5 is commanded Closed and moved to address 2 while unconfirmed: the
    /// points there get a copy of its wait. t5 is removed; the copy stays with the points. t1 is commanded Thrown, then moved
    /// onto those points (its input now inverted). Half a second into t1's travel time its input changes to read Closed: the
    /// old copy's position, not t1's command. Within t1's travel time only Thrown may be taken, so t1 stays unknown; a
    /// change to Thrown later settles it.
    /// </summary>
    [Test]
    public async Task Seed2442_TurnoutMovedOntoPointsHoldingAnOlderWait_KeepsItsOwnCommand() {
        var time = new CountingTimeProvider();
        await using var svc = await StartedWithFeedback(time);
        SetSensor(svc, 21, true);
        await Apply(svc, Edit(svc,
            new ConfigEdit.Add(ConfigKind.Sensors, Json("""{ "id": "t5-fb", "connection": "sim", "number": 21 }""")),
            new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t5", "connection": "sim", "address": 3, "feedback": "t5-fb" }"""))));
        time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => svc.State.TurnoutPosition("t5") == DCCTurnoutState.Thrown, "t5 thrown by feedback");

        await svc.SetTurnoutAsync("t5", DCCTurnoutState.Closed).WaitAsync(Wait);
        await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Turnouts, "t5",
            Json("""{ "id": "t5", "connection": "sim", "address": 2, "feedback": "t5-fb" }"""))));
        await Apply(svc, Edit(svc, new ConfigEdit.Remove(ConfigKind.Turnouts, "t5")));
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await Apply(svc, Edit(svc, new ConfigEdit.Update(ConfigKind.Turnouts, "t1",
            Json("""{ "id": "t1", "connection": "sim", "address": 2, "feedback": "t1-fb", "feedbackInvert": true }"""))));

        SetSensor(svc, 20, true); // reads Closed
        await AssertStaysUnknown(svc, time);
        time.Advance(TurnoutTracker.FeedbackTimeout);
        await AssertStaysUnknown(svc, time);

        SetSensor(svc, 20, false); // reads Thrown
        await AssertSettlesThrown(svc, time);
    }
}
