using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using Serilog;
using Spectre.Console;

namespace DCCRailway.Cli.Shell;

/// <summary>
/// Runs prompt commands against a started <see cref="RailwayService"/>. A failing command prints
/// <c>error: {message}</c> (never a stack trace; the full exception goes to the log).
/// </summary>
/// <remarks>
/// The event feed, <c>watch</c>, commands and the interactive prompt (its <c>dcc&gt;</c> and input echo) write from
/// different threads, so every write goes through <see cref="Write"/>, one writer at a time; a command's multi-line
/// output (a table, <c>why</c>) is written as one unit, so a feed line never lands in the middle of it. Nothing is
/// awaited while writing.
/// </remarks>
/// <param name="waitForEnter">
/// Completes when the user presses Enter; makes <c>watch</c> available. Null (scripts, tests): <c>watch</c> is skipped.
/// </param>
public sealed class ShellRunner(RailwayService service, IAnsiConsole console, Func<CancellationToken, Task>? waitForEnter = null) {
    private readonly RailwayService _service = service ?? throw new ArgumentNullException(nameof(service));
    private readonly IAnsiConsole _console = console ?? throw new ArgumentNullException(nameof(console));
    private readonly object _output = new(); // one writer at a time; never held across an await
    private volatile bool _watching;

    /// <summary>The events the interactive prompt shows as they happen; <c>watch</c> shows every event.</summary>
    public static bool IsFeedEvent(RailwayEvent e) => e is ConnectionStateChanged or CommandFailed or BlockChanged or SignalChanged;

    /// <summary>
    /// Background feed for the interactive prompt: prints each <see cref="IsFeedEvent"/> event as it happens (paused while
    /// <c>watch</c> shows the full stream). Subscribes before returning, so nothing after the call is missed.
    /// The returned task ends when <paramref name="ct"/> is cancelled or the service is disposed; it never throws.
    /// </summary>
    public Task RunEventFeedAsync(CancellationToken ct) {
        var reader = _service.ReadEventsAsync(ct);
        return Task.Run(async () => {
            try {
                await foreach (var e in reader.ConfigureAwait(false)) {
                    if (!_watching && IsFeedEvent(e)) Write(c => c.MarkupLine($"[grey]{Markup.Escape(EventFormatter.Format(e))}[/]"));
                }
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                // feed ended
            } catch (Exception ex) {
                Log.Warning(ex, "Event feed stopped");
            }
        }, CancellationToken.None);
    }

    /// <summary>Runs one line. Blank lines and <c>#</c> comments do nothing.</summary>
    /// <returns>false when the line was <c>quit</c>.</returns>
    public async Task<bool> ExecuteAsync(string line, CancellationToken ct) {
        if (IsBlank(line)) return true;
        try {
            return await RunAsync(ShellCommandParser.Parse(line), ct).ConfigureAwait(false);
        } catch (Exception ex) when (!IsCancellation(ex, ct)) {
            Log.Debug(ex, "Command '{Line}' failed", line);
            Error($"error: {Message(ex)}");
            return true;
        }
    }

    /// <summary>
    /// Runs every line of <paramref name="script"/>, echoing each. Stops at the first failing line
    /// (prints <c>line {n}: {message}</c>, returns 1) or at <c>quit</c>; otherwise returns 0.
    /// </summary>
    public async Task<int> RunScriptAsync(TextReader script, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(script);
        var number = 0;
        while (await script.ReadLineAsync(ct).ConfigureAwait(false) is { } line) {
            number++;
            if (IsBlank(line)) continue;
            Write(c => c.WriteLine($"> {line.Trim()}"));
            try {
                if (!await RunAsync(ShellCommandParser.Parse(line), ct).ConfigureAwait(false)) return 0;
            } catch (Exception ex) when (!IsCancellation(ex, ct)) {
                Log.Debug(ex, "Script line {Number} '{Line}' failed", number, line);
                Error($"line {number}: {Message(ex)}");
                return 1;
            }
        }
        return 0;
    }

    // ---- commands ----------------------------------------------------------------------------

    private async Task<bool> RunAsync(ShellCommand command, CancellationToken ct) {
        switch (command) {
            case QuitCommand:
                return false;
            case HelpCommand:
                Write(ShowHelp);
                break;
            case StatusCommand:
                Write(ShowStatus);
                break;
            case BlocksCommand:
                Write(ShowBlocks);
                break;
            case SensorsCommand:
                Write(ShowSensors);
                break;
            case SignalsCommand:
                Write(ShowSignals);
                break;
            case SignalReleaseCommand r:
                await _service.ReleaseSignalAsync(r.Mast, ct).ConfigureAwait(false);
                Ok($"signal {r.Mast} released");
                break;
            case WhyCommand w:
                Write(c => ShowWhy(c, w.Mast));
                break;
            case RulesTableCommand r:
                var table = RuleTable.Render(_service.RuleTable(r.Book, r.Pattern));
                Write(c => c.WriteLine(table));
                break;
            case WatchCommand:
                await WatchAsync(ct).ConfigureAwait(false);
                break;
            case PowerCommand p:
                await _service.SetPowerAsync(p.On, p.Connection, ct).ConfigureAwait(false);
                Ok($"power {(p.On ? "on" : "off")} ({p.Connection ?? "all connections"})");
                break;
            case LocoSpeedCommand l:
                await _service.SetLocoSpeedAsync(l.Loco, l.Speed, l.Direction, ct).ConfigureAwait(false);
                Ok($"loco {l.Loco} speed {l.Speed}{(l.Direction is { } d ? $" {EventFormatter.DirectionText(d)}" : "")}");
                break;
            case LocoFunctionCommand f:
                await _service.SetLocoFunctionAsync(f.Loco, f.Function, f.On, ct).ConfigureAwait(false);
                Ok($"loco {f.Loco} fn {f.Function} {(f.On ? "on" : "off")}");
                break;
            case LocoStopCommand s:
                await _service.StopLocoAsync(s.Loco, ct).ConfigureAwait(false);
                Ok($"loco {s.Loco} stopped");
                break;
            case EStopCommand e:
                await EStopAsync(e.CutPower, ct).ConfigureAwait(false);
                break;
            case TurnoutCommand t:
                await _service.SetTurnoutAsync(t.Turnout, t.State, ct).ConfigureAwait(false);
                Ok($"turnout {t.Turnout} {EventFormatter.TurnoutText(t.State)}");
                break;
            case LightCommand l:
                await _service.SetLightAsync(l.Light, l.On, ct).ConfigureAwait(false);
                Ok($"light {l.Light} {(l.On ? "on" : "off")}");
                break;
            case SignalCommand s:
                await _service.SetSignalAsync(s.Mast, s.Aspect, ct).ConfigureAwait(false);
                Ok($"signal {s.Mast} {s.Aspect}");
                break;
            case RawAspectCommand r:
                await _service.SetRawAspectAsync(r.Target, r.Aspect, ct).ConfigureAwait(false);
                Ok($"signal {r.Target} aspect {r.Aspect}");
                break;
            case SimBlockCommand b:
                await _service.SetSimBlockAsync(b.Block, b.Occupied, ct).ConfigureAwait(false);
                Ok($"block {b.Block} {(b.Occupied ? "occupied" : "clear")}");
                break;
            case SimSensorCommand s:
                SimSensor(s);
                break;
            case SimFaultCommand f:
                Simulator(f.Connection).InjectFault(f.Reason);
                Ok($"fault injected on {f.Connection}: {f.Reason}");
                break;
            default:
                throw new InvalidOperationException($"no handler for {command.GetType().Name}");
        }
        return true;
    }

    private async Task EStopAsync(bool cutPower, CancellationToken ct) {
        var failures = new List<CommandFailed>();
        void OnEvent(object? _, RailwayEvent e) {
            if (e is CommandFailed f) lock (failures) failures.Add(f);
        }
        _service.EventRaised += OnEvent;
        try {
            await _service.EmergencyStopAllAsync(cutPower, ct).ConfigureAwait(false);
        } finally {
            _service.EventRaised -= OnEvent;
        }
        CommandFailed[] failed;
        lock (failures) failed = failures.ToArray();
        Write(c => {
            foreach (var f in failed) Error(c, $"warning: {f.Connection}: {f.Command} failed: {f.Error}");
            Ok(c, cutPower ? "e-stop sent, track power cut" : "e-stop sent");
        });
    }

    private async Task WatchAsync(CancellationToken ct) {
        if (waitForEnter is null) {
            Write(c => c.WriteLine("watch: interactive only, skipped"));
            return;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _watching = true; // the prompt's feed pauses: watch prints everything
        var reader = _service.ReadEventsAsync(stop.Token); // subscribes now: nothing after this line is missed
        Write(c => c.MarkupLine("[grey]watching events; press Enter to stop[/]"));
        var printing = Task.Run(async () => {
            try {
                await foreach (var e in reader.ConfigureAwait(false)) Write(c => c.WriteLine(EventFormatter.Format(e)));
            } catch (OperationCanceledException) when (stop.IsCancellationRequested) {
                // watch ended
            }
        }, CancellationToken.None);
        try {
            await waitForEnter(ct).ConfigureAwait(false);
        } finally {
            await stop.CancelAsync().ConfigureAwait(false);
            await printing.ConfigureAwait(false);
            _watching = false;
        }
    }

    private void SimSensor(SimSensorCommand s) {
        string connection;
        int number;
        if (ShellCommandParser.TryCabPin(s.Sensor, out number)) {
            connection = s.Connection
                         ?? _service.Connections.Values.FirstOrDefault(c => c.TryGetService<ISimulatorControl>(out _))?.Name
                         ?? throw new InvalidOperationException("no simulator connection is running");
        } else {
            var sensor = _service.Config.Sensors.FirstOrDefault(x => x.Id == s.Sensor)
                         ?? throw new UnknownEntityException($"no sensor called '{s.Sensor}' (use a sensor id or cab:pin)");
            connection = sensor.Connection;
            number = ConfigLoader.SensorNumber(sensor);
        }
        Simulator(connection).SetSensor(number, s.On);
        Ok($"sensor {s.Sensor} ({connection}) {(s.On ? "active" : "inactive")}");
    }

    private ISimulatorControl Simulator(string connection) {
        if (!_service.Connections.TryGetValue(connection, out var conn)) {
            if (_service.Config.Connections.Any(c => string.Equals(c.Name, connection, StringComparison.OrdinalIgnoreCase))) {
                throw new InvalidOperationException($"connection '{connection}' is not running");
            }
            throw new UnknownEntityException($"no connection called '{connection}'");
        }
        return conn.TryGetService<ISimulatorControl>(out var control)
            ? control
            : throw new InvalidOperationException($"connection '{conn.Name}' is not a simulator");
    }

    // ---- views -------------------------------------------------------------------------------

    private void ShowHelp(IAnsiConsole console) {
        var table = new Table().Border(TableBorder.Simple).AddColumn("command").AddColumn("does");
        foreach (var (syntax, description) in ShellCommandParser.Help) table.AddRow(Markup.Escape(syntax), Markup.Escape(description));
        console.Write(table);
        console.WriteLine("Ids are entity ids from the config, or a raw connection:address. Lines starting with # are ignored.");
    }

    private void ShowStatus(IAnsiConsole console) {
        var config = _service.Config;
        var state = _service.State;

        var connections = Table("connection", "plugin", "state", "power", "reason");
        foreach (var c in config.Connections) {
            connections.AddRow(Cells(c.Name, c.Plugin, state.Connection(c.Name).ToString().ToLowerInvariant(), OnOff(state.Power(c.Name)),
                state.ConnectionReason(c.Name) ?? ""));
        }
        console.Write(connections);

        if (config.Locos.Count > 0) {
            var locos = Table("loco", "connection", "address", "speed", "direction", "functions");
            foreach (var l in config.Locos) {
                var conn = l.Connection ?? config.DefaultThrottleConnection;
                var address = l.DccAddress();
                var s = conn is null ? null : state.Loco(conn, address);
                locos.AddRow(Cells(l.Id, conn ?? "?", l.Address.ToString(), s?.Speed.ToString() ?? "?",
                    s is null ? "?" : EventFormatter.DirectionText(s.Direction), s is null ? "?" : EventFormatter.FunctionsText(s.Functions).Trim()));
            }
            console.Write(locos);
        }

        if (config.Turnouts.Count > 0) {
            // commanded: the last command sent; position: the known position (with feedback, what the sensor has settled on).
            var turnouts = Table("turnout", "connection", "address", "commanded", "position");
            foreach (var t in config.Turnouts) {
                var s = state.Turnout(t.Connection, t.Address);
                var position = state.TurnoutPosition(t.Id);
                turnouts.AddRow(Cells(t.Id, t.Connection, t.Address.ToString(), s is { } v ? EventFormatter.TurnoutText(v) : "?",
                    position == DCCTurnoutState.Unknown ? "?" : EventFormatter.TurnoutText(position)));
            }
            console.Write(turnouts);
        }

        if (config.Lights.Count > 0) {
            var lights = Table("light", "connection", "address", "state");
            foreach (var l in config.Lights) lights.AddRow(Cells(l.Id, l.Connection, l.Address.ToString(), OnOff(state.Light(l.Connection, l.Address))));
            console.Write(lights);
        }

        if (config.Signals.Count > 0) {
            var signals = Table("signal", "system", "aspect");
            foreach (var m in config.Signals) signals.AddRow(Cells(m.Id, m.System, state.Mast(m.Id) ?? "?"));
            console.Write(signals);
            console.WriteLine($"signals: {_service.Signals().Count(x => x.Held)} held");
        }
    }

    private void ShowSignals(IAnsiConsole console) {
        var table = Table("mast", "aspect", "mode", "in step");
        foreach (var s in _service.Signals()) table.AddRow(Cells(s.Mast, s.Aspect ?? "?", s.Held ? "held" : "rules", s.InStep ? "yes" : "no"));
        console.Write(table);
    }

    private void ShowWhy(IAnsiConsole console, string mast) {
        var why = _service.ExplainSignal(mast);
        var aspect = why.Aspect ?? "?";
        if (why.Held) {
            console.WriteLine($"held at {aspect}");    // its rules don't drive it, so their slots say nothing
            return;
        }
        console.WriteLine(why switch {
            { Error: { } error }                  => $"can't evaluate: {error} → {aspect}",
            { Reason: { Line: { } line } r }      => $"{r.Book} / {r.Pattern} / line {line} → {aspect}",
            { Reason: { } r }                     => $"{r.Book} / {r.Pattern} / no rule matched → {aspect}",
            // Not evaluated yet (the rules run when the service starts).
            _                                     => $"no rule → {aspect}"
        });
        foreach (var (slot, value) in why.Slots) console.WriteLine($"  {slot}: {value}");
    }

    private void ShowBlocks(IAnsiConsole console) {
        var blocks = Table("block", "sensors", "state");
        foreach (var b in _service.Config.Blocks) {
            var s = _service.State.Block(b.Id);
            blocks.AddRow(Cells(b.Id, string.Join(", ", b.Sensors), s is null ? "?" : s.Value ? "occupied" : "clear"));
        }
        console.Write(blocks);
    }

    private void ShowSensors(IAnsiConsole console) {
        var sensors = Table("sensor", "connection", "input", "kind", "state");
        foreach (var s in _service.Config.Sensors) {
            string input, value;
            try {
                var number = ConfigLoader.SensorNumber(s);
                input = s.Aiu ?? number.ToString();
                value = _service.State.Sensor(s.Connection, number) is { } active ? active ? "active" : "inactive" : "?";
            } catch (FormatException) {
                input = s.Aiu ?? "?";
                value = "invalid";
            }
            sensors.AddRow(Cells(s.Id, s.Connection, input, s.Kind, value));
        }
        console.Write(sensors);
    }

    // ---- helpers -----------------------------------------------------------------------------

    private static Table Table(params string[] columns) {
        var table = new Table().Border(TableBorder.Rounded);
        foreach (var c in columns) table.AddColumn(Markup.Escape(c));
        return table;
    }

    private static string[] Cells(params string[] values) => values.Select(Markup.Escape).ToArray();

    private static string OnOff(bool? value) => value is null ? "?" : value.Value ? "on" : "off";

    /// <summary>Runs <paramref name="write"/> as the only writer: all of its output appears together. The interactive
    /// prompt uses it for <c>dcc&gt;</c> and the input echo, so a feed line never lands inside them.
    /// <paramref name="write"/> must not block or await.</summary>
    public void Write(Action<IAnsiConsole> write) {
        ArgumentNullException.ThrowIfNull(write);
        lock (_output) write(_console);
    }

    private void Ok(string message) => Write(c => Ok(c, message));

    private void Error(string message) => Write(c => Error(c, message));

    private static void Ok(IAnsiConsole console, string message) => console.MarkupLine($"[green]{Markup.Escape(message)}[/]");

    private static void Error(IAnsiConsole console, string message) => console.MarkupLine($"[red]{Markup.Escape(message)}[/]");

    private static bool IsBlank(string line) => string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#');

    private static bool IsCancellation(Exception ex, CancellationToken ct) => ex is OperationCanceledException && ct.IsCancellationRequested;

    /// <summary>The exception's message without .NET's "(Parameter 'x')" suffix or an aggregate's repeated inner messages.</summary>
    internal static string Message(Exception ex) {
        var message = ex.Message;
        if (ex is AggregateException agg) {
            foreach (var inner in agg.InnerExceptions) message = message.Replace($" ({inner.Message})", "");
        }
        if (ex is ArgumentException && message.IndexOf(" (Parameter '", StringComparison.Ordinal) is var cut and >= 0) message = message[..cut];
        return message.Trim();
    }
}
