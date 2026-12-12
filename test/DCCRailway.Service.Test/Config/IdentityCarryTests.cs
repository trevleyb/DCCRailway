using System.Diagnostics;
using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Test.Rules;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// State carried across an edit follows items through the batch (<see cref="EditOutcome.Identity"/>), never id text. The
/// probes P1 to P6 come from the Phase 2 final review: each route is being set while the batch lands. <c>T</c> is thrown,
/// <c>N</c> normal, and each turnout's address is its number.
/// </summary>
[TestFixture]
public class IdentityCarryTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private const DCCTurnoutState Closed = DCCTurnoutState.Closed;
    private const DCCTurnoutState Thrown = DCCTurnoutState.Thrown;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static RouteTurnout T(string turnout, string position = "thrown") => new(turnout, position);

    private static RouteConfig Route(string id, params RouteTurnout[] turnouts) => new(id, turnouts);

    private static RailwayConfig Layout(params RouteConfig[] routes) => new() {
        Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "simA", 1, "none"), new TurnoutConfig("t2", "simA", 2, "none"), new TurnoutConfig("t3", "simA", 3, "none")],
        Routes = routes,
        RouteStepMs = 250
    };

    /// <summary>P1's route r, which P3 to P5 share: t1 thrown, t2 normal, t3 thrown.</summary>
    private static RailwayConfig RouteR() => Layout(Route("r", T("t1"), T("t2", "normal"), T("t3")));

    private static ConfigEdit Ren(ConfigKind kind, string from, string to) => new ConfigEdit.Rename(kind, from, to);
    private static ConfigEdit Rem(ConfigKind kind, string id) => new ConfigEdit.Remove(kind, id);

    private static ConfigEdit UpdateRoute(string id, params (string Turnout, string Position)[] turnouts) =>
        new ConfigEdit.Update(ConfigKind.Routes, id, Json(JsonSerializer.Serialize(new {
            id, turnouts = turnouts.Select(t => new { turnout = t.Turnout, position = t.Position })
        })));

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        r.Register(typeof(LampFakeFactory));
        r.Register(typeof(SensorFakeFactory));
        return r;
    }

    /// <summary>A started service on the simulator, and every event it publishes.</summary>
    private sealed class Harness : IAsyncDisposable {
        public CountingTimeProvider Time { get; } = new();
        public RailwayService Service { get; }
        private readonly List<RailwayEvent> _events = [];

        public Harness(RailwayConfig config) {
            Service = new RailwayService(config, Plugins(), Logger.None, Time);
            Service.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        }

        public List<RailwayEvent> Events { get { lock (_events) return _events.ToList(); } }

        /// <summary>The turnout commands that reached the simulator, by address, in order.</summary>
        public List<(int Address, DCCTurnoutState State)> Sent => Events.OfType<TurnoutChanged>().Select(t => (t.Address, t.State)).ToList();

        public List<(string Connection, string Command)> Failed => Events.OfType<CommandFailed>().Select(f => (f.Connection, f.Command)).ToList();

        public void Clear() { lock (_events) _events.Clear(); }

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private static async Task<Harness> Start(RailwayConfig config) {
        var h = new Harness(config);
        try {
            await h.Service.StartAsync().WaitAsync(Wait);
        } catch {
            await h.DisposeAsync();
            throw;
        }
        return h;
    }

    /// <summary>The batch applied to the running layout as the config store does it: checked first, then applied.</summary>
    private static async Task Edit(RailwayService svc, params ConfigEdit[] batch) {
        var outcome = ConfigEdits.Apply(svc.Config, batch);
        Assert.That(ConfigValidator.Check(outcome.Next, Plugins()).Errors, Is.Empty, "the edit passes the check");
        await svc.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait);
    }

    /// <summary>
    /// Sets <paramref name="route"/> (three turnouts), lands <paramref name="batch"/> once the first is sent, and lets the
    /// sequence run to its end.
    /// </summary>
    private static async Task SetRouteThroughEdit(Harness h, string route, params ConfigEdit[] batch) {
        var timers = h.Time.TimersCreated;
        var set = h.Service.SetRouteAsync(route);
        await WaitUntil(() => h.Time.TimersCreated == timers + 1, "the first step wait armed");
        await Edit(h.Service, batch);
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => set.IsCompleted || h.Time.TimersCreated == timers + 2, "the second step wait armed, or the sequence stopped");
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);
    }

    [Test]
    public async Task P1_RemoveTurnout_RenameAnotherIntoItsId() {
        await using var h = await Start(RouteR());

        await SetRouteThroughEdit(h, "r", UpdateRoute("r", ("t1", "thrown"), ("t3", "thrown")), Rem(ConfigKind.Turnouts, "t2"),
            Ren(ConfigKind.Turnouts, "t3", "t2"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown), (3, Thrown) }));
            Assert.That(h.Failed, Is.EqualTo(new[] { ("simA", "route r turnout t2") }));
        });
    }

    [Test]
    public async Task P2_RemoveRoute_RenameAnotherIntoItsId() {
        await using var h = await Start(Layout(Route("A", T("t1"), T("t2")), Route("B", T("t3"))));

        await SetRouteThroughEdit(h, "A", Rem(ConfigKind.Routes, "A"), Ren(ConfigKind.Routes, "B", "A"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown) }), "A's run stops");
            Assert.That(h.Failed, Is.Empty);
            Assert.That(h.Service.RouteStateOf("A"), Is.Not.EqualTo(RouteState.Setting), "the new A is not being set");
        });
    }

    [Test]
    public async Task P3_RemoveTurnout_RotateIdsThroughIt() {
        await using var h = await Start(RouteR());

        // Old t1 ends as t2, old t2 as t1; old t3 is removed.
        await SetRouteThroughEdit(h, "r", UpdateRoute("r", ("t1", "thrown"), ("t2", "normal")), Rem(ConfigKind.Turnouts, "t3"),
            Ren(ConfigKind.Turnouts, "t1", "t3"), Ren(ConfigKind.Turnouts, "t2", "t1"), Ren(ConfigKind.Turnouts, "t3", "t2"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown), (2, Closed) }), "t1 and t2 reach their own points; nothing for old t3");
            Assert.That(h.Failed, Is.EqualTo(new[] { ("simA", "route r turnout t3") }), "old t3's command fails");
        });
    }

    [Test]
    public async Task P4_RemoveTurnout_SwapOthersThroughSpare() {
        await using var h = await Start(RouteR());

        await SetRouteThroughEdit(h, "r", UpdateRoute("r", ("t1", "thrown"), ("t2", "normal")), Rem(ConfigKind.Turnouts, "t3"),
            Ren(ConfigKind.Turnouts, "t1", "tmp"), Ren(ConfigKind.Turnouts, "t2", "t1"), Ren(ConfigKind.Turnouts, "tmp", "t2"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown), (2, Closed) }));
            Assert.That(h.Failed, Is.EqualTo(new[] { ("simA", "route r turnout t3") }));
        });
    }

    [Test]
    public async Task P5_SwapThroughSpare_RemoveOne_RenameThirdIntoItsId() {
        await using var h = await Start(RouteR());

        // After the swap, t1 names old t2's points (address 2); it is removed and old t3 takes the id.
        await SetRouteThroughEdit(h, "r", Ren(ConfigKind.Turnouts, "t1", "tmp"), Ren(ConfigKind.Turnouts, "t2", "t1"),
            Ren(ConfigKind.Turnouts, "tmp", "t2"), UpdateRoute("r", ("t2", "thrown"), ("t3", "thrown")), Rem(ConfigKind.Turnouts, "t1"),
            Ren(ConfigKind.Turnouts, "t3", "t1"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown), (3, Thrown) }), "address 3 never gets old t2's normal");
            Assert.That(h.Failed, Is.EqualTo(new[] { ("simA", "route r turnout t2") }), "old t2's command fails");
        });
    }

    [Test]
    public async Task P6_RemoveRoute_RotateOtherIdsThroughIt() {
        await using var h = await Start(Layout(Route("A", T("t1"), T("t2")), Route("B", T("t3")), Route("C", T("t2"))));

        // Old B ends as C, old C as B; old A is removed.
        await SetRouteThroughEdit(h, "A", Rem(ConfigKind.Routes, "A"), Ren(ConfigKind.Routes, "B", "A"), Ren(ConfigKind.Routes, "C", "B"),
            Ren(ConfigKind.Routes, "A", "C"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown) }), "A's run stops: t2 is not sent");
            Assert.That(h.Failed, Is.Empty);
            Assert.That(new[] { "A", "B", "C" }.Where(r => h.Service.RouteStateOf(r) == RouteState.Setting), Is.Empty, "no route is being set");
        });
    }

    /// <summary>P5's batch on turnouts at rest: each position goes with its points' turnout, whatever id it ends with.</summary>
    [Test]
    public async Task M6_TurnoutState_FollowsItem() {
        await using var h = await Start(Layout());
        await h.Service.SetTurnoutAsync("t1", Thrown).WaitAsync(Wait);
        await h.Service.SetTurnoutAsync("t2", Thrown).WaitAsync(Wait);
        await h.Service.SetTurnoutAsync("t3", Closed).WaitAsync(Wait);
        h.Clear();

        await Edit(h.Service, Ren(ConfigKind.Turnouts, "t1", "tmp"), Ren(ConfigKind.Turnouts, "t2", "t1"), Ren(ConfigKind.Turnouts, "tmp", "t2"),
            Rem(ConfigKind.Turnouts, "t1"), Ren(ConfigKind.Turnouts, "t3", "t1"));

        Assert.Multiple(() => {
            Assert.That(h.Service.State.TurnoutPosition("t2"), Is.EqualTo(Thrown), "old t1 (address 1)");
            Assert.That(h.Service.State.TurnoutPosition("t1"), Is.EqualTo(Closed), "old t3 (address 3), not old t2's thrown");
            Assert.That(h.Sent, Is.Empty, "an edit moves no hardware");
        });
    }

    /// <summary>An id removed and reused in one batch names another item: the removed one's position is not carried to it.</summary>
    [Test]
    public async Task M6_TurnoutState_IdReused_NotCarried() {
        await using var h = await Start(Layout());
        await h.Service.SetTurnoutAsync("t2", Thrown).WaitAsync(Wait);
        await h.Service.SetTurnoutAsync("t3", Closed).WaitAsync(Wait);
        h.Clear();

        // Old t3 is moved onto t2's points and takes its id: the same points, but another turnout, moved.
        await Edit(h.Service, Rem(ConfigKind.Turnouts, "t2"),
            new ConfigEdit.Update(ConfigKind.Turnouts, "t3", Json("""{ "id": "t3", "connection": "simA", "address": 2, "startup": "none" }""")),
            Ren(ConfigKind.Turnouts, "t3", "t2"));

        Assert.Multiple(() => {
            Assert.That(h.Service.State.TurnoutPosition("t2"), Is.EqualTo(DCCTurnoutState.Unknown), "a moved turnout is unknown");
            Assert.That(h.Sent, Is.Empty);
        });
    }

    /// <summary>P5's batch on three held masts: each hold goes with its mast, and nothing is sent.</summary>
    [Test]
    public async Task M6_MastHeld_FollowsItem() {
        var abcd = ConfigLoader.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json"));
        var plain = abcd.Signals.Single(m => m.Id == "D-end");
        var config = abcd with {
            Signals = [.. abcd.Signals, Mast(plain, "m1", 160), Mast(plain, "m2", 170), Mast(plain, "m3", 180)]
        };
        await using var h = await Start(config);
        await h.Service.SetSignalAsync("m1", "Clear").WaitAsync(Wait);
        await h.Service.SetSignalAsync("m2", "Approach").WaitAsync(Wait);
        await h.Service.SetSignalAsync("m3", "Medium to Clear").WaitAsync(Wait);
        await h.Service.WhenSignalsIdleAsync().WaitAsync(Wait);
        h.Clear();

        await Edit(h.Service, Ren(ConfigKind.Signals, "m1", "tmp"), Ren(ConfigKind.Signals, "m2", "m1"), Ren(ConfigKind.Signals, "tmp", "m2"),
            Rem(ConfigKind.Signals, "m1"), Ren(ConfigKind.Signals, "m3", "m1"));
        await h.Service.WhenSignalsIdleAsync().WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(Shown(h.Service, "m2"), Is.EqualTo(((string?)"Clear", true)), "old m1");
            Assert.That(Shown(h.Service, "m1"), Is.EqualTo(((string?)"Medium to Clear", true)), "old m3, not old m2's approach");
            Assert.That(h.Service.State.Mast("m2"), Is.EqualTo("Clear"));
            Assert.That(h.Service.State.Mast("m1"), Is.EqualTo("Medium to Clear"));
            Assert.That(h.Events.Where(e => e is TurnoutChanged or LightChanged or SignalAspectSent), Is.Empty, "nothing sent");
        });

        static MastConfig Mast(MastConfig like, string id, int lamps) => like with {
            Id = id,
            Heads = like.Heads.Select((head, i) => head with {
                Lamps = head.Lamps!.ToDictionary(l => l.Key, l => lamps + 3 * i + (l.Value - 1) % 3 + 1)
            }).ToList()
        };
    }

    /// <summary>
    /// A route removed while being set, and another renamed into its id: the new route is not left being set. Old B is listed
    /// first, so following id text would hand it old A's setting.
    /// </summary>
    [Test]
    public async Task M6_RouteState_FollowsItem() {
        await using var h = await Start(Layout(Route("B", T("t3")), Route("A", T("t1"), T("t2"))));

        await SetRouteThroughEdit(h, "A", Rem(ConfigKind.Routes, "A"), Ren(ConfigKind.Routes, "B", "A"));

        Assert.Multiple(() => {
            Assert.That(h.Sent, Is.EqualTo(new[] { (1, Thrown) }));
            Assert.That(h.Service.RouteStateOf("A"), Is.EqualTo(RouteState.Inactive), "old B: t3 unknown, and not being set");
            Assert.That(h.Service.State.RouteState("A"), Is.EqualTo(RouteState.Inactive));
        });
    }

    private static (string? Aspect, bool Held) Shown(RailwayService svc, string mast) {
        var x = svc.ExplainSignal(mast);
        return (x.Aspect, x.Held);
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }
}
