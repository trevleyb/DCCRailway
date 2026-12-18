using System.Text.Json;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;
using Serilog;
using Spectre.Console;

namespace DCCRailway.Cli.Shell;

/// <summary>
/// Runs prompt commands against a railway, through <see cref="IRailwayControl"/>. A failing command prints
/// <c>error: {message}</c> (never a stack trace; the full exception goes to the log).
/// </summary>
/// <remarks>
/// The event feed, <c>watch</c>, commands and the interactive prompt (its <c>dcc&gt;</c> and input echo) write from
/// different threads, so every write goes through <see cref="Write"/>, one writer at a time; a command's multi-line
/// output (a table, <c>why</c>) is written as one unit, so a feed line never lands in the middle of it. Nothing is
/// awaited while writing, and no async member of the control is called: what a command prints is fetched before it writes.
/// </remarks>
/// <remarks>
/// State is read only from <see cref="IRailwayControl.Snapshot"/> and <see cref="IRailwayControl.Config"/>, so the output is
/// the same whether the railway runs in this process or behind the server. Edit commands (<c>add</c>, <c>remove</c>,
/// <c>restart</c> and the like) print the control's error when it cannot edit.
/// </remarks>
/// <param name="waitForEnter">
/// Completes when the user presses Enter; makes <c>watch</c> available. Null (scripts, tests): <c>watch</c> is skipped.
/// </param>
public sealed class ShellRunner(IRailwayControl control, IAnsiConsole console, Func<CancellationToken, Task>? waitForEnter = null) {
    private readonly IRailwayControl _control = control ?? throw new ArgumentNullException(nameof(control));
    private readonly IAnsiConsole _console = console ?? throw new ArgumentNullException(nameof(console));
    private readonly object _output = new(); // one writer at a time; never held across an await
    private volatile bool _watching;

    /// <summary>The events the interactive prompt shows as they happen; <c>watch</c> shows every event.</summary>
    public static bool IsFeedEvent(RailwayEvent e) => e is ConnectionStateChanged or CommandFailed or BlockChanged or BlockTagChanged or SignalChanged or RouteStateChanged
        or ConfigChanged;

    /// <summary>
    /// Background feed for the interactive prompt: prints each <see cref="IsFeedEvent"/> event as it happens (paused while
    /// <c>watch</c> shows the full stream). Subscribes before returning, so nothing after the call is missed.
    /// The returned task ends when <paramref name="ct"/> is cancelled or the control's event stream ends; it never throws. The
    /// stream carries on across a restart.
    /// </summary>
    public Task RunEventFeedAsync(CancellationToken ct) {
        var reader = _control.ReadEventsAsync(ct);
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
            Fail("error: ", ex);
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
                Fail($"line {number}: ", ex);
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
                var status = _control.Snapshot();
                Write(c => ShowStatus(c, status));
                break;
            case BlocksCommand:
                var blocks = _control.Snapshot();
                Write(c => ShowBlocks(c, blocks));
                break;
            case SensorsCommand:
                var sensors = _control.Snapshot();
                Write(c => ShowSensors(c, sensors));
                break;
            case SignalsCommand:
                Write(ShowSignals);
                break;
            case SignalReleaseCommand r:
                await _control.ReleaseSignalAsync(r.Mast, ct).ConfigureAwait(false);
                Ok($"signal {r.Mast} released");
                break;
            case WhyCommand w:
                var why = await _control.ExplainSignalAsync(w.Mast, ct).ConfigureAwait(false);
                Write(c => ShowWhy(c, why));
                break;
            case RulesTableCommand r:
                var table = RuleTable.Render(await _control.RuleTableAsync(r.Book, r.Pattern, ct).ConfigureAwait(false));
                Write(c => c.WriteLine(table));
                break;
            case WatchCommand:
                await WatchAsync(ct).ConfigureAwait(false);
                break;
            case PowerCommand p:
                await _control.SetPowerAsync(p.On, p.Connection, ct).ConfigureAwait(false);
                Ok($"power {(p.On ? "on" : "off")} ({p.Connection ?? "all connections"})");
                break;
            case LocoSpeedCommand l:
                await _control.SetLocoSpeedAsync(l.Loco, l.Speed, l.Direction, ct).ConfigureAwait(false);
                Ok($"loco {l.Loco} speed {l.Speed}{(l.Direction is { } d ? $" {EventFormatter.DirectionText(d)}" : "")}");
                break;
            case LocoFunctionCommand f:
                await _control.SetLocoFunctionAsync(f.Loco, f.Function, f.On, ct).ConfigureAwait(false);
                Ok($"loco {f.Loco} fn {f.Function} {(f.On ? "on" : "off")}");
                break;
            case RosterCommand r:
                Write(c => ShowRoster(c, r.Loco));
                break;
            case RoutesCommand:
                Write(ShowRoutes);
                break;
            case RouteShowCommand r:
                var route = _control.Snapshot();
                Write(c => ShowRoute(c, route, r.Route));
                break;
            case RouteSetCommand r:
                await _control.SetRouteAsync(r.Route, ct).ConfigureAwait(false);
                Ok($"route {r.Route} set");
                break;
            case LocoStopCommand s:
                await _control.StopLocoAsync(s.Loco, ct).ConfigureAwait(false);
                Ok($"loco {s.Loco} stopped");
                break;
            case EStopCommand e:
                await EStopAsync(e.CutPower, ct).ConfigureAwait(false);
                break;
            case TurnoutCommand t:
                await _control.SetTurnoutAsync(t.Turnout, t.State, ct).ConfigureAwait(false);
                Ok($"turnout {t.Turnout} {EventFormatter.TurnoutText(t.State)}");
                break;
            case LightCommand l:
                await _control.SetLightAsync(l.Light, l.On, ct).ConfigureAwait(false);
                Ok($"light {l.Light} {(l.On ? "on" : "off")}");
                break;
            case SignalCommand s:
                await _control.SetSignalAsync(s.Mast, s.Aspect, ct).ConfigureAwait(false);
                Ok($"signal {s.Mast} {s.Aspect}");
                break;
            case RawAspectCommand r:
                await _control.SetRawAspectAsync(r.Target, r.Aspect, ct).ConfigureAwait(false);
                Ok($"signal {r.Target} aspect {r.Aspect}");
                break;
            case SimBlockCommand b:
                await _control.SetSimBlockAsync(b.Block, b.Occupied, ct).ConfigureAwait(false);
                Ok($"block {b.Block} {(b.Occupied ? "occupied" : "clear")}");
                break;
            case SimSensorCommand s:
                var connection = await _control.SetSimSensorAsync(s.Sensor, s.Connection, s.On, ct).ConfigureAwait(false);
                Ok($"sensor {s.Sensor} ({connection}) {(s.On ? "active" : "inactive")}");
                break;
            case SimFaultCommand f:
                await _control.InjectFaultAsync(f.Connection, f.Reason, ct).ConfigureAwait(false);
                Ok($"fault injected on {f.Connection}: {f.Reason}");
                break;
            case AddCommand a:
                await EditAsync(new ConfigEdit.Add(a.Kind, ParseJson(a.Json)), ct).ConfigureAwait(false);
                break;
            case UpdateCommand u:
                var item = ParseJson(u.Json);
                CheckSameId(u, item);
                await EditAsync(new ConfigEdit.Update(u.Kind, u.Id, item), ct).ConfigureAwait(false);
                break;
            case RemoveCommand r:
                await EditAsync(new ConfigEdit.Remove(r.Kind, r.Id), ct).ConfigureAwait(false);
                break;
            case RenameCommand r:
                await EditAsync(new ConfigEdit.Rename(r.Kind, r.OldId, r.NewId), ct).ConfigureAwait(false);
                break;
            case RulesSetCommand r:
                await EditAsync(new ConfigEdit.SetRuleBook(r.Book, await ReadBookAsync(r.File, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
                break;
            case RulesRemoveCommand r:
                await EditAsync(new ConfigEdit.SetRuleBook(r.Book, null), ct).ConfigureAwait(false);
                break;
            case RestartCommand:
                Report(await _control.RestartAsync(ct).ConfigureAwait(false), "service restarted");
                break;
            case ConfigSaveCommand:
                Report(await _control.SaveAllAsync(ct).ConfigureAwait(false));
                break;
            case ResetTurnoutsCommand r:
                await ResetTurnoutsAsync(r.Connection, ct).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException($"no handler for {command.GetType().Name}");
        }
        return true;
    }

    private async Task EditAsync(ConfigEdit edit, CancellationToken ct) => Report(await _control.EditAsync([edit], ct).ConfigureAwait(false));

    /// <summary>Prints <paramref name="ok"/> and then any warnings; a refusal is an error listing every diagnostic.</summary>
    private void Report(EditResult result, string ok = "ok") {
        if (!result.Applied) throw new RefusedException(result.Errors);
        Write(c => {
            Ok(c, ok);
            foreach (var w in result.Warnings) c.MarkupLine($"[yellow]{Markup.Escape($"warning: {w}")}[/]");
        });
    }

    private async Task ResetTurnoutsAsync(string? connection, CancellationToken ct) {
        await _control.ResetTurnoutsAsync(connection, ct).ConfigureAwait(false);
        var reset = _control.Config.Turnouts.Where(t => t.StartupState() is not null
                                                      && (connection is null || string.Equals(t.Connection, connection, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Write(c => {
            foreach (var t in reset) c.WriteLine($"turnout {t.Id} {EventFormatter.TurnoutText(t.StartupState()!.Value)}");
            Ok(c, "ok");
        });
    }

    private static JsonElement ParseJson(string json) {
        try {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        } catch (JsonException ex) {
            throw new FormatException($"the item is not valid JSON: {ex.Message.ReplaceLineEndings(" ")}");
        }
    }

    /// <summary>An update keeps the id; a different one in the JSON is a mistake that would otherwise look like a rename.</summary>
    private static void CheckSameId(UpdateCommand u, JsonElement item) {
        if (item.ValueKind != JsonValueKind.Object) return;
        var name = ShellCommandParser.Kinds.First(k => k.Kind == u.Kind).Name;
        foreach (var p in item.EnumerateObject()) {
            var isId = p.NameEquals("id") || (u.Kind == ConfigKind.Connections && p.NameEquals("name"));
            if (isId && p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() != u.Id) {
                throw new FormatException($"the item's id is '{p.Value.GetString()}', not '{u.Id}'; use 'rename {name} {u.Id} {p.Value.GetString()}' to change an id");
            }
        }
    }

    private static async Task<string> ReadBookAsync(string file, CancellationToken ct) {
        try {
            return await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) {
            throw new InvalidOperationException($"cannot read '{file}': {ex.Message.ReplaceLineEndings(" ")}");
        }
    }

    private sealed class RefusedException(IReadOnlyList<string> errors) : Exception(string.Join("; ", errors)) {
        public IReadOnlyList<string> Errors { get; } = errors;
    }

    private async Task EStopAsync(bool cutPower, CancellationToken ct) {
        var failed = await _control.EmergencyStopAllAsync(cutPower, ct).ConfigureAwait(false);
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
        var reader = _control.ReadEventsAsync(stop.Token); // subscribes now: nothing after this line is missed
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

    // ---- views -------------------------------------------------------------------------------

    private void ShowHelp(IAnsiConsole console) {
        var table = new Table().Border(TableBorder.Simple).AddColumn("command").AddColumn("does");
        foreach (var (syntax, description) in ShellCommandParser.Help) table.AddRow(Markup.Escape(syntax), Markup.Escape(description));
        console.Write(table);
        console.WriteLine("Ids are entity ids from the config, or a raw connection:address. Lines starting with # are ignored.");
    }

    /// <summary>One line per loco; for one loco, that line then one line per function.</summary>
    private void ShowRoster(IAnsiConsole console, string? id) {
        var config = _control.Config;
        var locos = id is null
            ? config.Locos
            : [config.Locos.FirstOrDefault(l => l.Id == id) ?? throw new UnknownEntityException($"no loco called '{id}'")];
        var rows = locos.Select(l => new[] {
            l.Id, l.Address.ToString(), l.Name ?? "", $"{l.Road} {l.RoadNumber}".Trim(), l.Connection ?? config.DefaultThrottleConnection ?? ""
        }).ToArray();
        if (rows.Length == 0) {
            console.WriteLine("no locos configured");
            return;
        }
        var widths = Enumerable.Range(0, 5).Select(c => rows.Max(r => r[c].Length)).ToArray();
        foreach (var r in rows) console.WriteLine(string.Join("  ", r.Select((v, c) => v.PadRight(widths[c]))).TrimEnd());
        if (id is null) return;
        foreach (var f in locos[0].Functions ?? []) console.WriteLine($"F{f.Number}  {f.Label}{(f.Momentary ? " (momentary)" : "")}");
    }

    /// <summary>One line per route: id, name, state.</summary>
    private void ShowRoutes(IAnsiConsole console) {
        var rows = _control.Config.Routes.Select(r => new[] { r.Id, r.Name ?? "", RouteText(_control.RouteStateOf(r.Id)) }).ToArray();
        if (rows.Length == 0) {
            console.WriteLine("no routes configured");
            return;
        }
        WriteColumns(console, rows);
    }

    /// <summary>One line per turnout of the route: the position it wants, and the known position.</summary>
    private static void ShowRoute(IAnsiConsole console, RailwaySnapshot snapshot, string id) {
        var route = snapshot.Config.Routes.FirstOrDefault(r => r.Id == id) ?? throw new UnknownEntityException($"unknown route '{id}'");
        var rows = route.Turnouts.Select(t => new[] {
            t.Turnout, $"wants {(t.State() is { } wanted ? EventFormatter.TurnoutText(wanted) : t.Position)}",
            $"is {EventFormatter.TurnoutText(snapshot.Turnouts.FirstOrDefault(x => x.Id == t.Turnout)?.Position ?? DCCTurnoutState.Unknown)}"
        }).ToArray();
        WriteColumns(console, rows);
    }

    private static string RouteText(RouteState state) => state.ToString().ToLowerInvariant();

    /// <summary>Each row on one line, columns padded to the widest and two spaces apart.</summary>
    private static void WriteColumns(IAnsiConsole console, string[][] rows) {
        if (rows.Length == 0) return;
        var widths = Enumerable.Range(0, rows[0].Length).Select(c => rows.Max(r => r[c].Length)).ToArray();
        foreach (var r in rows) console.WriteLine(string.Join("  ", r.Select((v, c) => v.PadRight(widths[c]))).TrimEnd());
    }

    private static void ShowStatus(IAnsiConsole console, RailwaySnapshot snapshot) {
        var connections = Table("connection", "plugin", "state", "power", "reason");
        foreach (var c in snapshot.Connections) {
            connections.AddRow(Cells(c.Id, c.Plugin, c.State.ToString().ToLowerInvariant(), OnOff(c.Power), c.Reason ?? ""));
        }
        console.Write(connections);

        if (snapshot.Locos.Count > 0) {
            var locos = Table("loco", "connection", "address", "speed", "direction", "functions");
            foreach (var l in snapshot.Locos) {
                locos.AddRow(Cells(l.Id, l.Connection ?? "?", l.Address.ToString(), l.Speed?.ToString() ?? "?",
                    l.Direction is { } d ? EventFormatter.DirectionText(d) : "?", l.Functions is { } f ? EventFormatter.FunctionsText(f).Trim() : "?"));
            }
            console.Write(locos);
        }

        if (snapshot.Turnouts.Count > 0) {
            // commanded: the last command sent; position: the known position (with feedback, what the sensor has settled on).
            var turnouts = Table("turnout", "connection", "address", "commanded", "position");
            foreach (var t in snapshot.Turnouts) {
                turnouts.AddRow(Cells(t.Id, t.Connection, t.Address.ToString(), t.Commanded is { } v ? EventFormatter.TurnoutText(v) : "?",
                    t.Position == DCCTurnoutState.Unknown ? "?" : EventFormatter.TurnoutText(t.Position)));
            }
            console.Write(turnouts);
        }

        if (snapshot.Lights.Count > 0) {
            var lights = Table("light", "connection", "address", "state");
            foreach (var l in snapshot.Lights) lights.AddRow(Cells(l.Id, l.Connection, l.Address.ToString(), OnOff(l.On)));
            console.Write(lights);
        }

        if (snapshot.Signals.Count > 0) {
            var signals = Table("signal", "system", "aspect");
            foreach (var m in snapshot.Signals) signals.AddRow(Cells(m.Id, m.System, m.Aspect ?? "?"));
            console.Write(signals);
            console.WriteLine($"signals: {snapshot.Signals.Count(x => x.Held)} held");
        }
    }

    private void ShowSignals(IAnsiConsole console) {
        var table = Table("mast", "aspect", "mode", "in step");
        foreach (var s in _control.Signals()) table.AddRow(Cells(s.Mast, s.Aspect ?? "?", s.Held ? "held" : "rules", s.InStep ? "yes" : "no"));
        console.Write(table);
    }

    private static void ShowWhy(IAnsiConsole console, SignalExplanation why) {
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

    private static void ShowBlocks(IAnsiConsole console, RailwaySnapshot snapshot) {
        var blocks = Table("block", "sensors", "state");
        foreach (var b in snapshot.Blocks) {
            blocks.AddRow(Cells(b.Id, string.Join(", ", b.Sensors), b.Occupied is not { } occupied ? "?" : occupied ? "occupied" : "clear"));
        }
        console.Write(blocks);
    }

    private static void ShowSensors(IAnsiConsole console, RailwaySnapshot snapshot) {
        var sensors = Table("sensor", "connection", "input", "kind", "state");
        foreach (var s in snapshot.Sensors) {
            var value = s.Invalid ? "invalid" : s.Active is { } active ? active ? "active" : "inactive" : "?";
            sensors.AddRow(Cells(s.Id, s.Connection, s.Input, s.Kind, value));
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

    /// <summary>One error line, or for a refused edit one per diagnostic, each starting with <paramref name="prefix"/>.</summary>
    private void Fail(string prefix, Exception ex) {
        IReadOnlyList<string> lines = ex is RefusedException refused ? refused.Errors : [Message(ex)];
        Write(c => {
            foreach (var line in lines) Error(c, $"{prefix}{line}");
        });
    }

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
