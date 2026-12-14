using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test;

[TestFixture]
public class RailwayStateTests {
    private FakeControl _control = null!;
    private RailwayState _state = null!;
    private int _t1;
    private int _t2;

    [SetUp]
    public void SetUp() {
        _control = new FakeControl(FakeControl.SnapshotOf(turnouts: [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2)]));
        _state = new RailwayState(_control);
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
    public void A_failed_event_stream_is_lost_and_wakes_everything() {
        var link = 0;
        _state.WatchLink(() => link++);
        _control.EndEvents(new IOException("stream broke"));
        // The loop is told on its own: the watchers are woken in the order they came, so the link watcher is last.
        Assert.That(() => link, Is.EqualTo(1).After(2000, 10));
        Assert.Multiple(() => {
            Assert.That(_state.Link, Is.EqualTo(LinkState.Lost));
            Assert.That(_t1, Is.EqualTo(1));
            Assert.That(_t2, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Disposing_stops_reading_events() {
        await _state.DisposeAsync();
        Assert.That(_control.Readers, Is.EqualTo(0));
        _control.Raise(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));
        Assert.That(_t1, Is.EqualTo(0));
    }

    [Test]
    public void Snapshot_is_read_from_the_control_every_time() {
        var later = _control.State with { ConfigVersion = 7 };
        _control.State = later;
        Assert.That(_state.Snapshot, Is.SameAs(later));
    }
}
