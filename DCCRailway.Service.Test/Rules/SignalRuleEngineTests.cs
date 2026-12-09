using System.Collections.Concurrent;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DCCRailway.Service.Test.Rules;

[TestFixture]
public class SignalRuleEngineTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    // A small test book (not UCOR).
    private const string TestBook =
        "book \"Test\"\n" +                                       // 1
        "stop \"Stop\"\n" +                                       // 2
        "aspects\n" +                                             // 3
        "  Clear    = top green\n" +                              // 4
        "  Approach = top yellow\n" +                             // 5
        "  Stop     = top red\n" +                                // 6
        "\n" +                                                    // 7
        "pattern block-signal(next: block, nextSignal: signal)\n" + // 8
        "  when next is occupied     -> Stop\n" +                 // 9
        "  when nextSignal is Stop   -> Approach\n" +             // 10
        "  otherwise                 -> Clear\n" +                // 11
        "\n" +                                                    // 12
        "pattern end(next: block)\n" +                            // 13
        "  when next is occupied -> Stop\n" +                     // 14
        "  otherwise             -> Clear\n" +                    // 15
        "\n" +                                                    // 16
        "pattern follow(next: block, nextSignal: signal)\n" +     // 17
        "  when next is occupied   -> Stop\n" +                   // 18
        "  when nextSignal is Stop -> Stop\n" +                   // 19
        "  otherwise               -> Clear\n" +                  // 20
        "\n" +                                                    // 21
        "pattern turnout(t: turnout, next: block)\n" +            // 22
        "  when t is unknown                 -> Stop\n" +         // 23
        "  when t is normal and next is clear -> Clear\n" +       // 24
        "  otherwise                         -> Stop\n" +         // 25
        "\n" +                                                    // 26
        "pattern watch(s: signal)\n" +                            // 27
        "  when s is Halt -> Approach\n" +                        // 28
        "  otherwise      -> Clear\n";                            // 29

    // A second book whose stop aspect has a different name.
    private const string OtherBook =
        "book \"Other\"\n" +
        "stop \"Halt\"\n" +
        "aspects\n" +
        "  Proceed = top green\n" +
        "  Halt    = top red\n" +
        "\n" +
        "pattern p(next: block)\n" +
        "  when next is clear -> Proceed\n";

    private static RuleLibrary Library()
    {
        var load = RuleLibrary.FromTexts([("test.rules", TestBook), ("other.rules", OtherBook)]);
        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        return load.Library;
    }

    private static MastConfig Mast(string id, string? pattern, params (string Slot, string Id)[] bindings) =>
        Mast(id, "Test", "sim", pattern, bindings);

    private static MastConfig Mast(string id, string system, string connection, string? pattern, params (string Slot, string Id)[] bindings)
    {
        Dictionary<string, string>? rules = null;
        if (pattern != null)
        {
            rules = new Dictionary<string, string> { [MastConfig.PatternKey] = pattern };
            foreach (var (slot, bound) in bindings) rules[slot] = bound;
        }

        return new MastConfig(id, system, [new HeadConfig("top", "lamp-outputs", connection, null, null, new Dictionary<string, int> { ["red"] = 1 })], rules);
    }

    private static RailwayConfig Config(params MastConfig[] masts) => new() { Signals = masts };

    private sealed class Inputs : IRuleInputs
    {
        public ConcurrentDictionary<string, bool?> Blocks { get; } = new();
        public ConcurrentDictionary<string, DCCTurnoutState> Turnouts { get; } = new();
        public HashSet<string> Throwing { get; } = [];
        public string ThrowMessage { get; set; } = "boom";

        public bool? Block(string blockId)
        {
            if (Throwing.Contains(blockId)) throw new InvalidOperationException($"{ThrowMessage}: {blockId}");
            return Blocks.TryGetValue(blockId, out var v) ? v : null;
        }

        public DCCTurnoutState Turnout(string turnoutId) =>
            Turnouts.TryGetValue(turnoutId, out var v) ? v : DCCTurnoutState.Unknown;
    }

    private sealed record Sent(string Mast, string Aspect, SignalReason? Reason, bool Held);

    private sealed class Masts
    {
        private readonly List<Sent> _sent = [];
        public ConcurrentDictionary<string, bool> Failing { get; } = new();
        public ConcurrentDictionary<string, Func<Task>> Before { get; } = new();

        public async Task Set(string mast, string aspect, SignalReason? reason, bool held, CancellationToken ct)
        {
            if (Before.TryGetValue(mast, out var before)) await before();
            if (Failing.ContainsKey(mast)) throw new IOException($"connection down for {mast}");
            lock (_sent) _sent.Add(new Sent(mast, aspect, reason, held));
        }

        public Sent[] All { get { lock (_sent) return _sent.ToArray(); } }
        public Sent[] For(string mast) => All.Where(s => s.Mast == mast).ToArray();
        public string? Last(string mast) => For(mast).LastOrDefault()?.Aspect;
        public void Clear() { lock (_sent) _sent.Clear(); }
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly List<LogEvent> _events = [];
        public void Emit(LogEvent logEvent) { lock (_events) _events.Add(logEvent); }
        public LogEvent[] Events { get { lock (_events) return _events.ToArray(); } }
    }

    private Inputs _inputs = null!;
    private Masts _masts = null!;
    private CapturingSink _log = null!;
    private SignalRuleEngine? _engine;

    [SetUp]
    public void SetUp()
    {
        _inputs = new Inputs();
        _masts = new Masts();
        _log = new CapturingSink();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_engine != null) await _engine.DisposeAsync();
        _engine = null;
    }

    private SignalRuleEngine Engine(RailwayConfig config)
    {
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(_log).CreateLogger();
        _engine = new SignalRuleEngine(config, Library(), _inputs, _masts.Set, logger);
        return _engine;
    }

    private async Task Idle() => await _engine!.WhenIdleAsync().WaitAsync(Wait);

    private void Block(string id, bool? occupied)
    {
        _inputs.Blocks[id] = occupied;
        _engine?.Notify(new BlockChanged(id, occupied));
    }

    // A ← C (A reads C), C on B2, D on B3, X a mast without rules.
    private static RailwayConfig Line() => Config(
        Mast("A", "block-signal", ("next", "B1"), ("nextSignal", "C")),
        Mast("C", "end", ("next", "B2")),
        Mast("D", "end", ("next", "B3")),
        Mast("X", null));

    private async Task<SignalRuleEngine> StartedLine()
    {
        _inputs.Blocks["B1"] = false;
        _inputs.Blocks["B2"] = false;
        _inputs.Blocks["B3"] = false;
        var engine = Engine(Line());
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        await Idle();   // A reads C as Stop until C has been sent, then follows it
        return engine;
    }

    /// <summary>
    /// After a config apply, events wait in a backlog and reach the new engine before its start. A Connected queued then
    /// must not send a carried mast's stale aspect: the worker only starts after the start work is queued and takes the
    /// whole queue as one pass, which evaluates before it sends.
    /// </summary>
    [Test]
    public async Task Carried_ConnectedQueuedBeforeStart_SendsOnlyTheEvaluatedAspect()
    {
        _inputs.Blocks["B2"] = true; // C now reads Stop; it was carried wanting Clear, out of step
        var logger = new LoggerConfiguration().WriteTo.Sink(_log).CreateLogger();
        _engine = new SignalRuleEngine(Config(Mast("C", "end", ("next", "B2"))), Library(), _inputs, _masts.Set, logger,
            new Dictionary<string, CarriedMast> { ["C"] = new("Clear", false, null) });
        _engine.Notify(new ConnectionStateChanged("sim", ConnectionState.Faulted, null));
        _engine.Notify(new ConnectionStateChanged("sim", ConnectionState.Connected, null));

        await _engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        await Idle();

        Assert.That(_masts.For("C").Select(s => s.Aspect), Is.EqualTo(new[] { "Stop" }));
    }

    [Test]
    public async Task Start_SetsEveryRuleDrivenMast()
    {
        var engine = Engine(Line());
        _inputs.Blocks["B1"] = false;
        _inputs.Blocks["B2"] = true;
        _inputs.Blocks["B3"] = false;
        Assert.That(_masts.All, Is.Empty, "nothing is sent before start");

        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(_masts.All.Select(s => s.Mast), Is.EquivalentTo(new[] { "A", "C", "D" }), "each rule-driven mast once; X has no rules");
        Assert.That(_masts.Last("C"), Is.EqualTo("Stop"));
        Assert.That(_masts.Last("A"), Is.EqualTo("Approach"));
        Assert.That(_masts.Last("D"), Is.EqualTo("Clear"));
        Assert.That(_masts.All.All(s => !s.Held), Is.True);
        Assert.That(_masts.For("A")[0].Reason, Is.EqualTo(new SignalReason("Test", "block-signal", 10)));
    }

    [Test]
    public async Task BlockChange_UpdatesOnlyDependants()
    {
        var engine = await StartedLine();
        _masts.Clear();

        Block("B2", true);
        await Idle();

        Assert.That(_masts.All.Select(s => (s.Mast, s.Aspect)),
            Is.EquivalentTo(new[] { ("C", "Stop"), ("A", "Approach") }));

        _masts.Clear();
        Block("B3", false);     // unchanged: D is evaluated but not sent
        await Idle();
        Assert.That(_masts.All, Is.Empty);
        Assert.That(engine.Explain("D").Aspect, Is.EqualTo("Clear"));
    }

    // S0 reads S1 reads ... S19; declared in that order, so config order is the wrong evaluation order.
    private const int ChainLength = 20;

    private RailwayConfig Chain()
    {
        const int n = ChainLength;
        for (var i = 0; i < n; i++) _inputs.Blocks[$"B{i}"] = false;
        return Config(Enumerable.Range(0, n).Select(i => i == n - 1
            ? Mast($"S{i}", "end", ("next", $"B{i}"))
            : Mast($"S{i}", "follow", ("next", $"B{i}"), ("nextSignal", $"S{i + 1}"))).ToArray());
    }

    [Test]
    public async Task Chain_ChangeTowardsStop_PropagatesBackwards_InOnePass()
    {
        const int n = ChainLength;
        var engine = Engine(Chain());
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        await Idle();
        Assert.That(Enumerable.Range(0, n).Select(i => _masts.Last($"S{i}")), Is.All.EqualTo("Clear"));
        _masts.Clear();

        // Every send waits until all 20 are in flight: that only happens if one pass sends all of them.
        var inFlight = 0;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        for (var i = 0; i < n; i++)
            _masts.Before[$"S{i}"] = async () =>
            {
                if (Interlocked.Increment(ref inFlight) == n) all.TrySetResult();
                await all.Task.WaitAsync(Wait);
            };

        Block($"B{n - 1}", true);
        await Idle();

        Assert.That(all.Task.IsCompletedSuccessfully, Is.True, "all 20 masts were sent concurrently in one pass");
        for (var i = 0; i < n; i++)
        {
            Assert.That(_masts.For($"S{i}").Select(s => s.Aspect), Is.EqualTo(new[] { "Stop" }), $"S{i} sent once, Stop");
            Assert.That(engine.Explain($"S{i}").Aspect, Is.EqualTo("Stop"));
        }
    }

    [Test]
    public async Task Chain_ChangeAwayFromStop_ClearsOneSignalPerSend_EachSentOnce()
    {
        const int n = ChainLength;
        var config = Chain();
        _inputs.Blocks[$"B{n - 1}"] = true;
        var engine = Engine(config);
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        await Idle();
        Assert.That(Enumerable.Range(0, n).Select(i => _masts.Last($"S{i}")), Is.All.EqualTo("Stop"));
        _masts.Clear();

        Block($"B{n - 1}", false);
        await Idle();

        // A mast clears only once the one ahead of it is on the hardware: so the sends run from S19 back to S0.
        Assert.That(_masts.All.Select(s => (s.Mast, s.Aspect)),
            Is.EqualTo(Enumerable.Range(0, n).Reverse().Select(i => ($"S{i}", "Clear"))));
        Assert.That(engine.All().Select(e => (e.Aspect, e.InStep)), Is.All.EqualTo(("Clear", true)));
    }

    [Test]
    public async Task BouncingSensor_Coalesced_FinalAspectCorrect()
    {
        var engine = await StartedLine();
        Assert.That(_masts.For("C").Select(s => s.Aspect), Is.EqualTo(new[] { "Clear" }));

        // Park the worker in a send, so the bounce is all queued before it runs again.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _masts.Before["X"] = async () => { entered.TrySetResult(); await gate.Task.WaitAsync(Wait); };
        engine.Hold("X", "Stop");
        await entered.Task.WaitAsync(Wait);

        Block("B2", true);
        Block("B2", false);
        Block("B2", true);
        gate.SetResult();
        await Idle();

        Assert.That(_masts.Last("C"), Is.EqualTo("Stop"));
        Assert.That(_masts.For("C"), Has.Length.LessThan(3));
        Assert.That(_masts.For("C").Skip(1).Select(s => s.Aspect), Is.EqualTo(new[] { "Stop" }), "one send after the bounce");
    }

    [Test]
    public async Task Hold_DrivesDependants()
    {
        var engine = await StartedLine();
        _masts.Clear();

        engine.Hold("C", "stop");
        await Idle();

        Assert.That(_masts.For("C"), Is.EqualTo(new[] { new Sent("C", "Stop", null, true) }));
        Assert.That(_masts.Last("A"), Is.EqualTo("Approach"));
        Assert.That(engine.Explain("C"), Has.Property("Held").True.And.Property("Aspect").EqualTo("Stop"));

        // A held mast isn't driven by its rules.
        _masts.Clear();
        Block("B2", true);
        Block("B2", false);
        await Idle();
        Assert.That(_masts.For("C"), Is.Empty);
        Assert.That(engine.Explain("C").Aspect, Is.EqualTo("Stop"));

        // A mast without rules: Hold just sends.
        engine.Hold("X", "Approach");
        await Idle();
        Assert.That(_masts.For("X"), Is.EqualTo(new[] { new Sent("X", "Approach", null, true) }));

        Assert.Throws<UnknownEntityException>(() => engine.Hold("nope", "Stop"));
        Assert.Throws<UnknownEntityException>(() => engine.Hold("C", "Purple"));
    }

    [Test]
    public async Task Release_ReevaluatesMastAndDependants()
    {
        var engine = await StartedLine();
        engine.Hold("C", "Stop");
        await Idle();
        _masts.Clear();

        engine.Release("C");
        await Idle();

        Assert.That(_masts.For("C"), Is.EqualTo(new[] { new Sent("C", "Clear", new SignalReason("Test", "end", 15), false) }));
        Assert.That(_masts.Last("A"), Is.EqualTo("Clear"));
        Assert.That(engine.Explain("C").Held, Is.False);
        Assert.Throws<UnknownEntityException>(() => engine.Release("nope"));
    }

    [Test]
    public async Task FailedSend_KeepsWanted_ResendsOnConnected()
    {
        var engine = await StartedLine();
        _masts.Clear();
        _masts.Failing["C"] = true;

        Block("B2", true);
        await Idle();

        Assert.That(_masts.For("C"), Is.Empty);
        Assert.That(engine.Explain("C"), Has.Property("Aspect").EqualTo("Stop").And.Property("InStep").False);
        Assert.That(_masts.Last("A"), Is.EqualTo("Approach"), "dependants read the wanted aspect; other masts still sent");
        Assert.That(_log.Events.Any(e => e.Level == LogEventLevel.Warning), Is.True);

        _masts.Failing.TryRemove("C", out _);
        engine.Notify(new ConnectionStateChanged("other", ConnectionState.Connected, null));
        await Idle();
        Assert.That(_masts.For("C"), Is.Empty, "a different connection doesn't resend");

        engine.Notify(new ConnectionStateChanged("sim", ConnectionState.Faulted, null));
        await Idle();
        Assert.That(_masts.For("C"), Is.Empty);

        engine.Notify(new ConnectionStateChanged("sim", ConnectionState.Connected, null));
        await Idle();
        Assert.That(_masts.For("C").Select(s => s.Aspect), Is.EqualTo(new[] { "Stop" }));
        Assert.That(_masts.For("A").Select(s => s.Aspect), Is.EqualTo(new[] { "Approach", "Approach" }),
            "masts in step before the fault are resent too: the hardware may have lost state");
        Assert.That(engine.Explain("C").InStep, Is.True);
    }

    [Test]
    public async Task Fault_ResendsEveryMastOnThatConnection_HeldWithHeld_OthersUntouched()
    {
        _inputs.Blocks["B1"] = false;
        _inputs.Blocks["B2"] = false;
        var engine = Engine(Config(
            Mast("A", "Test", "sim", "end", ("next", "B1")),
            Mast("H", "Test", "sim", "end", ("next", "B1")),
            Mast("X", "Test", "sim", null),                         // no rules, held
            Mast("N", "Test", "sim", null),                         // no rules, never set: nothing to send
            Mast("O", "Test", "other", "end", ("next", "B2"))));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        await engine.HoldAsync("H", "Stop", CancellationToken.None).WaitAsync(Wait);
        await engine.HoldAsync("X", "Approach", CancellationToken.None).WaitAsync(Wait);
        _masts.Clear();

        engine.Notify(new ConnectionStateChanged("sim", ConnectionState.Faulted, "unplugged"));
        await Idle();
        Assert.That(_masts.All, Is.Empty, "nothing is sent while the connection is down");
        Assert.That(engine.All().Where(e => e.Mast is "A" or "H" or "X").Select(e => e.InStep), Is.All.False);
        Assert.That(engine.Explain("O").InStep, Is.True);

        engine.Notify(new ConnectionStateChanged("sim", ConnectionState.Connected, null));
        await Idle();
        Assert.That(_masts.All.Select(s => (s.Mast, s.Aspect, s.Held)), Is.EquivalentTo(new[] {
            ("A", "Clear", false), ("H", "Stop", true), ("X", "Approach", true) }));
        Assert.That(engine.All().Select(e => e.InStep), Is.All.True);

        // Disconnected counts as a loss too.
        _masts.Clear();
        engine.Notify(new ConnectionStateChanged("other", ConnectionState.Disconnected, null));
        engine.Notify(new ConnectionStateChanged("other", ConnectionState.Connected, null));
        await Idle();
        Assert.That(_masts.All.Select(s => (s.Mast, s.Aspect)), Is.EqualTo(new[] { ("O", "Clear") }));
    }

    [Test]
    public async Task Explain_ShowsRuleLineAndSlotValues()
    {
        var engine = await StartedLine();
        Block("B2", true);
        await Idle();

        var a = engine.Explain("A");
        Assert.That(a.Mast, Is.EqualTo("A"));
        Assert.That(a.Aspect, Is.EqualTo("Approach"));
        Assert.That(a.Held, Is.False);
        Assert.That(a.InStep, Is.True);
        Assert.That(a.Reason, Is.EqualTo(new SignalReason("Test", "block-signal", 10)));
        Assert.That(a.Slots, Is.EquivalentTo(new Dictionary<string, string> { ["next"] = "B1 = clear", ["nextSignal"] = "C = Stop" }));

        Block("B1", null);
        await Idle();
        Assert.That(engine.Explain("A").Slots["next"], Is.EqualTo("B1 = unknown"));
        Assert.That(engine.Explain("A").Reason, Is.EqualTo(new SignalReason("Test", "block-signal", 9)));

        Assert.That(engine.All().Select(e => e.Mast), Is.EqualTo(new[] { "A", "C", "D", "X" }));
        Assert.That(engine.Explain("X"), Has.Property("Aspect").Null.And.Property("Reason").Null);
        Assert.Throws<UnknownEntityException>(() => engine.Explain("nope"));
    }

    [Test]
    public async Task UnknownTurnout_GivesStop()
    {
        _inputs.Blocks["B1"] = false;
        _inputs.Turnouts["T1"] = DCCTurnoutState.Closed;
        var engine = Engine(Config(Mast("P", "turnout", ("t", "T1"), ("next", "B1"))));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        Assert.That(_masts.Last("P"), Is.EqualTo("Clear"));
        Assert.That(engine.Explain("P").Slots["t"], Is.EqualTo("T1 = normal"));

        _inputs.Turnouts["T1"] = DCCTurnoutState.Unknown;
        engine.Notify(new TurnoutPositionChanged("T1", DCCTurnoutState.Unknown, TurnoutSource.Command));
        await Idle();

        Assert.That(_masts.Last("P"), Is.EqualTo("Stop"));
        Assert.That(engine.Explain("P").Reason, Is.EqualTo(new SignalReason("Test", "turnout", 23)));
        Assert.That(engine.Explain("P").Slots["t"], Is.EqualTo("T1 = unknown"));

        _inputs.Turnouts["T1"] = DCCTurnoutState.Thrown;
        engine.Notify(new TurnoutPositionChanged("T1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        await Idle();
        Assert.That(engine.Explain("P").Slots["t"], Is.EqualTo("T1 = thrown"));
        Assert.That(engine.Explain("P").Reason, Is.EqualTo(new SignalReason("Test", "turnout", 25)));
    }

    [Test]
    public async Task NeverSetSignalSlot_ReadsAsStop()
    {
        _inputs.Blocks["B1"] = false;
        // N has no rules and is never set: A reads it as its book's stop.
        var engine = Engine(Config(
            Mast("A", "block-signal", ("next", "B1"), ("nextSignal", "N")),
            Mast("N", null)));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(_masts.Last("A"), Is.EqualTo("Approach"));
        Assert.That(engine.Explain("A").Slots["nextSignal"], Is.EqualTo("N = Stop"));
    }

    [Test]
    public async Task NeverSetSignalSlot_ReadsTheBoundMastsBookStop()
    {
        // W (book Test, stop "Stop") reads H (book Other, stop "Halt"), never set: W must see "Halt".
        var engine = Engine(Config(
            Mast("W", "watch", ("s", "H")),
            Mast("H", "Other", "sim", null)));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(_masts.Last("W"), Is.EqualTo("Approach"));
        Assert.That(engine.Explain("W").Slots["s"], Is.EqualTo("H = Halt"));
    }

    [Test]
    public async Task FailingMast_GivesBookStop_AndOthersStillUpdate()
    {
        _inputs.Blocks["B1"] = false;
        _inputs.Blocks["B2"] = false;
        _inputs.Throwing.Add("BOOM");
        var engine = Engine(Config(
            Mast("E", "end", ("next", "BOOM")),             // the input source throws
            Mast("U", "no-such-pattern", ("next", "B1")),   // binding doesn't resolve
            Mast("M", "end"),                               // slot not bound
            Mast("G", "end", ("next", "B2"))));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);

        foreach (var mast in new[] { "E", "U", "M" })
        {
            Assert.That(_masts.Last(mast), Is.EqualTo("Stop"), mast);
            Assert.That(engine.Explain(mast).Reason, Is.Null, mast);
        }

        Assert.That(_masts.Last("G"), Is.EqualTo("Clear"));
        Assert.That(_log.Events.Count(e => e.Level == LogEventLevel.Error), Is.GreaterThanOrEqualTo(3));

        // Later passes too: E fails again, G still follows its block.
        _inputs.Blocks["B2"] = true;
        engine.Notify(new BlockChanged("B2", true));
        engine.Notify(new BlockChanged("BOOM", true));
        await Idle();
        Assert.That(_masts.Last("G"), Is.EqualTo("Stop"));
        Assert.That(engine.Explain("E").Aspect, Is.EqualTo("Stop"));
    }

    [Test]
    public async Task FailedSend_DoesNotStopOtherSendsInThePass()
    {
        var engine = await StartedLine();
        _masts.Clear();
        _masts.Failing["A"] = true;

        Block("B2", true);
        await Idle();

        Assert.That(_masts.For("C").Select(s => s.Aspect), Is.EqualTo(new[] { "Stop" }));
        Assert.That(engine.Explain("A"), Has.Property("Aspect").EqualTo("Approach").And.Property("InStep").False);
    }

    [Test]
    public async Task HoldAsync_CompletesWhenSent_FailsWithTheSendError_KeepsTheHold()
    {
        var engine = await StartedLine();
        _masts.Clear();

        await engine.HoldAsync("C", "approach", CancellationToken.None).WaitAsync(Wait);
        Assert.That(_masts.For("C"), Is.EqualTo(new[] { new Sent("C", "Approach", null, true) }), "sent before it completes");

        // Already showing it, held: nothing to send, completes at once.
        await engine.HoldAsync("C", "Approach", CancellationToken.None).WaitAsync(Wait);
        Assert.That(_masts.For("C"), Has.Length.EqualTo(1));

        _masts.Failing["X"] = true;
        var ex = Assert.ThrowsAsync<IOException>(() => engine.HoldAsync("X", "Stop", CancellationToken.None).WaitAsync(Wait));
        Assert.That(ex!.Message, Does.Contain("X"));
        Assert.That(engine.Explain("X"), Has.Property("Aspect").EqualTo("Stop").And.Property("Held").True.And.Property("InStep").False);

        Assert.Throws<UnknownEntityException>(() => engine.HoldAsync("C", "Purple", CancellationToken.None));
    }

    [Test]
    public async Task ReleaseAsync_CompletesWhenReevaluatedAndSent()
    {
        var engine = await StartedLine();
        await engine.HoldAsync("C", "Stop", CancellationToken.None).WaitAsync(Wait);
        _masts.Clear();

        await engine.ReleaseAsync("C", CancellationToken.None).WaitAsync(Wait);

        Assert.That(_masts.For("C").Select(s => (s.Aspect, s.Held)), Is.EqualTo(new[] { ("Clear", false) }));
        Assert.Throws<UnknownEntityException>(() => engine.ReleaseAsync("nope", CancellationToken.None));
    }

    [Test]
    public async Task MastWithoutRules_ReadsAsHeld()
    {
        var engine = await StartedLine();

        Assert.That(engine.Explain("X"), Has.Property("Held").True.And.Property("Reason").Null.And.Property("Aspect").Null);
        Assert.That(engine.All().Single(e => e.Mast == "X").Held, Is.True);
    }

    [Test]
    public async Task DisposeAsync_Twice_IsANoOp_AndPendingHoldsFail()
    {
        var engine = Engine(Line());
        var pending = engine.HoldAsync("X", "Stop", CancellationToken.None);    // queued; the worker never started

        await engine.DisposeAsync();
        await engine.DisposeAsync();

        Assert.ThrowsAsync<ObjectDisposedException>(() => pending.WaitAsync(Wait));
        Assert.Throws<ObjectDisposedException>(() => engine.HoldAsync("X", "Stop", CancellationToken.None));
        await engine.WhenIdleAsync().WaitAsync(Wait);
    }

    // ---------------------------------------------------------------- a mast out of step reads as its book's stop

    // A (on "sim") reads C (on "cconn"); both on their blocks, all clear.
    private async Task<SignalRuleEngine> StartedSplit()
    {
        _inputs.Blocks["B1"] = false;
        _inputs.Blocks["B2"] = false;
        var engine = Engine(Config(
            Mast("A", "Test", "sim", "block-signal", ("next", "B1"), ("nextSignal", "C")),
            Mast("C", "Test", "cconn", "end", ("next", "B2"))));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        await Idle();
        Assert.That((_masts.Last("A"), _masts.Last("C")), Is.EqualTo(("Clear", "Clear")));
        return engine;
    }

    [Test]
    public async Task OutOfStepSignal_ReadsAsStop_UntilItIsSentAgain()
    {
        var engine = await StartedSplit();
        _masts.Failing["C"] = true;

        // C wants Stop but can't be sent: A reads Stop either way.
        Block("B2", true);
        await Idle();
        Assert.That(_masts.Last("A"), Is.EqualTo("Approach"));

        // C now wants Clear but is still not on the hardware: A must keep reading Stop, not C's wanted Clear.
        _masts.Clear();
        Block("B2", false);
        await Idle();
        Assert.That(engine.Explain("C"), Has.Property("Aspect").EqualTo("Clear").And.Property("InStep").False);
        Assert.That(_masts.For("A"), Is.Empty, "A never shows Clear while C is not in step");
        Assert.That(engine.Explain("A").Aspect, Is.EqualTo("Approach"));
        Assert.That(engine.Explain("A").Slots["nextSignal"], Is.EqualTo("C = Stop"));

        // C's connection comes back and C is sent: A follows C back to the permissive aspect.
        _masts.Failing.TryRemove("C", out _);
        engine.Notify(new ConnectionStateChanged("cconn", ConnectionState.Connected, null));
        await Idle();
        Assert.That(_masts.For("C").Select(s => s.Aspect), Is.EqualTo(new[] { "Clear" }));
        Assert.That(_masts.For("A").Select(s => s.Aspect), Is.EqualTo(new[] { "Clear" }));
        Assert.That(engine.Explain("A").Slots["nextSignal"], Is.EqualTo("C = Clear"));
    }

    [Test]
    public async Task SendFailure_OfAPermissiveChange_ReevaluatesReaders()
    {
        var engine = await StartedSplit();
        engine.Hold("C", "Stop");
        await Idle();
        Assert.That(_masts.Last("A"), Is.EqualTo("Approach"));

        // C's release to Clear fails to send: A must not be left showing Clear.
        _masts.Failing["C"] = true;
        _masts.Clear();
        engine.Release("C");
        await Idle();

        Assert.That(engine.Explain("C").InStep, Is.False);
        Assert.That(engine.Explain("A").Aspect, Is.EqualTo("Approach"));
        Assert.That(_masts.For("A").Select(s => s.Aspect), Is.Empty.Or.EqualTo(new[] { "Approach" }));
    }

    [Test]
    public async Task ConnectionLost_DropsReadersToTheRestrictiveAspect_WithoutABlockChange()
    {
        var engine = await StartedSplit();
        _masts.Clear();

        engine.Notify(new ConnectionStateChanged("cconn", ConnectionState.Faulted, "unplugged"));
        await Idle();

        Assert.That(_masts.For("A").Select(s => s.Aspect), Is.EqualTo(new[] { "Approach" }));
        Assert.That(_masts.For("C"), Is.Empty, "C is not sent while its connection is down");

        // Back: C is resent and A follows it.
        _masts.Clear();
        engine.Notify(new ConnectionStateChanged("cconn", ConnectionState.Connected, null));
        await Idle();
        Assert.That(_masts.For("C").Select(s => s.Aspect), Is.EqualTo(new[] { "Clear" }));
        Assert.That(_masts.For("A").Select(s => s.Aspect), Is.EqualTo(new[] { "Clear" }));
    }

    [Test]
    public async Task HeldMastOutOfStep_ReadsAsStop()
    {
        var engine = await StartedSplit();
        _masts.Failing["C"] = true;

        // Holding C at Clear can't reach the hardware (C was Clear by rules, so it was in step until now).
        engine.Notify(new ConnectionStateChanged("cconn", ConnectionState.Faulted, null));
        await Idle();
        Assert.ThrowsAsync<IOException>(() => engine.HoldAsync("C", "Clear", CancellationToken.None).WaitAsync(Wait));
        await Idle();

        Assert.That(engine.Explain("C"), Has.Property("Held").True.And.Property("InStep").False);
        Assert.That(engine.Explain("A").Aspect, Is.EqualTo("Approach"));
    }

    // ---------------------------------------------------------------- evaluation errors

    [Test]
    public async Task Explain_CarriesTheEvaluationError_ClearedOnSuccess()
    {
        _inputs.Throwing.Add("B1");
        var engine = Engine(Config(Mast("E", "end", ("next", "B1"))));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(engine.Explain("E").Error, Is.EqualTo("boom: B1"));
        Assert.That(engine.Explain("E").Aspect, Is.EqualTo("Stop"));

        _inputs.Throwing.Remove("B1");
        Block("B1", false);
        await Idle();
        Assert.That(engine.Explain("E"), Has.Property("Error").Null.And.Property("Aspect").EqualTo("Clear"));
    }

    [Test]
    public async Task EvaluationError_LoggedOnlyWhenItStartsOrChanges()
    {
        _inputs.Throwing.Add("B1");
        var engine = Engine(Config(Mast("E", "end", ("next", "B1"))));
        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);
        int Errors() => _log.Events.Count(e => e.Level == LogEventLevel.Error);
        Assert.That(Errors(), Is.EqualTo(1));

        engine.Notify(new BlockChanged("B1", true));
        engine.Notify(new BlockChanged("B1", false));
        await Idle();
        engine.Notify(new BlockChanged("B1", true));
        await Idle();
        Assert.That(Errors(), Is.EqualTo(1), "the same failure again is not logged again");

        _inputs.ThrowMessage = "bang";
        engine.Notify(new BlockChanged("B1", true));
        await Idle();
        Assert.That(Errors(), Is.EqualTo(2), "a different message is logged");

        _inputs.Throwing.Remove("B1");
        Block("B1", false);
        await Idle();
        _inputs.Throwing.Add("B1");
        engine.Notify(new BlockChanged("B1", true));
        await Idle();
        Assert.That(Errors(), Is.EqualTo(3), "failing again after a success is logged");
    }

    // ---------------------------------------------------------------- lifecycle

    [Test]
    public async Task HoldQueuedBeforeStart_IsAppliedInTheStartPass()
    {
        _inputs.Blocks["B1"] = false;
        _inputs.Blocks["B2"] = false;
        _inputs.Blocks["B3"] = false;
        var engine = Engine(Line());
        engine.Hold("C", "Stop");

        await engine.StartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(_masts.For("C"), Is.EqualTo(new[] { new Sent("C", "Stop", null, true) }), "C is sent held, never by its rules");
        Assert.That(_masts.For("A").Select(s => s.Aspect), Is.EqualTo(new[] { "Approach" }), "A read the hold in the same pass");
    }

    [Test]
    public async Task StartAsync_AfterDispose_ThrowsObjectDisposed()
    {
        var engine = Engine(Line());
        await engine.DisposeAsync();

        Assert.ThrowsAsync<ObjectDisposedException>(() => engine.StartAsync(CancellationToken.None).WaitAsync(Wait));
    }
}
