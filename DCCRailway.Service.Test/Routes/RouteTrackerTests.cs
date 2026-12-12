using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Routes;

[TestFixture]
public class RouteTrackerTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private const DCCTurnoutState Closed = DCCTurnoutState.Closed;
    private const DCCTurnoutState Thrown = DCCTurnoutState.Thrown;
    private const DCCTurnoutState Unknown = DCCTurnoutState.Unknown;

    private readonly Dictionary<string, DCCTurnoutState> _positions = new(StringComparer.Ordinal);

    [SetUp]
    public void SetUp() => _positions.Clear();

    private DCCTurnoutState Position(string id) => _positions.GetValueOrDefault(id, Unknown);

    private static RouteTurnout T(string turnout, string position = "thrown") => new(turnout, position);

    private static RouteConfig Route(string id, params RouteTurnout[] turnouts) => new(id, turnouts);

    private RouteTracker Tracker(params RouteConfig[] routes) => new(routes, Position);

    private static IdentityMap Ids(RouteConfig[] before, RouteConfig[] after, params RenameRecord[] renames) =>
        TextIdentity.Of(new RailwayConfig { Routes = before }, new RailwayConfig { Routes = after }, renames);

    private static (string RouteId, RouteState State, string? EntityId) Changed(string id, RouteState state) => (id, state, id);

    /// <summary>Events compared without their timestamps.</summary>
    private static List<(string RouteId, RouteState State, string? EntityId)> S(IEnumerable<RouteStateChanged> events) =>
        events.Select(e => (e.RouteId, e.State, e.EntityId)).ToList();

    [Test]
    public void Active_WhenAllMatch() {
        _positions["t1"] = Thrown;
        _positions["t2"] = Closed;
        var tracker = Tracker(Route("r", T("t1"), T("t2", "normal")));

        Assert.That(S(tracker.Prime()), Is.EqualTo(new[] { Changed("r", RouteState.Active) }));
        Assert.That(tracker.State("r"), Is.EqualTo(RouteState.Active));
    }

    [Test]
    public void Inactive_WhenOneUnknown() {
        _positions["t1"] = Thrown;
        var tracker = Tracker(Route("r", T("t1"), T("t2", "normal")), Route("wrong", T("t1", "normal")));

        Assert.That(S(tracker.Prime()), Is.EqualTo(new[] { Changed("r", RouteState.Inactive), Changed("wrong", RouteState.Inactive) }));
        Assert.That(tracker.State("r"), Is.EqualTo(RouteState.Inactive));
        Assert.That(tracker.State("no-such-route"), Is.EqualTo(RouteState.Inactive));
    }

    [Test]
    public void TurnoutMoved_OnlyAffectedRoutes() {
        _positions["t1"] = Thrown;
        var tracker = Tracker(Route("a", T("t1")), Route("b", T("t1"), T("t2")));
        tracker.Prime();
        Assert.That((tracker.State("a"), tracker.State("b")), Is.EqualTo((RouteState.Active, RouteState.Inactive)));

        _positions["t2"] = Thrown;
        Assert.That(S(tracker.TurnoutMoved("t2")), Is.EqualTo(new[] { Changed("b", RouteState.Active) }));

        Assert.That(tracker.TurnoutMoved("t2"), Is.Empty, "nothing changed since");
        Assert.That(tracker.TurnoutMoved("t9"), Is.Empty, "a turnout in no route");

        _positions["t1"] = Closed;
        Assert.That(S(tracker.TurnoutMoved("t1")), Is.EqualTo(new[] { Changed("a", RouteState.Inactive), Changed("b", RouteState.Inactive) }));
    }

    [Test]
    public void Setting_OverridesActive_ThenRecomputes() {
        _positions["t1"] = Thrown;
        var tracker = Tracker(Route("r", T("t1")));
        tracker.Prime();

        Assert.That(S(tracker.SetSetting("r", true)), Is.EqualTo(new[] { Changed("r", RouteState.Setting) }));
        _positions["t1"] = Closed;
        Assert.That(tracker.TurnoutMoved("t1"), Is.Empty, "setting holds while the commands go out");
        Assert.That(tracker.SetSetting("r", true), Is.Empty, "already setting");
        _positions["t1"] = Thrown;

        Assert.That(S(tracker.SetSetting("r", false)), Is.EqualTo(new[] { Changed("r", RouteState.Active) }));
        Assert.That(tracker.SetSetting("r", false), Is.Empty);
        Assert.That(tracker.SetSetting("no-such-route", true), Is.Empty);
    }

    [Test]
    public void Carry_Rename_KeepsSetting_NoEventWhenSame() {
        _positions["t1"] = Thrown;
        RouteConfig[] before = [Route("r", T("t1")), Route("s", T("t1"))], after = [Route("r2", T("t1")), Route("s2", T("t1"))];
        var old = Tracker(before);
        old.Prime();
        old.SetSetting("r", true);

        var next = RouteTracker.Carry(old, after,
            Ids(before, after, new RenameRecord(ConfigKind.Routes, "r", "r2"), new RenameRecord(ConfigKind.Routes, "s", "s2")), Position, out var changed);

        Assert.That(changed, Is.Empty);
        Assert.That((next.State("r2"), next.State("s2")), Is.EqualTo((RouteState.Setting, RouteState.Active)));
        Assert.That(S(next.SetSetting("r2", false)), Is.EqualTo(new[] { Changed("r2", RouteState.Active) }));
    }

    [Test]
    public void Carry_Removed_NoEvent() {
        _positions["t1"] = Thrown;
        RouteConfig[] before = [Route("r", T("t1")), Route("gone", T("t1"))], after = [Route("r", T("t1"))];
        var old = Tracker(before);
        old.Prime();

        var next = RouteTracker.Carry(old, after, Ids(before, after), Position, out var changed);

        Assert.That(changed, Is.Empty);
        Assert.That(next.State("gone"), Is.EqualTo(RouteState.Inactive));
        Assert.That(next.TurnoutMoved("t1"), Is.Empty);
    }

    [Test]
    public void Carry_TurnoutListChanged_RecomputesAndReports() {
        _positions["t1"] = Thrown;
        _positions["t2"] = Closed;
        RouteConfig[] before = [Route("r", T("t1")), Route("s", T("t2")), Route("same", T("t1"))],
            after = [Route("r", T("t1"), T("t2")), Route("s", T("t2", "normal")), Route("same", T("t1"))];
        var old = Tracker(before);
        old.Prime();
        Assert.That((old.State("r"), old.State("s")), Is.EqualTo((RouteState.Active, RouteState.Inactive)));

        var next = RouteTracker.Carry(old, after, Ids(before, after), Position, out var changed);

        Assert.That(S(changed), Is.EqualTo(new[] { Changed("r", RouteState.Inactive), Changed("s", RouteState.Active) }));
        _positions["t2"] = Thrown;
        Assert.That(S(next.TurnoutMoved("t2")), Is.EqualTo(new[] { Changed("r", RouteState.Active), Changed("s", RouteState.Inactive) }),
            "the new tracker follows the new turnout lists");
    }

    [Test]
    public void Carry_Added_ReportedWithItsState() {
        _positions["t1"] = Thrown;
        RouteConfig[] before = [Route("r", T("t1"))], after = [Route("r", T("t1")), Route("new", T("t1")), Route("new-off", T("t1", "normal"))];
        var old = Tracker(before);
        old.Prime();

        RouteTracker.Carry(old, after, Ids(before, after), Position, out var changed);

        Assert.That(S(changed), Is.EqualTo(new[] { Changed("new", RouteState.Active), Changed("new-off", RouteState.Inactive) }));
    }

    // ---- service ----

    private static RailwayService NewService(RailwayConfig config, TimeProvider? time = null) {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return new RailwayService(config, r, Logger.None, time ?? new CountingTimeProvider());
    }

    private static RailwayConfig Layout(TurnoutConfig[] turnouts, params RouteConfig[] routes) => new() {
        Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
        Turnouts = turnouts,
        Routes = routes
    };

    private static List<(string RouteId, RouteState State, string? EntityId)> Routes(List<RailwayEvent> events) {
        lock (events) return S(events.OfType<RouteStateChanged>());
    }

    [Test]
    public async Task Service_RouteBecomesActive_WhenTurnoutsReport() {
        var config = Layout([new TurnoutConfig("t1", "simA", 1, "none"), new TurnoutConfig("t2", "simA", 2, "none")],
            Route("yard", T("t1"), T("t2", "normal")));
        await using var svc = NewService(config);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        await svc.StartAsync();
        Assert.That(Routes(events), Is.EqualTo(new[] { Changed("yard", RouteState.Inactive) }), "primed at start");
        Assert.That(svc.State.RouteState("yard"), Is.EqualTo(RouteState.Inactive));

        await svc.SetTurnoutAsync("t1", Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.TurnoutPosition("t1") == Thrown, "t1 known");
        Assert.That(svc.State.RouteState("yard"), Is.EqualTo(RouteState.Inactive), "t2 still unknown");

        await svc.SetTurnoutAsync("t2", Closed).WaitAsync(Wait);
        await WaitUntil(() => svc.State.RouteState("yard") == RouteState.Active, "route active");
        Assert.That(Routes(events), Is.EqualTo(new[] { Changed("yard", RouteState.Inactive), Changed("yard", RouteState.Active) }));

        await svc.SetTurnoutAsync("t1", Closed).WaitAsync(Wait);
        await WaitUntil(() => svc.State.RouteState("yard") == RouteState.Inactive, "route no longer active");
    }

    [Test]
    public async Task Service_FeedbackNeverConfirms_StaysInactive() {
        // Feedback pin 1:1 = simulator sensor 0, which stays inactive (closed): a thrown command is never confirmed.
        var config = Layout([new TurnoutConfig("t1", "simA", 1, "none", Feedback: "1:1")], Route("r", T("t1")));
        var time = new CountingTimeProvider();
        await using var svc = NewService(config, time);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        await svc.StartAsync();
        await WaitUntil(() => time.TimersCreated == 1, "settle armed by the start read");
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(Closed));

        await svc.SetTurnoutAsync("t1", Thrown).WaitAsync(Wait);
        await WaitUntil(() => time.TimersCreated == 3, "the send's bounded wait and the travel timer armed by the command");
        time.Advance(TimeSpan.FromSeconds(11)); // past the feedback timeout: the sensor still says closed

        await WaitUntil(() => { lock (events) return events.OfType<TurnoutFeedbackMismatch>().Any(); }, "mismatch reported");
        Assert.That(svc.State.RouteState("r"), Is.EqualTo(RouteState.Inactive));
        Assert.That(Routes(events), Is.EqualTo(new[] { Changed("r", RouteState.Inactive) }), "never active");
    }

    [Test]
    public async Task Service_TurnoutAndRouteRenamed_RouteStaysActive_NoEvent() {
        var config = Layout([new TurnoutConfig("t1", "simA", 1, "none")], Route("r", T("t1")));
        await using var svc = NewService(config);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        await svc.StartAsync();
        await svc.SetTurnoutAsync("t1", Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.RouteState("r") == RouteState.Active, "route active");

        var next = Layout([new TurnoutConfig("t1b", "simA", 1, "none")], Route("r2", T("t1b")));
        RenameRecord[] renames = [new(ConfigKind.Turnouts, "t1", "t1b"), new(ConfigKind.Routes, "r", "r2")];
        await svc.ApplyConfigAsync(next, renames, TextIdentity.Of(svc.Config, next, renames), CancellationToken.None).WaitAsync(Wait);

        Assert.That(svc.State.RouteState("r2"), Is.EqualTo(RouteState.Active), "state moved to the new id");
        Assert.That(svc.State.RouteState("r"), Is.EqualTo(RouteState.Inactive), "nothing left under the old id");
        Assert.That(Routes(events), Is.EqualTo(new[] { Changed("r", RouteState.Inactive), Changed("r", RouteState.Active) }), "no event for the edit");

        await svc.SetTurnoutAsync("t1b", Closed).WaitAsync(Wait);
        await WaitUntil(() => svc.State.RouteState("r2") == RouteState.Inactive, "the new tracker follows the renamed turnout");
    }

    [Test]
    public async Task Service_RouteRemoved_StateForgotten_TurnoutListChanged_Published() {
        var config = Layout([new TurnoutConfig("t1", "simA", 1, "none"), new TurnoutConfig("t2", "simA", 2, "none")],
            Route("gone", T("t1")), Route("r", T("t1")));
        await using var svc = NewService(config);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        await svc.StartAsync();
        await svc.SetTurnoutAsync("t1", Thrown).WaitAsync(Wait);
        await WaitUntil(() => svc.State.RouteState("r") == RouteState.Active && svc.State.RouteState("gone") == RouteState.Active, "routes active");

        var next = Layout(config.Turnouts.ToArray(), Route("r", T("t1"), T("t2")));
        await svc.ApplyConfigAsync(next, [], TextIdentity.Of(svc.Config, next), CancellationToken.None).WaitAsync(Wait);

        Assert.That(svc.State.RouteState("r"), Is.EqualTo(RouteState.Inactive), "t2 is unknown");
        Assert.That(Routes(events).Last(), Is.EqualTo(Changed("r", RouteState.Inactive)));
        Assert.That(Routes(events).Count(e => e.RouteId == "gone"), Is.EqualTo(2), "no event for the removed route");
        Assert.That(svc.State.RouteState("gone"), Is.EqualTo(RouteState.Inactive), "its state is forgotten");
    }

    private static async Task WaitUntil(Func<bool> condition, string because, TimeSpan? timeout = null) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > (timeout ?? Wait)) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }
}
