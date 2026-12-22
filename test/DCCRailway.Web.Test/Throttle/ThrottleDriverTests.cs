using DCCRailway.Service;
using DCCRailway.Service.Config;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>One throttle's session: opened, kept alive, used for every command, opened again when the server lost it, ended.</summary>
[TestFixture]
public class ThrottleDriverTests {
    private FakeControl _control = null!;
    private RailwaySession _session = null!;
    private FakeTimeProvider _clock = null!;
    private CapturingLogger<ThrottleDriver> _log = null!;
    private ThrottleDriver _driver = null!;

    [SetUp]
    public async Task SetUp() {
        _control = new FakeControl(FakeControl.SnapshotOf(locos: [new LocoConfig("l1", 3, null), new LocoConfig("l2", 4, null)], defaultThrottleConnection: "sim"));
        _session = Sessions.New(_control, new FakeServerHandler { TokenRequired = false });
        await _session.StartAsync(CancellationToken.None);
        _clock = new FakeTimeProvider();
        _log = new CapturingLogger<ThrottleDriver>();
        _driver = new ThrottleDriver(_session, _clock, _log);
    }

    [TearDown]
    public async Task TearDown() {
        await _driver.DisposeAsync();
        await _session.DisposeAsync();
        await _control.DisposeAsync();
    }

    private List<(string Method, object?[] Args)> CallsTo(string method) => _control.Calls.Where(c => c.Method == method).ToList();

    private static readonly string[] Sessionless = [nameof(FakeControl.SetLocoSpeedAsync), nameof(FakeControl.SetLocoFunctionAsync), nameof(FakeControl.StopLocoAsync)];

    private async Task AdvanceAsync(double seconds) {
        for (var t = 0.0; t < seconds - 1e-9; t += 0.25) {
            _clock.Advance(TimeSpan.FromSeconds(0.25));
            await Task.Delay(1); // lets a beat's continuation run
        }
    }

    [Test]
    public async Task Start_opens_a_session_with_the_name_and_beats_every_second() {
        await _driver.StartAsync("Web throttle");

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)).Single().Args, Is.EqualTo(new object?[] { "Web throttle" }));
        await AdvanceAsync(3.0);
        var beats = CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync));
        Assert.That(beats, Has.Count.EqualTo(3));
        Assert.That(beats.Select(b => b.Args[0]), Is.All.EqualTo(_driver.SessionId));
        Assert.That(_driver.Name, Is.EqualTo("Web throttle"));
    }

    [Test]
    public async Task Take_takes_through_the_session_and_a_second_take_lets_go_of_the_first() {
        await _driver.StartAsync("Web throttle");

        await _driver.TakeAsync("l1");
        await _driver.TakeAsync("l2");

        var s = _driver.SessionId;
        Assert.That(_control.Calls.Where(c => c.Method is nameof(FakeControl.TakeLocoAsync) or nameof(FakeControl.ReleaseLocoAsync))
                .Select(c => (c.Method, c.Args[0], c.Args[1])),
            Is.EqualTo(new[] { (nameof(FakeControl.TakeLocoAsync), (object?)s, (object?)"l1"), (nameof(FakeControl.ReleaseLocoAsync), s, "l1"), (nameof(FakeControl.TakeLocoAsync), s, "l2") }));
        Assert.That(_driver.Loco, Is.EqualTo("l2"));
    }

    [Test]
    public async Task Commands_go_through_the_session_never_the_sessionless_calls() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");

        await _driver.SpeedAsync(30, "rev");
        await _driver.FunctionAsync(2, true);
        await _driver.StopAsync();

        var s = _driver.SessionId;
        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Single().Args, Is.EqualTo(new object?[] { s, "l1", 30, "rev" }));
        Assert.That(CallsTo(nameof(FakeControl.ThrottleFunctionAsync)).Single().Args, Is.EqualTo(new object?[] { s, "l1", 2, true }));
        Assert.That(CallsTo(nameof(FakeControl.ThrottleStopAsync)).Single().Args, Is.EqualTo(new object?[] { s, "l1" }));
        Assert.That(_control.Calls.Select(c => c.Method), Has.None.AnyOf(Sessionless));
    }

    [Test]
    public async Task A_beat_that_finds_no_session_reopens_retakes_and_says_why_the_loco_stopped() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        var first = _driver.SessionId;
        var changed = 0;
        _driver.Changed += () => changed++;

        _control.DropSessions(); // the server let the session lapse (the phone slept)
        await AdvanceAsync(1.0);

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(2));
        Assert.That(_driver.SessionId, Is.Not.EqualTo(first).And.Not.Null);
        Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)).Last().Args, Is.EqualTo(new object?[] { _driver.SessionId, "l1" }));
        Assert.That(_driver.Notice, Is.EqualTo(string.Format(ThrottleDriver.NoticeFormat, "l1")));
        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)), Is.Empty, "it never sets the loco moving on its own");
        Assert.That(changed, Is.GreaterThan(0));
    }

    [Test]
    public async Task A_session_ended_elsewhere_is_not_reopened_lets_go_and_says_so() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        var changed = 0;
        _driver.Changed += () => changed++;

        await _control.EndThrottleAsync(_driver.SessionId!, CancellationToken.None); // End, on Connections
        await AdvanceAsync(1.0);

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(1), "no new session");
        Assert.That((_driver.SessionId, _driver.Loco, _driver.Ended), Is.EqualTo(((string?)null, (string?)null, true)));
        Assert.That(_driver.Notice, Is.EqualTo(ThrottleDriver.EndedNotice));
        Assert.That(changed, Is.GreaterThan(0));
        var beats = CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)).Count;
        await AdvanceAsync(3.0);
        Assert.That(CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)), Has.Count.EqualTo(beats), "it stops beating");
    }

    [Test]
    public async Task Picking_a_loco_after_an_end_opens_a_new_session() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        await _control.EndThrottleAsync(_driver.SessionId!, CancellationToken.None);
        await AdvanceAsync(1.0);

        await _driver.TakeAsync("l2");

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(2));
        Assert.That((_driver.Loco, _driver.Ended, _driver.Notice), Is.EqualTo(("l2", false, (string?)null)));
        Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)).Last().Args, Is.EqualTo(new object?[] { _driver.SessionId, "l2" }));
        var beats = CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)).Count;
        await AdvanceAsync(2.0);
        Assert.That(CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)).Count, Is.GreaterThan(beats), "it beats for the new session");
    }

    [Test]
    public async Task A_command_that_meets_an_end_lets_go_and_says_so() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        await _control.EndThrottleAsync(_driver.SessionId!, CancellationToken.None);

        await _driver.SpeedAsync(30, null);

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(1));
        Assert.That((_driver.Loco, _driver.Ended, _driver.Notice), Is.EqualTo(((string?)null, true, ThrottleDriver.EndedNotice)));
    }

    [Test]
    public async Task A_command_that_meets_a_lapse_is_sent_once_after_the_retake() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        var thrown = false;
        _control.OnThrottle = (method, _) => {
            if (method == nameof(FakeControl.ThrottleSpeedAsync) && !thrown) {
                thrown = true;
                throw new UnknownEntityException("no throttle session 'x'; open a new one");
            }
            return Task.CompletedTask;
        };

        await _driver.SpeedAsync(30, null);

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(2));
        Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)), Has.Count.EqualTo(2));
        var speeds = CallsTo(nameof(FakeControl.ThrottleSpeedAsync));
        Assert.That(speeds, Has.Count.EqualTo(2), "the one that met the lapse, and once more");
        Assert.That(speeds[1].Args, Is.EqualTo(new object?[] { _driver.SessionId, "l1", 30, null }));
        Assert.That(_driver.Notice, Is.Null, "the user has acted");
    }

    [Test]
    public async Task A_command_that_meets_a_lapse_twice_fails_rather_than_loops() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        _control.OnThrottle = (method, _) => method == nameof(FakeControl.ThrottleSpeedAsync)
            ? throw new UnknownEntityException("no throttle session 'x'; open a new one") : Task.CompletedTask;

        Assert.ThrowsAsync<UnknownEntityException>(() => _driver.SpeedAsync(30, null));
        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(2));
    }

    [Test]
    public async Task An_unknown_loco_is_not_taken_for_a_lapse() {
        await _driver.StartAsync("Web throttle");
        Assert.ThrowsAsync<UnknownEntityException>(() => _driver.TakeAsync("nope"));
        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task The_notice_clears_on_the_next_command() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        _control.DropSessions();
        await AdvanceAsync(1.0);
        // The beat that finds the session gone finishes on the thread pool: wait for its notice (it was flaky under a full run).
        Assert.That(() => _driver.Notice, Is.Not.Null.After(5000, 10));

        await _driver.StopAsync();

        Assert.That(_driver.Notice, Is.Null);
    }

    [Test]
    public async Task Rename_opens_the_new_session_takes_the_loco_then_ends_the_old_one() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        var old = _driver.SessionId;
        var from = _control.Calls.Count;

        await _driver.RenameAsync("Trevor's phone");

        var after = _control.Calls.Skip(from).Select(c => (c.Method, string.Join(",", c.Args))).ToList();
        Assert.That(after, Is.EqualTo(new[] {
            (nameof(FakeControl.OpenThrottleAsync), "Trevor's phone"),
            (nameof(FakeControl.TakeLocoAsync), $"{_driver.SessionId},l1"),
            (nameof(FakeControl.EndThrottleAsync), old!)
        }));
        Assert.That(_driver.Name, Is.EqualTo("Trevor's phone"));
    }

    [Test]
    public async Task Dispose_ends_the_session_and_stops_beating() {
        await _driver.StartAsync("Web throttle");
        var s = _driver.SessionId;

        await _driver.DisposeAsync();
        await AdvanceAsync(5.0);

        Assert.That(CallsTo(nameof(FakeControl.EndThrottleAsync)).Single().Args, Is.EqualTo(new object?[] { s }));
        Assert.That(CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)), Is.Empty);
    }

    [Test]
    public async Task A_failed_beat_is_logged_and_the_next_one_still_runs() {
        await _driver.StartAsync("Web throttle");
        var failed = false;
        _control.OnThrottle = (method, _) => {
            if (method == nameof(FakeControl.ThrottleHeartbeatAsync) && !failed) {
                failed = true;
                throw new InvalidOperationException("server unavailable");
            }
            return Task.CompletedTask;
        };

        await AdvanceAsync(2.0);

        Assert.That(CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)), Has.Count.EqualTo(2));
        Assert.That(_log.Entries.Count(e => e.Level == LogLevel.Warning), Is.EqualTo(1));
        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(1), "a failed beat is not a lapse");
    }

    [Test]
    public async Task Beats_do_not_pile_up_while_one_is_out() {
        await _driver.StartAsync("Web throttle");
        var hang = new TaskCompletionSource();
        _control.OnThrottle = (method, _) => method == nameof(FakeControl.ThrottleHeartbeatAsync) ? hang.Task : Task.CompletedTask;

        await AdvanceAsync(3.0);

        Assert.That(CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)), Has.Count.EqualTo(1));
        hang.SetResult();
    }

    [Test]
    public async Task A_beat_and_a_command_that_meet_one_lapse_share_one_new_session() {
        _control.EchoThrottleCommands = true; // the fake refuses a loco the session does not hold, as the server does
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        _control.DropSessions();
        var gate = new TaskCompletionSource();
        _control.OnThrottle = async (method, _) => {
            if (method == nameof(FakeControl.OpenThrottleAsync)) await gate.Task; // the first recovery's open is slow
        };

        var beat = AdvanceAsync(1.0); // the beat finds no session and starts recovering
        await Task.Delay(20);
        var command = _driver.SpeedAsync(30, null); // the user moves the lever meanwhile
        await Task.Delay(20);
        gate.SetResult();
        await beat;
        await command;

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(2), "the start, and one recovery");
        Assert.That(_control.Throttles, Has.Count.EqualTo(1));
        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Last().Args[0], Is.EqualTo(_driver.SessionId));
        Assert.That(_control.State.Locos.Single(l => l.Id == "l1").Speed, Is.EqualTo(30));
        Assert.That(_driver.Notice, Is.Null, "the user drove on");
    }

    [Test]
    public async Task A_recovery_whose_take_fails_keeps_trying_and_never_drives_an_unheld_loco() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        _control.DropSessions();
        var fail = true;
        _control.OnThrottle = (method, _) =>
            fail && method == nameof(FakeControl.TakeLocoAsync) ? throw new InvalidOperationException("server unavailable") : Task.CompletedTask;

        await AdvanceAsync(1.0); // the recovery opens, but its take fails

        Assert.That(() => CallsTo(nameof(FakeControl.EndThrottleAsync)), Has.Count.EqualTo(1).After(2000, 10), "the half-made session is ended");
        Assert.That(_control.Throttles, Is.Empty);
        fail = false;
        await AdvanceAsync(1.0); // the next beat finds no session again and recovers properly
        Assert.That(() => _control.Throttles.SelectMany(t => t.Locos), Is.EqualTo(new[] { "l1" }).After(2000, 10));
        Assert.That(_control.Throttles.Single().Session, Is.EqualTo(_driver.SessionId));
        Assert.That(_driver.Notice, Is.Not.Null);
    }

    [Test]
    public async Task A_rename_whose_take_fails_keeps_the_old_session_holding_the_loco() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        var old = _driver.SessionId;
        _control.OnThrottle = (method, _) =>
            method == nameof(FakeControl.TakeLocoAsync) ? throw new InvalidOperationException("server unavailable") : Task.CompletedTask;

        Assert.ThrowsAsync<InvalidOperationException>(() => _driver.RenameAsync("Trevor's phone"));

        Assert.That(_driver.SessionId, Is.EqualTo(old));
        Assert.That(_control.Throttles.Select(t => t.Session), Is.EqualTo(new[] { old }), "the new one is ended, the old one kept");
        await AdvanceAsync(1.0);
        Assert.That(CallsTo(nameof(FakeControl.ThrottleHeartbeatAsync)).Last().Args[0], Is.EqualTo(old), "still beating for the session that holds the loco");
    }

    [Test]
    public async Task A_command_in_flight_when_a_rename_ends_the_old_session_goes_to_the_new_one_without_a_recovery() {
        _control.EchoThrottleCommands = true; // the fake refuses a session it no longer has, as the server does
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        var gate = new TaskCompletionSource();
        var held = 0;
        _control.OnThrottle = async (method, _) => {
            if (method == nameof(FakeControl.ThrottleSpeedAsync) && Interlocked.Increment(ref held) == 1) await gate.Task; // the first send is slow
        };

        var command = _driver.SpeedAsync(30, null); // out on the old session
        await Task.Delay(20);
        await _driver.RenameAsync("Trevor's phone"); // ends the old session meanwhile
        gate.SetResult();
        await command;

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)), Has.Count.EqualTo(2), "the start and the rename: no recovery");
        Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Last().Args[0], Is.EqualTo(_driver.SessionId));
        Assert.That(_control.Throttles, Has.Count.EqualTo(1));
        Assert.That(_driver.Notice, Is.Null, "the loco never stopped");
    }

    [Test]
    public async Task A_release_that_does_not_reach_the_server_keeps_the_loco() {
        await _driver.StartAsync("Web throttle");
        await _driver.TakeAsync("l1");
        _control.OnThrottle = (method, _) =>
            method == nameof(FakeControl.ReleaseLocoAsync) ? throw new InvalidOperationException("server unavailable") : Task.CompletedTask;

        Assert.ThrowsAsync<InvalidOperationException>(() => _driver.ReleaseAsync());

        Assert.That(_driver.Loco, Is.EqualTo("l1"));
    }
}
