using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Turnouts;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// Random sequences of commands, sensor changes, time and edits on the simulator, against a small model of what each set of
/// points has proved since its last command: no edit makes an unconfirmed turnout's position known without a live change of
/// its sensor after the command, held for the settle time.
/// </summary>
[TestFixture]
public class TurnoutGuardModelTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);
    private static readonly int[] Addresses = [1, 2];
    private static readonly int[] Inputs = [20, 21];

    /// <summary>The last command to one set of points, until something proves their position.</summary>
    private sealed class Command(DCCTurnoutState state, DateTimeOffset at) {
        public DCCTurnoutState State { get; } = state;
        public DateTimeOffset At { get; } = at;
        public bool HadFeedback;   // at the command, or given by an edit within the travel time
        public bool Edited;        // an edit came while the position was unknown
    }

    private sealed class Run(RailwayService svc, CountingTimeProvider time, int seed) {
        private readonly Random _random = new(seed);
        private readonly Dictionary<int, Command> _commands = [];
        private readonly Dictionary<int, (bool Active, DateTimeOffset At)> _changes = []; // the last live change of each input
        private readonly List<string> _log = [];
        private int _next = 10;

        public int ConfirmedAfterEdit { get; private set; }

        private DateTimeOffset Now => time.GetUtcNow();
        private IReadOnlyList<TurnoutConfig> Turnouts => svc.Config.Turnouts;
        private T Pick<T>(IReadOnlyList<T> from) => from[_random.Next(from.Count)];

        public async Task Step() {
            var before = Turnouts.ToDictionary(t => t.Address, t => svc.State.TurnoutPosition(t.Id));
            switch (_random.Next(10)) {
                case 0 or 1: await Throw(Pick(Addresses), Pick([DCCTurnoutState.Closed, DCCTurnoutState.Thrown])); break;
                case 2 or 3 or 4: Sensor(Pick(Inputs), _random.Next(2) == 0); break;
                case 5 or 6: Advance(TimeSpan.FromMilliseconds(Pick([100, 400, 500, 3000, 10000]))); break;
                default: await Edit(); before = Turnouts.ToDictionary(t => t.Address, _ => DCCTurnoutState.Unknown); break;
            }
            Check(before);
        }

        private async Task Throw(int address, DCCTurnoutState state) {
            _log.Add($"turnout {address} {state}");
            var t = Turnouts.FirstOrDefault(t => t.Address == address);
            var atRest = t?.Feedback != null && svc.State.TurnoutPosition(t.Id) == state;
            await svc.SetTurnoutAsync($"sim:{address}", state).WaitAsync(Wait);
            if (!atRest) _commands[address] = new Command(state, Now) { HadFeedback = t?.Feedback != null };
        }

        private void Sensor(int number, bool active) {
            _log.Add($"sensor {number} {active}");
            var control = svc.Connections["sim"].GetService<ISimulatorControl>();
            if (svc.Connections["sim"].GetService<ISensorService>().GetSensor(number) == active) return;
            _changes[number] = (active, Now);
            control.SetSensor(number, active);
        }

        private void Advance(TimeSpan by) {
            _log.Add($"advance {by.TotalMilliseconds}");
            time.Advance(by);
        }

        private async Task Edit() {
            foreach (var (address, c) in _commands) {
                var t = Turnouts.FirstOrDefault(t => t.Address == address);
                if (t == null || svc.State.TurnoutPosition(t.Id) == DCCTurnoutState.Unknown || t.Feedback == null) c.Edited = true;
            }
            var config = svc.Config;
            List<RenameRecord> renames = [];
            for (var n = _random.Next(1, 3); n > 0; n--) config = OneEdit(config, renames);
            await svc.ApplyConfigAsync(config, renames, CancellationToken.None).WaitAsync(Wait);
            foreach (var t in Turnouts.Where(t => t.Feedback != null))
                if (_commands.TryGetValue(t.Address, out var c) && Now - c.At < TurnoutTracker.FeedbackTimeout) c.HadFeedback = true;
        }

        private RailwayConfig OneEdit(RailwayConfig c, List<RenameRecord> renames) {
            var turnouts = c.Turnouts.ToList();
            var i = turnouts.Count == 0 ? -1 : _random.Next(turnouts.Count);
            var kind = i < 0 ? Pick([0, 1, 2]) : _random.Next(8);
            switch (kind) {
                case 0:
                    _log.Add("edit: unrelated");
                    return c with { Locos = [.. c.Locos, new LocoConfig($"L{_next}", _next++, "sim")] };
                case 1:
                    _log.Add("edit: reopen");
                    _changes.Clear(); // a new simulator: every input clear
                    return c with {
                        Connections = [new ConnectionConfig { Name = "sim", Plugin = "Simulator", Options = new Dictionary<string, string> { ["throwDelayMs"] = "0", ["x"] = $"{_next++}" } }]
                    };
                case 2:
                    if (Addresses.Except(turnouts.Select(t => t.Address)).ToArray() is not { Length: > 0 } free) return c;
                    turnouts.Add(new TurnoutConfig($"t{_next++}", "sim", Pick(free), Startup: "none", Feedback: Pick(new[] { "fb1", "fb2" })));
                    break;
                case 3: turnouts.RemoveAt(i); break;
                case 4: turnouts[i] = turnouts[i] with { Feedback = turnouts[i].Feedback == null ? "fb1" : null }; break;
                case 5:
                    var id = $"t{_next++}";
                    renames.Add(new RenameRecord(ConfigKind.Turnouts, turnouts[i].Id, id));
                    turnouts[i] = turnouts[i] with { Id = id };
                    break;
                case 6: // the sensors swap inputs
                    _log.Add("edit: swap inputs");
                    return c with { Sensors = c.Sensors.Select(s => s with { Number = s.Number == 20 ? 21 : 20 }).ToList() };
                case 7:
                    if (turnouts.Count == 2) { // swap addresses
                        (turnouts[0], turnouts[1]) = (turnouts[0] with { Address = turnouts[1].Address }, turnouts[1] with { Address = turnouts[0].Address });
                    } else turnouts[i] = turnouts[i] with { Address = 3 - turnouts[i].Address };
                    break;
            }
            _log.Add("edit: " + string.Join(", ", turnouts.Select(t => $"{t.Id}@{t.Address} {t.Feedback}")));
            return c with { Turnouts = turnouts };
        }

        private void Check(Dictionary<int, DCCTurnoutState> before) {
            foreach (var t in Turnouts.Where(t => t.Feedback != null)) {
                if (!_commands.TryGetValue(t.Address, out var command)) continue;
                if (!command.HadFeedback && Now - command.At >= TurnoutTracker.FeedbackTimeout) continue; // at rest before it had feedback
                var position = svc.State.TurnoutPosition(t.Id);
                if (position == DCCTurnoutState.Unknown) continue;
                if (command.Edited) {
                    var input = svc.Config.Sensors.First(s => s.Id == t.Feedback).Number!.Value;
                    var proof = _changes.TryGetValue(input, out var change) && change.At >= command.At
                                && change.Active == (position == DCCTurnoutState.Thrown) && Now - change.At >= Settle
                                && (position == command.State || change.At - command.At >= TurnoutTracker.FeedbackTimeout);
                    if (!proof) {
                        Assert.Fail($"seed {seed}: {t.Id}@{t.Address} is {position} (was {before.GetValueOrDefault(t.Address)}) but nothing proves it since "
                                    + $"the command:\n{string.Join("\n", _log)}");
                    }
                    ConfirmedAfterEdit++;
                }
                _commands.Remove(t.Address); // established
            }
        }

        /// <summary>Whatever happened before, a command that the sensor follows makes the position known.</summary>
        public async Task Recovers() {
            foreach (var t in Turnouts.Where(t => t.Feedback != null).ToList()) {
                var input = svc.Config.Sensors.First(s => s.Id == t.Feedback).Number!.Value;
                var thrown = svc.State.TurnoutPosition(t.Id) != DCCTurnoutState.Thrown;
                await svc.SetTurnoutAsync(t.Id, thrown ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed).WaitAsync(Wait);
                Sensor(input, thrown);
                time.Advance(TurnoutTracker.FeedbackTimeout);
                Assert.That(svc.State.TurnoutPosition(t.Id), Is.EqualTo(thrown ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed),
                    $"seed {seed}: stuck after\n{string.Join("\n", _log)}");
            }
        }
    }

    [Test]
    public async Task RandomSequences_NoEditMakesAnUnconfirmedPositionKnown() {
        var confirmed = 0;
        for (var seed = 1; seed <= 60; seed++) {
            var plugins = new ConnectionPluginRegistry(Logger.None);
            plugins.Register(typeof(SimulatorFactory));
            var time = new CountingTimeProvider();
            await using var svc = new RailwayService(new RailwayConfig {
                Connections = [new ConnectionConfig { Name = "sim", Plugin = "Simulator" }],
                Sensors = [new SensorConfig("fb1", "sim", 20, null), new SensorConfig("fb2", "sim", 21, null)],
                Turnouts = [new TurnoutConfig("t1", "sim", 1, Startup: "none", Feedback: "fb1"), new TurnoutConfig("t2", "sim", 2, Startup: "none", Feedback: "fb2")]
            }, plugins, Logger.None, time);
            await svc.StartAsync().WaitAsync(Wait);
            var run = new Run(svc, time, seed);
            for (var step = 0; step < 80; step++) await run.Step();
            await run.Recovers();
            confirmed += run.ConfirmedAfterEdit;
        }
        Assert.That(confirmed, Is.GreaterThan(20), "the sequences do reach positions proved after an edit");
    }
}
