using System.Collections.Concurrent;
using System.Text.Json;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Throttles;
using Microsoft.Extensions.Time.Testing;
using Serilog.Core;

namespace DCCRailway.Service.Test.Throttles;

/// <summary>
/// Throttle sessions on the demo layout. Most tests drive their own <see cref="ThrottleSessions"/> on a fake clock, following
/// the store's running service; the store's own sessions are used where the store must act on them (edits, restarts, switches).
/// </summary>
[TestFixture]
public class ThrottleSessionsTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private const string Gp9 = "gp9", Switcher = "switcher";

    private string _root = "";
    private ConfigStore _store = null!;
    private FakeTimeProvider _clock = null!;
    private ThrottleSessions _sessions = null!;
    private readonly ConcurrentQueue<RailwayEvent> _events = new();

    [SetUp]
    public async Task SetUp() {
        _events.Clear();
        _root = Directory.CreateTempSubdirectory("dcc-throttles-").FullName;
        CopyFolder(Path.Combine(AppContext.BaseDirectory, "Samples", "layout-demo"), Path.Combine(_root, "demo"));
        _store = await ConfigStore.OpenAsync(Path.Combine(_root, "demo"), Plugins(), Logger.None).WaitAsync(Wait);
        _store.Service.EventRaised += OnEvent;
        _store.ServiceReplaced += (_, next) => next.EventRaised += OnEvent;
        _clock = new FakeTimeProvider();
        _sessions = new ThrottleSessions(() => _store.Service, _clock, Logger.None);
    }

    [TearDown]
    public async Task TearDown() {
        _sessions.Dispose();
        await _store.DisposeAsync();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    // ---- R7a: momentum and the brake on the server

    [Test]
    public async Task A_plain_speed_ends_the_servers_ease() {
        await _store.Service.DriveLocoAsync(Gp9, 100, null, 5, BrakePosition.Release).WaitAsync(Wait);
        Assert.That(_store.Service.Motion(Gp9)?.Target, Is.EqualTo(100));

        await _store.Service.SetLocoSpeedAsync(Gp9, 10, null).WaitAsync(Wait);

        Assert.That(_store.Service.Motion(Gp9), Is.Null);
    }

    [Test]
    public async Task Stop_all_and_a_stop_end_the_servers_ease() {
        await _store.Service.DriveLocoAsync(Gp9, 100, null, 5, BrakePosition.Release).WaitAsync(Wait);
        await _store.Service.EmergencyStopAllAsync(cutPower: false).WaitAsync(Wait);
        Assert.That(_store.Service.Motion(Gp9), Is.Null, "Stop all");

        await _store.Service.DriveLocoAsync(Gp9, 100, null, 5, BrakePosition.Release).WaitAsync(Wait);
        await _store.Service.StopLocoAsync(Gp9).WaitAsync(Wait);
        Assert.That(_store.Service.Motion(Gp9), Is.Null, "a stop");
    }

    [Test]
    public async Task The_same_loco_by_address_is_the_same_ease() {
        await _store.Service.DriveLocoAsync(Gp9, 100, null, 5, BrakePosition.Release).WaitAsync(Wait);
        var loco = _store.Service.Config.Locos.Single(l => l.Id == Gp9);
        var address = $"{loco.Connection ?? _store.Service.Config.Connections[0].Name}:{loco.Address.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        Assert.That(_store.Service.Motion(address)?.Target, Is.EqualTo(100));
        await _store.Service.StopLocoAsync(Gp9).WaitAsync(Wait);
    }

    [Test] // review I2: a restart ends the ease; a braked train is stopped, not left running
    public async Task A_restart_stops_a_braked_loco() {
        await _store.Service.SetLocoSpeedAsync(Gp9, 80, null).WaitAsync(Wait);
        await _store.Service.DriveLocoAsync(Gp9, 80, null, 5, BrakePosition.Full).WaitAsync(Wait);
        var old = _store.Service;
        var config = old.Config.Locos.Single(l => l.Id == Gp9);

        await _store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(old.State.Loco(config.Connection!, config.DccAddress())?.Speed, Is.EqualTo(0));
    }

    private void OnEvent(object? sender, RailwayEvent e) => _events.Enqueue(e);

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private List<ThrottleSessionChanged> SessionEvents() => _events.OfType<ThrottleSessionChanged>().ToList();

    private int? Speed(string loco) {
        var config = _store.Config.Locos.Single(l => l.Id == loco);
        return _store.Service.State.Loco(config.Connection!, config.DccAddress())?.Speed;
    }

    private async Task DriveAsync(string loco, int speed) {
        await _store.Service.SetLocoSpeedAsync(loco, speed, null).WaitAsync(Wait);
        await WaitForAsync(() => Speed(loco) == speed, $"{loco} at {speed}");
    }

    private static async Task WaitForAsync(Func<bool> condition, string what) {
        var until = DateTime.UtcNow + Wait;
        while (!condition()) {
            if (DateTime.UtcNow > until) Assert.Fail($"timed out waiting for {what}");
            await Task.Delay(10);
        }
    }

    /// <summary>Gives a stop sent off the timer time to arrive, then says whether the loco still runs at <paramref name="speed"/>.</summary>
    private async Task StillAtAsync(string loco, int speed) {
        await Task.Delay(300);
        Assert.That(Speed(loco), Is.EqualTo(speed), $"{loco} is still at {speed}");
    }

    private void Advance(double seconds) {
        // In half-second steps, as the timer ticks: each tick checks the sessions as they are then.
        for (var t = 0.0; t < seconds - 1e-9; t += 0.1) _clock.Advance(TimeSpan.FromSeconds(Math.Min(0.1, seconds - t)));
    }

    [Test]
    public async Task An_ended_session_says_it_was_ended_where_a_lapsed_one_is_only_gone() {
        var ended = _sessions.Open("Kitchen phone");
        var lapsed = _sessions.Open("Hall phone");
        await _sessions.EndAsync(ended.Session, CancellationToken.None);
        Advance(3.6);
        await WaitForAsync(() => _sessions.All().Count == 0, "the other session lapsed");

        var beat = Assert.Throws<SessionEndedException>(() => _sessions.Beat(ended.Session));
        Assert.That(beat!.Message, Is.EqualTo($"throttle session '{ended.Session}' was ended; open a new one to drive again"));
        Assert.Throws<SessionEndedException>(() => _sessions.Holding(ended.Session, Gp9));
        Assert.Throws<SessionEndedException>(() => _sessions.Take(ended.Session, Gp9));
        Assert.That(_sessions.Beat(lapsed.Session), Is.False);
        var gone = Assert.Throws<NoSessionException>(() => _sessions.Holding(lapsed.Session, Gp9));
        Assert.That(gone, Is.Not.InstanceOf<SessionEndedException>());
    }

    [Test]
    public void Open_take_and_beat_keep_a_session_and_publish_its_state() {
        var opened = _sessions.Open("  Trevor's phone ");
        _sessions.Take(opened.Session, Gp9);
        Advance(2.5);
        Assert.That(_sessions.Beat(opened.Session), Is.True);
        Advance(2.5);

        Assert.That(opened.Name, Is.EqualTo("Trevor's phone"));
        Assert.That(opened.Session, Does.Match("^[0-9a-f]{32}$"));
        Assert.That(_sessions.All().Single().Locos, Is.EqualTo(new[] { Gp9 }));
        var events = SessionEvents();
        Assert.That(events.Select(e => (e.Open, e.Locos.Count, e.Reason)), Is.EqualTo(new[] { (true, 0, (string?)"opened"), (true, 1, (string?)null) }));
        Assert.That(events[1].Locos, Is.EqualTo(new[] { Gp9 }));
    }

    [Test]
    public async Task A_silent_session_lapses_after_the_grace_and_its_running_loco_is_stopped_at_once() {
        var s = _sessions.Open("Trevor's phone");
        _sessions.Take(s.Session, Gp9);
        await DriveAsync(Gp9, 40);

        Advance(3.6);

        await WaitForAsync(() => Speed(Gp9) == 0, "gp9 stopped");
        Assert.That(SessionEvents().Last(), Is.EqualTo(new ThrottleSessionChanged(s.Session, "Trevor's phone", [Gp9], false) { Reason = "lapsed" })
            .Using<ThrottleSessionChanged>((a, b) => a.Session == b.Session && a.Name == b.Name && a.Open == b.Open && a.Reason == b.Reason
                                                     && a.Locos.SequenceEqual(b.Locos)));
        var stop = _events.OfType<LocoStateChanged>().Last();
        Assert.That(stop.Cause, Is.EqualTo(new EventCause(EventCause.Session, "Trevor's phone")));
        Assert.That(_sessions.Beat(s.Session), Is.False);
        Assert.That(_sessions.All(), Is.Empty);
    }

    [Test]
    public async Task A_session_is_not_lapsed_before_the_grace() {
        var s = _sessions.Open("Trevor's phone");
        _sessions.Take(s.Session, Gp9);
        await DriveAsync(Gp9, 40);

        Advance(2.9);

        await StillAtAsync(Gp9, 40);
        Assert.That(_sessions.Beat(s.Session), Is.True);
    }

    [Test]
    public async Task A_beat_that_arrives_just_before_the_check_keeps_the_session() {
        var s = _sessions.Open("Trevor's phone");
        _sessions.Take(s.Session, Gp9);
        await DriveAsync(Gp9, 40);

        Advance(2.9);
        _sessions.Beat(s.Session);
        Advance(2.9);

        await StillAtAsync(Gp9, 40);
        Assert.That(_sessions.All().Single().Session, Is.EqualTo(s.Session));
        Assert.That(SessionEvents().Any(e => !e.Open), Is.False);
    }

    [Test]
    public async Task A_loco_another_session_holds_is_not_stopped_when_one_lapses() {
        var a = _sessions.Open("A");
        var b = _sessions.Open("B");
        _sessions.Take(a.Session, Gp9);
        _sessions.Take(b.Session, Gp9);
        await DriveAsync(Gp9, 40);

        for (var i = 0; i < 4; i++) {
            Advance(1);
            _sessions.Beat(b.Session);
        }

        await StillAtAsync(Gp9, 40);
        Assert.That(_sessions.All().Select(x => x.Name), Is.EqualTo(new[] { "B" }));
        Assert.That(SessionEvents().Single(e => !e.Open).Reason, Is.EqualTo("lapsed"));

        await _sessions.EndAsync(b.Session, CancellationToken.None).WaitAsync(Wait);
        await WaitForAsync(() => Speed(Gp9) == 0, "gp9 stopped when its last holder ended");
        Assert.That(_events.OfType<LocoStateChanged>().Last().Cause, Is.EqualTo(new EventCause(EventCause.Session, "B")));
    }

    [Test]
    public async Task Releasing_a_shared_loco_does_not_stop_it_and_releasing_the_last_holder_does() {
        var a = _sessions.Open("A");
        var b = _sessions.Open("B");
        _sessions.Take(a.Session, Gp9);
        _sessions.Take(b.Session, Gp9);
        await _store.Service.SetLocoSpeedAsync(Gp9, 30, DCCRailway.Common.Types.DCCDirection.Reverse).WaitAsync(Wait);
        await WaitForAsync(() => Speed(Gp9) == 30, "gp9 at 30");

        var afterA = await _sessions.ReleaseAsync(a.Session, Gp9, CancellationToken.None).WaitAsync(Wait);
        await StillAtAsync(Gp9, 30);
        Assert.That(afterA.Locos, Is.Empty);

        await _sessions.ReleaseAsync(b.Session, Gp9, CancellationToken.None).WaitAsync(Wait);
        await WaitForAsync(() => Speed(Gp9) == 0, "gp9 stopped");
        var config = _store.Config.Locos.Single(l => l.Id == Gp9);
        Assert.That(_store.Service.State.Loco(config.Connection!, config.DccAddress())!.Direction, Is.EqualTo(DCCRailway.Common.Types.DCCDirection.Reverse),
            "an ordinary stop keeps the direction");
    }

    [Test]
    public async Task Taking_twice_and_releasing_what_is_not_held_change_nothing() {
        var s = _sessions.Open("A");
        _sessions.Take(s.Session, Gp9);
        var before = SessionEvents().Count;

        _sessions.Take(s.Session, Gp9);
        await _sessions.ReleaseAsync(s.Session, Switcher, CancellationToken.None).WaitAsync(Wait);

        Assert.That(SessionEvents(), Has.Count.EqualTo(before));
        Assert.That(_sessions.All().Single().Locos, Is.EqualTo(new[] { Gp9 }));
    }

    [Test]
    public void Holding_names_the_session_and_refuses_a_loco_it_does_not_hold() {
        var s = _sessions.Open("Trevor's phone");
        _sessions.Take(s.Session, Gp9);

        Assert.That(_sessions.Holding(s.Session, Gp9), Is.EqualTo("Trevor's phone"));
        var refused = Assert.Throws<NotHeldException>(() => _sessions.Holding(s.Session, Switcher))!;
        Assert.That(refused.Message, Is.EqualTo("throttle 'Trevor's phone' does not hold loco 'switcher'; take it first"));
    }

    [Test]
    public void Commands_count_as_beats() {
        var s = _sessions.Open("A");
        _sessions.Take(s.Session, Gp9);
        for (var i = 0; i < 5; i++) {
            Advance(2);
            _sessions.Holding(s.Session, Gp9);
        }
        Assert.That(_sessions.All(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Unknown_sessions_locos_and_bad_names_are_refused() {
        Assert.That(Assert.Throws<NoSessionException>(() => _sessions.Take("nope", Gp9))!.Message, Is.EqualTo("no throttle session 'nope'; open a new one"));
        Assert.Throws<NoSessionException>(() => _sessions.Holding("nope", Gp9));
        Assert.ThrowsAsync<NoSessionException>(() => _sessions.EndAsync("nope", CancellationToken.None));
        var s = _sessions.Open("A");
        Assert.That(Assert.Throws<UnknownEntityException>(() => _sessions.Take(s.Session, "nope"))!.Message, Is.EqualTo("no loco called 'nope'"));
        foreach (var name in new[] { "", "   ", new string('x', 41) }) {
            Assert.That(Assert.Throws<ArgumentException>(() => _sessions.Open(name))!.Message, Does.StartWith("a throttle needs a name of 1 to 40 characters"));
        }
        Assert.That(_sessions.Open(new string('x', 40)).Name, Has.Length.EqualTo(40));
    }

    private static ConfigEdit Rename(string from, string to) => new ConfigEdit.Rename(ConfigKind.Locos, from, to);

    [Test]
    public async Task An_edit_that_renames_a_held_loco_is_followed_and_one_that_removes_it_releases_it_without_moving_it() {
        var sessions = _store.Throttles;
        var s = sessions.Open("A");
        sessions.Take(s.Session, Gp9);
        sessions.Take(s.Session, Switcher);
        await DriveAsync(Gp9, 25);

        var renamed = await _store.EditAsync([Rename(Gp9, "gp9-4204")], CancellationToken.None).WaitAsync(Wait);
        Assert.That(renamed.Applied, Is.True, string.Join("; ", renamed.Errors));
        Assert.That(sessions.All().Single().Locos, Is.EqualTo(new[] { "gp9-4204", Switcher }));

        // The demo's train "local" lists gp9: it goes in the same batch, or the checker refuses the removal.
        var removed = await _store.EditAsync([new ConfigEdit.Remove(ConfigKind.Trains, "local"), new ConfigEdit.Remove(ConfigKind.Locos, "gp9-4204")],
            CancellationToken.None).WaitAsync(Wait);
        Assert.That(removed.Applied, Is.True, string.Join("; ", removed.Errors));
        Assert.That(sessions.All().Single().Locos, Is.EqualTo(new[] { Switcher }));
        Assert.That(SessionEvents().TakeLast(2).Select(e => string.Join(",", e.Locos)), Is.EqualTo(new[] { "gp9-4204,switcher", "switcher" }));

        var address = new DCCRailway.Common.Types.DCCAddress(3204, DCCRailway.Common.Types.DCCAddressType.Long);
        await Task.Delay(300);
        Assert.That(_store.Service.State.Loco("sim", address)?.Speed, Is.EqualTo(25), "an edit never moves the loco");
    }

    [Test]
    public async Task A_restart_keeps_sessions_and_a_lapse_after_it_stops_the_loco_on_the_new_service() {
        var s = _sessions.Open("A");
        _sessions.Take(s.Session, Gp9);
        var restarted = await _store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
        Assert.That(restarted.Applied, Is.True, string.Join("; ", restarted.Errors));
        await DriveAsync(Gp9, 40);

        Assert.That(_sessions.All().Single().Locos, Is.EqualTo(new[] { Gp9 }));
        Advance(3.6);
        await WaitForAsync(() => Speed(Gp9) == 0, "gp9 stopped on the new service");
    }

    [Test]
    public async Task The_store_s_sessions_survive_a_restart_and_drop_a_loco_removed_on_disk() {
        var s = _store.Throttles.Open("A");
        _store.Throttles.Take(s.Session, Gp9);
        _store.Throttles.Take(s.Session, Switcher);
        var file = Path.Combine(_store.Folder, "locos.json");
        var locos = JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>(File.ReadAllText(file))!;
        var items = locos["items"]!.AsArray();
        items.Remove(items.First(i => (string?)i!["id"] == Switcher));
        File.WriteAllText(file, locos.ToJsonString());

        var restarted = await _store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(restarted.Applied, Is.True, string.Join("; ", restarted.Errors));
        Assert.That(_store.Throttles.All().Single().Locos, Is.EqualTo(new[] { Gp9 }));
    }

    [Test]
    public async Task A_switch_ends_every_session_before_the_old_layout_is_stopped() {
        CopyFolder(Path.Combine(_root, "demo"), Path.Combine(_root, "other"));
        var a = _store.Throttles.Open("A");
        _store.Throttles.Take(a.Session, Gp9);
        _store.Throttles.Open("B");
        await DriveAsync(Gp9, 40);
        var start = _events.Count;

        var switched = await _store.SwitchAsync(Path.Combine(_root, "other"), CancellationToken.None).WaitAsync(Wait);

        Assert.That(switched.Applied, Is.True, string.Join("; ", switched.Errors));
        Assert.That(_store.Throttles.All(), Is.Empty);
        Assert.That(_store.Throttles.Beat(a.Session), Is.False);
        var after = _events.Skip(start).ToList();
        var ended = after.OfType<ThrottleSessionChanged>().ToList();
        Assert.That(ended.Select(e => (e.Name, e.Open, e.Reason)), Is.EqualTo(new[] { ("A", false, (string?)"switched"), ("B", false, "switched") }));
        var lastEnd = after.FindLastIndex(e => e is ThrottleSessionChanged);
        var firstStop = after.FindIndex(e => e is LocoStateChanged { Speed: 0 });
        Assert.That(firstStop, Is.GreaterThan(lastEnd), "the sessions end before the old layout's e-stop");
    }

    [Test]
    public void The_snapshot_lists_the_open_sessions_and_leaves_them_out_when_none_is_open() {
        Assert.That(RailwaySnapshots.Of(_store).Throttles, Is.Null);
        var s = _store.Throttles.Open("A");
        _store.Throttles.Take(s.Session, Gp9);

        var listed = RailwaySnapshots.Of(_store).Throttles!.Single();
        Assert.That((listed.Session, listed.Name, string.Join(",", listed.Locos)), Is.EqualTo((s.Session, "A", Gp9)));
        Assert.That(JsonSerializer.Serialize(RailwaySnapshots.Of(_store), ApiJson.Options), Does.Contain("\"throttles\":[{\"session\":"));
    }

    [Test]
    public void A_session_change_is_carried_on_the_wire() {
        var e = new ThrottleSessionChanged("abc", "A", ["gp9"], false) { Reason = "lapsed" };

        var json = ApiJson.Event(e, 3);

        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        Assert.That(((string?)node["type"], (long?)node["seq"], (string?)node["session"], (bool?)node["open"], (string?)node["reason"]),
            Is.EqualTo(("ThrottleSessionChanged", (long?)3, "abc", (bool?)false, "lapsed")));
        var back = (ThrottleSessionChanged)ApiJson.ParseEvent(json)!;
        Assert.That((back.Session, back.Name, back.Open, back.Reason, string.Join(",", back.Locos)), Is.EqualTo(("abc", "A", false, (string?)"lapsed", "gp9")));
    }

    [Test]
    public void Disposing_stops_the_timer() {
        var s = _sessions.Open("A");
        _sessions.Dispose();
        var before = SessionEvents().Count;

        Assert.DoesNotThrow(() => Advance(5));
        Assert.That(SessionEvents(), Has.Count.EqualTo(before), "no lapse after dispose");
        Assert.That(s.Session, Is.Not.Empty);
    }
    // ---- final review fixes

    [Test]
    public async Task Ending_or_releasing_with_a_cancelled_request_still_stops_the_loco() {
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync(); // the phone's request was aborted: the session is gone, so the stop is the server's to send
        var a = _sessions.Open("A");
        _sessions.Take(a.Session, Gp9);
        var b = _sessions.Open("B");
        _sessions.Take(b.Session, Switcher);
        await DriveAsync(Gp9, 40);
        await DriveAsync(Switcher, 30);

        await _sessions.ReleaseAsync(a.Session, Gp9, gone.Token);
        await _sessions.EndAsync(b.Session, gone.Token);

        await WaitForAsync(() => Speed(Gp9) == 0, "gp9 stopped");
        await WaitForAsync(() => Speed(Switcher) == 0, "switcher stopped");
    }

    [Test]
    public async Task A_stop_due_while_the_service_is_replaced_is_sent_on_the_new_service() {
        var s = _store.Throttles.Open("A");
        _store.Throttles.Take(s.Session, Gp9);
        await DriveAsync(Gp9, 40);
        var replacedAt = -1;
        _store.ServiceReplaced += (_, _) => replacedAt = _events.Count;
        // The session ends while the restart runs (a lapse would do the same): the old service is on its way out.
        _store.RestartHook = () => _store.Throttles.EndAsync(s.Session, CancellationToken.None);

        var restarted = await _store.RestartAsync(CancellationToken.None).WaitAsync(Wait);

        Assert.That(restarted.Applied, Is.True, string.Join("; ", restarted.Errors));
        await WaitForAsync(() => _events.Skip(Math.Max(replacedAt, 0)).Any(e => e is LocoStateChanged { Speed: 0, Cause.Kind: EventCause.Session }) && replacedAt >= 0,
            "the stop sent on the new service");
        Assert.That(_events.Take(replacedAt).Any(e => e is LocoStateChanged { Cause.Kind: EventCause.Session }), Is.False, "not on the old one");
    }

    [Test]
    public async Task No_session_can_open_or_take_a_loco_while_the_layout_switches() {
        CopyFolder(Path.Combine(_root, "demo"), Path.Combine(_root, "other"));
        var early = _store.Throttles.Open("early");
        Exception? opening = null, taking = null;
        _store.RestartHook = () => {
            opening = Assert.Catch(() => _store.Throttles.Open("late"));
            taking = Assert.Catch(() => _store.Throttles.Take(early.Session, Gp9));
            return Task.CompletedTask;
        };

        var switched = await _store.SwitchAsync(Path.Combine(_root, "other"), CancellationToken.None).WaitAsync(Wait);

        Assert.That(switched.Applied, Is.True, string.Join("; ", switched.Errors));
        Assert.That(opening, Is.TypeOf<SwitchingLayoutException>());
        Assert.That(taking, Is.TypeOf<SwitchingLayoutException>());
        Assert.That(opening!.Message, Is.EqualTo("the layout is being switched; open a throttle again in a moment"));
        Assert.That(_store.Throttles.All(), Is.Empty, "no session survives into the new layout");
        _store.RestartHook = null;
        Assert.That(_store.Throttles.Open("after").Name, Is.EqualTo("after"), "open again once it is done");
    }
}
