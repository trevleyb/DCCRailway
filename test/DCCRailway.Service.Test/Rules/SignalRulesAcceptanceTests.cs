using System.Collections.Concurrent;
using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Rules;

/// <summary>Light outputs that record what they are sent, and fail like hardware while the connection isn't Connected.</summary>
public sealed class FakeLights(FakeConnection connection) : ILightService {
    private readonly ConcurrentDictionary<int, bool> _lights = new();

    public bool? Light(int address) => _lights.TryGetValue(address, out var on) ? on : null;

    /// <summary>Forgets every output, as a decoder that lost its state.</summary>
    public void Forget() => _lights.Clear();

    public Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        if (connection.State != ConnectionState.Connected) {
            throw new ConnectionUnavailableException(connection.Name, connection.State, "not connected");
        }
        _lights[address] = on;
        return Task.CompletedTask;
    }
}

/// <summary>Creates a <see cref="FakeConnection"/> offering <see cref="FakeLights"/>; tests find it by connection name.</summary>
[ConnectionPlugin("LampFake", Services = [typeof(ILightService)])]
public sealed class LampFakeFactory : IConnectionFactory {
    internal static readonly ConcurrentDictionary<string, (FakeConnection Connection, FakeLights Lights)> Made = new();
    internal static readonly ConcurrentDictionary<string, TimeProvider> Times = new();
    internal static readonly ConcurrentDictionary<string, Action<FakeConnection>> Setup = new();

    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) {
        var conn = new FakeConnection(Times.GetValueOrDefault(config.Name), config.Name);
        var lights = new FakeLights(conn);
        conn.Register<ILightService>(lights);
        if (Setup.TryGetValue(config.Name, out var setup)) setup(conn);
        Made[config.Name] = (conn, lights);
        return conn;
    }
}

/// <summary>
/// The spec's acceptance case on the Simulator: A ends at turnout t1; normal leads to B then D, thrown to C.
/// D-end and E-end have no rules and are held at Clear. B's sensor is on its own connection, simB.
/// </summary>
[TestFixture]
public class SignalRulesAcceptanceTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    // Lines of test.rules.
    private const int BlockSignalNextSignalStop = 14;
    private const int TurnoutSignalNormalNextOccupied = 20;

    // A-end's lamp addresses (fixture): top red/yellow/green 111-113, bottom 114-116.
    private const int AEndTopRed = 111, AEndTopYellow = 112, AEndTopGreen = 113, AEndBottomRed = 114;

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static async Task WaitUntil(Func<bool> condition, string because, TimeSpan? timeout = null) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > (timeout ?? Wait)) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private static RailwayService NewService(RailwayConfig config) {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        r.Register(typeof(LampFakeFactory));
        return new RailwayService(config, r, Logger.None, new CountingTimeProvider());
    }

    /// <summary>The fixture, with A-end's heads moved to a <see cref="LampFakeFactory"/> connection (unique name).</summary>
    private static (RailwayConfig Config, string Lamps) WithAEndOnFake(RailwayConfig config) {
        var lamps = $"lamps{Guid.NewGuid():N}";
        return (config with {
            Connections = [.. config.Connections, new ConnectionConfig { Name = lamps, Plugin = "LampFake" }],
            Signals = config.Signals.Select(m => m.Id != "A-end" ? m : m with { Heads = m.Heads.Select(h => h with { Connection = lamps }).ToArray() })
                .ToArray()
        }, lamps);
    }

    /// <summary>Starts the service, holds D-end and E-end at Clear and waits until the signals have settled.</summary>
    private static async Task<RailwayService> Started(RailwayConfig? config = null) {
        var svc = NewService(config ?? ConfigLoader.Load(FixturePath));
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

    private static async Task Block(RailwayService svc, string block, bool occupied) {
        await svc.SetSimBlockAsync(block, occupied);
        await Settled(svc);
    }

    private static string? Aspect(RailwayService svc, string mast) => svc.ExplainSignal(mast).Aspect;

    private static List<RailwayEvent> Record(RailwayService svc) {
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        return events;
    }

    private static SignalChanged[] SignalChanges(List<RailwayEvent> events, string mast) {
        lock (events) return events.OfType<SignalChanged>().Where(s => s.MastId == mast).ToArray();
    }

    [Test]
    public void Fixture_PassesConfigCheck() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));

        Assert.That(ConfigValidator.Check(ConfigLoader.Load(FixturePath), r).Errors, Is.Empty);
    }

    [Test]
    public async Task AllClear_AClear_BeforeAClear() {
        await using var svc = await Started();

        Assert.That(Aspect(svc, "A-end"), Is.EqualTo("Clear"));
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Clear"));
        Assert.That(Aspect(svc, "B-end"), Is.EqualTo("Clear"));
        Assert.That(Aspect(svc, "C-end"), Is.EqualTo("Clear"));
        // What reached the hardware: A-end's top green and bottom red.
        Assert.That(svc.State.Mast("A-end"), Is.EqualTo("Clear"));
        Assert.That((svc.State.Light("sim", AEndTopGreen), svc.State.Light("sim", AEndTopRed), svc.State.Light("sim", AEndBottomRed)),
            Is.EqualTo(((bool?)true, (bool?)false, (bool?)true)));
    }

    [Test]
    public async Task BOccupied_AStop_BeforeAApproach() {
        await using var svc = await Started();

        await Block(svc, "B", true);

        Assert.That(Aspect(svc, "A-end"), Is.EqualTo("Stop"));
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Approach"));
        Assert.That(svc.State.Mast("before-A"), Is.EqualTo("Approach"));
    }

    [Test]
    public async Task DOccupied_AApproach() {
        await using var svc = await Started();

        await Block(svc, "D", true);

        Assert.That(Aspect(svc, "B-end"), Is.EqualTo("Stop"));
        Assert.That(Aspect(svc, "A-end"), Is.EqualTo("Approach"));
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Clear"));
    }

    [Test]
    public async Task Thrown_CClear_MediumToClear() {
        await using var svc = await Started();

        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Thrown, "t1 thrown");
        await Settled(svc);

        Assert.That(Aspect(svc, "A-end"), Is.EqualTo("Medium to Clear"));
        Assert.That(svc.State.Mast("A-end"), Is.EqualTo("Medium to Clear"));
    }

    [Test]
    public async Task Thrown_COccupied_AStop() {
        await using var svc = await Started();
        await svc.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == DCCTurnoutState.Thrown, "t1 thrown");

        await Block(svc, "C", true);

        Assert.That(Aspect(svc, "A-end"), Is.EqualTo("Stop"));
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Approach"));
    }

    [Test]
    public async Task HoldAStop_BeforeAApproach_ReleaseRestores() {
        await using var svc = await Started();

        await svc.SetSignalAsync("A-end", "stop").WaitAsync(Wait);
        await Settled(svc);
        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Stop").And.Property("Held").True);
        Assert.That(svc.State.Mast("A-end"), Is.EqualTo("Stop"), "the hold has been sent when SetSignalAsync completes");
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Approach"));

        await svc.ReleaseSignalAsync("A-end").WaitAsync(Wait);
        await Settled(svc);
        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Clear").And.Property("Held").False);
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Clear"));
    }

    [Test]
    public async Task BSensorConnectionFault_AStop() {
        await using var svc = await Started();

        svc.Connections["simB"].GetService<ISimulatorControl>().InjectFault("unplugged");
        await WaitUntil(() => svc.State.Block("B") is null, "B unknown after the fault");
        await Settled(svc);

        Assert.That(Aspect(svc, "A-end"), Is.EqualTo("Stop"));
        Assert.That(svc.ExplainSignal("A-end").Slots["next"], Is.EqualTo("B = unknown"));
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Approach"));

        // The simulator reconnects on the real clock (first backoff step) and re-reads B's sensor.
        await WaitUntil(() => Aspect(svc, "A-end") == "Clear", "A clear again after reconnect", TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task SignalChanged_CarriesHeldAndReason() {
        await using var svc = await Started();
        var events = Record(svc);

        await Block(svc, "B", true);
        var byRules = SignalChanges(events, "A-end");
        Assert.That(byRules.Select(s => (s.Aspect, s.Held, s.Reason)),
            Is.EqualTo(new[] { ("Stop", false, (string?)$"test/turnout-signal line {TurnoutSignalNormalNextOccupied}") }));
        Assert.That(SignalChanges(events, "before-A").Select(s => s.Reason).Last(), Is.EqualTo($"test/block-signal line {BlockSignalNextSignalStop}"));

        await svc.SetSignalAsync("A-end", "Approach").WaitAsync(Wait);
        var held = SignalChanges(events, "A-end").Last();
        Assert.That((held.Aspect, held.Held, held.Reason), Is.EqualTo(("Approach", true, (string?)null)));

        // A mast without rules is always held.
        await svc.SetSignalAsync("D-end", "Approach").WaitAsync(Wait);
        Assert.That(SignalChanges(events, "D-end").Select(s => (s.Aspect, s.Held, s.Reason)), Is.EqualTo(new[] { ("Approach", true, (string?)null) }));
    }

    [Test]
    public async Task Signals_EveryMast_MastsWithoutRulesHeld() {
        await using var svc = await Started();

        var all = svc.Signals();

        Assert.That(all.Select(s => s.Mast), Is.EqualTo(new[] { "before-A", "A-end", "B-end", "C-end", "D-end", "E-end" }));
        Assert.That(all.Select(s => s.Held), Is.EqualTo(new[] { false, false, false, false, true, true }));
        Assert.That(all.Where(s => s.Held).Select(s => s.Reason), Is.All.Null);
        Assert.That(all.Select(s => s.InStep), Is.All.True);
        var aEnd = svc.ExplainSignal("A-end");
        Assert.That(aEnd.Reason, Is.EqualTo(new SignalReason("test", "turnout-signal", 22)));
        Assert.That(aEnd.Slots["turnout"], Is.EqualTo("t1 = normal"));
        Assert.That(aEnd.Slots["nextSignal"], Is.EqualTo("B-end = Clear"));
        Assert.Throws<UnknownEntityException>(() => svc.ExplainSignal("nope"));
    }

    [Test]
    public async Task SetSignal_UnknownMastOrAspect_Throws() {
        await using var svc = await Started();

        Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetSignalAsync("nope", "Stop"));
        Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetSignalAsync("A-end", "Purple"));
        Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetSignalAsync("D-end", "Purple"));
        Assert.ThrowsAsync<UnknownEntityException>(() => svc.ReleaseSignalAsync("nope"));
        Assert.That(svc.ExplainSignal("A-end").Held, Is.False);
    }

    [Test]
    public async Task RuleTable_ForBookPattern() {
        await using var svc = await Started();

        var table = svc.RuleTable("test", "block-signal");

        Assert.That(table.Columns, Is.EqualTo(new[] { "next", "nextSignal" }));
        Assert.That(table.Rows.Select(r => r.Line).Distinct(), Is.EqualTo(new int?[] { 13, 14, 15 }));
        Assert.That(table.Uncovered, Is.Empty);
        Assert.Throws<UnknownEntityException>(() => svc.RuleTable("nope", "block-signal"));
        Assert.Throws<UnknownEntityException>(() => svc.RuleTable("test", "nope"));
    }

    /// <summary>Review Focus 5: a hold sent before its connection faults survives, is re-sent (still held) when the
    /// connection recovers, and release still re-evaluates.</summary>
    [Test]
    public async Task HeldMast_ConnectionFaultAndRecover_HoldResent_ReleaseStillWorks() {
        var (config, lamps) = WithAEndOnFake(ConfigLoader.Load(FixturePath));
        var time = new CountingTimeProvider();
        LampFakeFactory.Times[lamps] = time;
        await using var svc = await Started(config);
        var (fake, lights) = LampFakeFactory.Made[lamps];
        await svc.SetSignalAsync("A-end", "Stop").WaitAsync(Wait);
        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Stop").And.Property("InStep").True);
        Assert.That(lights.Light(AEndTopRed), Is.True);
        var events = Record(svc);

        fake.Fault(new IOException("unplugged"));
        await WaitUntil(() => svc.State.Connection(lamps) == ConnectionState.Faulted, "faulted");
        await Settled(svc);
        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Stop").And.Property("Held").True.And.Property("InStep").False);
        lights.Forget();     // as if the decoder lost its state during the outage

        await WaitUntil(() => time.TimersCreated >= 1, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => svc.ExplainSignal("A-end").InStep, "held aspect re-sent on reconnect");
        await Settled(svc);

        Assert.That(SignalChanges(events, "A-end").Select(s => (s.Aspect, s.Held)), Is.EqualTo(new[] { ("Stop", true) }));
        Assert.That((lights.Light(AEndTopRed), lights.Light(AEndBottomRed), lights.Light(AEndTopGreen)),
            Is.EqualTo(((bool?)true, (bool?)true, (bool?)false)), "lamps re-driven");
        Assert.That(svc.ExplainSignal("A-end").Held, Is.True);

        await svc.ReleaseSignalAsync("A-end").WaitAsync(Wait);
        await Settled(svc);
        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Clear").And.Property("Held").False.And.Property("InStep").True);
        Assert.That(lights.Light(AEndTopGreen), Is.True);
    }

    /// <summary>Review Focus 3, later loss: a rule-driven mast sent successfully, whose connection faults later, is
    /// re-sent with its wanted aspect when the connection recovers.</summary>
    [Test]
    public async Task MastConnectionFaultsLater_ResentWithWantedAspectOnConnected() {
        var (config, lamps) = WithAEndOnFake(ConfigLoader.Load(FixturePath));
        var time = new CountingTimeProvider();
        LampFakeFactory.Times[lamps] = time;
        await using var svc = await Started(config);
        var (fake, lights) = LampFakeFactory.Made[lamps];
        await Block(svc, "D", true);
        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Approach").And.Property("InStep").True);
        var events = Record(svc);

        fake.Fault(new IOException("unplugged"));
        await WaitUntil(() => svc.State.Connection(lamps) == ConnectionState.Faulted, "faulted");
        await Settled(svc);
        Assert.That(svc.ExplainSignal("A-end").InStep, Is.False);
        lights.Forget();

        await WaitUntil(() => time.TimersCreated >= 1, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => svc.ExplainSignal("A-end").InStep, "re-sent on reconnect");
        await Settled(svc);

        Assert.That(SignalChanges(events, "A-end").Select(s => (s.Aspect, s.Held)), Is.EqualTo(new[] { ("Approach", false) }));
        Assert.That((lights.Light(AEndTopYellow), lights.Light(AEndBottomRed)), Is.EqualTo(((bool?)true, (bool?)true)));
        Assert.That(SignalChanges(events, "B-end"), Is.Empty, "masts on other connections aren't resent");
        // before-A reads A-end: while A-end is out of step it reads Stop, then follows A-end back once it is resent.
        Assert.That(SignalChanges(events, "before-A").Select(s => s.Aspect), Is.EqualTo(new[] { "Approach", "Clear" }));
    }

    /// <summary>Review Focus 3: a mast whose connection is down when rules first run keeps its wanted aspect, reports
    /// InStep=false, and is sent once its connection reaches Connected.</summary>
    [Test]
    public async Task MastConnectionDownAtStart_InStepFalse_SentOnConnected() {
        var (config, lamps) = WithAEndOnFake(ConfigLoader.Load(FixturePath));
        var time = new CountingTimeProvider();
        LampFakeFactory.Times[lamps] = time;
        LampFakeFactory.Setup[lamps] = c => c.FailOpens = 1;     // down at start
        await using var svc = await Started(config);
        var (fake, lights) = LampFakeFactory.Made[lamps];
        Assert.That(fake.State, Is.EqualTo(ConnectionState.Faulted));

        Assert.That(svc.ExplainSignal("A-end"), Has.Property("Aspect").EqualTo("Clear").And.Property("InStep").False);
        Assert.That(svc.State.Mast("A-end"), Is.Null, "nothing reached the hardware");
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Approach"), "before-A reads A-end as Stop until A-end is on the hardware");
        var events = Record(svc);

        await WaitUntil(() => time.TimersCreated >= 1, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => svc.ExplainSignal("A-end").InStep, "sent on Connected");
        await Settled(svc);

        Assert.That(SignalChanges(events, "A-end").Select(s => (s.Aspect, s.Held)), Is.EqualTo(new[] { ("Clear", false) }));
        Assert.That(Aspect(svc, "before-A"), Is.EqualTo("Clear"), "before-A follows A-end once it is sent");
        Assert.That((lights.Light(AEndTopGreen), lights.Light(AEndBottomRed)), Is.EqualTo(((bool?)true, (bool?)true)));
    }

    [Test]
    public void MastWithRulesNotBoundToARuleBookPattern_ServiceRefusesToStart_NamingEveryOne() {
        var config = ConfigLoader.Load(FixturePath);
        var plain = new SignalSystemConfig("plain", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>());
        config = config with {
            SignalSystems = [plain],
            Signals = config.Signals.Select(m => m.Id switch {
                "before-A" => m with { System = "plain" },                                                       // not a rule book
                "C-end"    => m with { Rules = new Dictionary<string, string>(m.Rules!) { ["pattern"] = "nope" } }, // not in its book
                _          => m
            }).ToArray()
        };

        var ex = Assert.Throws<InvalidOperationException>(() => NewService(config));

        Assert.That(ex!.Message, Does.Contain("before-A").And.Contain("C-end"));
        Assert.That(ex.Message, Does.Contain("but 'plain' is a signal system").And.Contain("pattern 'nope' is not in book 'test'"));
        Assert.That(ex.Message, Does.Not.Contain("A-end").And.Not.Contain("B-end"));
    }

    /// <summary>The errors <see cref="RuleConfigChecker"/> (as <c>dcc run</c> uses it) reports for <paramref name="config"/>.</summary>
    private static IReadOnlyList<string> CheckerErrors(RailwayConfig config) =>
        RuleConfigChecker.Check(config, RuleLibrary.Load(config.RuleBooks, config.BaseDirectory)).Errors;

    [Test]
    public void Service_RefusesSignalLoop() {
        var config = ConfigLoader.Load(FixturePath);
        config = config with {
            Signals = config.Signals.Select(m => m.Id switch {
                // B-end already reads D-end; now D-end reads B-end.
                "D-end" => m with { Rules = new Dictionary<string, string> { ["pattern"] = "block-signal", ["next"] = "B", ["nextSignal"] = "B-end" } },
                _       => m
            }).ToArray()
        };
        Assert.That(CheckerErrors(config), Has.Member("signals depend on each other in a loop: B-end -> D-end -> B-end"));

        var ex = Assert.Throws<InvalidOperationException>(() => NewService(config));

        Assert.That(ex!.Message, Does.Contain("loop").And.Contain("B-end -> D-end -> B-end"));
        Assert.That(ex.Message, Does.Not.Contain("A-end").And.Not.Contain("C-end"));
    }

    [Test]
    public void Service_RefusesMissingSlotBinding() {
        var config = ConfigLoader.Load(FixturePath);
        config = config with {
            Signals = config.Signals.Select(m => m.Id switch {
                "C-end" => m with { Rules = new Dictionary<string, string>(m.Rules!.Where(r => r.Key != "nextSignal")) },
                _       => m
            }).ToArray()
        };
        Assert.That(CheckerErrors(config), Has.Member("signal 'C-end': slot 'nextSignal' of pattern 'block-signal' is not bound"));

        var ex = Assert.Throws<InvalidOperationException>(() => NewService(config));

        Assert.That(ex!.Message, Does.Contain("signal 'C-end': slot 'nextSignal' of pattern 'block-signal' is not bound"));
        Assert.That(ex.Message, Does.Not.Contain("A-end").And.Not.Contain("B-end"));
    }

    /// <summary>The fixture with <paramref name="book"/> (a rule book's text) added to its rule books, from a temp file.</summary>
    private static RailwayConfig WithBook(RailwayConfig config, string book, string dir) {
        var path = Path.Combine(dir, $"{Guid.NewGuid():N}.rules");
        File.WriteAllText(path, book);
        return config with { RuleBooks = [.. config.RuleBooks, path] };
    }

    private static string TempDir() {
        var dir = Path.Combine(Path.GetTempPath(), $"dcc-rules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDir(string dir) {
        foreach (var file in Directory.GetFiles(dir)) File.Delete(file);
        Directory.Delete(dir);
    }

    [Test]
    public void Service_RefusesAspectNotInBoundBook() {
        const string typo = """
            book "typo"
            stop "Stop"
            aspects
              Clear    = top green,  bottom red
              Approach = top yellow, bottom red
              Stop     = top red,    bottom red
            pattern block-signal(next: block, nextSignal: signal)
              when next is occupied           -> Stop
              when nextSignal is not Stpo     -> Clear
              otherwise                       -> Approach
            """;
        var dir = TempDir();
        try {
            var config = WithBook(ConfigLoader.Load(FixturePath), typo, dir);
            config = config with { Signals = config.Signals.Select(m => m.Id == "B-end" ? m with { System = "typo" } : m).ToArray() };
            const string expected = "signal 'B-end': pattern 'block-signal' tests slot 'nextSignal' for 'Stpo' (line 9), " +
                                    "but signal 'D-end' uses book 'test', which has no such aspect";
            Assert.That(CheckerErrors(config), Is.EqualTo(new[] { expected }));

            var ex = Assert.Throws<InvalidOperationException>(() => NewService(config));

            Assert.That(ex!.Message, Does.Contain(expected));
        } finally {
            DeleteDir(dir);
        }
    }

    [Test]
    public void Service_RefusesAspectOfAnotherBook() {
        // B-end (book "test") tests `nextSignal is Stop`, but D-end's book calls its stop "Danger": the rule could never match.
        const string danger = """
            book "danger"
            stop "Danger"
            aspects
              Clear   = top green,  bottom red
              Caution = top yellow, bottom red
              Danger  = top red,    bottom red
            """;
        var dir = TempDir();
        try {
            var config = WithBook(ConfigLoader.Load(FixturePath), danger, dir);
            config = config with { Signals = config.Signals.Select(m => m.Id == "D-end" ? m with { System = "danger" } : m).ToArray() };
            const string expected = "signal 'B-end': pattern 'block-signal' tests slot 'nextSignal' for 'Stop' (line 14), " +
                                    "but signal 'D-end' uses book 'danger', which has no such aspect";
            Assert.That(CheckerErrors(config), Is.EqualTo(new[] { expected }));

            var ex = Assert.Throws<InvalidOperationException>(() => NewService(config));

            Assert.That(ex!.Message, Does.Contain(expected));
            Assert.That(ex.Message, Does.Not.Contain("A-end").And.Not.Contain("C-end"));
        } finally {
            DeleteDir(dir);
        }
    }

    [Test]
    public async Task StartAsync_AfterStopAsync_ThrowsObjectDisposedPromptly() {
        await using var svc = NewService(ConfigLoader.Load(FixturePath));
        await svc.StopAsync().WaitAsync(Wait);

        Assert.ThrowsAsync<ObjectDisposedException>(() => svc.StartAsync().WaitAsync(Wait));
    }

    [Test]
    public async Task StartAsync_AfterStartAndStop_ThrowsObjectDisposedPromptly() {
        await using var svc = await Started();
        await svc.StopAsync().WaitAsync(Wait);

        Assert.ThrowsAsync<ObjectDisposedException>(() => svc.StartAsync().WaitAsync(Wait));
    }
}
