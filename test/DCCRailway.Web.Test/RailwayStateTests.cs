using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.Logging;

namespace DCCRailway.Web.Test;

[TestFixture]
public class RailwayStateTests {
    private FakeControl _control = null!;
    private RailwayState _state = null!;
    private CapturingLogger<RailwayState> _log = null!;
    private int _t1;
    private int _t2;

    [SetUp]
    public void SetUp() {
        _control = new FakeControl(FakeControl.SnapshotOf(
            locos: [new LocoConfig("l1", 3, null), new LocoConfig("l2", 4, "other")],
            turnouts: [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2)],
            lights: [new LightConfig("lamp1", "sim", 5), new LightConfig("lamp2", "sim", 6)],
            defaultThrottleConnection: "sim"));
        _log = new CapturingLogger<RailwayState>();
        _state = new RailwayState(_control, _log);
        _t1 = _t2 = 0;
        _state.Watch(new StateKey(StateKind.Turnout, "t1"), () => _t1++);
        _state.Watch(new StateKey(StateKind.Turnout, "t2"), () => _t2++);
        _state.Start();
    }

    [TearDown]
    public async Task TearDown() {
        await _state.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void A_turnout_event_wakes_only_that_turnout() {
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.Multiple(() => {
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(0));
        });
    }

    [Test]
    public void A_raw_turnout_event_is_matched_by_address() {
        _control.Raise(new TurnoutChanged("sim", 1, DCCTurnoutState.Thrown));
        Assert.Multiple(() => {
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(0));
        });
    }

    [Test]
    public void A_kind_watcher_hears_every_item() {
        var heard = 0;
        _state.Watch(StateKind.Turnout, () => heard++);
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        _control.Raise(new TurnoutPositionChanged("t2", DCCTurnoutState.Closed, TurnoutSource.Command));
        Assert.That(heard, Is.EqualTo(2));
    }

    [Test]
    public void Losing_the_server_wakes_everything_and_sets_lost() {
        var link = 0;
        _state.WatchLink(() => link++);
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, "gone"));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Lost));
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(1));
            Assert.That(link, Is.EqualTo(1));
        });
    }

    [Test]
    public void A_faulted_server_is_lost_and_a_connected_one_live() {
        // What RailwayApiClient really raises when its stream is lost, and when it is back.
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        Assert.That(_state.Link, Is.EqualTo(LinkState.Lost));
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Connected, null));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
            Assert.That(_t1, Is.EqualTo(2));
            Assert.That(_t2, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_layout_connection_event_wakes_only_that_connection() {
        var sim = 0;
        var other = 0;
        _state.Watch(new StateKey(StateKind.Connection, "sim"), () => sim++);
        _state.Watch(new StateKey(StateKind.Connection, "other"), () => other++);
        _control.Raise(new ConnectionStateChanged("sim", ConnectionState.Faulted, "unplugged"));
        _control.Raise(new PowerChanged("sim", true));
        Assert.Multiple(() => {
            Assert.That(sim, Is.EqualTo(2));
            Assert.That(other, Is.EqualTo(0));
            Assert.That(_t1, Is.EqualTo(0));
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
        });
    }

    [Test]
    public void A_restart_wakes_everything() {
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        _control.Raise(new ServiceRestarted());
        Assert.Multiple(() => {
            Assert.That(_t1, Is.EqualTo(2));
            Assert.That(_t2, Is.EqualTo(2));
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
        });
    }

    [Test]
    public void Restart_required_carries_its_reason() {
        _control.Raise(new RestartRequired("restart failed: x"));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.RestartRequired));
            Assert.That(_state.LinkReason, Is.EqualTo("restart failed: x"));
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(1));
        });
    }

    [Test]
    public void A_restart_after_restart_required_is_live_again() {
        _control.Raise(new RestartRequired("restart failed: x"));
        _control.Raise(new ServiceRestarted());
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
            Assert.That(_state.LinkReason, Is.Null);
            Assert.That(_t1, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_reconnect_after_restart_required_is_live_until_told_again() {
        // A server still waiting for a restart says so again straight after the reconnect's snapshot.
        _control.Raise(new RestartRequired("restart failed: x"));
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Connected, null));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
            Assert.That(_state.LinkReason, Is.Null);
        });
    }

    [Test]
    public void A_disposed_watch_is_not_called() {
        var heard = 0;
        var watch = _state.Watch(new StateKey(StateKind.Turnout, "t1"), () => heard++);
        watch.Dispose();
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.Multiple(() => {
            Assert.That(heard, Is.EqualTo(0));
            Assert.That(_t1, Is.EqualTo(1));
        });
    }

    [Test]
    public void A_watch_disposed_in_its_own_callback_is_not_called_again() {
        var heard = 0;
        IDisposable? watch = null;
        watch = _state.Watch(new StateKey(StateKind.Turnout, "t1"), () => {
            heard++;
            watch!.Dispose();
        });
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Closed, TurnoutSource.Command));
        Assert.Multiple(() => {
            Assert.That(heard, Is.EqualTo(1));
            Assert.That(_t1, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_throwing_watcher_does_not_stop_the_rest() {
        _state.Watch(StateKind.Turnout, () => throw new InvalidOperationException("boom"));
        var after = 0;
        _state.Watch(StateKind.Turnout, () => after++);
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        _control.Raise(new TurnoutPositionChanged("t2", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.Multiple(() => {
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(1));
            Assert.That(after, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_throwing_watcher_is_logged_with_what_it_watches() {
        _state.Watch(new StateKey(StateKind.Turnout, "t1"), () => throw new InvalidOperationException("boom"));
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        var entry = _log.Entries.Single();
        Assert.Multiple(() => {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Error));
            Assert.That(entry.Message, Does.Contain("Turnout t1").And.Contain("boom"));
            Assert.That(entry.Exception, Is.InstanceOf<InvalidOperationException>());
        });
    }

    [Test]
    public void A_failed_event_stream_is_lost_and_wakes_everything() {
        var link = 0;
        _state.WatchLink(() => link++);
        _control.EndEvents(new IOException("stream broke"));
        // The loop is told on its own: the watchers are woken in the order they came, so the link watcher is last.
        Assert.That(() => link, Is.EqualTo(1).After(2000, 10));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Lost));
            Assert.That(_state.LinkReason, Is.EqualTo("stream broke"));
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(1));
            Assert.That(_log.Entries.Single().Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(_log.Entries.Single().Exception, Is.InstanceOf<IOException>());
        });
    }

    [Test]
    public void An_event_stream_that_ends_is_lost() {
        var link = 0;
        _state.WatchLink(() => link++);
        _control.EndEvents();
        Assert.That(() => link, Is.EqualTo(1).After(2000, 10));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Lost));
            Assert.That(_state.LinkReason, Is.EqualTo("the event stream ended"));
        });
    }

    // ---- one test per row of the mapping table not covered above

    [Test]
    public void A_light_event_is_matched_by_address() {
        var (lamp1, lamp2) = (Count(StateKind.Light, "lamp1"), Count(StateKind.Light, "lamp2"));
        _control.Raise(new LightChanged("SIM", 5, true)); // connection names are not case-sensitive
        Assert.Multiple(() => {
            Assert.That(lamp1(), Is.EqualTo(1));
            Assert.That(lamp2(), Is.EqualTo(0));
        });
    }

    [Test]
    public void A_loco_without_a_connection_of_its_own_is_matched_on_the_default_throttle_connection() {
        var (l1, l2) = (Count(StateKind.Loco, "l1"), Count(StateKind.Loco, "l2"));
        _control.Raise(new LocoStateChanged("sim", new DCCAddress(3, DCCAddressType.Short), 10, DCCDirection.Forward, new Dictionary<int, bool>(),
            LocoStateSource.Reported));
        _control.Raise(new LocoStateChanged("sim", new DCCAddress(4, DCCAddressType.Short), 10, DCCDirection.Forward, new Dictionary<int, bool>(),
            LocoStateSource.Reported)); // l2 has address 4, but on "other"
        Assert.Multiple(() => {
            Assert.That(l1(), Is.EqualTo(1));
            Assert.That(l2(), Is.EqualTo(0));
        });
    }

    [Test]
    public void A_sensor_event_wakes_every_sensor() {
        var (s1, s2, kind) = (Count(StateKind.Sensor, "s1"), Count(StateKind.Sensor, "s2"), Count(StateKind.Sensor));
        _control.Raise(new SensorChanged("sim", 7, true));
        Assert.Multiple(() => {
            Assert.That(s1(), Is.EqualTo(1));
            Assert.That(s2(), Is.EqualTo(1));
            Assert.That(kind(), Is.EqualTo(1));
            Assert.That(_t1, Is.EqualTo(0));
        });
    }

    [Test]
    public void A_block_event_wakes_only_that_block() {
        var (b1, b2) = (Count(StateKind.Block, "b1"), Count(StateKind.Block, "b2"));
        _control.Raise(new BlockChanged("b1", true));
        Assert.Multiple(() => {
            Assert.That(b1(), Is.EqualTo(1));
            Assert.That(b2(), Is.EqualTo(0));
        });
    }

    [Test]
    public void A_signal_event_wakes_only_that_mast() {
        var (m1, m2) = (Count(StateKind.Signal, "m1"), Count(StateKind.Signal, "m2"));
        _control.Raise(new SignalChanged("m1", "Clear"));
        Assert.Multiple(() => {
            Assert.That(m1(), Is.EqualTo(1));
            Assert.That(m2(), Is.EqualTo(0));
        });
    }

    [Test]
    public void A_signal_state_event_wakes_only_that_mast() {
        var (m1, m2) = (Count(StateKind.Signal, "m1"), Count(StateKind.Signal, "m2"));
        _control.Raise(new SignalStateChanged("m2", "Stop", false, true));
        Assert.Multiple(() => {
            Assert.That(m1(), Is.EqualTo(0));
            Assert.That(m2(), Is.EqualTo(1));
        });
    }

    [Test]
    public void A_raw_aspect_wakes_every_mast() {
        var (m1, m2) = (Count(StateKind.Signal, "m1"), Count(StateKind.Signal, "m2"));
        _control.Raise(new SignalAspectSent("sim", 20, 1));
        Assert.Multiple(() => {
            Assert.That(m1(), Is.EqualTo(1));
            Assert.That(m2(), Is.EqualTo(1));
            Assert.That(_t1, Is.EqualTo(0));
        });
    }

    [Test]
    public void A_route_event_wakes_only_that_route() {
        var (r1, r2) = (Count(StateKind.Route, "r1"), Count(StateKind.Route, "r2"));
        _control.Raise(new RouteStateChanged("r1", RouteState.Active));
        Assert.Multiple(() => {
            Assert.That(r1(), Is.EqualTo(1));
            Assert.That(r2(), Is.EqualTo(0));
        });
    }

    [Test]
    public void A_config_change_wakes_everything_and_sets_live() {
        var (config, link) = (Count(StateKind.Config), 0);
        _state.WatchLink(() => link++);
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        _control.Raise(new ConfigChanged(new HashSet<string> { "turnouts" }, []));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
            Assert.That(_t1, Is.EqualTo(2));
            Assert.That(config(), Is.EqualTo(2));
            Assert.That(link, Is.EqualTo(2));
        });
    }

    [Test]
    public void An_item_event_says_it_is_about_the_item() {
        var (key, kind) = (new List<Wake>(), new List<Wake>());
        _state.Watch(new StateKey(StateKind.Turnout, "t1"), key.Add);
        _state.Watch(StateKind.Turnout, kind.Add);
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.Multiple(() => {
            Assert.That(key, Is.EqualTo(new[] { Wake.Item }));
            Assert.That(kind, Is.EqualTo(new[] { Wake.Item }));
        });
    }

    [Test]
    public void A_config_change_says_everything_may_have_changed() {
        var (key, kind) = (new List<Wake>(), new List<Wake>());
        _state.Watch(new StateKey(StateKind.Turnout, "t1"), key.Add);
        _state.Watch(StateKind.Light, kind.Add);
        _control.Raise(new ConfigChanged(new HashSet<string> { "lights" }, []));
        Assert.Multiple(() => {
            Assert.That(key, Is.EqualTo(new[] { Wake.Everything }));
            Assert.That(kind, Is.EqualTo(new[] { Wake.Everything }));
        });
    }

    [Test]
    public void A_lost_server_says_everything_may_have_changed() {
        var key = new List<Wake>();
        _state.Watch(new StateKey(StateKind.Turnout, "t1"), key.Add);
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, "gone"));
        _control.Raise(new ServiceRestarted());
        _control.Raise(new RestartRequired("bad"));
        Assert.That(key, Is.EqualTo(new[] { Wake.Everything, Wake.Everything, Wake.Everything }));
    }

    [Test]
    public void A_failed_command_wakes_nothing() {
        var (kind, link) = (Count(StateKind.Turnout), 0);
        _state.WatchLink(() => link++);
        _control.Raise(new CommandFailed("sim", "turnout t1 thrown", "no answer"));
        Assert.Multiple(() => {
            Assert.That(_t1 + _t2 + kind() + link, Is.EqualTo(0));
            Assert.That(_state.Link, Is.EqualTo(LinkState.Live));
        });
    }

    [Test]
    public void An_events_watcher_hears_every_event_once_and_link_watchers_not_it() {
        var (events, link) = (0, 0);
        _state.WatchEvents(() => events++);
        _state.WatchLink(() => link++);
        _control.Raise(new CommandFailed("sim", "turnout t1 thrown", "no answer"));
        _control.Raise(new TurnoutChanged("sim", 1, DCCTurnoutState.Thrown));
        _control.Raise(new ServiceRestarted());
        _control.Raise(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Disconnected, "gone"));
        Assert.That((events, link), Is.EqualTo((4, 2)));
    }

    [Test]
    public void An_address_event_with_no_snapshot_to_match_wakes_the_whole_kind() {
        _control.SnapshotError = new InvalidOperationException("server unavailable");
        var lamp1 = Count(StateKind.Light, "lamp1");
        _control.Raise(new TurnoutChanged("sim", 1, DCCTurnoutState.Thrown));
        Assert.Multiple(() => {
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(1));
            Assert.That(lamp1(), Is.EqualTo(0));
        });
    }

    // ---- start and dispose

    [Test]
    public async Task Start_after_dispose_throws() {
        await _state.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => _state.Start());
    }

    [Test]
    public async Task Dispose_racing_start_leaves_no_reader() {
        for (var i = 0; i < 50; i++) {
            var control = new FakeControl();
            var state = new RailwayState(control);
            var starting = Task.Run(() => {
                try {
                    state.Start();
                } catch (ObjectDisposedException) {
                    // the dispose won: it never started
                }
            });
            await state.DisposeAsync();
            await starting;
            Assert.That(control.Readers, Is.EqualTo(0), $"run {i}");
        }
    }

    [Test]
    public void Raise_on_the_context_a_reader_runs_on_says_to_use_RaiseAsync() {
        var control = new FakeControl();
        var context = new SynchronizationContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try {
            _ = control.ReadEventsAsync(CancellationToken.None);
            var ex = Assert.Throws<InvalidOperationException>(() => control.Raise(new ServiceRestarted()));
            Assert.That(ex!.Message, Does.Contain("RaiseAsync"));
        } finally {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    [Test]
    public async Task Disposing_stops_reading_events() {
        await _state.DisposeAsync();
        Assert.That(_control.Readers, Is.EqualTo(0));
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.That(_t1, Is.EqualTo(0));
    }

    /// <summary>Watches one item (or, with no id, the kind) and gives a way to read how often it was woken.</summary>
    private Func<int> Count(StateKind kind, string? id = null) {
        var count = 0;
        if (id is null) _state.Watch(kind, () => Interlocked.Increment(ref count));
        else _state.Watch(new StateKey(kind, id), () => Interlocked.Increment(ref count));
        return () => Volatile.Read(ref count);
    }

    [Test]
    public void Snapshot_is_read_from_the_control_every_time() {
        var later = _control.State with { ConfigVersion = 7 };
        _control.State = later;
        Assert.That(_state.Snapshot, Is.SameAs(later));
    }
    [Test]
    public void A_session_change_wakes_throttle_watchers_and_the_loco_watchers_it_concerns() {
        int throttles = 0, l1 = 0, l2 = 0, turnouts = 0;
        _state.Watch(StateKind.Throttle, () => throttles++);
        _state.Watch(new StateKey(StateKind.Loco, "l1"), () => l1++);
        _state.Watch(new StateKey(StateKind.Loco, "l2"), () => l2++);
        _state.Watch(StateKind.Turnout, () => turnouts++);
        const string Id = "0123456789abcdef0123456789abcdef";

        _control.Raise(new ThrottleSessionChanged(Id, "cab", [], true) { Reason = ThrottleSessionChanged.Opened });
        Assert.That((throttles, l1, l2), Is.EqualTo((1, 0, 0)), "opened: no loco concerned");
        _control.Raise(new ThrottleSessionChanged(Id, "cab", ["l1"], true));
        Assert.That((throttles, l1, l2), Is.EqualTo((2, 1, 0)), "took l1");
        _control.Raise(new ThrottleSessionChanged(Id, "cab", ["l2"], true));
        Assert.That((throttles, l1, l2), Is.EqualTo((3, 2, 1)), "l1 released (it was in the list before), l2 taken");
        _control.Raise(new ThrottleSessionChanged(Id, "cab", ["l2"], false) { Reason = ThrottleSessionChanged.Ended });
        Assert.That((throttles, l1, l2, turnouts, _t1), Is.EqualTo((4, 2, 2, 0, 0)), "ended: its loco, and nothing else");
    }

    [Test]
    public void A_session_it_has_not_seen_before_wakes_every_loco_watcher() {
        int l1 = 0, l2 = 0;
        _state.Watch(new StateKey(StateKind.Loco, "l1"), () => l1++);
        _state.Watch(new StateKey(StateKind.Loco, "l2"), () => l2++);

        // A session from the snapshot this page started on, releasing a loco: what it held before is not known here.
        _control.Raise(new ThrottleSessionChanged("fedcba9876543210fedcba9876543210", "visitor", [], true));

        Assert.That((l1, l2), Is.EqualTo((1, 1)));
    }
}
