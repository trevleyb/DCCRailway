using System.Text.Json;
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
        public bool EverReconnected { get; set; }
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
        private readonly Dictionary<int, DateTimeOffset> _changed = []; // the last change of each input the service can know of
        private readonly Dictionary<int, bool> _live = Inputs.ToDictionary(n => n, _ => false); // its value then
        private readonly Dictionary<int, Command> _commands = [];
        private readonly Dictionary<int, bool> _aligned = Addresses.ToDictionary(a => a, _ => true); // edited and twin watch alike since the last command
        private readonly List<string> _log = [];
        private readonly HashSet<int> _pending = []; // inputs whose event is on the way
        private readonly HashSet<int> _unseen = [];
        // Commands sent with no feedback on their points that an edit gave feedback within the travel time: the travel
        // timeout must still judge them (a mismatch exactly when the sensor disagrees), unless something since cut it short.
        private readonly Dictionary<int, (DCCTurnoutState State, DateTimeOffset At)> _feedbackAdded = [];
        // Edits of feedbackSettleMs, by address, while both worlds were alike: until the settle running then ends (or the
        // input changes), the edited turnout must not be known where the twin isn't.
        private readonly Dictionary<int, DateTimeOffset> _settleEdits = [];
        // Addresses an edit left with no turnout whose last one watched an input and was known, its input (as the service
        // saw it) agreeing: until that input is seen to report otherwise or the connection is lost or reopened, a command
        // there in that position finds the points at rest, as it would have found that turnout, and a turnout put back
        // there watching the same input the same way goes on from it (NR2). Comparable: the turnout was comparable with the
        // twin's when it left; one put back is compared with the twin's again.
        private readonly Dictionary<int, ((int Input, bool Invert) Watched, DCCTurnoutState Position, bool Comparable)> _vacated = [];
        private readonly Dictionary<int, TurnoutConfig> _removed = []; // the turnout last removed from each address
        private TimeSpan _minSettle = Settle; // the shortest settle time any turnout has had // inputs changed while down or unpolled: the service sees them when read or polled
        private int _next = 10;
        private int _checkedMismatches;

        public int ProvedAfterRewire { get; private set; }
        public int BatchEdits { get; private set; } // real batches: a connection removed and added again, or a turnout id reused
        public int ComparedWithTwin { get; private set; }
        public int ReadsAhead { get; private set; } // edits whose read gets ahead of a pending event
        public int EditsBeforeFirstPoll { get; private set; }
        public int FeedbackAddedJudged { get; private set; } // travel timeouts judged after an edit gave the points feedback
        public int SettleEditsCompared { get; private set; } // steps compared with the twin while a settle edited mid-way runs // edits after an NCE reconnect, before its first poll
        public int PutBackCompared { get; private set; } // turnouts put back on vacated points, compared with the twin from then on

        private DateTimeOffset Now => edited.Time.GetUtcNow();
        private T Pick<T>(IReadOnlyList<T> from) => from[_random.Next(from.Count)];
        private World[] Both => [edited, twin];
        private string History => $"seed {seed} nce {nce}:\n" + string.Join("\n", _log);

        public async Task Step() {
            switch (_random.Next(24)) {
                case < 4: await Throw(Pick(Addresses), Pick([DCCTurnoutState.Closed, DCCTurnoutState.Thrown])); break;
                case < 8: await Sensor(Pick(Inputs), _random.Next(2) == 0); break;
                case 8 or 9: await Sensor(Pick(Inputs), _random.Next(2) == 0, delayed: true); break;
                case 10: Deliver(); break;
                case < 14: Advance(TimeSpan.FromMilliseconds(Pick([100, 400, 500, 3000, 10000]))); break;
                case 14: await Fault(); break;
                case 15: await Reconnect(); break;
                case 16 or 17: await FirstPoll(); break;
                default: await Edit(); break;
            }
            Check();
        }

        private async Task Throw(int address, DCCTurnoutState state) {
            _log.Add($"turnout {address} {state} at {Now:HH:mm:ss.fff}");
            var t = edited.At(address);
            var vacated = t is null && _vacated.TryGetValue(address, out var left) ? left.Position : (DCCTurnoutState?)null;
            var atRest = (t?.Feedback != null && edited.Svc.State.TurnoutPosition(t.Id) == state) || vacated == state;
            // The same history from here only if both worlds start the command alike: a rewiring edit may have left this one
            // unknown where the twin is known, or kept a settle from starting that the twin has running. Once they differ,
            // only the same known position (no settle running) makes them alike again.
            var position = t is null ? DCCTurnoutState.Unknown : edited.Svc.State.TurnoutPosition(t.Id);
            var samePosition = t != null && twin.At(address) is { } before && _commands.GetValueOrDefault(address) is not { Rewired: true }
                               && position == twin.Svc.State.TurnoutPosition(before.Id)
                               && (_aligned[address] || position != DCCTurnoutState.Unknown);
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
            if (vacated != null && vacated != state) _vacated.Remove(address);
            _feedbackAdded.Remove(address);
            _settleEdits.Remove(address);
            _aligned[address] = samePosition && twin.At(address) is { } theirs && edited.Watched(t) == twin.Watched(theirs);
            if (atRest) {
                if (_commands.TryGetValue(address, out var c)) _commands[address] = new Command { State = state, At = Now, Watched = c.Watched };
                return;
            }
            _commands[address] = new Command { State = state, At = Now, Watched = edited.Watched(t) };
        }

        /// <param name="delayed">The connection has the new value, but its event is still on the way (<see cref="Deliver"/>):
        /// an edit's read may get ahead of it.</param>
        private async Task Sensor(int number, bool active, bool delayed = false) {
            if (_pending.Contains(number)) Deliver();
            _log.Add($"sensor {number} {active}{(delayed ? " (event delayed)" : "")}");
            if (_hardware[number] == active) return;
            _hardware[number] = active;
            if (edited.Down || edited.Unpolled) _unseen.Add(number);
            else if (!delayed) Changed(number);
            foreach (var w in Both) {
                if (w.Down) {
                    if (!nce) w.Readings.Set(number, active); // read when it is back
                } else if (!w.Unpolled) {
                    w.Readings.Set(number, active);
                    if (!delayed) ((FakeConnection)w.Connection).Publish(new SensorChanged(w.ConnectionId, number, active));
                }
            }
            if (delayed && !edited.Down && !edited.Unpolled) _pending.Add(number);
            await Task.CompletedTask;
        }

        // The delayed events arrive, in both worlds at once.
        private void Deliver() {
            if (_pending.Count == 0) return;
            _log.Add("events delivered");
            foreach (var n in _pending) {
                Changed(n);
                foreach (var w in Both.Where(w => !w.Down && !w.Unpolled))
                    ((FakeConnection)w.Connection).Publish(new SensorChanged(w.ConnectionId, n, _hardware[n]));
            }
            _pending.Clear();
        }

        // What changed while down or unpolled, as the service sees it once it reads or polls: a change then, if the value differs.
        private void Seen() {
            foreach (var n in _unseen.Where(n => _hardware[n] != _live[n])) Changed(n);
            _unseen.Clear();
        }

        // A poll, read or loss may start a new settle, which takes the edited settle time: no longer comparable.
        private void EndSettleEdits() {
            foreach (var a in _settleEdits.Keys) _aligned[a] = false;
            _settleEdits.Clear();
        }

        private void Changed(int number) {
            _live[number] = _hardware[number];
            _changed[number] = Now;
            foreach (var (address, left) in _vacated.ToList())
                if (left.Watched.Input == number && Position(_live[number], left.Watched.Invert) != left.Position) _vacated.Remove(address);
        }

        private void Advance(TimeSpan by) {
            _log.Add($"advance {by.TotalMilliseconds}");
            var from = Now;
            foreach (var w in Both) w.Time.Advance(by);
            foreach (var (address, c) in _feedbackAdded.ToList()) {
                var due = c.At + Travel;
                if (due > Now) continue;
                _feedbackAdded.Remove(address);
                if (due <= from || edited.At(address) is not { } t || edited.Watched(t) is not { } w) continue;
                bool? visible = edited.Down || edited.Unpolled ? null : _live[w.Input];
                var reported = visible is { } v ? Position(v, w.Invert) : DCCTurnoutState.Unknown;
                var reportedMismatch = edited.Mismatches.Any(m => m.Id == t.Id && m.At >= due && m.At <= Now && m.Commanded == c.State);
                if (reportedMismatch != (reported != c.State))
                    Assert.Fail($"{t.Id}@{address}: feedback given by an edit within the travel time of {c.State} at {c.At:HH:mm:ss.fff}; "
                                + $"sensor reports {reported} at its end, mismatch {(reportedMismatch ? "" : "not ")}reported\n{History}");
                FeedbackAddedJudged++;
            }
        }

        private async Task Fault() {
            if (edited.Down) return;
            _log.Add("fault");
            _unseen.UnionWith(_pending); // lost with the connection: seen when it is back, as a change while down
            _feedbackAdded.Clear(); // the loss cuts the travel short
            _vacated.Clear();
            EndSettleEdits();
            _pending.Clear();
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
                w.EverReconnected = true;
                await Read(w);
            }
        }

        // Without NCE the service reads every input when the connection is up: wait for it.
        private async Task Read(World w) {
            if (w == edited) EndSettleEdits();
            if (nce) return;
            if (w == edited) Seen();
            foreach (var n in Inputs) await WaitUntil(() => w.Svc.State.Sensor(w.ConnectionId, n) == _hardware[n], $"input {n} read");
        }

        private async Task FirstPoll() {
            if (Both.Any(w => !w.Down && w.Unpolled)) Deliver();
            foreach (var w in Both.Where(w => !w.Down && w.Unpolled)) {
                _log.Add(w == edited ? "first poll" : "first poll (twin)");
                w.Unpolled = false;
                w.EverPolled = true;
                if (w == edited) {
                    Seen();
                    EndSettleEdits();
                }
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
            ConfigEdit[]? batch = null; // a real batch, alone in its edit: its identity map is the one the store would give
            var count = _random.Next(1, 3);
            // Points a comparable turnout left: the next edit puts it back as it was, under a new id (NR2). Commands and
            // sensor changes may come between.
            if (_vacated.FirstOrDefault(v => v.Value.Comparable && _removed.ContainsKey(v.Key)).Key is var back and > 0
                && config.Turnouts.All(x => x.Address != back)) {
                config = config with { Turnouts = [.. config.Turnouts, _removed[back] with { Id = $"t{_next++}", Connection = config.Connections[0].Id }] };
                _log.Add("edit: put back, " + string.Join(", ", config.Turnouts.Select(x => $"{x.Id}@{x.Address} {x.Feedback}{(x.FeedbackInvert ? " inverted" : "")}")));
                count = 0;
            }
            for (var i = 0; i < count && batch == null; i++) {
                var turnouts = config.Turnouts.ToList();
                var t = turnouts.Count == 0 ? -1 : _random.Next(turnouts.Count);
                switch (t < 0 ? Pick([0, 1, 3, 10]) : _random.Next(13)) {
                    case 0:
                        _log.Add("edit: unrelated");
                        config = config with { Locos = [.. config.Locos, new LocoConfig($"L{_next}", _next++, edited.ConnectionId)] };
                        continue;
                    case 1 when i == 0 && !edited.Down && _random.Next(3) == 0:
                        // The connection removed and added again in one batch: a new connection under the same id, reopened.
                        _log.Add("edit: connection removed and added again");
                        reopen = true;
                        batch = [
                            new ConfigEdit.Remove(ConfigKind.Connections, edited.ConnectionId),
                            new ConfigEdit.Add(ConfigKind.Connections, JsonSerializer.SerializeToElement(config.Connections[0], ConfigLoader.Options))
                        ];
                        continue;
                    case 1 when i == 0 && turnouts.Count == 2 && _random.Next(2) == 0:
                        // One turnout removed and the other renamed into its id: the id now names the other points.
                        _log.Add($"edit: {turnouts[0].Id} removed, {turnouts[1].Id} renamed into its id");
                        batch = [
                            new ConfigEdit.Remove(ConfigKind.Turnouts, turnouts[0].Id),
                            new ConfigEdit.Rename(ConfigKind.Turnouts, turnouts[1].Id, turnouts[0].Id)
                        ];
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
                        var at = Pick(free);
                        // The turnout last removed from there, if any, is put back as it was (NR2), under a new id.
                        turnouts.Add(_removed.TryGetValue(at, out var gone)
                            ? gone with { Id = $"t{_next++}", Connection = config.Connections[0].Id }
                            : new TurnoutConfig($"t{_next++}", config.Connections[0].Id, at, Startup: "none",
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
                        config = config with { Sensors = config.Sensors.Select((s, k) => k < numbers.Length ? s with { Number = numbers[k] } : s).ToList() };
                        continue;
                    case 11:
                        var ms = Pick([100, 250, 1000]);
                        _minSettle = TimeSpan.FromMilliseconds(Math.Min(_minSettle.TotalMilliseconds, ms));
                        turnouts[t] = turnouts[t] with { FeedbackSettleMs = ms };
                        _log.Add($"edit: {turnouts[t].Id} settles in {ms} ms");
                        break;
                    case 10:
                        _log.Add("edit: a sensor added (its connection is read)");
                        config = config with { Sensors = [.. config.Sensors, new SensorConfig($"s{_next}", config.Connections[0].Id, 100 + _next++, null)] };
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
            IdentityMap identity;
            if (batch != null) {
                BatchEdits++;
                var outcome = ConfigEdits.Apply(config, batch);
                (config, identity) = (outcome.Next, outcome.Identity);
                renames.AddRange(outcome.Renames);
                _log.Add("edit: " + string.Join(", ", config.Turnouts.Select(x => $"{x.Id}@{x.Address} {x.Feedback}{(x.FeedbackInvert ? " inverted" : "")}")));
            } else {
                identity = TextIdentity.Of(edited.Svc.Config, config, renames);
            }
            if (_pending.Count > 0) ReadsAhead++;
            if (edited.Unpolled && edited.EverReconnected) EditsBeforeFirstPoll++;
            var watchedBefore = Addresses.ToDictionary(a => a, a => edited.Watched(edited.At(a)));
            var hadTurnout = Addresses.ToDictionary(a => a, a => edited.At(a) != null);
            var turnoutBefore = Addresses.ToDictionary(a => a, a => edited.At(a));
            var positionBefore = Addresses.ToDictionary(a => a, a => edited.At(a) is { } x ? edited.Svc.State.TurnoutPosition(x.Id) : DCCTurnoutState.Unknown);
            var addressBefore = edited.Turnouts.ToDictionary(x => x.Id, x => x.Address);
            var comparableBefore = Addresses.Where(a => edited.At(a) is { } x && x.Feedback != null && Comparable(x) != null).ToHashSet();
            var settleBefore = Addresses.ToDictionary(a => a, a => edited.At(a)?.FeedbackSettleMs);
            // Where the edit can find the turnout unknown: none there, no feedback (an edit adding it makes it unknown), or unknown.
            var unknown = Addresses.Where(a => edited.At(a) is not { Feedback: not null } x || edited.Svc.State.TurnoutPosition(x.Id) == DCCTurnoutState.Unknown).ToHashSet();
            var connection = config.Connections[0].Id;
            SensorFakeFactory.Setup[connection] = s => { if (!nce) foreach (var n in Inputs) s.Set(n, _hardware[n]); };
            await edited.Svc.ApplyConfigAsync(config, renames, identity, CancellationToken.None).WaitAsync(Wait);
            edited.ConnectionId = connection;
            if (reopen) {
                await WaitUntil(() => edited.Svc.State.Connection(connection) == ConnectionState.Connected, "reopened");
                edited.Unpolled = nce;
                if (!nce) foreach (var n in _pending) Changed(n); // the reopened connection reads what its events still carry
                await Read(edited);
            }

            foreach (var a in Addresses)
                if (edited.Watched(edited.At(a)) != watchedBefore[a] || reopen) _aligned[a] = false;
            foreach (var a in Addresses) {
                if (edited.At(a) is { } x) {
                    // Put back on vacated points watching the same input the same way: as the twin's turnout from here on.
                    if (!reopen && !hadTurnout[a] && _vacated.TryGetValue(a, out var v) && v.Comparable && edited.Watched(x) == v.Watched
                        && twin.At(a) is { } y && twin.Watched(y) == v.Watched && y.FeedbackSettleMs == x.FeedbackSettleMs) {
                        _aligned[a] = true;
                        PutBackCompared++;
                    }
                    _vacated.Remove(a);
                } else if (reopen) {
                    _vacated.Remove(a);
                } else if (watchedBefore[a] is { } w && positionBefore[a] != DCCTurnoutState.Unknown && !edited.Down && !edited.Unpolled
                           && Position(_live[w.Input], w.Invert) == positionBefore[a]) {
                    _vacated[a] = (w, positionBefore[a], comparableBefore.Contains(a));
                    _removed[a] = turnoutBefore[a]!;
                }
            }
            foreach (var a in Addresses) {
                if (edited.Watched(edited.At(a)) != watchedBefore[a] || reopen) {
                    _feedbackAdded.Remove(a);
                    _settleEdits.Remove(a); // watched afresh: a new settle, with the edited time
                }
                if (edited.At(a)?.FeedbackSettleMs != settleBefore[a] && edited.Watched(edited.At(a)) == watchedBefore[a] && !reopen
                    && comparableBefore.Contains(a) && !_settleEdits.ContainsKey(a))
                    _settleEdits[a] = Now;
            }
            foreach (var (address, c) in _commands.ToList()) {
                var now = edited.Watched(edited.At(address));
                if (now is null) continue; // a removed turnout or feedback: the points keep the input they had
                if (c.Watched is null && Now - c.At >= Travel) {
                    _commands.Remove(address); // at rest before it had feedback
                    continue;
                }
                if (!unknown.Contains(address)) continue;
                if (c.Watched is null && !reopen && Now - c.At < Travel) _feedbackAdded[address] = (c.State, c.At);
                if (now != c.Watched || reopen) {
                    if (!c.Rewired) c.UnreadAtRewire = nce && !edited.EverPolled;
                    c.Rewired = true;
                }
                c.Watched = now;
            }
            // A turnout moved to other points, unknown there and with no command of their own, takes its command along
            // (rewired), as the tracker copies its record.
            foreach (var x in edited.Turnouts.Where(x => !_commands.ContainsKey(x.Address))) {
                var old = renames.FirstOrDefault(r => r.Kind == ConfigKind.Turnouts && r.NewId == x.Id)?.OldId ?? x.Id;
                if (!addressBefore.TryGetValue(old, out var from) || from == x.Address || !_commands.TryGetValue(from, out var moved)) continue;
                if (edited.Svc.State.TurnoutPosition(x.Id) != DCCTurnoutState.Unknown) continue;
                if (moved.Watched is null && Now - moved.At >= Travel) continue; // at rest before it had feedback: gone
                _commands[x.Address] = new Command {
                    State = moved.State, At = moved.At, Watched = edited.Watched(x) ?? moved.Watched, Rewired = true,
                    UnreadAtRewire = moved.Rewired ? moved.UnreadAtRewire : nce && !edited.EverPolled
                };
                _aligned[x.Address] = false;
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
                    var held = _changed.TryGetValue(input, out var at) && at >= command.At && Now - at >= _minSettle
                               && Position(_live[input], watched.Invert) == position
                               && (position == command.State || at - command.At >= Travel);
                    var firstPoll = command.UnreadAtRewire && position == command.State && Position(_live[input], watched.Invert) == position;
                    if (!held && !firstPoll) Assert.Fail($"{t.Id}@{t.Address} is {position} after a rewiring edit, with no change of input {input} since the command ({command.State} at {command.At:HH:mm:ss.fff}, now {Now:HH:mm:ss.fff})\n{History}");
                    ProvedAfterRewire++;
                    _commands.Remove(t.Address);
                    continue;
                }
                if (position != DCCTurnoutState.Unknown) _feedbackAdded.Remove(t.Address); // established: no timeout to judge
                if (_settleEdits.TryGetValue(t.Address, out var settleEdit)) {
                    // The settle running at the edit ends no sooner than without it: not known where the twin isn't.
                    if (Now - settleEdit >= Settle || (_changed.TryGetValue(watched.Input, out var changedAt) && changedAt >= settleEdit)) {
                        _settleEdits.Remove(t.Address);
                        _aligned[t.Address] = false;
                    } else if (twin.At(t.Address) is { } other && position != DCCTurnoutState.Unknown) {
                        var theirs = twin.Svc.State.TurnoutPosition(other.Id);
                        if (theirs != position) Assert.Fail($"{t.Id}@{t.Address} is {position} after its settle time was edited, without the edits {theirs}\n{History}");
                        SettleEditsCompared++;
                    }
                }
                // Wherever the twin defines it, after every step: the same position, known or not.
                if (Comparable(t) is { } same && twin.Svc.State.TurnoutPosition(same.Id) != position)
                    Assert.Fail($"{t.Id}@{t.Address} is {position}, without the edits {twin.Svc.State.TurnoutPosition(same.Id)}\n{History}");
                if (position != DCCTurnoutState.Unknown) {
                    if (Comparable(t) is not null) ComparedWithTwin++;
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
            return other != null && twin.Watched(other) == edited.Watched(t) && other.FeedbackSettleMs == t.FeedbackSettleMs ? other : null;
        }

        /// <summary>Everything settles: what the twin knows, the edited world knows (unless an edit rewired it since its last
        /// command); then a command that the sensor follows makes every turnout known.</summary>
        public async Task Finish() {
            Deliver();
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

    // Seeds per run; TURNOUT_GUARD_SEEDS overrides it for a longer search (2500 pass), and TURNOUT_GUARD_SEED runs that seed alone.
    private const int Seeds = 300;

    [Test]
    public async Task RandomSequences_EditsNeverMorePermissiveNorStuck([Values] bool nce) {
        int proved = 0, compared = 0, readsAhead = 0, beforeFirstPoll = 0, feedbackAdded = 0, settleEdits = 0, batchEdits = 0, putBack = 0;
        var seeds = int.TryParse(Environment.GetEnvironmentVariable("TURNOUT_GUARD_SEEDS"), out var n) ? n : Seeds;
        var single = int.TryParse(Environment.GetEnvironmentVariable("TURNOUT_GUARD_SEED"), out var only);
        var first = single ? only : 1;
        if (single) seeds = only;
        for (var seed = first; seed <= seeds; seed++) {
            var edited = await StartWorld(nce);
            var twin = await StartWorld(nce);
            await using var a = edited.Svc;
            await using var b = twin.Svc;
            var run = new Run(seed, nce, edited, twin);
            for (var step = 0; step < 150; step++) await run.Step();
            await run.Finish();
            proved += run.ProvedAfterRewire;
            compared += run.ComparedWithTwin;
            readsAhead += run.ReadsAhead;
            beforeFirstPoll += run.EditsBeforeFirstPoll;
            feedbackAdded += run.FeedbackAddedJudged;
            settleEdits += run.SettleEditsCompared;
            batchEdits += run.BatchEdits;
            putBack += run.PutBackCompared;
        }
        TestContext.Out.WriteLine($"proved after a rewiring edit: {proved}; compared with the twin: {compared}; "
                                  + $"edit reads ahead of an event: {readsAhead}; edits after a reconnect before the first poll: {beforeFirstPoll}; "
                                  + $"travel times judged after feedback was given: {feedbackAdded}; compared while an edited settle ran: {settleEdits}; "
                                  + $"real batches: {batchEdits}; turnouts put back on vacated points, compared with the twin: {putBack}");
        if (single) return; // one seed alone: too few steps for the coverage below
        Assert.That(proved, Is.GreaterThan(5), "the sequences reach positions proved after a rewiring edit");
        Assert.That(compared, Is.GreaterThan(50), "and positions compared with the twin");
        Assert.That(readsAhead, Is.GreaterThan(20), "and edits whose read gets ahead of a pending event");
        if (nce) Assert.That(beforeFirstPoll, Is.GreaterThan(20), "and edits after a reconnect, before its first poll");
        Assert.That(feedbackAdded, Is.GreaterThan(5), "and travel times judged after an edit gave the points feedback");
        Assert.That(settleEdits, Is.GreaterThan(5), "and settles whose time an edit changed while they ran");
        Assert.That(putBack, Is.GreaterThan(5), "and turnouts put back on vacated points, then compared with the twin (NR2)");
        Assert.That(batchEdits, Is.GreaterThan(20), "and real batches that remove and re-add the connection or reuse a turnout id");
    }
}
