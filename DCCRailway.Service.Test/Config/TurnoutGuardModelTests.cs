using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Turnouts;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// Random sequences of commands, sensor changes, time, connection losses, first polls and edits, run twice on the same
/// hardware history: once with the edits and once without (the twin). After every step:
/// <list type="bullet">
/// <item>where an edit rewired an unconfirmed turnout (gave it feedback, changed its input or invert, reopened its
/// connection, or came while the connection was down), its position is known only with a hardware change of its input
/// after the command, held for the settle time (within the travel time only to the commanded position), or the first
/// poll of an input never read, agreeing with the command;</item>
/// <item>anywhere else an edited turnout that is known reads what the twin's turnout on the same points and input reads
/// (never more permissive), and a mismatch it reports the twin reports too;</item>
/// <item>at the end, after everything has settled, such a turnout is known whenever the twin's is (never stuck), and
/// a command that the sensor follows makes every turnout known.</item>
/// </list>
/// The connection is a SensorFake with its own reconnect clock; in NCE mode its readings are forgotten on a loss and
/// come back only with the first poll, which reports every input.
/// </summary>
[TestFixture]
public class TurnoutGuardModelTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Travel = TurnoutTracker.FeedbackTimeout;
    private static readonly int[] Addresses = [1, 2];
    private static readonly int[] Inputs = [20, 21, 22];
    private static readonly string[] Sensors = ["fb1", "fb2", "fb3"];

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(2);
        }
    }

    private static DCCTurnoutState Position(bool active, bool invert) => active != invert ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed;

    /// <summary>One service on its own fake connection, fed the shared hardware history.</summary>
    private sealed class World {
        public required RailwayService Svc { get; init; }
        public required CountingTimeProvider Time { get; init; }
        public required CountingTimeProvider ConnectionTime { get; init; }
        public required string ConnectionId { get; set; }
        public bool Down { get; set; }
        public bool Unpolled { get; set; } // NCE: no reading since the connection came up
        public bool EverPolled { get; set; }
        public int ReconnectTimers { get; set; }
        public List<(DateTimeOffset At, string Id, DCCTurnoutState Commanded, DCCTurnoutState Reported)> Mismatches { get; } = [];
        public IConnection Connection => Svc.Connections[ConnectionId];
        public FakeSensors Readings => (FakeSensors)Connection.GetService<ISensorService>();
        public IReadOnlyList<TurnoutConfig> Turnouts => Svc.Config.Turnouts;

        public TurnoutConfig? At(int address) => Turnouts.FirstOrDefault(t => t.Address == address);

        public (int Input, bool Invert)? Watched(TurnoutConfig? t) =>
            t?.Feedback is { } fb ? (Svc.Config.Sensors.First(s => s.Id == fb).Number!.Value, t.FeedbackInvert) : null;
    }

    /// <summary>The last command to one set of points, until the edited world establishes their position.</summary>
    private sealed class Command {
        public required DCCTurnoutState State { get; init; }
        public required DateTimeOffset At { get; init; }
        public (int Input, bool Invert)? Watched { get; set; }
        public bool Rewired { get; set; }
        public bool UnreadAtRewire { get; set; }
    }

    private sealed class Run(int seed, bool nce, World edited, World twin) {
        private readonly Random _random = new(seed);
        private readonly Dictionary<int, bool> _hardware = Inputs.ToDictionary(n => n, _ => false);
        private readonly Dictionary<int, DateTimeOffset> _changed = []; // the last hardware change of each input
        private readonly Dictionary<int, Command> _commands = [];
        private readonly Dictionary<int, bool> _aligned = Addresses.ToDictionary(a => a, _ => true); // edited and twin watch alike since the last command
        private readonly List<string> _log = [];
        private int _next = 10;
        private int _checkedMismatches;

        public int ProvedAfterRewire { get; private set; }
        public int ComparedWithTwin { get; private set; }

        private DateTimeOffset Now => edited.Time.GetUtcNow();
        private T Pick<T>(IReadOnlyList<T> from) => from[_random.Next(from.Count)];
        private World[] Both => [edited, twin];
        private string History => $"seed {seed} nce {nce}:\n" + string.Join("\n", _log);

        public async Task Step() {
            switch (_random.Next(21)) {
                case < 4: await Throw(Pick(Addresses), Pick([DCCTurnoutState.Closed, DCCTurnoutState.Thrown])); break;
                case < 9: await Sensor(Pick(Inputs), _random.Next(2) == 0); break;
                case < 12: Advance(TimeSpan.FromMilliseconds(Pick([100, 400, 500, 3000, 10000]))); break;
                case 12: await Fault(); break;
                case 13: await Reconnect(); break;
                case 14 or 15: await FirstPoll(); break;
                default: await Edit(); break;
            }
            Check();
        }

        private async Task Throw(int address, DCCTurnoutState state) {
            _log.Add($"turnout {address} {state} at {Now:HH:mm:ss.fff}");
            var t = edited.At(address);
            var atRest = t?.Feedback != null && edited.Svc.State.TurnoutPosition(t.Id) == state;
            var sent = false;
            foreach (var w in Both) {
                try {
                    await w.Svc.SetTurnoutAsync($"{w.ConnectionId}:{address}", state).WaitAsync(Wait);
                    sent |= w == edited;
                } catch (Controller.Connections.Exceptions.ConnectionUnavailableException) {
                    // down: in both worlds
                }
            }
            if (!sent) return;
            _aligned[address] = t != null && twin.At(address) is { } theirs && edited.Watched(t) == twin.Watched(theirs);
            if (atRest) {
                if (_commands.TryGetValue(address, out var c)) _commands[address] = new Command { State = state, At = Now, Watched = c.Watched };
                return;
            }
            _commands[address] = new Command { State = state, At = Now, Watched = edited.Watched(t) };
        }

        private async Task Sensor(int number, bool active) {
            _log.Add($"sensor {number} {active}");
            if (_hardware[number] == active) return;
            _hardware[number] = active;
            _changed[number] = Now;
            foreach (var w in Both) {
                if (w.Down) {
                    if (!nce) w.Readings.Set(number, active); // read when it is back
                } else if (!w.Unpolled) {
                    w.Readings.Set(number, active);
                    ((FakeConnection)w.Connection).Publish(new SensorChanged(w.ConnectionId, number, active));
                }
            }
            await Task.CompletedTask;
        }

        private void Advance(TimeSpan by) {
            _log.Add($"advance {by.TotalMilliseconds}");
            foreach (var w in Both) w.Time.Advance(by);
        }

        private async Task Fault() {
            if (edited.Down) return;
            _log.Add("fault");
            foreach (var w in Both) {
                w.ReconnectTimers = w.ConnectionTime.TimersCreated;
                ((FakeConnection)w.Connection).Fault(new IOException("unplugged"));
                await WaitUntil(() => w.Svc.State.Connection(w.ConnectionId) == ConnectionState.Faulted, "faulted");
                w.Down = true;
                if (nce) w.Readings.Clear();
            }
        }

        private async Task Reconnect() {
            if (!edited.Down) return;
            _log.Add("reconnect");
            foreach (var w in Both) {
                await WaitUntil(() => w.ConnectionTime.TimersCreated > w.ReconnectTimers, "reconnect delay armed");
                w.ConnectionTime.Advance(ConnectionBase.Backoff[0]);
                await WaitUntil(() => w.Svc.State.Connection(w.ConnectionId) == ConnectionState.Connected, "reconnected");
                w.Down = false;
                w.Unpolled = nce;
                await Read(w);
            }
        }

        // Without NCE the service reads every input when the connection is up: wait for it.
        private async Task Read(World w) {
            if (nce) return;
            foreach (var n in Inputs) await WaitUntil(() => w.Svc.State.Sensor(w.ConnectionId, n) == _hardware[n], $"input {n} read");
        }

        private async Task FirstPoll() {
            foreach (var w in Both.Where(w => !w.Down && w.Unpolled)) {
                _log.Add(w == edited ? "first poll" : "first poll (twin)");
                w.Unpolled = false;
                w.EverPolled = true;
                foreach (var n in Inputs) {
                    w.Readings.Set(n, _hardware[n]);
                    ((FakeConnection)w.Connection).Publish(new SensorChanged(w.ConnectionId, n, _hardware[n]));
                }
            }
            await Task.CompletedTask;
        }

        private async Task Edit() {
            var config = edited.Svc.Config;
            var renames = new List<RenameRecord>();
            var reopen = false;
            var count = _random.Next(1, 3);
            for (var i = 0; i < count; i++) {
                var turnouts = config.Turnouts.ToList();
                var t = turnouts.Count == 0 ? -1 : _random.Next(turnouts.Count);
                switch (t < 0 ? Pick([0, 1, 3]) : _random.Next(11)) {
                    case 0:
                        _log.Add("edit: unrelated");
                        config = config with { Locos = [.. config.Locos, new LocoConfig($"L{_next}", _next++, edited.ConnectionId)] };
                        continue;
                    case 1:
                        if (edited.Down || i > 0) continue; // a reopen opens at once: keep both worlds' connections alike
                        _log.Add("edit: reopen");
                        reopen = true;
                        config = config with {
                            Connections = [new ConnectionConfig { Name = edited.ConnectionId, Plugin = "SensorFake", Options = new Dictionary<string, string> { ["x"] = $"{_next++}" } }]
                        };
                        continue;
                    case 2:
                        if (renames.Count > 0) continue;
                        var id = $"c{_next++}";
                        _log.Add($"edit: connection renamed {id}");
                        var outcome = ConfigEdits.Apply(config, [new ConfigEdit.Rename(ConfigKind.Connections, edited.ConnectionId, id)]);
                        config = outcome.Next;
                        renames.AddRange(outcome.Renames);
                        SensorFakeFactory.Times[id] = edited.ConnectionTime;
                        continue;
                    case 3:
                        if (Addresses.Except(turnouts.Select(x => x.Address)).ToArray() is not { Length: > 0 } free) continue;
                        turnouts.Add(new TurnoutConfig($"t{_next++}", config.Connections[0].Id, Pick(free), Startup: "none",
                            Feedback: Pick(Sensors), FeedbackInvert: _random.Next(4) == 0));
                        break;
                    case 4: turnouts.RemoveAt(t); break;
                    case 5: turnouts[t] = turnouts[t] with { Feedback = turnouts[t].Feedback == null ? Pick(Sensors) : null }; break;
                    case 6: turnouts[t] = turnouts[t] with { FeedbackInvert = !turnouts[t].FeedbackInvert }; break;
                    case 7:
                        if (renames.Any(r => r.Kind == ConfigKind.Turnouts && r.NewId == turnouts[t].Id)) continue;
                        var newId = $"t{_next++}";
                        renames.Add(new RenameRecord(ConfigKind.Turnouts, turnouts[t].Id, newId));
                        turnouts[t] = turnouts[t] with { Id = newId };
                        break;
                    case 8:
                        var numbers = Inputs.OrderBy(_ => _random.Next()).ToArray();
                        _log.Add($"edit: sensors on {string.Join(",", numbers)}");
                        config = config with { Sensors = config.Sensors.Select((s, k) => s with { Number = numbers[k] }).ToList() };
                        continue;
                    case 9:
                        if (turnouts.Count == 2) {
                            (turnouts[0], turnouts[1]) = (turnouts[0] with { Address = turnouts[1].Address }, turnouts[1] with { Address = turnouts[0].Address });
                        } else turnouts[t] = turnouts[t] with { Address = 3 - turnouts[t].Address };
                        break;
                    default:
                        turnouts[t] = turnouts[t] with { Feedback = Pick(Sensors) };
                        break;
                }
                config = config with { Turnouts = turnouts };
                _log.Add("edit: " + string.Join(", ", turnouts.Select(x => $"{x.Id}@{x.Address} {x.Feedback}{(x.FeedbackInvert ? " inverted" : "")}")));
            }
            var down = edited.Down;
            var watchedBefore = Addresses.ToDictionary(a => a, a => edited.Watched(edited.At(a)));
            // Where the edit can find the turnout unknown: none there, no feedback (an edit adding it makes it unknown), or unknown.
            var unknown = Addresses.Where(a => edited.At(a) is not { Feedback: not null } x || edited.Svc.State.TurnoutPosition(x.Id) == DCCTurnoutState.Unknown).ToHashSet();
            var connection = config.Connections[0].Id;
            SensorFakeFactory.Setup[connection] = s => { if (!nce) foreach (var n in Inputs) s.Set(n, _hardware[n]); };
            await edited.Svc.ApplyConfigAsync(config, renames, CancellationToken.None).WaitAsync(Wait);
            edited.ConnectionId = connection;
            if (reopen) {
                await WaitUntil(() => edited.Svc.State.Connection(connection) == ConnectionState.Connected, "reopened");
                edited.Unpolled = nce;
                await Read(edited);
            }

            foreach (var a in Addresses)
                if (edited.Watched(edited.At(a)) != watchedBefore[a] || reopen) _aligned[a] = false;
            foreach (var (address, c) in _commands.ToList()) {
                var now = edited.Watched(edited.At(address));
                if (now is null) continue; // a removed turnout or feedback: the points keep the input they had
                if (c.Watched is null && Now - c.At >= Travel) {
                    _commands.Remove(address); // at rest before it had feedback
                    continue;
                }
                if (!unknown.Contains(address)) continue;
                if (now != c.Watched || down || reopen) {
                    if (!c.Rewired) c.UnreadAtRewire = nce && !edited.EverPolled;
                    c.Rewired = true;
                }
                c.Watched = now;
            }
        }

        private void Check() {
            foreach (var t in edited.Turnouts.Where(t => t.Feedback != null)) {
                var position = edited.Svc.State.TurnoutPosition(t.Id);
                var watched = edited.Watched(t)!.Value;
                _commands.TryGetValue(t.Address, out var command);
                if (command is { Rewired: true }) {
                    if (position == DCCTurnoutState.Unknown) continue;
                    var input = watched.Input;
                    var held = _changed.TryGetValue(input, out var at) && at >= command.At && Now - at >= Settle
                               && Position(_hardware[input], watched.Invert) == position
                               && (position == command.State || at - command.At >= Travel);
                    var firstPoll = command.UnreadAtRewire && position == command.State && Position(_hardware[input], watched.Invert) == position;
                    if (!held && !firstPoll) Assert.Fail($"{t.Id}@{t.Address} is {position} after a rewiring edit, with no change of input {input} since the command ({command.State} at {command.At:HH:mm:ss.fff}, now {Now:HH:mm:ss.fff})\n{History}");
                    ProvedAfterRewire++;
                    _commands.Remove(t.Address);
                    continue;
                }
                if (position != DCCTurnoutState.Unknown) {
                    if (Comparable(t) is { } other) {
                        var theirs = twin.Svc.State.TurnoutPosition(other.Id);
                        if (theirs != position) Assert.Fail($"{t.Id}@{t.Address} is {position}, without the edits {theirs}\n{History}");
                        ComparedWithTwin++;
                    }
                    _commands.Remove(t.Address); // established
                }
            }
            var mismatches = edited.Mismatches.Skip(_checkedMismatches).ToList();
            _checkedMismatches = edited.Mismatches.Count;
            foreach (var m in mismatches) {
                if (edited.Turnouts.FirstOrDefault(t => t.Id == m.Id) is not { } t || _commands.TryGetValue(t.Address, out var c) && c.Rewired) continue;
                if (Comparable(t) is not { } other) continue;
                if (!twin.Mismatches.Contains((m.At, other.Id, m.Commanded, m.Reported)))
                    Assert.Fail($"{t.Id}@{t.Address}: mismatch {m.Commanded}/{m.Reported} at {m.At:HH:mm:ss.fff} that the twin doesn't report\n{History}");
            }
        }

        // The twin's turnout on the same points watching the same input the same way, while both connections are alike.
        private TurnoutConfig? Comparable(TurnoutConfig t) {
            if (edited.Down != twin.Down || edited.Unpolled != twin.Unpolled || !_aligned[t.Address]) return null;
            var other = twin.At(t.Address);
            return other != null && twin.Watched(other) == edited.Watched(t) ? other : null;
        }

        /// <summary>Everything settles: what the twin knows, the edited world knows (unless an edit rewired it since its last
        /// command); then a command that the sensor follows makes every turnout known.</summary>
        public async Task Finish() {
            await Reconnect();
            await FirstPoll();
            Advance(Travel + Settle);
            Check();
            foreach (var t in edited.Turnouts.Where(t => t.Feedback != null)) {
                if (_commands.TryGetValue(t.Address, out var c) && c.Rewired) continue;
                if (Comparable(t) is not { } other) continue;
                var theirs = twin.Svc.State.TurnoutPosition(other.Id);
                if (theirs != DCCTurnoutState.Unknown)
                    Assert.That(edited.Svc.State.TurnoutPosition(t.Id), Is.EqualTo(theirs), $"{t.Id}@{t.Address} stuck where the twin is known\n{History}");
            }
            foreach (var t in edited.Turnouts.Where(t => t.Feedback != null).ToList()) {
                var (input, invert) = edited.Watched(t)!.Value;
                var target = edited.Svc.State.TurnoutPosition(t.Id) == DCCTurnoutState.Thrown ? DCCTurnoutState.Closed : DCCTurnoutState.Thrown;
                await Throw(t.Address, target);
                await Sensor(input, (target == DCCTurnoutState.Thrown) != invert);
                Advance(Travel);
                Assert.That(edited.Svc.State.TurnoutPosition(t.Id), Is.EqualTo(target), $"{t.Id}@{t.Address} stuck after a command\n{History}");
            }
        }
    }

    private static async Task<World> StartWorld(bool nce) {
        var hw = $"hw{Guid.NewGuid():N}";
        var time = new CountingTimeProvider();
        var connectionTime = new CountingTimeProvider();
        SensorFakeFactory.Times[hw] = connectionTime;
        SensorFakeFactory.Setup[hw] = s => { if (!nce) foreach (var n in Inputs) s.Set(n, false); };
        var plugins = new ConnectionPluginRegistry(Logger.None);
        plugins.Register(typeof(SensorFakeFactory));
        var svc = new RailwayService(new RailwayConfig {
            Connections = [new ConnectionConfig { Name = hw, Plugin = "SensorFake" }],
            Sensors = Sensors.Select((s, i) => new SensorConfig(s, hw, Inputs[i], null)).ToList(),
            Turnouts = [new TurnoutConfig("t1", hw, 1, Startup: "none", Feedback: "fb1"), new TurnoutConfig("t2", hw, 2, Startup: "none", Feedback: "fb2")]
        }, plugins, Logger.None, time);
        var world = new World { Svc = svc, Time = time, ConnectionTime = connectionTime, ConnectionId = hw, Unpolled = nce };
        svc.EventRaised += (_, e) => {
            if (e is TurnoutFeedbackMismatch m) lock (world.Mismatches) world.Mismatches.Add((time.GetUtcNow(), m.TurnoutId, m.Commanded, m.Reported));
        };
        await svc.StartAsync().WaitAsync(Wait);
        return world;
    }

    [Test]
    public async Task RandomSequences_EditsNeverMorePermissiveNorStuck([Values] bool nce) {
        var proved = 0;
        var compared = 0;
        for (var seed = 1; seed <= 80; seed++) {
            var edited = await StartWorld(nce);
            var twin = await StartWorld(nce);
            await using var a = edited.Svc;
            await using var b = twin.Svc;
            var run = new Run(seed, nce, edited, twin);
            for (var step = 0; step < 150; step++) await run.Step();
            await run.Finish();
            proved += run.ProvedAfterRewire;
            compared += run.ComparedWithTwin;
        }
        TestContext.Out.WriteLine($"proved after a rewiring edit: {proved}; compared with the twin: {compared}");
        Assert.That(proved, Is.GreaterThan(5), "the sequences reach positions proved after a rewiring edit");
        Assert.That(compared, Is.GreaterThan(50), "and positions compared with the twin");
    }
}
