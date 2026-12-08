using System.Collections.Concurrent;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Blocks;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Signals;
using DCCRailway.Service.Turnouts;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Service;

/// <summary>
/// The hub: creates and connects every configured connection, routes named entities to (connection, address),
/// keeps <see cref="State"/>, fans events out, and does emergency stop.
/// </summary>
/// <remarks>
/// Connection events arrive on the connection's own thread, sometimes inside its internal lock, so the handler only
/// fills <c>EntityId</c>, updates the concurrent <see cref="StateStore"/> and publishes (non-blocking). The service never
/// holds a lock while calling into a connection. <see cref="EventRaised"/> subscribers must not block.
/// <para>
/// Each time a connection reaches Connected (first connect and every reconnect) its configured sensors are read from
/// its <see cref="ISensorService"/> off the event thread; a known value that differs from <see cref="State"/> is fed
/// through the same path as a live <see cref="SensorChanged"/> (store, blocks, publish), so blocks are known as soon
/// as the hardware can tell. A read only feeds values if the connection has not been lost since its Connected event.
/// </para>
/// <para>
/// On a connection's first Connected only (whether during <see cref="StartAsync"/> or later; never on a reconnect),
/// after that first sensor read and off the event thread, every turnout on it whose <c>Startup</c> is "normal" or
/// "thrown" is commanded, one after another. <see cref="StartAsync"/> returns after the sensor read and the startup
/// set of every connection that connected while it ran. The commands have then been sent; a turnout without feedback
/// is known at once, but one with feedback stays <see cref="DCCTurnoutState.Unknown"/> until its sensor has settled
/// (see <see cref="TurnoutTracker"/>).
/// </para>
/// <para>
/// Each turnout's known position (<see cref="StateStore.TurnoutPosition"/>, <see cref="TurnoutPositionChanged"/>) is
/// derived by a <see cref="TurnoutTracker"/> from the commands and feedback sensors that arrive through
/// <see cref="OnConnectionEvent"/>; <c>TurnoutChanged</c> stays the raw command event.
/// </para>
/// </remarks>
public sealed class RailwayService : IAsyncDisposable {
    private readonly RailwayConfig _config;
    private readonly ConnectionPluginRegistry _plugins;
    private readonly ILogger _logger;
    private readonly EntityResolver _resolver;
    private readonly EventHub _hub;
    private readonly BlockTracker _blocks;
    private readonly SignalMastController _signals;
    private readonly RuleLibrary _rules;
    private readonly IReadOnlyList<Diagnostic> _ruleWarnings;
    private readonly SignalRuleEngine? _engine; // null when no mast has rules
    private readonly TurnoutTracker _turnouts;
    private readonly object _blockGate = new(); // sensor + block publishing; guards _sensorVersions
    private readonly Dictionary<(string Connection, int Number), long> _sensorVersions = new();
    private readonly Dictionary<string, long> _lossEpochs = new(); // per connection, bumped on loss; guards _blockGate
    private readonly ConcurrentDictionary<string, Task> _sensorReads = new(StringComparer.OrdinalIgnoreCase); // latest after-Connected work
    private readonly ConcurrentDictionary<string, Task> _startupSets = new(StringComparer.OrdinalIgnoreCase); // first-Connected work
    private readonly HashSet<string> _connectedOnce = new(StringComparer.OrdinalIgnoreCase); // guarded by _blockGate
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<string, IConnection> _connections = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _createErrors = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Connection, int Address, DCCAddressType Type), DCCAddress> _commanded = new();
    private IReadOnlyDictionary<string, IConnection> _published = new Dictionary<string, IConnection>();
    private int _started;
    private int _stopped;
    private int _disposed;

    /// <param name="signalDrivers">Signal drivers by name; null for just the built-ins.</param>
    /// <exception cref="InvalidOperationException">a rule book (<see cref="RailwayConfig.RuleBooks"/>) can't be read or has
    /// errors; a mast has rules but its system is not a loaded rule book, its pattern isn't in that book (it could never
    /// be driven) or a slot of its pattern isn't bound; or signals read each other in a loop. The message lists them all.</exception>
    public RailwayService(RailwayConfig config, ConnectionPluginRegistry plugins, ILogger logger, TimeProvider? time = null,
                          SignalDriverRegistry? signalDrivers = null) {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(logger);
        _config = config;
        _plugins = plugins;
        _logger = logger;
        Time = time ?? TimeProvider.System;
        _resolver = new EntityResolver(config, logger);
        _hub = new EventHub(logger);
        _blocks = new BlockTracker(config.Blocks, _resolver.SensorLocation);
        _turnouts = new TurnoutTracker(config.Turnouts, _resolver.SensorLocation, Time, e => Publish(this, e));
        // Rules from a library with errors are never bound or evaluated. Each book is also a signal system.
        var rules = RuleLibrary.Load(config.RuleBooks, config.BaseDirectory);
        var ruleErrors = rules.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (ruleErrors.Count > 0) {
            throw new InvalidOperationException($"rule books have errors:\n{string.Join("\n", ruleErrors)}");
        }
        _rules = rules.Library;
        _ruleWarnings = rules.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).ToList();
        var systems = config.SignalSystems.Concat(rules.Library.Books.Select(b => b.ToSignalSystem()));
        _signals = new SignalMastController(systems, config.Signals, signalDrivers ?? new SignalDriverRegistry(logger),
            Connection, Time, e => Publish(this, e), logger);
        if (config.Signals.Any(m => m.Rules != null)) {
            var problems = RuleProblems(config, _rules);
            if (problems.Count > 0) {
                throw new InvalidOperationException($"signal rules can't be driven:\n{string.Join("\n", problems)}");
            }
            _engine = new SignalRuleEngine(config, _rules, State, SetMastFromRulesAsync, logger);
        }
        foreach (var c in config.Connections) State.SetConnection(c.Name, ConnectionState.Disconnected);
    }

    /// <summary>
    /// One line per problem that stops a mast's rules being driven, in config order: its system isn't a rule book, its
    /// pattern isn't in it, or a slot of the pattern isn't bound; then one line per loop of signals reading each other
    /// (with ripple clearing a loop could re-send forever). The same findings as <see cref="RuleConfigChecker"/>.
    /// </summary>
    private static List<string> RuleProblems(RailwayConfig config, RuleLibrary library) {
        var problems = new List<string>();
        foreach (var mast in config.Signals.Where(m => m.Rules != null)) {
            if (SignalDependencies.PatternOf(mast, library) is { } pattern) {
                foreach (var slot in SignalDependencies.UnboundSlots(mast, pattern)) {
                    problems.Add($"  signal '{mast.Id}': slot '{slot}' of pattern '{pattern.Name}' is not bound");
                }
                continue;
            }
            var book = SignalDependencies.BookOf(mast, library);
            problems.Add(book == null
                ? $"  signal '{mast.Id}': system '{mast.System}' is not a rule book"
                : mast.Rules!.TryGetValue(MastConfig.PatternKey, out var name)
                    ? $"  signal '{mast.Id}': pattern '{name}' is not in book '{book.Name}'"
                    : $"  signal '{mast.Id}': rules have no pattern");
        }
        foreach (var loop in SignalDependencies.Loops(SignalDependencies.Build(config, library))) {
            problems.Add($"  signals depend on each other in a loop: {string.Join(" -> ", loop)}");
        }
        return problems;
    }

    /// <summary>The configuration the service was built from.</summary>
    public RailwayConfig Config => _config;

    /// <summary>Clock for service-level timing (e.g. signal flashing).</summary>
    internal TimeProvider Time { get; }

    /// <summary>Connections that were created (a connection whose plugin failed to create is absent). Empty until <see cref="StartAsync"/>.</summary>
    public IReadOnlyDictionary<string, IConnection> Connections => Volatile.Read(ref _published);

    public StateStore State { get; } = new();

    /// <summary>Every event, enriched with <c>EntityId</c>. Raised on the publishing thread; handlers must not block.</summary>
    public event EventHandler<RailwayEvent>? EventRaised {
        add => _hub.EventRaised += value;
        remove => _hub.EventRaised -= value;
    }

    /// <summary>Each call is a new reader that gets every event published from this call on.</summary>
    public IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct) => _hub.Subscribe(ct);

    internal int ReaderCount => _hub.ReaderCount;

    // ---- lifecycle ---------------------------------------------------------------------------

    /// <summary>
    /// Creates and connects every configured connection concurrently. A connection that cannot be created is recorded as
    /// Faulted (with a <see cref="ConnectionStateChanged"/> event); one whose first open fails goes Faulted and retries
    /// on its own. Neither stops the others. Then, when any mast has rules, evaluates and sets every rule-driven mast
    /// once (a mast whose connection is down is sent when it reaches Connected) and returns once they have been sent.
    /// </summary>
    /// <exception cref="ObjectDisposedException">the service has been stopped or disposed (it can't be restarted).</exception>
    public async Task StartAsync(CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _stopped) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("RailwayService is already started.");
        foreach (var warning in _ruleWarnings) _logger.Warning("Rule books: {Warning}", warning.ToString());

        foreach (var cfg in _config.Connections) {
            if (_connections.ContainsKey(cfg.Name) || _createErrors.ContainsKey(cfg.Name)) continue; // duplicate name
            try {
                var conn = _plugins.Create(cfg);
                conn.EventRaised += OnConnectionEvent;
                _connections[cfg.Name] = conn;
            } catch (Exception ex) {
                _logger.Error(ex, "Connection {Connection}: cannot create: {Reason}", cfg.Name, ex.Message);
                _createErrors[cfg.Name] = ex.Message;
                Publish(this, new ConnectionStateChanged(cfg.Name, ConnectionState.Faulted, ex.Message));
            }
        }
        Volatile.Write(ref _published, new Dictionary<string, IConnection>(_connections, StringComparer.OrdinalIgnoreCase));

        // A connection that could not be created never connects: its startup turnouts can never be set.
        foreach (var name in _createErrors.Keys) {
            foreach (var turnout in StartupTurnouts(name)) {
                Failed(name, $"turnout {turnout.Id} startup", new ConnectionUnavailableException(name, ConnectionState.Faulted, _createErrors[name]));
            }
        }

        // Task.Run: a plugin whose open blocks synchronously must not hold up the others.
        await Task.WhenAll(_connections.Values.Select(c => Task.Run(() => ConnectOneAsync(c, ct), CancellationToken.None)))
            .ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // After the sensor reads and the turnout startup set, so the first evaluation sees them.
        if (_engine != null) await _engine.StartAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The configured turnouts on <paramref name="connection"/> whose <c>Startup</c> is normal or thrown, in config order.</summary>
    private List<TurnoutConfig> StartupTurnouts(string connection) =>
        _config.Turnouts.Where(t => t.StartupState() is not null
                                    && string.Equals(_resolver.Canonical(t.Connection) ?? t.Connection, connection, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>
    /// Commands each of <paramref name="turnouts"/> (one connection's) one after another. Runs off the event threads and
    /// outside every lock. A failure is published as <see cref="CommandFailed"/> and the rest carry on.
    /// </summary>
    private async Task SetStartupPositionsAsync(string connection, IReadOnlyList<TurnoutConfig> turnouts, CancellationToken ct) {
        foreach (var turnout in turnouts) {
            if (ct.IsCancellationRequested) return;
            try {
                await SetTurnoutAsync(turnout.Id, turnout.StartupState()!.Value, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return;
            } catch (Exception ex) {
                Failed(connection, $"turnout {turnout.Id} startup", ex);
            }
        }
    }

    private async Task ConnectOneAsync(IConnection conn, CancellationToken ct) {
        try {
            await conn.ConnectAsync(ct).ConfigureAwait(false);
            // Queued by the Connected event (raised inside ConnectAsync); wait so sensors are known and the startup set
            // has been sent when StartAsync returns.
            if (_sensorReads.TryGetValue(conn.Name, out var read)) await read.WaitAsync(ct).ConfigureAwait(false);
            if (_startupSets.TryGetValue(conn.Name, out var startup)) await startup.WaitAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // reported by StartAsync
        } catch (Exception ex) {
            _logger.Error(ex, "Connection {Connection}: connect failed: {Reason}", conn.Name, ex.Message);
            Publish(this, new ConnectionStateChanged(conn.Name, ConnectionState.Faulted, ex.Message));
        }
    }

    /// <summary>
    /// Stops the signal rules (signals are no longer driven or held), then signal drivers (ends flashing), then
    /// disconnects every connection concurrently; a failure in one is logged and does not stop the others.
    /// </summary>
    public async Task StopAsync(CancellationToken ct = default) {
        Volatile.Write(ref _stopped, 1);
        if (_engine != null) await _engine.DisposeAsync().ConfigureAwait(false);
        await _signals.StopAsync().ConfigureAwait(false);
        await Task.WhenAll(Connections.Values.Select(c => Task.Run(async () => {
            try {
                await c.DisconnectAsync(ct).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger.Warning(ex, "Connection {Connection}: disconnect failed: {Reason}", c.Name, ex.Message);
            }
        }, CancellationToken.None))).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _lifetime.CancelAsync().ConfigureAwait(false); // ends a startup set still running
        try {
            if (_engine != null) await _engine.DisposeAsync().ConfigureAwait(false); // before the masts it drives
            await _signals.DisposeAsync().ConfigureAwait(false);
            await StopAsync().ConfigureAwait(false);
        } finally {
            foreach (var c in Connections.Values) {
                try {
                    await c.DisposeAsync().ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger.Warning(ex, "Connection {Connection}: dispose failed", c.Name);
                }
                c.EventRaised -= OnConnectionEvent;
            }
            _turnouts.Dispose();
            _hub.Complete();
        }
    }

    // ---- events ------------------------------------------------------------------------------

    // May run inside a connection's internal lock: non-blocking work only.
    private void OnConnectionEvent(object? sender, RailwayEvent e) {
        try {
            // Inverted lights: publish and store the logical state the user commands, not the physical output.
            if (e is LightChanged light && _resolver.IsInvertedLight(light.Connection, light.Address)) e = light with { On = !light.On };
            if (e.EntityId is null && _resolver.EntityIdFor(e) is { } id) e = e with { EntityId = id };
            if (e is SensorChanged sensor) {
                // Own short lock, never held across a call into a connection; keeps block events in sensor order.
                lock (_blockGate) {
                    var key = SensorKey(sensor.Connection, sensor.Number);
                    _sensorVersions[key] = _sensorVersions.GetValueOrDefault(key) + 1;
                    PublishSensorLocked(sender ?? this, sensor);
                }
            } else {
                Publish(sender ?? this, e);
                if (e is TurnoutChanged turnout) _turnouts.OnTurnoutChanged(turnout);
            }
            if (e is ConnectionStateChanged { State: ConnectionState.Faulted or ConnectionState.Disconnected } lost) OnConnectionLost(lost.Connection);
            if (e is ConnectionStateChanged { State: ConnectionState.Connected } connected) QueueAfterConnected(connected.Connection);
        } catch (Exception ex) {
            _logger.Error(ex, "Handling {Event} from {Connection} failed", e.GetType().Name, e.Connection);
        }
    }

    /// <summary>
    /// A faulted or disconnected connection's sensor values are stale: forget them so its blocks become unknown
    /// (a later Connected re-reads the sensors). The one place connection loss invalidates derived state.
    /// </summary>
    private void OnConnectionLost(string connection) {
        lock (_blockGate) {
            State.ForgetSensors(connection);
            // Invalidate any sensor read already in flight so it cannot re-feed a value from before the loss.
            var name = connection.ToLowerInvariant();
            _lossEpochs[name] = _lossEpochs.GetValueOrDefault(name) + 1;
            foreach (var b in _blocks.ForgetConnection(connection)) Publish(this, b);
            _turnouts.ForgetConnection(connection);
        }
    }

    private static (string, int) SensorKey(string connection, int number) => (connection.ToLowerInvariant(), number);

    // Caller holds _blockGate.
    private void PublishSensorLocked(object sender, SensorChanged sensor) {
        Publish(sender, sensor);
        foreach (var b in _blocks.Apply(sensor)) Publish(this, b);
        _turnouts.OnSensorChanged(sensor);
    }

    /// <summary>
    /// Runs on the connection's event thread, maybe inside its lock: only queues the work. Captures the loss epoch now,
    /// at the Connected event, so a loss between here and the read starting is not missed. On the connection's first
    /// Connected the startup set follows the sensor read.
    /// </summary>
    private void QueueAfterConnected(string connection) {
        if (!Connections.TryGetValue(connection, out var conn)) return;
        long epoch;
        bool first;
        lock (_blockGate) {
            epoch = _lossEpochs.GetValueOrDefault(conn.Name.ToLowerInvariant());
            first = _connectedOnce.Add(conn.Name);
        }
        var read = _resolver.SensorNumbers(conn.Name).Count > 0;
        var startup = first ? StartupTurnouts(conn.Name) : [];
        if (!read && startup.Count == 0) return;
        var ct = _lifetime.Token;
        var work = Task.Run(async () => {
            if (read) ReadSensors(conn, epoch);
            if (startup.Count > 0) await SetStartupPositionsAsync(conn.Name, startup, ct).ConfigureAwait(false);
        }, CancellationToken.None);
        _sensorReads[conn.Name] = work;
        if (startup.Count > 0) _startupSets[conn.Name] = work;
    }

    /// <summary>
    /// Feeds each configured sensor's current value through the live sensor path when it is known (non-null) and
    /// differs from the store. A live event for the sensor that arrives between the read and the feed wins; nothing is
    /// fed once the connection has been lost since <paramref name="epoch"/> (captured at its Connected event).
    /// </summary>
    private void ReadSensors(IConnection conn, long epoch) {
        try {
            if (!conn.TryGetService<ISensorService>(out var service)) return;
            foreach (var number in _resolver.SensorNumbers(conn.Name)) {
                var key = SensorKey(conn.Name, number);
                long version;
                lock (_blockGate) version = _sensorVersions.GetValueOrDefault(key);
                if (service.GetSensor(number) is not { } active) continue; // not known yet (e.g. NCE before its first poll)
                lock (_blockGate) {
                    // The connection was lost since this read began: cached values are stale, a Connected re-reads.
                    if (_lossEpochs.GetValueOrDefault(conn.Name.ToLowerInvariant()) != epoch) return;
                    if (_sensorVersions.GetValueOrDefault(key) != version) continue; // a newer live event got there first
                    if (State.Sensor(conn.Name, number) == active) continue;
                    _sensorVersions[key] = version + 1;
                    SensorChanged sensor = new(conn.Name, number, active);
                    if (_resolver.EntityIdFor(sensor) is { } id) sensor = sensor with { EntityId = id };
                    PublishSensorLocked(conn, sensor);
                }
            }
        } catch (Exception ex) {
            _logger.Warning(ex, "Connection {Connection}: reading initial sensor states failed: {Reason}", conn.Name, ex.Message);
        }
    }

    /// <summary>Stores, tells the rule engine (it only queues: this may run inside a connection's lock), then publishes.
    /// The engine hears an event before subscribers do, so a subscriber that sees it can wait for the signals to settle.</summary>
    private void Publish(object sender, RailwayEvent e) {
        State.Apply(e);
        _engine?.Notify(e);
        _hub.Publish(sender, e);
    }

    // ---- commands ----------------------------------------------------------------------------

    /// <summary>Power on/off for one connection, or every connection that supports power when <paramref name="connection"/> is null.</summary>
    public async Task SetPowerAsync(bool on, string? connection = null, CancellationToken ct = default) {
        if (connection is not null) {
            await Connection(connection).GetService<IPowerService>().SetPowerAsync(on, ct).ConfigureAwait(false);
            return;
        }

        var targets = Connections.Values.Where(c => c.Services.Contains(typeof(IPowerService))).ToArray();
        var errors = await RunEachAsync(targets, c => c.GetService<IPowerService>().SetPowerAsync(on, ct)).ConfigureAwait(false);
        if (errors.Count == 0) return;
        var detail = string.Join("; ", errors.Select(x => $"{x.Connection}: {x.Error.Message}"));
        throw new AggregateException($"power {(on ? "on" : "off")} failed on {detail}", errors.Select(x => x.Error));
    }

    /// <param name="dir">Null keeps the loco's last known direction (forward if unknown).</param>
    public Task SetLocoSpeedAsync(string locoIdOrAddress, int speed, DCCDirection? dir, CancellationToken ct = default) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        return Connection(conn).GetService<IThrottleService>().SetSpeedAsync(address, speed, dir ?? LastDirection(conn, address), ct);
    }

    public Task SetLocoFunctionAsync(string locoIdOrAddress, int function, bool on, CancellationToken ct = default) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        return Connection(conn).GetService<IThrottleService>().SetFunctionAsync(address, function, on, ct);
    }

    /// <summary>Speed 0, keeping the last known direction (forward if unknown).</summary>
    public Task StopLocoAsync(string locoIdOrAddress, CancellationToken ct = default) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        return Connection(conn).GetService<IThrottleService>().SetSpeedAsync(address, 0, LastDirection(conn, address), ct);
    }

    private DCCDirection LastDirection(string connection, DCCAddress address) =>
        State.Loco(connection, address)?.Direction is { } d and not DCCDirection.Stop ? d : DCCDirection.Forward;

    /// <summary>
    /// Emergency-stops every loco the service knows about (configured locos plus every address commanded this session,
    /// deduplicated by number and address type) on every connection that offers a throttle, via the queue-jumping path.
    /// Each connection runs independently: its e-stops, then (if <paramref name="cutPower"/>) its power-off, so a slow or
    /// faulted connection never holds up another. Power is cut on every connection that supports it, locos or not.
    /// Failures are published as <see cref="CommandFailed"/> and never abort the rest; this method does not throw for them.
    /// </summary>
    public async Task EmergencyStopAllAsync(bool cutPower, CancellationToken ct = default) {
        var locos = new Dictionary<(int, DCCAddressType), DCCAddress>();
        foreach (var loco in _resolver.Locos) {
            if (loco.Address is < EntityResolver.MinLocoAddress or > EntityResolver.MaxLocoAddress) continue; // reported by config validation
            var address = loco.DccAddress();
            locos.TryAdd((address.Address, address.AddressType), address);
        }
        foreach (var ((_, number, type), address) in _commanded) locos.TryAdd((number, type), address);
        var addresses = locos.Values.ToArray();

        var tasks = new List<Task>();
        foreach (var cfg in _config.Connections) {
            if (Connections.TryGetValue(cfg.Name, out var conn)) {
                tasks.Add(Task.Run(() => EStopConnectionAsync(conn, addresses, cutPower, ct), CancellationToken.None));
            } else if (_createErrors.TryGetValue(cfg.Name, out var reason)) {
                Failed(cfg.Name, "estop", new ConnectionUnavailableException(cfg.Name, ConnectionState.Faulted, reason));
            }
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task EStopConnectionAsync(IConnection conn, IReadOnlyList<DCCAddress> locos, bool cutPower, CancellationToken ct) {
        if (locos.Count > 0 && conn.TryGetService<IThrottleService>(out var throttle)) {
            if (conn.State != ConnectionState.Connected) {
                // Known down: one failure for the connection rather than one per loco.
                Failed(conn.Name, "estop", new ConnectionUnavailableException(conn.Name, conn.State, "e-stop not sent"));
            } else {
                foreach (var address in locos) {
                    try {
                        await throttle.EmergencyStopAsync(address, ct).ConfigureAwait(false);
                    } catch (Exception ex) {
                        Failed(conn.Name, $"estop loco {address.Address}", ex);
                    }
                }
            }
        }

        if (cutPower && conn.TryGetService<IPowerService>(out var power)) {
            try {
                await power.SetPowerAsync(false, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                Failed(conn.Name, "power off", ex);
            }
        }
    }

    public Task SetTurnoutAsync(string idOrRaw, DCCTurnoutState state, CancellationToken ct = default) {
        var (conn, address) = _resolver.Turnout(idOrRaw);
        return Connection(conn).GetService<ITurnoutService>().SetTurnoutAsync(address, state, ct);
    }

    /// <summary>Sets a light; a configured light with <c>Invert</c> is sent the opposite state.</summary>
    public Task SetLightAsync(string idOrRaw, bool on, CancellationToken ct = default) {
        var (conn, address, invert) = _resolver.Light(idOrRaw);
        return Connection(conn).GetService<ILightService>().SetLightAsync(address, on ^ invert, ct);
    }

    /// <summary>Sends <paramref name="aspect"/> to a raw <c>connection:address</c> signal decoder.</summary>
    public Task SetRawAspectAsync(string raw, byte aspect, CancellationToken ct = default) {
        var (conn, address) = _resolver.Raw(raw, EntityResolver.SignalKind);
        return Connection(conn).GetService<ISignalService>().SetAspectAsync(address, aspect, ct);
    }

    /// <summary>
    /// Holds a signal mast at an aspect of its signal system (name matched case-insensitively) until
    /// <see cref="ReleaseSignalAsync"/>: sets it on every head, then publishes <see cref="SignalChanged"/> with the aspect
    /// name as written in the system and <c>Held</c> true. Completes once that has been sent; if sending fails the
    /// exception propagates, and a rule-driven layout keeps the hold and sends it when the mast's connection is back.
    /// Works on any mast; a mast without rules is always held. When any mast has rules, a hold made before
    /// <see cref="StartAsync"/> is applied (and the call completes) when the rules first run.
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown mast, or its system has no such aspect (nothing is held).</exception>
    public async Task SetSignalAsync(string mastId, string aspect, CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_engine == null) {
            await _signals.SetAspectAsync(mastId, aspect, ct, held: true).ConfigureAwait(false);
            return;
        }
        var name = _signals.AspectName(mastId, aspect);
        await _engine.HoldAsync(mastId, name, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns a held mast to its rules: it is evaluated at once and its dependants follow. Completes once it has been
    /// sent (a send failure propagates; the mast is sent when its connection is back). A mast without rules stays as set.
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public Task ReleaseSignalAsync(string mastId, CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_engine != null) return _engine.ReleaseAsync(mastId, ct);
        MastConfigFor(mastId);
        return Task.CompletedTask;
    }

    /// <summary>Why a mast shows what it shows: the rule and slot values, or that it is held. A mast without rules is
    /// always held, with no reason.</summary>
    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public SignalExplanation ExplainSignal(string mastId) => _engine?.Explain(mastId) ?? WithoutRules(MastConfigFor(mastId));

    /// <summary>Every configured mast, in config order (see <see cref="ExplainSignal"/>).</summary>
    public IReadOnlyList<SignalExplanation> Signals() =>
        _engine?.All() ?? _config.Signals.DistinctBy(m => m.Id, StringComparer.Ordinal).Select(WithoutRules).ToList();

    /// <summary>
    /// The generated table for a pattern of a loaded rule book (see <see cref="Rules.RuleTable"/>). Signal slots
    /// take the book's own aspects, as for a pattern not bound to a particular mast.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such book, or the book has no such pattern.</exception>
    public RuleTableResult RuleTable(string book, string pattern) {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(pattern);
        if (!_rules.TryGetBook(book, out var found)) throw new UnknownEntityException($"no rule book called '{book}'");
        if (!found.Patterns.TryGetValue(pattern, out var compiled)) {
            throw new UnknownEntityException($"rule book '{found.Name}' has no pattern '{pattern}'");
        }
        var aspects = found.Aspects.Values.Select(a => a.Name).ToList();
        return Rules.RuleTable.Build(compiled, found, _ => aspects, _ => found.StopAspect);
    }

    /// <summary>Tests: completes once the rule engine has processed everything queued so far (at once without rules).</summary>
    internal Task WhenSignalsIdleAsync() => _engine?.WhenIdleAsync() ?? Task.CompletedTask;

    /// <summary>The rule engine's mast setter: sends through the mast controller, which publishes <see cref="SignalChanged"/>.</summary>
    private Task SetMastFromRulesAsync(string mastId, string aspect, SignalReason? reason, bool held, CancellationToken ct) =>
        _signals.SetAspectAsync(mastId, aspect, ct, held, reason is null ? null : Describe(reason));

    /// <summary>"book/pattern line N", or "book/pattern no rule matched".</summary>
    private static string Describe(SignalReason reason) =>
        $"{reason.Book}/{reason.Pattern} {(reason.Line is { } line ? $"line {line}" : "no rule matched")}";

    /// <summary>Without rules every mast is held; what the store has is what reached the hardware.</summary>
    private SignalExplanation WithoutRules(MastConfig mast) =>
        new(mast.Id, State.Mast(mast.Id), true, true, null, new Dictionary<string, string>());

    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    private MastConfig MastConfigFor(string mastId) {
        ArgumentNullException.ThrowIfNull(mastId);
        return _config.Signals.FirstOrDefault(m => string.Equals(m.Id, mastId, StringComparison.Ordinal))
               ?? throw new UnknownEntityException($"no signal called '{mastId}'");
    }

    /// <summary>
    /// Simulator only: sets every sensor of a block, so occupancy flows back through the normal sensor events.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such block.</exception>
    /// <exception cref="InvalidOperationException">a sensor of the block is not on a simulator connection (nothing is changed).</exception>
    public Task SetSimBlockAsync(string blockId, bool occupied, CancellationToken ct = default) {
        var controls = new List<(ISimulatorControl Control, int Number)>();
        foreach (var sensorId in _resolver.BlockSensors(blockId)) {
            ISimulatorControl? control = null;
            var (conn, number) = _resolver.SensorLocation(sensorId);
            if (!Connections.TryGetValue(conn, out var c) || !c.TryGetService(out control)) {
                throw new InvalidOperationException($"block '{blockId}': sensor '{sensorId}' is not on a simulator connection");
            }
            controls.Add((control!, number));
        }
        foreach (var (control, number) in controls) {
            ct.ThrowIfCancellationRequested();
            control.SetSensor(number, occupied);
        }
        return Task.CompletedTask;
    }

    // ---- helpers -----------------------------------------------------------------------------

    private (string Connection, DCCAddress Address) ResolveLoco(string locoIdOrAddress) {
        var (conn, address) = _resolver.Loco(locoIdOrAddress);
        _commanded.TryAdd((conn.ToLowerInvariant(), address.Address, address.AddressType), address);
        return (conn, address);
    }

    /// <exception cref="UnknownEntityException">not a configured connection.</exception>
    /// <exception cref="ConnectionUnavailableException">configured but could not be created, or not started yet.</exception>
    private IConnection Connection(string name) {
        if (Connections.TryGetValue(name, out var conn)) return conn;
        var canonical = _resolver.Canonical(name) ?? throw new UnknownEntityException($"no connection called '{name}'");
        var reason = _createErrors.GetValueOrDefault(canonical) ?? "service not started";
        throw new ConnectionUnavailableException(canonical, State.Connection(canonical), reason);
    }

    private static async Task<List<(string Connection, Exception Error)>> RunEachAsync(IEnumerable<IConnection> targets, Func<IConnection, Task> action) {
        var errors = new List<(string, Exception)>();
        var running = targets.Select(async c => {
            try {
                await Task.Run(() => action(c)).ConfigureAwait(false);
            } catch (Exception ex) {
                lock (errors) errors.Add((c.Name, ex));
            }
        });
        await Task.WhenAll(running).ConfigureAwait(false);
        return errors;
    }

    private void Failed(string connection, string command, Exception ex) {
        _logger.Warning("Connection {Connection}: {Command} failed: {Reason}", connection, command, ex.Message);
        Publish(this, new CommandFailed(connection, command, ex.Message));
    }
}
