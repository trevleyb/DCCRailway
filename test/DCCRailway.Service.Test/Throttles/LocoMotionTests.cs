using DCCRailway.Common.Types;
using DCCRailway.Service.Throttles;
using Microsoft.Extensions.Time.Testing;

namespace DCCRailway.Service.Test.Throttles;

/// <summary>Momentum and the brake on the server (R7a): the ramp toward a notch, each brake position's rate, and every way it ends.</summary>
[TestFixture]
public class LocoMotionTests {
    private FakeTimeProvider _clock = null!;
    private LocoMotion _motion = null!;
    private readonly List<(string Loco, int Speed)> _sent = [];
    private readonly List<string> _estops = [];
    private int _now;
    private bool _fail;
    private TaskCompletionSource? _hold; // when set, a send waits on it (a step queued behind another command)
    private readonly List<CancellationToken> _tokens = [];
    private readonly List<DCCDirection?> _directions = [];

    [SetUp]
    public void SetUp() {
        _sent.Clear();
        _estops.Clear();
        _now = 0;
        _fail = false;
        _clock = new FakeTimeProvider();
        _hold = null;
        _tokens.Clear();
        _directions.Clear();
        _motion = new LocoMotion(_clock, _ => _now, (loco, speed, dir, ct) => {
            if (_fail) return Task.FromException(new InvalidOperationException("connection gone"));
            _tokens.Add(ct);
            _directions.Add(dir);
            _sent.Add((loco, speed));
            _now = speed;
            return _hold?.Task ?? Task.CompletedTask;
        }, loco => {
            _estops.Add(loco);
            _now = 0;
            return Task.CompletedTask;
        });
    }

    [TearDown]
    public void TearDown() => _motion.Dispose();

    private void Run(double seconds) {
        for (var t = 0; t < (int)Math.Round(seconds * 10); t++) _clock.Advance(TimeSpan.FromMilliseconds(100));
    }

    [Test]
    public async Task Momentum_eases_up_to_the_notch_at_its_rate() {
        await _motion.DriveAsync("gp9", 63, momentum: 5, BrakePosition.Release); // 12.6 steps a second

        Run(1);
        Assert.That(_now, Is.EqualTo(12));
        Run(4);
        Assert.That(_now, Is.EqualTo(63));
        Assert.That(_motion.State("gp9"), Is.Null, "finished");
        Assert.That(_sent.Select(s => s.Speed), Is.Ordered.Ascending.And.Unique, "a step only when the whole speed changes");
    }

    [Test]
    public async Task Momentum_eases_down_too() {
        _now = 60;
        await _motion.DriveAsync("gp9", 0, momentum: 5, BrakePosition.Release);
        Run(1);
        Assert.That(_now, Is.EqualTo(48)); // 60 − 12.6, whole steps
    }

    [Test]
    public async Task No_momentum_sends_the_notch_at_once() {
        await _motion.DriveAsync("gp9", 40, momentum: 0, BrakePosition.Release);
        Assert.That(_sent, Is.EqualTo(new[] { ("gp9", 40) }));
        Assert.That(_motion.State("gp9"), Is.Null);
    }

    [Test]
    public async Task The_brake_slows_at_its_rate_until_released_then_it_eases_back() {
        _now = 60;
        await _motion.DriveAsync("gp9", 60, momentum: 5, BrakePosition.Service); // 15 steps a second
        Run(1);
        Assert.That(_now, Is.EqualTo(45));
        Assert.That(_motion.State("gp9"), Is.EqualTo(new MotionState("gp9", 60, 5, BrakePosition.Service, 45)));

        await _motion.DriveAsync("gp9", 60, momentum: 5, BrakePosition.Release);
        Run(1);
        Assert.That(_now, Is.EqualTo(57));
    }

    [Test]
    public async Task Each_brake_position_has_its_own_rate() {
        foreach (var (brake, after) in new[] { (BrakePosition.Minimum, 120), (BrakePosition.Full, 91) }) {
            _now = 126;
            await _motion.DriveAsync("gp9", 126, momentum: 0, brake);
            Run(1);
            Assert.That(_now, Is.EqualTo(after), brake.ToString());
            _motion.End("gp9");
        }
    }

    [Test]
    public async Task A_brake_holds_the_loco_at_zero_until_released() {
        _now = 3;
        await _motion.DriveAsync("gp9", 60, momentum: 5, BrakePosition.Full);
        Run(2);
        Assert.That(_now, Is.EqualTo(0));
        Assert.That(_motion.State("gp9"), Is.Not.Null, "still held by the brake");
    }

    [Test]
    public async Task Emergency_is_an_estop_at_once_and_ends_the_ease() {
        _now = 80;
        await _motion.DriveAsync("gp9", 80, momentum: 5, BrakePosition.Emergency);
        Assert.That(_estops, Is.EqualTo(new[] { "gp9" }));
        Run(1);
        Assert.That(_sent, Is.Empty);
        Assert.That(_motion.State("gp9"), Is.Null);
    }

    [Test]
    public async Task Stop_all_ends_every_ease_and_nothing_follows() {
        await _motion.DriveAsync("gp9", 100, momentum: 5, BrakePosition.Release);
        await _motion.DriveAsync("switcher", 100, momentum: 5, BrakePosition.Release);
        Run(0.5);
        var before = _sent.Count;

        _motion.EndAll();
        Run(2);

        Assert.That(_sent, Has.Count.EqualTo(before));
        Assert.That((_motion.State("gp9"), _motion.State("switcher")), Is.EqualTo(((MotionState?)null, (MotionState?)null)));
    }

    [Test]
    public async Task A_plain_speed_ends_the_ease() {
        await _motion.DriveAsync("gp9", 100, momentum: 5, BrakePosition.Release);
        Run(0.5);
        _motion.End("gp9");
        var before = _sent.Count;
        Run(1);
        Assert.That(_sent, Has.Count.EqualTo(before));
    }

    [Test]
    public async Task A_failed_send_ends_the_ease() {
        await _motion.DriveAsync("gp9", 100, momentum: 5, BrakePosition.Release);
        _fail = true;
        Run(0.3);
        Assert.That(_motion.State("gp9"), Is.Null);
    }

    [Test]
    public void Momentum_outside_0_to_10_and_speed_outside_0_to_126_are_refused() {
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _motion.DriveAsync("gp9", 10, momentum: 11, BrakePosition.Release));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _motion.DriveAsync("gp9", 127, momentum: 1, BrakePosition.Release));
    }

    // ---- review fix C1: a step queued behind other commands must not run after the ease ended

    [Test]
    public async Task Stop_all_cancels_a_step_still_queued() {
        _hold = new TaskCompletionSource();
        await _motion.DriveAsync("gp9", 126, momentum: 1, BrakePosition.Release);
        Run(0.1);
        Assert.That(_tokens, Has.Count.EqualTo(1), "one step on its way");

        _motion.EndAll();

        Assert.That(_tokens[0].IsCancellationRequested, Is.True, "the queued step is abandoned, not run after the stop");
        _hold.SetResult();
    }

    [Test]
    public async Task Ending_one_loco_cancels_its_queued_step() {
        _hold = new TaskCompletionSource();
        await _motion.DriveAsync("gp9", 126, momentum: 1, BrakePosition.Release);
        Run(0.1);

        _motion.End("gp9");

        Assert.That(_tokens.Single().IsCancellationRequested, Is.True);
        _hold.SetResult();
    }

    [Test]
    public async Task An_emergency_brake_cancels_a_queued_step() {
        _hold = new TaskCompletionSource();
        await _motion.DriveAsync("gp9", 126, momentum: 1, BrakePosition.Release);
        Run(0.1);

        await _motion.DriveAsync("gp9", 0, momentum: 1, BrakePosition.Emergency);

        Assert.That(_tokens.Single().IsCancellationRequested, Is.True);
        _hold.SetResult();
    }

    // ---- review fix I1: a reverse mid-ease must not be undone by the next step, which would carry the old direction

    [Test]
    public async Task Every_step_carries_the_direction_last_driven() {
        _now = 5;
        await _motion.DriveAsync("gp9", 0, momentum: 5, BrakePosition.Release, DCCDirection.Forward);
        await _motion.DriveAsync("gp9", 50, momentum: 5, BrakePosition.Release, DCCDirection.Reverse);

        Run(1);

        Assert.That(_directions, Is.Not.Empty.And.All.EqualTo(DCCDirection.Reverse));
    }

    [Test]
    public async Task A_drive_with_no_direction_keeps_the_one_before() {
        await _motion.DriveAsync("gp9", 60, momentum: 5, BrakePosition.Release, DCCDirection.Reverse);
        await _motion.DriveAsync("gp9", 80, momentum: 5, BrakePosition.Release);

        Run(1);

        Assert.That(_directions, Is.Not.Empty.And.All.EqualTo(DCCDirection.Reverse));
    }

    // ---- review fix I2: a restart ends every ease; a braked or slowing train must not be left running

    [Test]
    public async Task Settling_stops_a_braked_loco_and_takes_a_slowing_one_to_its_notch_but_never_speeds_one_up() {
        _now = 80;
        await _motion.DriveAsync("braked", 80, momentum: 5, BrakePosition.Full, DCCDirection.Forward);
        await _motion.DriveAsync("slowing", 20, momentum: 5, BrakePosition.Release, DCCDirection.Reverse);
        _now = 10;
        await _motion.DriveAsync("rising", 100, momentum: 5, BrakePosition.Release);

        var settled = _motion.Settle();

        Assert.Multiple(() => {
            Assert.That(settled, Is.EquivalentTo(new[] {
                new LocoMotion.Settled("braked", 0, DCCDirection.Forward), new LocoMotion.Settled("slowing", 20, DCCDirection.Reverse)
            }), "the rising one stays at the speed it had reached");
            Assert.That(_motion.State("braked"), Is.Null);
            Assert.That(_motion.State("rising"), Is.Null);
        });
    }
}
