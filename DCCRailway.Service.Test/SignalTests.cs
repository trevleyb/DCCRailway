using System.Diagnostics;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Signals;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class SignalTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "spec-example.json");

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    /// <summary>The spec example with its signals on a Simulator connection called "sim" (other entities dropped).</summary>
    private static RailwayConfig Spec(Func<SignalSystemConfig, SignalSystemConfig>? system = null,
                                      Func<HeadConfig, HeadConfig>? head = null) {
        var spec = ConfigLoader.Load(FixturePath);
        return spec with {
            Connections = [new ConnectionConfig { Name = "sim", Plugin = "Simulator" }],
            DefaultThrottleConnection = null,
            Turnouts = [], Lights = [], Sensors = [], Blocks = [], Locos = [],
            SignalSystems = spec.SignalSystems.Select(s => system?.Invoke(s) ?? s).ToArray(),
            Signals = spec.Signals.Select(m => m with {
                Heads = m.Heads.Select(h => head?.Invoke(h with { Connection = "sim" }) ?? h with { Connection = "sim" }).ToArray()
            }).ToArray()
        };
    }

    private static RailwayService NewService(RailwayConfig config, CountingTimeProvider? time = null, SignalDriverRegistry? drivers = null) {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return new RailwayService(config, r, Logger.None, time ?? new CountingTimeProvider(), drivers);
    }

    private static List<RailwayEvent> Record(RailwayService svc) {
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        return events;
    }

    private static RailwayEvent[] Snapshot(List<RailwayEvent> events) {
        lock (events) return events.ToArray();
    }

    private static bool[] Light(List<RailwayEvent> events, int address) =>
        Snapshot(events).OfType<LightChanged>().Where(l => l.Address == address).Select(l => l.On).ToArray();

    [Test]
    public async Task AspectDecoder_SendsMappedNumber() {
        await using var svc = NewService(Spec());
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetSignalAsync("s3", "Approach").WaitAsync(Wait);

        var relevant = Snapshot(events).Where(e => e is SignalAspectSent or SignalChanged).ToArray();
        Assert.That(relevant, Has.Length.EqualTo(2));
        var sent = (SignalAspectSent)relevant[0];
        Assert.That((sent.Connection, sent.Address, sent.Aspect), Is.EqualTo(("sim", 301, (byte)1)));
        var changed = (SignalChanged)relevant[1];
        Assert.That((changed.MastId, changed.Aspect), Is.EqualTo(("s3", "Approach")));
        Assert.That(svc.State.Mast("s3"), Is.EqualTo("Approach"));
    }

    [Test]
    public async Task AspectName_MatchesCaseInsensitively_EventCarriesSystemName() {
        await using var svc = NewService(Spec());
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetSignalAsync("s3", "approach").WaitAsync(Wait);

        var changed = Snapshot(events).OfType<SignalChanged>().Single();
        Assert.That(changed.Aspect, Is.EqualTo("Approach"));
    }

    [Test]
    public async Task LampOutputs_SwitchesLamps() {
        await using var svc = NewService(Spec());
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetSignalAsync("s4", "Clear").WaitAsync(Wait);

        Assert.That(svc.State.Light("sim", 403), Is.True);
        Assert.That(svc.State.Light("sim", 401), Is.False);
        Assert.That(svc.State.Light("sim", 402), Is.False);
        Assert.That(Snapshot(events).OfType<SignalChanged>().Select(e => (e.MastId, e.Aspect)), Is.EqualTo(new[] { ("s4", "Clear") }));
    }

    [Test]
    public async Task LampOutputs_FlashTogglesUntilNextAspect() {
        var time = new CountingTimeProvider();
        var config = Spec(system: s => s with {
            Aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(s.Aspects) {
                ["Caution"] = new Dictionary<string, IReadOnlyDictionary<string, string>> {
                    ["main"] = new Dictionary<string, string> { ["yellow"] = "flash" }
                }
            }
        });
        await using var svc = NewService(config, time);
        await svc.StartAsync();
        var events = Record(svc);

        var armed = time.TimersCreated;
        await svc.SetSignalAsync("s4", "Caution").WaitAsync(Wait);
        Assert.That(Light(events, 402), Is.EqualTo(new[] { true }), "flash starts lit");

        var expected = new List<bool> { true };
        for (var i = 0; i < 3; i++) {
            await WaitUntil(() => time.TimersCreated > armed, $"flash delay {i} armed");
            armed = time.TimersCreated;
            time.Advance(TimeSpan.FromMilliseconds(500));
            expected.Add(!expected[^1]);
            await WaitUntil(() => Light(events, 402).Length == expected.Count, $"toggle {i}");
            Assert.That(Light(events, 402), Is.EqualTo(expected));
        }

        await svc.SetSignalAsync("s4", "Stop").WaitAsync(Wait);
        var afterStop = Light(events, 402);
        Assert.That(afterStop[^1], Is.False, "Stop turns yellow off");
        Assert.That(svc.State.Light("sim", 401), Is.True);

        for (var i = 0; i < 4; i++) time.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(50);
        Assert.That(Light(events, 402), Is.EqualTo(afterStop), "no more 402 changes after the next aspect");
    }

    [Test]
    public async Task LampOutputs_FlashStopsOnDispose() {
        var time = new CountingTimeProvider();
        var config = Spec(system: s => s with {
            Aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(s.Aspects) {
                ["Caution"] = new Dictionary<string, IReadOnlyDictionary<string, string>> {
                    ["main"] = new Dictionary<string, string> { ["yellow"] = "flash" }
                }
            }
        });
        var svc = NewService(config, time);
        await svc.StartAsync();
        var armed = time.TimersCreated;
        await svc.SetSignalAsync("s4", "Caution").WaitAsync(Wait);
        await WaitUntil(() => time.TimersCreated > armed, "flash delay armed");

        var events = Record(svc);
        await svc.DisposeAsync().AsTask().WaitAsync(Wait);
        for (var i = 0; i < 10; i++) time.Advance(TimeSpan.FromMilliseconds(500)); // nothing left to fire; must not throw
        await Task.Delay(50);
        Assert.That(Light(events, 402), Is.Empty, "no flash toggles after dispose");
    }

    [Test]
    public async Task ConcurrentSetSignal_SameMast_FinalLampsMatchLastAspect() {
        await using var svc = NewService(Spec());
        await svc.StartAsync();
        var events = Record(svc);
        var lamps = new Dictionary<string, (int Address, bool On)[]> {
            ["Clear"] = [(401, false), (402, false), (403, true)],
            ["Stop"] = [(401, true), (402, false), (403, false)]
        };

        for (var round = 0; round < 30; round++) {
            var calls = Enumerable.Range(0, 8)
                .Select(i => Task.Run(() => svc.SetSignalAsync("s4", i % 2 == 0 ? "Clear" : "Stop")))
                .ToArray();
            await Task.WhenAll(calls).WaitAsync(Wait);

            var last = Snapshot(events).OfType<SignalChanged>().Last(e => e.MastId == "s4").Aspect;
            Assert.That(svc.State.Mast("s4"), Is.EqualTo(last), $"round {round}: store matches last event");
            var actual = lamps[last].Select(l => (l.Address, svc.State.Light("sim", l.Address))).ToArray();
            Assert.That(actual, Is.EqualTo(lamps[last].Select(l => (l.Address, (bool?)l.On)).ToArray()),
                $"round {round}: lamps match last published aspect '{last}'");
        }
    }

    [Test]
    public async Task DriverCreatedDuringDispose_IsDisposed() {
        var started = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var recording = new RecordingDriver();
        var drivers = new SignalDriverRegistry();
        drivers.Register("recording", (_, _, _) => {
            started.Set();
            release.Wait(Wait);
            return recording;
        });
        var config = Spec(head: h => h.Driver == "lamp-outputs" ? h with { Driver = "recording" } : h);
        var svc = NewService(config, drivers: drivers);
        await svc.StartAsync();

        var set = Task.Run(() => svc.SetSignalAsync("s4", "Clear"));
        Assert.That(started.Wait(Wait), Is.True, "driver creation started");
        await svc.DisposeAsync().AsTask().WaitAsync(Wait);
        release.Set();

        Assert.ThrowsAsync<ObjectDisposedException>(() => set.WaitAsync(Wait));
        Assert.That(recording.Disposed, Is.True, "driver created during dispose is disposed");
        Assert.That(recording.Applied, Is.Empty);
    }

    [Test]
    public async Task UnknownAspect_Throws() {
        await using var svc = NewService(Spec());
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetSignalAsync("s3", "Purple"));
        Assert.That(ex!.Message, Is.EqualTo("signal 's3' has no aspect 'Purple' (system 'trevor')"));
    }

    [Test]
    public async Task Searchlight_TwoLitLamps_ThrowsAndSendsNothing() {
        var aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>();
        var config = Spec(system: s => {
            foreach (var (name, heads) in s.Aspects) aspects[name] = heads;
            return s with { Aspects = aspects };
        }, head: h => h.Driver == "lamp-outputs" ? h with { Style = "searchlight" } : h);
        var both = new Dictionary<string, IReadOnlyDictionary<string, string>> {
            ["main"] = new Dictionary<string, string> { ["red"] = "on", ["yellow"] = "flash" }
        };
        aspects["Both"] = both;
        var refused = Assert.Throws<InvalidOperationException>(() => NewService(config), "`config check` rejects it, so the service does too");
        Assert.That(refused!.Message, Does.Contain("a searchlight shows one colour, but aspect 'Both' lights red and yellow"));

        // The guard behind that check: add the aspect after the service has checked the config.
        aspects.Remove("Both");
        await using var svc = NewService(config);
        aspects["Both"] = both;
        await svc.StartAsync();
        var events = Record(svc);

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => svc.SetSignalAsync("s4", "Both"));
        Assert.That(ex!.Message, Does.Contain("searchlight"));
        Assert.That(Snapshot(events).OfType<LightChanged>(), Is.Empty);

        await svc.SetSignalAsync("s4", "Clear").WaitAsync(Wait);     // one lit lamp is fine
        Assert.That(svc.State.Light("sim", 403), Is.True);
    }

    [Test]
    public async Task UnknownMast_Throws() {
        await using var svc = NewService(Spec());
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetSignalAsync("s99", "Clear"));
        Assert.That(ex!.Message, Is.EqualTo("no signal called 's99'"));
    }

    [Test]
    public async Task CustomDriver_CanBeRegistered() {
        var recording = new RecordingDriver();
        var drivers = new SignalDriverRegistry();
        HeadConfig? seenHead = null;
        IConnection? seenConnection = null;
        drivers.Register("recording", (h, c, _) => {
            seenHead = h;
            seenConnection = c;
            return recording;
        });
        var config = Spec(head: h => h.Driver == "lamp-outputs" ? h with { Driver = "recording" } : h);

        await using var svc = NewService(config, drivers: drivers);
        await svc.StartAsync();
        await svc.SetSignalAsync("s4", "Clear").WaitAsync(Wait);

        Assert.That(seenHead!.Name, Is.EqualTo("main"));
        Assert.That(seenConnection!.Name, Is.EqualTo("sim"));
        var (aspect, appearance) = recording.Applied.Single();
        Assert.That(aspect, Is.EqualTo("Clear"));
        Assert.That(appearance.Lamps["green"], Is.EqualTo(LampState.On));
        Assert.That(appearance.Lamps["red"], Is.EqualTo(LampState.Off));
        Assert.That(appearance.Lamps["yellow"], Is.EqualTo(LampState.Off));
    }

    [Test]
    public void Validator_AcceptsRegisteredCustomDriver() {
        var drivers = new SignalDriverRegistry();
        drivers.Register("recording", (_, _, _) => new RecordingDriver());
        var config = Spec(head: h => h.Driver == "lamp-outputs" ? h with { Driver = "recording" } : h);
        var plugins = new ConnectionPluginRegistry(Logger.None);
        plugins.Register(typeof(SimulatorFactory));

        Assert.That(ConfigValidator.Validate(config, plugins, drivers), Is.Empty);
        Assert.That(ConfigValidator.Validate(config, plugins),
            Is.EqualTo(new[] { "signal 's4' head 'main': unknown driver 'recording'" }));
    }

    private sealed class RecordingDriver : ISignalDriver {
        private readonly List<(string, HeadAppearance)> _applied = [];

        public IReadOnlyList<(string Aspect, HeadAppearance Appearance)> Applied {
            get { lock (_applied) return _applied.ToArray(); }
        }

        public Task ApplyAsync(string aspect, HeadAppearance appearance, CancellationToken ct) {
            lock (_applied) _applied.Add((aspect, appearance));
            return Task.CompletedTask;
        }

        public bool Disposed { get; private set; }

        public ValueTask DisposeAsync() {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
