namespace DCCRailway.Service.Throttles;

/// <summary>A diesel cab's brake handle, from off to an emergency stop.</summary>
public enum BrakePosition { Release, Minimum, Service, Full, Emergency }

/// <summary>A loco the server is easing: the speed asked for, the momentum and brake it eases with, and the speed sent so far.</summary>
public sealed record MotionState(string Loco, int Target, int Momentum, BrakePosition Brake, int Speed);

/// <summary>
/// Momentum and the brake, run on the server (spec: Throttles) so a train keeps easing when the phone sleeps. Each loco being
/// eased has a target speed, a momentum (0 to 10: <c>2 × m</c> seconds from 0 to full, up or down; 0 sends the target at
/// once) and a brake position (Minimum 6, Service 15, Full 35 speed steps a second, until released; Emergency is an e-stop at
/// once). While braked the speed only falls; released, it eases back to the target. One timer steps every eased loco every
/// 100 ms and sends a speed only when the whole speed changes, rounded toward where it started. Easing ends when the speed
/// reaches the target with the brake off, on <see cref="End"/> or <see cref="EndAll"/> (any other speed, stop or e-stop), or
/// when a send fails.
/// </summary>
public sealed class LocoMotion : IDisposable {
    public const int MaxMomentum = 10, MaxSpeed = 126;
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    private sealed class Ease {
        public required int Target;
        public required int Momentum;
        public required BrakePosition Brake;
        public required double Exact;
        public required int Sent;
        public bool Sending;
    }

    private readonly TimeProvider _time;
    private readonly Func<string, int> _speedNow;
    private readonly Func<string, int, Task> _send;
    private readonly Func<string, Task> _emergency;
    private readonly Dictionary<string, Ease> _eases = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private ITimer? _timer;
    private bool _disposed;

    /// <param name="speedNow">The loco's speed as last known (where an ease starts).</param>
    /// <param name="send">Sends a speed (the loco's own direction kept).</param>
    /// <param name="emergency">E-stops the loco.</param>
    public LocoMotion(TimeProvider time, Func<string, int> speedNow, Func<string, int, Task> send, Func<string, Task> emergency) {
        _time = time;
        _speedNow = speedNow;
        _send = send;
        _emergency = emergency;
    }

    /// <summary>Speed steps a second the brake takes off.</summary>
    public static double BrakeRate(BrakePosition brake) => brake switch {
        BrakePosition.Minimum => 6, BrakePosition.Service => 15, BrakePosition.Full => 35, _ => 0
    };

    /// <summary>Speed steps a second momentum <paramref name="m"/> eases by (infinite for 0).</summary>
    public static double MomentumRate(int m) => m == 0 ? double.PositiveInfinity : MaxSpeed / (2.0 * m);

    /// <summary>Eases <paramref name="loco"/> toward <paramref name="target"/>, or takes the new target, momentum and brake if it is easing.</summary>
    public Task DriveAsync(string loco, int target, int momentum, BrakePosition brake) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfLessThan(target, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(target, MaxSpeed);
        ArgumentOutOfRangeException.ThrowIfLessThan(momentum, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(momentum, MaxMomentum);
        if (brake == BrakePosition.Emergency) {
            End(loco);
            return _emergency(loco);
        }
        if (momentum == 0 && brake == BrakePosition.Release) {
            End(loco);
            return _send(loco, target);
        }
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_eases.TryGetValue(loco, out var ease)) {
                (ease.Target, ease.Momentum, ease.Brake) = (target, momentum, brake);
            } else {
                var now = Math.Clamp(_speedNow(loco), 0, MaxSpeed);
                _eases[loco] = new Ease { Target = target, Momentum = momentum, Brake = brake, Exact = now, Sent = now };
            }
            _timer ??= _time.CreateTimer(_ => Tick(), null, Step, Step);
        }
        return Task.CompletedTask;
    }

    /// <summary>What the server is doing with <paramref name="loco"/>: null when it is not easing it.</summary>
    public MotionState? State(string loco) {
        lock (_gate) {
            return _eases.TryGetValue(loco, out var e) ? new MotionState(loco, e.Target, e.Momentum, e.Brake, e.Sent) : null;
        }
    }

    /// <summary>Stops easing <paramref name="loco"/>; nothing more is sent for it.</summary>
    public void End(string loco) {
        lock (_gate) {
            _eases.Remove(loco);
            StopTimerIfIdle();
        }
    }

    /// <summary>Stops easing every loco (Stop all).</summary>
    public void EndAll() {
        lock (_gate) {
            _eases.Clear();
            StopTimerIfIdle();
        }
    }

    private void StopTimerIfIdle() {
        if (_eases.Count > 0 || _timer is null) return;
        _timer.Dispose();
        _timer = null;
    }

    private void Tick() {
        var sends = new List<(string Loco, int Speed, Ease Ease)>();
        lock (_gate) {
            var dt = Step.TotalSeconds;
            foreach (var (loco, e) in _eases.ToList()) {
                if (e.Sending) continue;
                var start = e.Exact;
                if (e.Brake != BrakePosition.Release) {
                    var rate = Math.Max(BrakeRate(e.Brake), e.Target < start ? MomentumRate(e.Momentum) : 0);
                    var floor = e.Target < start && double.IsPositiveInfinity(rate) ? e.Target : 0;
                    e.Exact = Math.Max(Math.Min(start - rate * dt, start), floor);
                } else {
                    var rate = MomentumRate(e.Momentum);
                    e.Exact = e.Target > start ? Math.Min(start + rate * dt, e.Target) : Math.Max(start - rate * dt, e.Target);
                }
                var whole = e.Exact >= e.Sent ? (int)Math.Floor(e.Exact + 1e-9) : (int)Math.Ceiling(e.Exact - 1e-9);
                if (whole != e.Sent) {
                    e.Sent = whole;
                    e.Sending = true;
                    sends.Add((loco, whole, e));
                }
                if (e.Brake == BrakePosition.Release && e.Sent == e.Target && Math.Abs(e.Exact - e.Target) < 1e-9 && !e.Sending) _eases.Remove(loco);
            }
        }
        foreach (var (loco, speed, ease) in sends) {
            Task task;
            try {
                task = _send(loco, speed);
            } catch (Exception) {
                task = Task.FromException(new InvalidOperationException("send failed"));
            }
            if (task.IsCompleted) Sent(loco, ease, task);
            else task.ContinueWith(t => Sent(loco, ease, t), TaskScheduler.Default);
        }
    }

    /// <summary>A send finished: a failure ends the ease; reaching the target with the brake off finishes it.</summary>
    private void Sent(string loco, Ease ease, Task task) {
        lock (_gate) {
            ease.Sending = false;
            if (!_eases.TryGetValue(loco, out var now) || !ReferenceEquals(now, ease)) return;
            if (task.IsFaulted || task.IsCanceled
                || (ease.Brake == BrakePosition.Release && ease.Sent == ease.Target && Math.Abs(ease.Exact - ease.Target) < 1e-9)) {
                _eases.Remove(loco);
                StopTimerIfIdle();
            }
        }
    }

    public void Dispose() {
        lock (_gate) {
            _disposed = true;
            _eases.Clear();
            _timer?.Dispose();
            _timer = null;
        }
    }
}
