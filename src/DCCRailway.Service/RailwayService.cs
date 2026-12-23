using System.Collections.Concurrent;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Blocks;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Signals;
using DCCRailway.Service.Turnouts;
using ILogger = Serilog.ILogger;
using DCCRailway.Service.Programming;

using DCCRailway.Service.Throttles;

namespace DCCRailway.Service;

/// <summary>
/// The hub: creates and connects every configured connection, routes named entities to (connection, address),
/// keeps <see cref="State"/>, fans events out, and does emergency stop.
/// </summary>
/// <remarks>
/// Connection events arrive on the connection's own thread, sometimes inside its internal lock, so the handler only
/// fills <c>EntityId</c>, updates the concurrent <see cref="StateStore"/> and publishes (non-blocking), under one short
/// lock that is never held across a call into a connection. The service never holds a lock while calling into a
/// connection. <see cref="EventRaised"/> subscribers must not block.
/// <para>
/// Each time a connection reaches Connected (first connect and every reconnect), and when an edit gives a connected
/// one a sensor it didn't have, its configured sensors are read from its <see cref="ISensorService"/> off the event
/// thread; a known value that differs from <see cref="State"/> is fed through the same path as a live
/// <see cref="SensorChanged"/> (store, blocks, publish), so blocks are known as soon as the hardware can tell. A read
/// only feeds values if the connection has not been lost since its Connected event (or the edit).
/// </para>
/// <para>
/// On a connection's first Connected only (whether during <see cref="StartAsync"/> or later; never on a reconnect, and
/// never for a connection an edit opened), after that first sensor read and off the event thread, every turnout on it
/// whose <c>Startup</c> is "normal" or "thrown" is commanded, one after another (<see cref="ResetTurnoutsAsync"/> runs the
/// same set on request). <see cref="StartAsync"/> returns after the sensor read and the startup set of every connection
/// that connected while it ran. The commands have then been sent; a turnout without feedback is known at once, but one
/// with feedback stays <see cref="DCCTurnoutState.Unknown"/> until its sensor has settled (see <see cref="TurnoutTracker"/>).
/// An edit (<see cref="ApplyConfigAsync"/>) ends a startup set still running, between sends, as a stop does: the turnouts it
/// had not set yet keep what they had (unknown if never known), and nothing is sent again after the edit.
/// </para>
/// <para>
/// Each turnout's known position (<see cref="StateStore.TurnoutPosition"/>, <see cref="TurnoutPositionChanged"/>) is
/// derived by a <see cref="TurnoutTracker"/> from the commands and feedback sensors that arrive through
/// <see cref="OnConnectionEvent"/>; <c>TurnoutChanged</c> stays the raw command event.
/// </para>
/// <para>
/// Each route's state (<see cref="StateStore.RouteState"/>, <see cref="RouteStateChanged"/>) is derived by a
/// <see cref="RouteTracker"/> from the turnouts' known positions: every <see cref="TurnoutPositionChanged"/> is fed to it
/// once published. <see cref="SetRouteAsync"/> marks a route as being set while it sends the route's commands.
/// </para>
/// <para>
/// Everything built from the config (resolver, trackers, rule engine) is one <see cref="Layout"/>, replaced whole by
/// <see cref="ApplyConfigAsync"/> under the event lock; a handler reads it once per event.
/// </para>
/// </remarks>
public sealed class RailwayService : IAsyncDisposable {
    /// <summary>What the service builds from one config snapshot. Replaced whole, never changed.</summary>
    /// <param name="Systems">Every signal system plus every rule book as one, as the mast controller and the engine see them.</param>
    /// <param name="Routes">Used only under <see cref="_routeGate"/>.</param>
    private sealed record Layout(RailwayConfig Config, EntityResolver Resolver, BlockTracker Blocks, TurnoutTracker Turnouts,
        RouteTracker Routes, RuleLibrary Rules, IReadOnlyList<SignalSystemConfig> Systems, SignalRuleEngine? Engine) {
        /// <summary>Each listen-only connection's id → the id of the connection it hears (as its settings name it).</summary>
        public IReadOnlyDictionary<string, string> Hears { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where each turntable's bridge is.</summary>
        public required Turntables.TurntableTracker Turntables { get; init; }
    }

    /// <summary>The parts of a layout that can fail, worked out before anything running is touched.</summary>
    private sealed record Prepared(RailwayConfig Config, EntityResolver Resolver, RuleLibrary Rules, IReadOnlyList<string> Warnings,
        IReadOnlyList<SignalSystemConfig> Systems);

    /// <summary>How the connections of the running config become those of the next one.</summary>
    /// <param name="Renamed">Old id → new id of a connection configured alike apart from its id: it keeps running.</param>
    /// <param name="Removed">Old ids of the connections that close (removed, or changed and re-added).</param>
    /// <param name="Added">The connections that open (added, or changed).</param>
    private sealed record ConnectionPlan(IReadOnlyDictionary<string, string> Renamed, IReadOnlyList<string> Removed,
        IReadOnlyList<ConnectionConfig> Added);

    private readonly ConnectionPluginRegistry _plugins;
    private readonly ILogger _logger;
    private readonly EventHub _hub;
    private readonly CauseBook _causes; // what each command expected to change: stamps the causes of events
    private readonly SignalMastController _signals;
    private readonly IReadOnlyList<string> _ruleWarnings;
    private Layout _layout; // replaced whole, under _blockGate
    private readonly object _blockGate = new(); // connection events, the layout swap; guards _sensorVersions, _lossEpochs, _connectedOnce, _connectionIds, _closing
    private readonly object _engineGate = new(); // guards _engineBacklog
    private readonly object _routeGate = new(); // guards the layout's RouteTracker; a leaf: no lock is taken and nothing is published under it
    private readonly Dictionary<string, RouteRun> _routeRuns = new(StringComparer.Ordinal); // the running sequence of each route, by its id now; under _blockGate
    private List<RailwayEvent>? _engineBacklog; // while an apply replaces the engine, the events the new one must hear
    private Task _engineSwap = Task.CompletedTask; // completes when the latest apply's new engine and masts are in place
    private readonly SemaphoreSlim _apply = new(1, 1); // one apply at a time; stop waits for it
    private readonly Dictionary<(string Connection, int Number), long> _sensorVersions = new();
    private readonly Dictionary<string, long> _lossEpochs = new(); // per connection, bumped on loss
    private readonly ConcurrentDictionary<string, Task> _sensorReads = new(StringComparer.OrdinalIgnoreCase); // latest after-Connected work
    private readonly ConcurrentDictionary<string, Task> _startupSets = new(StringComparer.OrdinalIgnoreCase); // first-Connected work
    private readonly HashSet<StartupRun> _startupRuns = []; // the startup sets running (first Connected, or a reset); under _blockGate
    private readonly HashSet<string> _connectedOnce = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _closing = new(StringComparer.OrdinalIgnoreCase); // closed by an apply, being lost; under _blockGate
    private readonly Dictionary<IConnection, string> _connectionIds = new(ReferenceEqualityComparer.Instance); // instance → its id now (a renamed one keeps its Name)
    private readonly CancellationTokenSource _lifetime = new();
    // Cancelled by StopAsync (and with _lifetime): ends a startup set between sends, so a stop waits for one send at most.
    private readonly CancellationTokenSource _stopping;
    private readonly Dictionary<string, IConnection> _connections = new(StringComparer.OrdinalIgnoreCase); // changed only by start and apply
    private readonly ConcurrentDictionary<string, string> _createErrors = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Connection, int Address, DCCAddressType Type), DCCAddress> _commanded = new();
    private IReadOnlyDictionary<string, IConnection> _published = new Dictionary<string, IConnection>();
    private int _started;
    private int _startDone;
    private int _stopped;
    private int _disposed;

    /// <param name="signalDrivers">Signal drivers by name; null for just the built-ins.</param>
    /// <exception cref="InvalidOperationException"><see cref="RuleConfigChecker"/> (as <c>config check</c> uses it) reports
    /// an error: for example a rule book (<see cref="RailwayConfig.RuleBooks"/>) can't be read or has errors, a mast's
    /// rules aren't bound to a pattern of its book, a slot is unbound or bound to the wrong kind of entity, a rule tests a
    /// signal for an aspect that signal's book doesn't have, or signals read each other in a loop. The message lists
    /// every error; warnings don't refuse.</exception>
    public RailwayService(RailwayConfig config, ConnectionPluginRegistry plugins, ILogger logger, TimeProvider? time = null,
                          SignalDriverRegistry? signalDrivers = null) {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(logger);
        _plugins = plugins;
        _logger = logger;
        Programming = new ProgrammingDesk(this);
        Time = time ?? TimeProvider.System;
        _causes = new CauseBook(Time);
        _motion = new LocoMotion(Time, key => _eased.TryGetValue(key, out var l) ? State.Loco(l.Connection, l.Address)?.Speed ?? 0 : 0,
            (key, speed, dir, ct) => _eased.TryGetValue(key, out var l) ? SendSpeedAsync(l.Connection, l.Address, speed, dir, ct) : Task.CompletedTask,
            key => _eased.TryGetValue(key, out var l) ? Connection(l.Connection).GetService<IThrottleService>().EmergencyStopAsync(l.Address, CancellationToken.None) : Task.CompletedTask);
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _hub = new EventHub(logger);
        var prepared = Prepare(config);
        _ruleWarnings = prepared.Warnings;
        _signals = new SignalMastController(prepared.Systems, config.Signals, signalDrivers ?? new SignalDriverRegistry(logger),
            Connection, Time, e => Publish(this, e), logger);
        _layout = Build(prepared, null, null, new RouteTracker(config.Routes, State.TurnoutPosition));
        foreach (var c in config.Connections) State.SetConnection(c.Name, ConnectionState.Disconnected);
    }

    /// <summary>
    /// The resolver and rule books for <paramref name="config"/>. Each book is also a signal system. The service refuses
    /// every error <c>config check</c> reports for rule books and the masts that use them (<see cref="RuleConfigChecker"/>),
    /// so the two can't disagree; warnings are returned to be logged.
    /// </summary>
    /// <exception cref="InvalidOperationException">the rules have errors.</exception>
    private Prepared Prepare(RailwayConfig config) {
        var rules = RuleLibrary.Load(config);
        var (ruleErrors, ruleWarnings) = RuleConfigChecker.Check(config, rules);
        if (ruleErrors.Count > 0) {
            throw new InvalidOperationException($"signal rules have errors:\n{string.Join("\n", ruleErrors.Select(e => $"  {e}"))}");
        }
        var systems = config.SignalSystems.Concat(rules.Library.Books.Select(b => b.ToSignalSystem())).ToList();
        return new Prepared(config, new EntityResolver(config, _logger), rules.Library, ruleWarnings, systems);
    }

    /// <summary>The trackers and engine for a prepared config, starting from carried state (none at start). Nothing runs yet.</summary>
    private Layout Build(Prepared p, IReadOnlyDictionary<string, DCCTurnoutState>? turnouts, IReadOnlyDictionary<string, CarriedMast>? masts,
                         RouteTracker routes, IdentityMap? identity = null, IReadOnlySet<string>? reopened = null) {
        var config = p.Config;
        var engine = config.Signals.Any(m => m.Rules != null)
            ? new SignalRuleEngine(config, p.Rules, State, SetMastFromRulesAsync, _logger, masts, e => Publish(this, e))
            : null; // no mast has rules
        return new Layout(config, p.Resolver, new BlockTracker(config.Blocks, p.Resolver.SensorLocation),
            new TurnoutTracker(config.Turnouts, p.Resolver.SensorLocation, Time, e => Publish(this, e), turnouts), routes, p.Rules, p.Systems, engine) {
            Hears = Hears(config),
            Turntables = new Turntables.TurntableTracker(config.Turntables, Time, Volatile.Read(ref _layout)?.Turntables, identity, reopened, config.Routes,
                State.RouteState)
        };
    }

    /// <summary>Each listen-only connection whose settings can be read and name a connection: its id → that connection's id.</summary>
    private Dictionary<string, string> Hears(RailwayConfig config) {
        var hears = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var conn in config.Connections) {
            if (!_plugins.TryGet(conn.Plugin, out var info) || !info.ListenOnly) continue;
            try {
                if (_plugins.Settings(conn) is IListeningSettings { ListensTo: { Length: > 0 } heard }) {
                    // As the heard connection's own id spells it: events and state are kept under that.
                    var id = config.Connections.FirstOrDefault(c => string.Equals(c.Name, heard.Trim(), StringComparison.OrdinalIgnoreCase))?.Name ?? heard.Trim();
                    hears.TryAdd(conn.Name, id);
                }
            } catch (FormatException ex) {
                _logger.Warning("Connection {Connection}: settings cannot be read ({Reason}); what it hears is not used", conn.Name, ex.Message);
            }
        }
        return hears;
    }

    private Layout Current => Volatile.Read(ref _layout);

    /// <summary>The configuration running now: the one the service was built from, or the last one applied.</summary>
    public RailwayConfig Config => Current.Config;

    /// <summary>Clock for service-level timing (e.g. signal flashing).</summary>
    internal TimeProvider Time { get; }

    /// <summary>Connections that were created (a connection whose plugin failed to create is absent). Empty until <see cref="StartAsync"/>.</summary>
    public IReadOnlyDictionary<string, IConnection> Connections => Volatile.Read(ref _published);

    public StateStore State { get; } = new();

    /// <summary>Reading and writing decoder CVs, with its checks and refusals.</summary>
    public ProgrammingDesk Programming { get; }

    /// <summary>Every event, enriched with <c>EntityId</c>. Raised on the publishing thread; handlers must not block.</summary>
    public event EventHandler<RailwayEvent>? EventRaised {
        add => _hub.EventRaised += value;
        remove => _hub.EventRaised -= value;
    }

    /// <summary>Each call is a new reader that gets every event published from this call on.</summary>
    public IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct) => _hub.Subscribe(ct);

    /// <summary>Runs just before an apply reconfigures the masts. A test seam, to make that step fail.</summary>
    internal Action? Reconfiguring { get; set; }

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
        foreach (var warning in _ruleWarnings) _logger.Warning("Signal rules: {Warning}", warning);
        var layout = Current;
        IReadOnlyList<RouteStateChanged> routes;
        lock (_routeGate) routes = layout.Routes.Prime();
        foreach (var r in routes) Publish(this, r);

        var created = CreateConnections(layout.Config.Connections);

        // A connection that could not be created never connects: its startup turnouts can never be set.
        foreach (var name in _createErrors.Keys) {
            foreach (var turnout in StartupTurnouts(layout, name)) {
                Failed(name, $"turnout {turnout.Id} startup", new ConnectionUnavailableException(name, ConnectionState.Faulted, _createErrors[name]));
            }
        }

        await ConnectAllAsync(created, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // After the sensor reads and the turnout startup set, so the first evaluation sees them.
        if (layout.Engine != null) await layout.Engine.StartAsync(ct).ConfigureAwait(false);
        Volatile.Write(ref _startDone, 1);
    }

    /// <summary>
    /// Creates and subscribes each connection; one that cannot be created is recorded as Faulted (with an event). A
    /// duplicate id is skipped. Publishes <see cref="Connections"/>. Returns the ones created.
    /// </summary>
    private List<(string Id, IConnection Connection)> CreateConnections(IEnumerable<ConnectionConfig> configs) {
        var created = new List<(string, IConnection)>();
        foreach (var cfg in configs) {
            if (_connections.ContainsKey(cfg.Name) || _createErrors.ContainsKey(cfg.Name)) continue; // duplicate name
            try {
                var conn = _plugins.Create(cfg);
                lock (_blockGate) _connectionIds[conn] = cfg.Name;
                conn.EventRaised += OnConnectionEvent;
                _connections[cfg.Name] = conn;
                created.Add((cfg.Name, conn));
            } catch (Exception ex) {
                _logger.Error(ex, "Connection {Connection}: cannot create: {Reason}", cfg.Name, ex.Message);
                _createErrors[cfg.Name] = ex.Message;
                Publish(this, new ConnectionStateChanged(cfg.Name, ConnectionState.Faulted, ex.Message));
            }
        }
        PublishConnections();
        return created;
    }

    private void PublishConnections() =>
        Volatile.Write(ref _published, new Dictionary<string, IConnection>(_connections, StringComparer.OrdinalIgnoreCase));

    // Task.Run: a plugin whose open blocks synchronously must not hold up the others.
    private Task ConnectAllAsync(IEnumerable<(string Id, IConnection Connection)> connections, CancellationToken ct) =>
        Task.WhenAll(connections.Select(c => Task.Run(() => ConnectOneAsync(c.Id, c.Connection, ct), CancellationToken.None)));

    /// <summary>The configured turnouts on <paramref name="connection"/> whose <c>Startup</c> is normal or thrown, in config order.</summary>
    private static List<TurnoutConfig> StartupTurnouts(Layout layout, string connection) =>
        layout.Config.Turnouts.Where(t => t.StartupState() is not null
                                          && string.Equals(layout.Resolver.Canonical(t.Connection) ?? t.Connection, connection, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>
    /// One startup set in progress: a connection's on its first Connected, or one connection's part of
    /// <see cref="ResetTurnoutsAsync"/>. Its turnouts were taken from the layout running when it was registered; an edit
    /// cancels it (<see cref="CancelStartupRunsLocked"/>) before it swaps the layout, so while it is not cancelled the
    /// layout running is still that one, and an id still names the points it named.
    /// </summary>
    private sealed class StartupRun {
        /// <summary>Set by an edit: nothing more is sent. Under <see cref="_blockGate"/>.</summary>
        public bool Cancelled { get; set; }
    }

    /// <summary>Registers a startup set. Caller holds <see cref="_blockGate"/> and took the set's turnouts from <see cref="Current"/> under it.</summary>
    private StartupRun NewStartupRunLocked() {
        var run = new StartupRun();
        _startupRuns.Add(run);
        return run;
    }

    /// <summary>
    /// An edit cancels every startup set in progress, between sends: a send in flight goes on (it was resolved on the layout it
    /// was meant for), nothing is sent after it, and the turnouts not yet set keep what they had (unknown, the most
    /// restrictive, if never known). Nothing is sent again after the edit. Caller holds <see cref="_blockGate"/>.
    /// </summary>
    private void CancelStartupRunsLocked() {
        foreach (var run in _startupRuns) run.Cancelled = true;
        _startupRuns.Clear();
    }

    /// <summary>
    /// Commands each of <paramref name="turnouts"/> (one connection's) one after another. Runs off the event threads and
    /// outside every lock. A failure is published as <see cref="CommandFailed"/> and the rest carry on. Ends early when
    /// <paramref name="ct"/> is cancelled (a stop) or an edit cancels <paramref name="run"/>; each turnout's id, the layout and
    /// the connections are read together under <see cref="_blockGate"/> with that check, so no send follows an edit's swap.
    /// </summary>
    private async Task SetStartupPositionsAsync(string connection, IReadOnlyList<TurnoutConfig> turnouts, StartupRun run, CancellationToken ct,
                                                EventCause? cause) {
        try {
            foreach (var turnout in turnouts) {
                if (ct.IsCancellationRequested) return;
                Layout layout;
                IReadOnlyDictionary<string, IConnection> connections;
                lock (_blockGate) {
                    if (run.Cancelled) return;
                    (layout, connections) = (Current, Connections);
                }
                try {
                    var (conn, address) = layout.Resolver.Turnout(turnout.Id);
                    _causes.Expect(CauseBook.Turnout(conn, address), cause, CauseBook.StateOf(turnout.StartupState()!.Value));
                    await SendTurnoutAsync(Connection(conn, connections, layout), turnout.Id, address, turnout.StartupState()!.Value, ct).ConfigureAwait(false);
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                    return;
                } catch (Exception ex) {
                    Failed(connection, $"turnout {turnout.Id} startup", ex);
                }
            }
        } finally {
            lock (_blockGate) _startupRuns.Remove(run);
        }
    }

    /// <summary>
    /// Sets every configured turnout whose <c>Startup</c> is normal or thrown to that position, as on a connection's first
    /// Connected: all of them, or those on <paramref name="connection"/> (any case). Each connection's turnouts are set one
    /// after another, connections concurrently; a failure is published as <see cref="CommandFailed"/> and the rest carry on.
    /// Completes when every command has been sent or has failed. An edit meanwhile ends it between sends, as it does a
    /// startup set on a first Connected (see <see cref="CancelStartupRunsLocked"/>).
    /// </summary>
    /// <exception cref="UnknownEntityException">not a configured connection.</exception>
    /// <exception cref="InvalidOperationException">the service has been stopped.</exception>
    /// <param name="cause">What the turnouts' events say caused them (null: not known).</param>
    public async Task ResetTurnoutsAsync(string? connection, CancellationToken ct, EventCause? cause = null) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Volatile.Read(ref _stopped) != 0) throw new InvalidOperationException("the service is stopped");
        List<(string Id, List<TurnoutConfig> Turnouts, StartupRun Run)> sets;
        lock (_blockGate) { // the turnouts and their runs from one layout: an edit after this cancels them
            var layout = Current;
            var ids = connection is null
                ? layout.Config.Connections.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : [layout.Resolver.Canonical(connection) ?? throw new UnknownEntityException($"no connection called '{connection}'")];
            sets = ids.Select(id => (Id: id, Turnouts: StartupTurnouts(layout, id)))
                .Where(c => c.Turnouts.Count > 0)
                .Select(c => (c.Id, c.Turnouts, NewStartupRunLocked()))
                .ToList();
        }
        await Task.WhenAll(sets.Select(c => Task.Run(() => SetStartupPositionsAsync(c.Id, c.Turnouts, c.Run, ct, cause), CancellationToken.None)))
            .ConfigureAwait(false);
    }

    private async Task ConnectOneAsync(string id, IConnection conn, CancellationToken ct) {
        try {
            await conn.ConnectAsync(ct).ConfigureAwait(false);
            // Queued by the Connected event (raised inside ConnectAsync); wait so sensors are known and the startup set
            // has been sent when StartAsync returns.
            if (_sensorReads.TryGetValue(id, out var read)) await read.WaitAsync(ct).ConfigureAwait(false);
            if (_startupSets.TryGetValue(id, out var startup)) await startup.WaitAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // reported by the caller
        } catch (Exception ex) {
            _logger.Error(ex, "Connection {Connection}: connect failed: {Reason}", id, ex.Message);
            Publish(this, new ConnectionStateChanged(id, ConnectionState.Faulted, ex.Message));
        }
    }

    /// <summary>
    /// Stops every route being set (<see cref="SetRouteAsync"/>) and waits for it (for a turnout send in flight at most
    /// <see cref="TurnoutSendTimeout"/>: then that turnout is unknown and a warning logged), then the signal rules (signals are no
    /// longer driven or held), then signal drivers (ends flashing), then disconnects every connection concurrently; a failure in one is logged and does not stop the others. Waits for an
    /// <see cref="ApplyConfigAsync"/> in progress.
    /// </summary>
    public async Task StopAsync(CancellationToken ct = default) {
        await SettleMotionAsync().ConfigureAwait(false); // while the connections still take commands (review I2)
        Volatile.Write(ref _stopped, 1);
        await _stopping.CancelAsync().ConfigureAwait(false); // ends a startup set between sends
        await _apply.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try {
            await StopRoutesAsync().ConfigureAwait(false);
            if (Current.Engine is { } engine) await engine.DisposeAsync().ConfigureAwait(false);
            await _signals.StopAsync().ConfigureAwait(false);
            await Task.WhenAll(Connections.Select(c => Task.Run(async () => {
                try {
                    await c.Value.DisconnectAsync(ct).ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger.Warning(ex, "Connection {Connection}: disconnect failed: {Reason}", c.Key, ex.Message);
                }
            }, CancellationToken.None))).ConfigureAwait(false);
        } finally {
            _apply.Release();
        }
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await SettleMotionAsync().ConfigureAwait(false);
        _motion.Dispose();
        await _lifetime.CancelAsync().ConfigureAwait(false); // ends a startup set still running, and an apply's waits
        try {
            await StopAsync().ConfigureAwait(false); // the engine before the masts it drives
            await _signals.DisposeAsync().ConfigureAwait(false);
        } finally {
            foreach (var (id, c) in Connections) {
                try {
                    await c.DisposeAsync().ConfigureAwait(false);
                } catch (Exception ex) {
                    _logger.Warning(ex, "Connection {Connection}: dispose failed", id);
                }
                c.EventRaised -= OnConnectionEvent;
            }
            Current.Turnouts.Dispose();
            _hub.Complete();
        }
    }

    // ---- live config -------------------------------------------------------------------------

    /// <summary>
    /// Runs <paramref name="next"/> in place of the running config. The caller has checked it; <paramref name="renames"/>
    /// are the renames that made it (for <see cref="ConfigChanged"/>), and <paramref name="identity"/> says which of its
    /// items is which item running now: all state is carried by it, never by id text. Nothing on the layout is commanded:
    /// the only sends are mast aspects the rule engine must resend, and what closing a connection does
    /// (<see cref="ConnectionConfig.StopOnDisconnect"/>).
    /// <list type="number">
    /// <item>A startup set still running (a connection's first Connected, or <see cref="ResetTurnoutsAsync"/>) ends between
    /// sends; what it had not set is not sent, then or later.</item>
    /// <item>Connections: a removed one closes, and its entities go unknown through the usual loss path. One configured
    /// alike apart from a new id keeps running under it. Any other change closes it, then opens it again after the swap.</item>
    /// <item>The old rule engine finishes its work and stops; events from then on wait for the new one.</item>
    /// <item>Under the event lock: the state of turnouts and masts is carried over (<see cref="TurnoutTracker.Carry"/>,
    /// <see cref="SignalRuleEngine.Carry"/>; a turnout or mast on a reopened connection is treated as changed), the state store is
    /// rekeyed and cleared of removed and unknown entries, the routes are worked out again from it (<see cref="RouteTracker.Carry"/>),
    /// the new layout is swapped in, the routes whose state changed are published, and the blocks recompute. A route being set
    /// (<see cref="SetRouteAsync"/>) and renamed goes on under its new id; one removed is cancelled once the lock is released,
    /// and the apply waits for it to stop.</item>
    /// <item>The masts' drivers are reconfigured, the sensors the edit added or moved to another input are read, and the new
    /// engine starts: it evaluates every rule-driven mast and sends only those out of step. It starts even when a step
    /// before it throws.</item>
    /// <item>The new and changed connections open (no start-up set) while the signals run; their masts are sent as each
    /// reaches Connected.</item>
    /// <item><see cref="ConfigChanged"/> is published.</item>
    /// </list>
    /// Completes when every affected mast has been evaluated and its send has completed or failed. One apply runs at a time.
    /// <paramref name="ct"/> only cancels waiting for an apply already running: once this one has begun it runs to the
    /// end (only disposing the service cuts it short), so the running layout is never left half started.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="StartAsync"/> hasn't completed, or the rules of
    /// <paramref name="next"/> have errors (nothing is changed).</exception>
    /// <exception cref="ObjectDisposedException">the service has been stopped or disposed.</exception>
    public async Task ApplyConfigAsync(RailwayConfig next, IReadOnlyList<RenameRecord> renames, IdentityMap identity, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(renames);
        ArgumentNullException.ThrowIfNull(identity);
        await _apply.WaitAsync(ct).ConfigureAwait(false);
        var swapped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _stopped) != 0, this);
            if (Volatile.Read(ref _startDone) == 0) throw new InvalidOperationException("RailwayService is not started.");
            var old = Current;
            var prepared = Prepare(next); // may throw: nothing has changed yet
            foreach (var warning in prepared.Warnings) _logger.Warning("Signal rules: {Warning}", warning);
            var plan = PlanConnections(old.Config, next, identity);
            var reopened = plan.Added.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            lock (_blockGate) CancelStartupRunsLocked(); // no more startup sends from here (Swap cancels any begun since)

            await CloseConnectionsAsync(plan.Removed).ConfigureAwait(false);

            // Export the masts only once the old engine can no longer change them; events wait for the new engine.
            Layout layout;
            IReadOnlyList<SensorRead> reads;
            List<RouteRun> routesRemoved;
            Volatile.Write(ref _engineSwap, swapped.Task);
            lock (_engineGate) _engineBacklog = [];
            try {
                if (old.Engine != null) {
                    await old.Engine.WhenIdleAsync().ConfigureAwait(false);
                    await old.Engine.DisposeAsync().ConfigureAwait(false);
                }
                lock (_blockGate) {
                    layout = Swap(old, prepared, identity, plan.Renamed, reopened, out routesRemoved);
                    reads = AddedSensors(old, layout, plan.Renamed, reopened);
                }
            } finally {
                lock (_engineGate) _engineBacklog = null; // Swap has handed it to the new engine
            }
            // Outside every lock: a removed route sends nothing more.
            await StopRouteRunsAsync(routesRemoved).ConfigureAwait(false);

            // The new layout is running: finish it whatever the caller's token says, or its masts would never be driven
            // and holds would wait for an engine that never starts. Only disposing the service cuts it short.
            var lifetime = _lifetime.Token;
            try {
                List<(string Id, IConnection Connection)> created;
                try {
                    created = CreateConnections(plan.Added);
                    Reconfiguring?.Invoke();
                    await _signals.ReconfigureAsync(prepared.Systems, next.Signals, identity, reopened).ConfigureAwait(false);
                    foreach (var r in reads) ReadSensors(r.Id, r.Connection, r.Epoch, edit: true);
                } finally {
                    swapped.TrySetResult(); // holds may go to the new engine
                    // Before anything opens: an open may take a whole connect timeout, and the signals must not wait for it.
                    if (layout.Engine != null) await layout.Engine.StartAsync(lifetime).ConfigureAwait(false);
                }
                await ConnectAllAsync(created, lifetime).ConfigureAwait(false);
                lifetime.ThrowIfCancellationRequested();
                // Each Connected queued a resend of its masts.
                if (layout.Engine != null) await layout.Engine.WhenIdleAsync().WaitAsync(lifetime).ConfigureAwait(false);
            } finally {
                Publish(this, new ConfigChanged(ChangedKinds(old.Config, next), renames));
            }
        } finally {
            swapped.TrySetResult(); // whatever failed, nothing waits for ever
            _apply.Release();
        }
    }

    /// <summary>A connection whose sensors are to be read, and its loss epoch when that was decided.</summary>
    private sealed record SensorRead(string Id, IConnection Connection, long Epoch);

    /// <summary>
    /// The connections that keep running, are Connected now and have a sensor number the old layout didn't have on them.
    /// (A new or reopened connection, or one down now, reads all its sensors when it reaches Connected.) Caller holds
    /// <see cref="_blockGate"/>; no call into a connection.
    /// </summary>
    private List<SensorRead> AddedSensors(Layout old, Layout layout, IReadOnlyDictionary<string, string> renamed, IReadOnlySet<string> reopened) {
        var before = renamed.ToDictionary(r => r.Value, r => r.Key, StringComparer.OrdinalIgnoreCase); // new id → old id
        var reads = new List<SensorRead>();
        foreach (var (id, conn) in _connections) {
            if (reopened.Contains(id) || State.Connection(id) != ConnectionState.Connected) continue;
            var had = old.Resolver.SensorNumbers(before.GetValueOrDefault(id, id));
            if (layout.Resolver.SensorNumbers(id).Except(had).Any())
                reads.Add(new SensorRead(id, conn, _lossEpochs.GetValueOrDefault(id.ToLowerInvariant())));
        }
        return reads;
    }

    /// <summary>Which connections close, open, or keep running under a new id (see <see cref="ConnectionPlan"/>).</summary>
    private static ConnectionPlan PlanConnections(RailwayConfig old, RailwayConfig next, IdentityMap identity) {
        var nextById = new Dictionary<string, ConnectionConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in next.Connections) nextById.TryAdd(c.Id, c);
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var removed = new List<string>();
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in old.Connections.DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase)) {
            if (identity.NewId(ConfigKind.Connections, c.Id) is { } id && nextById.TryGetValue(id, out var now) && ConfigCompare.SameConnection(c, now)) {
                kept.Add(now.Id);
                if (!string.Equals(c.Id, now.Id, StringComparison.Ordinal)) renamed[c.Id] = now.Id;
            } else {
                removed.Add(c.Id);
            }
        }
        return new ConnectionPlan(renamed, removed, nextById.Values.Where(c => !kept.Contains(c.Id)).ToList());
    }

    /// <summary>
    /// Closes each connection (its <c>StopOnDisconnect</c> applies) while the old layout is still in place, so its
    /// Disconnected event takes the usual loss path; then drops it. Outside every lock.
    /// </summary>
    private async Task CloseConnectionsAsync(IReadOnlyList<string> ids) {
        lock (_blockGate) _closing.UnionWith(ids);
        var closing = ids.Select(id => (Id: id, Connection: _connections.GetValueOrDefault(id))).ToList();
        await Task.WhenAll(closing.Where(c => c.Connection != null).Select(c => Task.Run(async () => {
            try {
                await c.Connection!.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger.Warning(ex, "Connection {Connection}: disconnect failed: {Reason}", c.Id, ex.Message);
            }
            c.Connection!.EventRaised -= OnConnectionEvent;
            try {
                await c.Connection.DisposeAsync().ConfigureAwait(false);
            } catch (Exception ex) {
                _logger.Warning(ex, "Connection {Connection}: dispose failed", c.Id);
            }
        }, CancellationToken.None))).ConfigureAwait(false);

        foreach (var (id, conn) in closing) {
            _connections.Remove(id);
            _createErrors.TryRemove(id, out _);
            _sensorReads.TryRemove(id, out _);
            _startupSets.TryRemove(id, out _);
            if (conn != null) lock (_blockGate) _connectionIds.Remove(conn);
        }
        lock (_blockGate) _closing.ExceptWith(ids);
        PublishConnections();
    }

    /// <summary>
    /// Builds the next layout from <paramref name="old"/>'s carried state and swaps it in. Caller holds
    /// <see cref="_blockGate"/> (so no sensor or turnout event is between trackers) and the old engine is disposed.
    /// No await, no call into a connection.
    /// </summary>
    /// <param name="routesRemoved">The running route sequences whose route the edit removed: the caller cancels them.</param>
    private Layout Swap(Layout old, Prepared prepared, IdentityMap identity, IReadOnlyDictionary<string, string> renamedConnections,
                        IReadOnlySet<string> reopened, out List<RouteRun> routesRemoved) {
        var next = prepared.Config;

        // A startup set begun since the apply started (a late first Connected) was taken from the old layout: it ends here.
        CancelStartupRunsLocked();
        old.Turnouts.Dispose(); // from here on the old tracker can't change
        // On a reopened connection a turnout is unknown, and a mast has a new driver (sent again), as if changed.
        var turnoutsOnReopened = next.Turnouts.Where(t => reopened.Contains(t.Connection)).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var turnouts = TurnoutTracker.Carry(old.Turnouts.Export(), old.Config.Turnouts, old.Resolver.SensorLocation,
                next.Turnouts, prepared.Resolver.SensorLocation, identity)
            .ToDictionary(t => t.Key, t => turnoutsOnReopened.Contains(t.Key) ? DCCTurnoutState.Unknown : t.Value, StringComparer.Ordinal);
        var mastsOnReopened = next.Signals.Where(m => m.Heads.Any(h => reopened.Contains(h.Connection))).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var masts = SignalRuleEngine.Carry(old.Engine?.ExportMasts() ?? HeldWithoutRules(old.Config), old.Config.Signals, old.Systems,
                next.Signals, prepared.Systems, identity)
            .ToDictionary(m => m.Key, m => mastsOnReopened.Contains(m.Key) ? new CarriedMast(m.Value.Held ? m.Value.Wanted : null, m.Value.Held, null) : m.Value,
                StringComparer.Ordinal);

        // The store under the new ids (removed items' state dropped) before the routes are worked out from its turnout positions.
        State.Rekey(identity);
        // A turnout that doesn't keep its position must not keep it in the store either.
        foreach (var (id, position) in turnouts)
            if (position == DCCTurnoutState.Unknown) State.Forget(ConfigKind.Turnouts, id);

        RouteTracker routes;
        IReadOnlyList<RouteStateChanged> routesChanged;
        lock (_routeGate) routes = RouteTracker.Carry(old.Routes, next.Routes, identity, State.TurnoutPosition, out routesChanged);
        routesRemoved = RekeyRouteRuns(identity);
        var layout = Build(prepared, turnouts, masts, routes, identity, reopened);

        RenameConnections(renamedConnections);
        foreach (var id in reopened) _connectedOnce.Add(id); // opened by an edit: no start-up set
        Volatile.Write(ref _layout, layout);
        // A bridge move published to the old tracker since the build (under its old id, if renamed): published again as it is now.
        foreach (var t in layout.Turntables.CatchUp()) Publish(this, t);
        foreach (var r in routesChanged) Publish(this, r); // the new layout is live

        // What the sensors last said still holds: the new trackers start from it.
        foreach (var b in layout.Blocks.Prime(State)) Publish(this, b);
        // The new tracker starts from what the old one knew of the inputs; one this edit reopens counts as forgotten.
        layout.Turnouts.Prime(State.Sensor, old.Turnouts.Pending().Select(p => p.Renamed(identity, reopened)).OfType<UnconfirmedTurnout>().ToList(),
            reopened.Contains, old.Turnouts.Memory().Renamed(identity, reopened));

        lock (_engineGate) {
            if (layout.Engine != null)
                foreach (var e in _engineBacklog ?? []) layout.Engine.Notify(e);
            _engineBacklog = null;
        }
        return layout;
    }

    /// <summary>Without rules there is no engine to export from: a mast set by hand is held at what reached it.</summary>
    private Dictionary<string, CarriedMast> HeldWithoutRules(RailwayConfig config) {
        var masts = new Dictionary<string, CarriedMast>(StringComparer.Ordinal);
        foreach (var m in config.Signals)
            if (State.Mast(m.Id) is { } aspect) masts.TryAdd(m.Id, new CarriedMast(aspect, true, (aspect, true)));
        return masts;
    }

    /// <summary>
    /// Moves a connection that keeps running under a new id: its instance (which keeps its old <c>Name</c>; its events are
    /// re-labelled), and everything kept by its id. All are taken out before any is put back, so ids can swap. Caller
    /// holds <see cref="_blockGate"/>.
    /// </summary>
    private void RenameConnections(IReadOnlyDictionary<string, string> renamed) {
        if (renamed.Count == 0) return;
        foreach (var (conn, id) in _connectionIds.ToList())
            if (renamed.TryGetValue(id, out var to)) _connectionIds[conn] = to;
        Move(_connections, renamed);
        Move(_createErrors, renamed);
        Move(_sensorReads, renamed);
        Move(_startupSets, renamed);
        var lower = renamed.ToDictionary(r => r.Key.ToLowerInvariant(), r => r.Value.ToLowerInvariant());
        foreach (var key in _sensorVersions.Keys.Where(k => lower.ContainsKey(k.Connection)).ToList()) {
            _sensorVersions.Remove(key, out var version);
            _sensorVersions[(lower[key.Connection], key.Number)] = version;
        }
        Move(_lossEpochs, lower);
        var once = _connectedOnce.Where(renamed.ContainsKey).ToList();
        foreach (var id in once) _connectedOnce.Remove(id);
        foreach (var id in once) _connectedOnce.Add(renamed[id]);
        State.RenameConnections(renamed);
        PublishConnections();
    }

    private static void Move<T>(IDictionary<string, T> map, IReadOnlyDictionary<string, string> renamed) {
        var moving = new List<(string, T)>();
        foreach (var (from, to) in renamed)
            if (map.Remove(from, out var value)) moving.Add((to, value));
        foreach (var (to, value) in moving) map[to] = value;
    }

    /// <summary>The kind a file of the folder holds: <c>panels</c> for a panel's file, else the file name without <c>.json</c>.</summary>
    private static string KindOf(string file) =>
        file.StartsWith(ConfigKinds.PanelsFolder + "/", StringComparison.Ordinal) ? ConfigKinds.PanelsFolder : Path.GetFileNameWithoutExtension(file);

    /// <summary>The kinds (file names without <c>.json</c>) that differ, plus <c>rules</c> when a rule book did.</summary>
    private static IReadOnlySet<string> ChangedKinds(RailwayConfig old, RailwayConfig next) {
        var before = ConfigFolder.Serialise(old);
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (file, text) in ConfigFolder.Serialise(next)) {
            if (before.GetValueOrDefault(file) != text) kinds.Add(KindOf(file));
        }
        if (before.Keys.Any(f => KindOf(f) == ConfigKinds.PanelsFolder && !next.Panels.Any(p => ConfigKinds.PanelFile(p.Id) == f)))
            kinds.Add(ConfigKinds.PanelsFolder);
        if (!old.RuleBooks.SequenceEqual(next.RuleBooks)
            || old.RuleBookTexts.Count != next.RuleBookTexts.Count
            || old.RuleBookTexts.Any(t => next.RuleBookTexts.GetValueOrDefault(t.Key) != t.Value))
            kinds.Add(ConfigKinds.RulesFolder);
        return kinds;
    }

    // ---- events ------------------------------------------------------------------------------

    // May run inside a connection's internal lock: non-blocking work only. One short lock, never held across a call
    // into a connection: keeps block events in sensor order, and no event falls between two layouts.
    private void OnConnectionEvent(object? sender, RailwayEvent e) {
        try {
            lock (_blockGate) {
                // A connection renamed while running keeps its old Name: its events carry its id now.
                if (sender is IConnection conn && _connectionIds.TryGetValue(conn, out var connectionId)
                    && !string.Equals(e.Connection, connectionId, StringComparison.Ordinal)) e = e with { Connection = connectionId };
                var layout = Current;
                if (e is LocoHeard or AccessoryHeard) {
                    // Heard on the rails by a listen-only connection: the state of the connection it hears, or nothing.
                    if (!layout.Hears.TryGetValue(e.Connection, out var heard) || FromHeard(layout, heard, e) is not { } made) return;
                    e = made;
                }
                // Inverted lights: publish and store the logical state the user commands, not the physical output.
                if (e is LightChanged light && layout.Resolver.IsInvertedLight(light.Connection, light.Address)) e = light with { On = !light.On };
                if (e.Heard && (AlreadyKnown(e) || SentLately(e))) return; // what the server sent, heard back; or the rails' endless repeats
                if (!e.Heard) RememberSent(e);
                if (e.EntityId is null && layout.Resolver.EntityIdFor(e) is { } id) e = e with { EntityId = id };
                if (e is SensorChanged sensor) {
                    var key = SensorKey(sensor.Connection, sensor.Number);
                    _sensorVersions[key] = _sensorVersions.GetValueOrDefault(key) + 1;
                    PublishSensorLocked(layout, sender ?? this, sensor);
                } else {
                    Publish(sender ?? this, e);
                    if (e is TurnoutChanged turnout) layout.Turnouts.OnTurnoutChanged(turnout);
                }
                if (e is ConnectionStateChanged { State: ConnectionState.Faulted or ConnectionState.Disconnected } lost) OnConnectionLost(layout, lost.Connection);
                if (e is ConnectionStateChanged { State: ConnectionState.Connected } connected) {
                    ReadVersionAfterConnected(layout, connected.Connection);
                    QueueAfterConnected(layout, connected.Connection);
                }
            }
        } catch (Exception ex) {
            _logger.Error(ex, "Handling {Event} from {Connection} failed", e.GetType().Name, e.Connection);
        }
    }

    /// <summary>
    /// What a listen-only connection heard, as the state of <paramref name="target"/>: an accessory at one of its lights is the
    /// light (thrown is on; the inverted-light step follows), any other accessory is a turnout, and a loco keeps what is known of
    /// it where the packet did not say (a function packet has no speed; one group of functions leaves the others).
    /// </summary>
    private RailwayEvent? FromHeard(Layout layout, string target, RailwayEvent e) {
        RailwayEvent? made = e switch {
            AccessoryHeard a when layout.Resolver.IsLight(target, a.Address) => new LightChanged(target, a.Address, a.State == DCCTurnoutState.Thrown),
            AccessoryHeard a => new TurnoutChanged(target, a.Address, a.State),
            LocoHeard l => FromHeardLoco(target, l),
            _ => null
        };
        return made is null ? null : made with { At = e.At, Heard = true };
    }

    private LocoStateChanged FromHeardLoco(string target, LocoHeard l) {
        var known = State.Loco(target, l.Address);
        var functions = new Dictionary<int, bool>(known?.Functions ?? new Dictionary<int, bool>());
        foreach (var (f, on) in l.Functions) functions[f] = on;
        return new LocoStateChanged(target, l.Address, l.Speed ?? known?.Speed ?? 0, l.Direction ?? known?.Direction ?? DCCDirection.Forward,
            functions, LocoStateSource.Reported);
    }

    /// <summary>How long a state the server's connection reported is remembered, to know it again when heard on the rails late.</summary>
    private static readonly TimeSpan HeardLateWithin = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, List<(string State, DateTimeOffset At)>> _sentLately = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Remembers a state the connection itself reported (what the server sent): a quick second command can be stored before the
    /// first is heard on the rails, and that first one must not come back as news. Caller holds <see cref="_blockGate"/>.
    /// </summary>
    private void RememberSent(RailwayEvent e) {
        if (HeardKey(e) is not { } key) return;
        var now = Time.GetUtcNow();
        if (!_sentLately.TryGetValue(key.Target, out var list)) _sentLately[key.Target] = list = [];
        list.RemoveAll(x => now - x.At > HeardLateWithin);
        list.Add((key.State, now));
    }

    /// <summary>True when a heard event says a state the connection reported within <see cref="HeardLateWithin"/>.</summary>
    private bool SentLately(RailwayEvent e) {
        if (HeardKey(e) is not { } key || !_sentLately.TryGetValue(key.Target, out var list)) return false;
        var now = Time.GetUtcNow();
        return list.Any(x => now - x.At <= HeardLateWithin && x.State == key.State);
    }

    private static (string Target, string State)? HeardKey(RailwayEvent e) => e switch {
        TurnoutChanged t => ($"t|{t.Connection}|{t.Address}", t.State.ToString()),
        LightChanged l => ($"l|{l.Connection}|{l.Address}", l.On.ToString()),
        LocoStateChanged l => ($"d|{l.Connection}|{l.Address}",
            $"{l.Speed}|{l.Direction}|{string.Join(',', l.Functions.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))}"),
        _ => null
    };

    /// <summary>True when the store already holds what a heard event says.</summary>
    private bool AlreadyKnown(RailwayEvent e) => e switch {
        TurnoutChanged t => State.Turnout(t.Connection, t.Address) == t.State,
        LightChanged l => State.Light(l.Connection, l.Address) == l.On,
        LocoStateChanged l => State.Loco(l.Connection, l.Address) is { } known && known.Speed == l.Speed && known.Direction == l.Direction
                              && known.Functions.Count == l.Functions.Count && known.Functions.All(kv => l.Functions.TryGetValue(kv.Key, out var on) && on == kv.Value),
        _ => false
    };

    /// <summary>
    /// A faulted or disconnected connection's sensor values are stale: forget them so its blocks become unknown
    /// (a later Connected re-reads the sensors). The one place connection loss invalidates derived state.
    /// Caller holds <see cref="_blockGate"/>.
    /// </summary>
    private void OnConnectionLost(Layout layout, string connection) {
        State.ForgetSensors(connection);
        // Invalidate any sensor read already in flight so it cannot re-feed a value from before the loss.
        var name = connection.ToLowerInvariant();
        _lossEpochs[name] = _lossEpochs.GetValueOrDefault(name) + 1;
        foreach (var b in layout.Blocks.ForgetConnection(connection)) Publish(this, b);
        layout.Turnouts.ForgetConnection(connection, _closing.Contains(connection));
    }

    private static (string, int) SensorKey(string connection, int number) => (connection.ToLowerInvariant(), number);

    // Caller holds _blockGate. read: the service read the value (ReadSensors); it isn't an event from the connection.
    // edit: an edit read it.
    private void PublishSensorLocked(Layout layout, object sender, SensorChanged sensor, bool read = false, bool edit = false) {
        Publish(sender, sensor);
        foreach (var b in layout.Blocks.Apply(sensor)) Publish(this, b);
        layout.Turnouts.OnSensorChanged(sensor, read, edit);
    }

    /// <summary>
    /// Asks a connection that has come up for its command station's version (<see cref="IConnectionCheck.VersionAsync"/>), off the
    /// event's thread, and publishes it (<see cref="ConnectionVersionRead"/>) unless the connection was lost or closed meanwhile;
    /// one renamed meanwhile has it published under its name now (its loss epoch moves with it).
    /// A station that does not answer shows no version; the connection is not faulted for it. Caller holds <see cref="_blockGate"/>.
    /// </summary>
    private void ReadVersionAfterConnected(Layout layout, string connection) {
        if (!Connections.TryGetValue(connection, out var conn) || conn is not IConnectionCheck check) return;
        var id = layout.Resolver.Canonical(connection) ?? connection;
        var epoch = _lossEpochs.GetValueOrDefault(id.ToLowerInvariant());
        var ct = _stopping.Token;
        _ = Task.Run(async () => {
            string version;
            try {
                version = await check.VersionAsync(ct).ConfigureAwait(false);
            } catch (Exception ex) {
                if (!ct.IsCancellationRequested) _logger.Information("Connection {Connection}: its version was not read: {Reason}", id, ex.Message);
                return;
            }
            lock (_blockGate) {
                if (!_connectionIds.TryGetValue(conn, out var now)) return;
                if (_lossEpochs.GetValueOrDefault(now.ToLowerInvariant()) != epoch || State.Connection(now) != ConnectionState.Connected) return;
                Publish(this, new ConnectionVersionRead(now, version));
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Runs on the connection's event thread, maybe inside its lock, under <see cref="_blockGate"/>: only queues the
    /// work. Captures the loss epoch now, at the Connected event, so a loss between here and the read starting is not
    /// missed. On the connection's first Connected the startup set follows the sensor read.
    /// </summary>
    private void QueueAfterConnected(Layout layout, string connection) {
        if (!Connections.TryGetValue(connection, out var conn)) return;
        var id = layout.Resolver.Canonical(connection) ?? connection;
        var epoch = _lossEpochs.GetValueOrDefault(id.ToLowerInvariant());
        var first = _connectedOnce.Add(id);
        var read = layout.Resolver.SensorNumbers(id).Count > 0;
        var startup = first ? StartupTurnouts(layout, id) : [];
        if (!read && startup.Count == 0) return;
        var ct = _stopping.Token;
        var run = startup.Count > 0 ? NewStartupRunLocked() : null; // under _blockGate, with the layout the turnouts came from
        var work = Task.Run(async () => {
            if (read) ReadSensors(id, conn, epoch);
            if (run != null) await SetStartupPositionsAsync(id, startup, run, ct, new EventCause(EventCause.Startup)).ConfigureAwait(false);
        }, CancellationToken.None);
        _sensorReads[id] = work;
        if (startup.Count > 0) _startupSets[id] = work;
    }

    /// <summary>
    /// Feeds each configured sensor's current value through the live sensor path (marked as read) when it is known
    /// (non-null) and differs from the store. A live event for the sensor that arrives between the read and the feed wins; nothing is
    /// fed once the connection has been lost since <paramref name="epoch"/> (captured at its Connected event, or by the apply), or has
    /// been renamed since. <paramref name="edit"/>: an edit asked for the read, so it is no evidence for a turnout command.
    /// </summary>
    private void ReadSensors(string id, IConnection conn, long epoch, bool edit = false) {
        try {
            if (!conn.TryGetService<ISensorService>(out var service)) return;
            foreach (var number in Current.Resolver.SensorNumbers(id)) {
                var key = SensorKey(id, number);
                long version;
                lock (_blockGate) version = _sensorVersions.GetValueOrDefault(key);
                if (service.GetSensor(number) is not { } active) continue; // not known yet (e.g. NCE before its first poll)
                lock (_blockGate) {
                    // The connection was lost (or renamed) since this read began: a Connected re-reads.
                    if (!_connectionIds.TryGetValue(conn, out var now) || !string.Equals(now, id, StringComparison.OrdinalIgnoreCase)) return;
                    if (_lossEpochs.GetValueOrDefault(id.ToLowerInvariant()) != epoch) return;
                    if (_sensorVersions.GetValueOrDefault(key) != version) continue; // a newer live event got there first
                    if (State.Sensor(id, number) == active) continue;
                    _sensorVersions[key] = version + 1;
                    var layout = Current;
                    SensorChanged sensor = new(id, number, active);
                    if (layout.Resolver.EntityIdFor(sensor) is { } entity) sensor = sensor with { EntityId = entity };
                    PublishSensorLocked(layout, conn, sensor, read: true, edit);
                }
            }
        } catch (Exception ex) {
            _logger.Warning(ex, "Connection {Connection}: reading initial sensor states failed: {Reason}", id, ex.Message);
        }
    }

    /// <summary>Stores, tells the rule engine (it only queues: this may run inside a connection's lock), then publishes.
    /// The engine hears an event before subscribers do, so a subscriber that sees it can wait for the signals to settle.
    /// A turnout's position change is then fed to the routes, and each route that changes is published the same way.</summary>
    private void Publish(object sender, RailwayEvent e) {
        e = _causes.Stamp(e, TargetsOf);
        State.Apply(e);
        lock (_engineGate) {
            if (_engineBacklog != null) _engineBacklog.Add(e); // an apply is replacing the engine: the new one hears it
            else Current.Engine?.Notify(e);
        }
        _hub.Publish(sender, e);
        if (e is TurnoutChanged or RouteStateChanged or ConnectionStateChanged) {
            foreach (var moved in Current.Turntables.Saw(e)) Publish(this, moved);
        }
        if (e is TurnoutPositionChanged turnout) {
            IReadOnlyList<RouteStateChanged> routes;
            lock (_routeGate) routes = Current.Routes.TurnoutMoved(turnout.TurnoutId);
            // A route moved by a turnout has the turnout's cause (a route being set gives its turnouts its own); the route's
            // own expectation is for the setting it publishes itself.
            foreach (var r in routes) Publish(this, turnout.Cause is { } moved ? r with { Cause = moved } : r);
        }
    }

    // ---- commands ----------------------------------------------------------------------------

    /// <summary>Power on/off for one connection, or every connection that supports power when <paramref name="connection"/> is null.</summary>
    public async Task SetPowerAsync(bool on, string? connection = null, CancellationToken ct = default, EventCause? cause = null) {
        if (connection is not null) {
            _causes.Expect(CauseBook.Connection(connection), cause);
            await Connection(connection).GetService<IPowerService>().SetPowerAsync(on, ct).ConfigureAwait(false);
            return;
        }

        var targets = Connections.Where(c => c.Value.Services.Contains(typeof(IPowerService))).ToArray();
        foreach (var (id, _) in targets) _causes.Expect(CauseBook.Connection(id), cause);
        var errors = await RunEachAsync(targets, c => c.GetService<IPowerService>().SetPowerAsync(on, ct)).ConfigureAwait(false);
        if (errors.Count == 0) return;
        var detail = string.Join("; ", errors.Select(x => $"{x.Connection}: {x.Error.Message}"));
        throw new PowerFailedException($"power {(on ? "on" : "off")} failed on {detail}", errors);
    }

    // ---- momentum and the brake (R7a): the server eases a loco toward a cab's notch; any other speed, stop or e-stop ends it

    private readonly LocoMotion _motion;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Connection, DCCAddress Address)> _eased = new(StringComparer.Ordinal);

    private static string MotionKey(string connection, DCCAddress address) => $"{connection}\u001f{address.Address}\u001f{address.AddressType}";

    /// <summary>
    /// Eases the loco toward <paramref name="target"/> at <paramref name="momentum"/> (0 to 10) with the brake at
    /// <paramref name="brake"/> (see <see cref="LocoMotion"/>); <paramref name="dir"/>, when given, is sent with the first step.
    /// </summary>
    public async Task DriveLocoAsync(string locoIdOrAddress, int target, DCCDirection? dir, int momentum, BrakePosition brake,
                                     CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        if (target > 0 && brake != BrakePosition.Emergency && Programming.TrackInUse(conn)) {
            throw new ProgrammingRefusedException($"the programming track on '{conn}' is in use: start trains when it finishes");
        }
        _causes.Expect(CauseBook.Loco(conn, address), cause);
        var key = MotionKey(conn, address);
        _eased[key] = (conn, address);
        if (dir is { } d && d != DCCDirection.Stop && State.Loco(conn, address)?.Direction != d) {
            await SendSpeedAsync(conn, address, State.Loco(conn, address)?.Speed ?? 0, d, ct).ConfigureAwait(false);
        }
        // The direction rides with every step (review I1): a step queued before the reverse lands must not set it back.
        var direction = dir is { } given && given != DCCDirection.Stop ? given : (DCCDirection?)null;
        await _motion.DriveAsync(key, target, momentum, brake, direction ?? (_motion.State(key) is null ? LastDirection(conn, address) : null)).ConfigureAwait(false);
    }

    /// <summary>What the server is easing for the loco: null when nothing.</summary>
    public MotionState? Motion(string locoIdOrAddress) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        return _motion.State(MotionKey(conn, address)) is { } m ? m with { Loco = locoIdOrAddress } : null;
    }

    /// <summary>
    /// Review I2: the service is going (a restart, a layout switch, shutdown), so no ease will finish: a braked loco is
    /// stopped and one slowing is set to its notch, before the connections close. Best effort, a few seconds at most.
    /// </summary>
    private async Task SettleMotionAsync() {
        foreach (var s in _motion.Settle()) {
            if (!_eased.TryGetValue(s.Loco, out var l)) continue;
            try {
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await SendSpeedAsync(l.Connection, l.Address, s.Speed, s.Direction, wait.Token).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger.Warning(ex, "Loco {Address} on {Connection}: settling its speed as the service stopped failed", l.Address, l.Connection);
            }
        }
    }

    private void EndMotion(string conn, DCCAddress address) => _motion.End(MotionKey(conn, address));

    private Task SendSpeedAsync(string conn, DCCAddress address, int speed, DCCDirection? dir, CancellationToken ct) =>
        Connection(conn).GetService<IThrottleService>().SetSpeedAsync(address, speed, dir ?? LastDirection(conn, address), ct);

    /// <param name="dir">Null keeps the loco's last known direction (forward if unknown).</param>
    public Task SetLocoSpeedAsync(string locoIdOrAddress, int speed, DCCDirection? dir, CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        EndMotion(conn, address);
        // The programming track can be the main with its power cut (a PowerCab): a train told to run now would run off when the
        // session ends. Stopping is always allowed.
        if (speed > 0 && Programming.TrackInUse(conn)) {
            throw new ProgrammingRefusedException($"the programming track on '{conn}' is in use: start trains when it finishes");
        }
        _causes.Expect(CauseBook.Loco(conn, address), cause);
        return Connection(conn).GetService<IThrottleService>().SetSpeedAsync(address, speed, dir ?? LastDirection(conn, address), ct);
    }

    /// <summary>The highest decoder function number.</summary>
    private const int MaxFunction = 28;

    public Task SetLocoFunctionAsync(string locoIdOrAddress, int function, bool on, CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        _causes.Expect(CauseBook.Loco(conn, address), cause);
        return Connection(conn).GetService<IThrottleService>().SetFunctionAsync(address, function, on, ct);
    }

    /// <summary>
    /// Sets a function by number, or by the label the loco's roster gives it. A label needs a configured loco that has it.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such function on that loco, or a label given for a raw address.</exception>
    /// <exception cref="ArgumentOutOfRangeException">a function number outside 0-28.</exception>
    public Task SetLocoFunctionAsync(string locoIdOrAddress, string functionNumberOrLabel, bool on, CancellationToken ct = default, EventCause? cause = null) {
        ArgumentNullException.ThrowIfNull(locoIdOrAddress);
        ArgumentNullException.ThrowIfNull(functionNumberOrLabel);
        var configured = Current.Resolver.Locos.FirstOrDefault(l => string.Equals(l.Id, locoIdOrAddress, StringComparison.Ordinal));
        var trimmed = functionNumberOrLabel.Trim();
        var isNumber = trimmed.Length > 0 && trimmed.All(char.IsAsciiDigit);
        var number = configured is not null
            ? configured.FunctionNumber(functionNumberOrLabel)
            : isNumber && int.TryParse(trimmed, out var n) ? n : null;
        // A number that is not a function (also one too big to parse) is out of range, not an unknown label.
        if (number is < 0 or > MaxFunction || (isNumber && number is null)) {
            throw new ArgumentOutOfRangeException(nameof(functionNumberOrLabel), functionNumberOrLabel, $"function must be 0 to {MaxFunction}");
        }
        return number is { } f
            ? SetLocoFunctionAsync(locoIdOrAddress, f, on, ct, cause)
            : throw new UnknownEntityException($"loco '{locoIdOrAddress}' has no function '{functionNumberOrLabel}'");
    }

    /// <summary>Speed 0, keeping the last known direction (forward if unknown).</summary>
    public Task StopLocoAsync(string locoIdOrAddress, CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        EndMotion(conn, address);
        _causes.Expect(CauseBook.Loco(conn, address), cause);
        return Connection(conn).GetService<IThrottleService>().SetSpeedAsync(address, 0, LastDirection(conn, address), ct);
    }

    /// <summary>Emergency-stops one loco through its connection's queue-jumping path (speed 0 at once, no momentum).</summary>
    public Task EmergencyStopLocoAsync(string locoIdOrAddress, CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address) = ResolveLoco(locoIdOrAddress);
        EndMotion(conn, address);
        _causes.Expect(CauseBook.Loco(conn, address), cause);
        return Connection(conn).GetService<IThrottleService>().EmergencyStopAsync(address, ct);
    }

    /// <summary>Publishes an event raised outside the service (a throttle session's change) as the service's own.</summary>
    internal void Announce(RailwayEvent e) => Publish(this, e);

    private DCCDirection LastDirection(string connection, DCCAddress address) =>
        State.Loco(connection, address)?.Direction is { } d and not DCCDirection.Stop ? d : DCCDirection.Forward;

    /// <summary>
    /// Emergency-stops every loco the service knows about (configured locos plus every address commanded this session,
    /// deduplicated by number and address type) on every connection that offers a throttle, via the queue-jumping path.
    /// Each connection runs independently: its e-stops, then (if <paramref name="cutPower"/>) its power-off, so a slow or
    /// faulted connection never holds up another. Power is cut on every connection that supports it, locos or not.
    /// Failures are published as <see cref="CommandFailed"/> and never abort the rest; this method does not throw for them.
    /// </summary>
    public async Task EmergencyStopAllAsync(bool cutPower, CancellationToken ct = default, EventCause? cause = null) {
        _motion.EndAll(); // before any e-stop is sent: no ramp step follows Stop all
        var locos = new Dictionary<(int, DCCAddressType), DCCAddress>();
        Layout layout;
        IReadOnlyDictionary<string, IConnection> connections;
        lock (_blockGate) (layout, connections) = (Current, Connections); // together: an apply may be renaming connections
        foreach (var loco in layout.Resolver.Locos) {
            if (loco.Address is < EntityResolver.MinLocoAddress or > EntityResolver.MaxLocoAddress) continue; // reported by config validation
            var address = loco.DccAddress();
            locos.TryAdd((address.Address, address.AddressType), address);
        }
        foreach (var ((_, number, type), address) in _commanded) locos.TryAdd((number, type), address);
        // A loco seen moving (driven from a handheld, heard on the rails) is stopped too: the app shows it, so Stop all must stop it.
        foreach (var address in State.MovingLocos()) locos.TryAdd((address.Address, address.AddressType), address);
        var addresses = locos.Values.ToArray();

        var tasks = new List<Task>();
        foreach (var cfg in layout.Config.Connections) {
            if (connections.TryGetValue(cfg.Name, out var conn)) {
                foreach (var address in addresses) _causes.Expect(CauseBook.Loco(cfg.Name, address), cause);
                if (cutPower) _causes.Expect(CauseBook.Connection(cfg.Name), cause);
                tasks.Add(Task.Run(() => EStopConnectionAsync(cfg.Name, conn, addresses, cutPower, ct), CancellationToken.None));
            } else if (_createErrors.TryGetValue(cfg.Name, out var reason)) {
                Failed(cfg.Name, "estop", new ConnectionUnavailableException(cfg.Name, ConnectionState.Faulted, reason));
            } else {
                // Not started, or an apply has closed it and not made it again yet.
                Failed(cfg.Name, "estop", new ConnectionUnavailableException(cfg.Name, State.Connection(cfg.Name), "e-stop not sent"));
            }
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task EStopConnectionAsync(string id, IConnection conn, IReadOnlyList<DCCAddress> locos, bool cutPower, CancellationToken ct) {
        if (locos.Count > 0 && conn.TryGetService<IThrottleService>(out var throttle)) {
            if (conn.State != ConnectionState.Connected) {
                // Known down: one failure for the connection rather than one per loco.
                Failed(id, "estop", new ConnectionUnavailableException(id, conn.State, "e-stop not sent"));
            } else {
                foreach (var address in locos) {
                    try {
                        await throttle.EmergencyStopAsync(address, ct).ConfigureAwait(false);
                    } catch (Exception ex) {
                        Failed(id, $"estop loco {address.Address}", ex);
                    }
                }
            }
        }

        if (cutPower && conn.TryGetService<IPowerService>(out var power)) {
            try {
                await power.SetPowerAsync(false, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                Failed(id, "power off", ex);
            }
        }
    }

    /// <summary>How long a turnout send is waited for (by the caller of <see cref="SetTurnoutAsync"/>, or by
    /// <see cref="StopAsync"/> or an edit cancelling a route) before giving up on it.</summary>
    internal static readonly TimeSpan TurnoutSendTimeout = Turnouts.TurnoutSendTimeoutException.SendTimeout;

    /// <summary>
    /// Commands a turnout, by id or <c>connection:address</c>. Waits for the send at most <see cref="TurnoutSendTimeout"/> (on
    /// <see cref="Time"/>), also when <paramref name="ct"/> is cancelled and the send ignores it; then the turnout is unknown.
    /// </summary>
    /// <exception cref="TurnoutSendTimeoutException">the send didn't complete in time.</exception>
    public Task SetTurnoutAsync(string idOrRaw, DCCTurnoutState state, CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address) = Current.Resolver.Turnout(idOrRaw);
        _causes.Expect(CauseBook.Turnout(conn, address), cause, CauseBook.StateOf(state));
        return Withdrawn(CauseBook.Turnout(conn, address), cause, () => SendTurnoutAsync(Connection(conn), idOrRaw, address, state, ct));
    }

    /// <summary>A send of <paramref name="turnout"/> to (<paramref name="connection"/>, <paramref name="address"/>) given up on.</summary>
    /// <param name="Send">The send itself, when known.</param>
    /// <param name="What">What was sent, when not a turnout's own command (a turntable's bay); <paramref name="Turnout"/> is then "".</param>
    private sealed record TurnoutSend(IConnection Connection, string Turnout, int Address, Task? Send = null, string? What = null);

    /// <summary>
    /// Sends a turnout command and waits for it at most <see cref="TurnoutSendTimeout"/>, whatever <paramref name="ct"/> says
    /// (the send gets it, and should stop at once); then <see cref="GiveUp"/>. A send that has completed already arms no wait.
    /// </summary>
    private async Task SendTurnoutAsync(IConnection conn, string turnout, int address, DCCTurnoutState state, CancellationToken ct, string? what = null) {
        var send = conn.GetService<ITurnoutService>().SetTurnoutAsync(address, state, ct);
        if (!await WithinSendBound(send).ConfigureAwait(false)) throw GiveUp(new TurnoutSend(conn, turnout, address, What: what));
        await send.ConfigureAwait(false);
    }

    /// <summary>
    /// The wait for a turnout send: <see cref="TurnoutSendTimeout"/> on <see cref="Time"/>. Its timer's state, so a test
    /// clock can tell these timers from the service's others (whether one is armed depends on how fast the send answers).
    /// </summary>
    internal sealed class SendBound : IDisposable {
        private readonly TaskCompletionSource _elapsed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ITimer _timer;

        public SendBound(TimeProvider time) =>
            _timer = time.CreateTimer(static state => ((SendBound)state!)._elapsed.TrySetResult(), this, TurnoutSendTimeout, Timeout.InfiniteTimeSpan);

        /// <summary>Completes when the bound has passed.</summary>
        public Task Elapsed => _elapsed.Task;

        public void Dispose() => _timer.Dispose();
    }

    /// <summary>
    /// Waits for <paramref name="task"/> at most <see cref="TurnoutSendTimeout"/> (a <see cref="SendBound"/>; none when it
    /// is done already). False: still not done at the bound.
    /// </summary>
    private async Task<bool> WithinSendBound(Task task) {
        if (task.IsCompleted) return true;
        using var bound = new SendBound(Time);
        await Task.WhenAny(task, bound.Elapsed).ConfigureAwait(false);
        return task.IsCompleted;
    }

    /// <summary>
    /// A send not completed in time: a warning, and the points are marked unknown through the tracker
    /// (<see cref="TurnoutTracker.SendTimedOut"/>) under the connection's id now. Takes only that short lock.
    /// </summary>
    private TurnoutSendTimeoutException GiveUp(TurnoutSend send) {
        var timedOut = send.What is { } what ? new TurnoutSendTimeoutException(send.Turnout, what) : new TurnoutSendTimeoutException(send.Turnout);
        _logger.Warning("{Reason}: it is now unknown", timedOut.Message);
        lock (_blockGate) {
            // The connection as it is called now (an edit may have renamed it); a closed one has made it unknown already.
            if (_connectionIds.TryGetValue(send.Connection, out var id)) Current.Turnouts.SendTimedOut(id, send.Address);
        }
        return timedOut;
    }

    // ---- routes ------------------------------------------------------------------------------

    /// <summary>One route's running sequence (<see cref="SetRouteAsync"/>).</summary>
    private sealed class RouteRun(string id, IEnumerable<string> turnouts, CancellationTokenSource cts) {
        /// <summary>The route's id now: an edit that renames the route moves it. Under <see cref="_blockGate"/>.</summary>
        public string Id { get; set; } = id;

        /// <summary>
        /// The id now of each turnout the run started with, in its order: an edit that renames a turnout moves it, and one
        /// that removes it leaves null. Under <see cref="_blockGate"/>.
        /// </summary>
        public string?[] Turnouts { get; } = turnouts.ToArray();

        public CancellationTokenSource Cts { get; } = cts;

        /// <summary>Completes when the sequence has stopped; never faults.</summary>
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The turnout send the sequence is waiting for, if any. Under the run's own lock.</summary>
        public TurnoutSend? Sending { get; set; }

        /// <summary>Set when the run's own send went unanswered for <see cref="TurnoutSendTimeout"/>: the run stopped there.</summary>
        public TurnoutSendTimeoutException? TimedOut { get; set; }

        /// <summary>The run this one superseded, while this one waits for it to stop. Under the run's own lock.</summary>
        public RouteRun? Prior { get; set; }

        /// <summary>Completed by a stop or an edit that gave up waiting for <see cref="Sending"/>: the sequence goes on without it.</summary>
        public TaskCompletionSource Abandoned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Cancel() {
            try {
                Cts.Cancel();
            } catch (ObjectDisposedException) {
                // already stopped
            }
        }
    }

    /// <summary>The bay turntable <paramref name="turntableId"/>'s bridge was last matched at; null when not known.</summary>
    public int? TurntableBay(string turntableId) => Current.Turntables.Bay(turntableId);

    /// <summary>
    /// Turns a turntable to one of its bays: sends the bay's accessory command on the turntable's connection, or sets its route.
    /// Where the bridge is follows when that command is seen (<see cref="TurntableChanged"/>, with <paramref name="cause"/>).
    /// </summary>
    /// <exception cref="UnknownEntityException">no such turntable.</exception>
    /// <exception cref="ArgumentOutOfRangeException">not one of its bays.</exception>
    public Task TurnTurntableAsync(string turntableId, int bay, CancellationToken ct = default, EventCause? cause = null) {
        ArgumentNullException.ThrowIfNull(turntableId);
        var layout = Current;
        var turntable = layout.Config.Turntables.FirstOrDefault(t => string.Equals(t.Id, turntableId, StringComparison.Ordinal))
                        ?? throw new UnknownEntityException($"unknown turntable '{turntableId}'");
        var target = turntable.Bays.FirstOrDefault(b => b.Number == bay)
                     ?? throw new ArgumentOutOfRangeException(null, $"bay {bay} is not one of turntable '{turntable.Id}''s bays");
        if (target.Route is null) {
            _ = turntable.Connection ?? throw new ArgumentOutOfRangeException(null, $"turntable '{turntable.Id}' has no connection");
            _ = target.Address ?? throw new ArgumentOutOfRangeException(null, $"turntable '{turntable.Id}' bay {bay} sends nothing");
        }
        // Expected before the send (its command can be seen before the send returns); forgotten again if the send fails.
        layout.Turntables.Expect(turntable.Id, bay, cause);
        return SentOrUnexpectedAsync(layout.Turntables, turntable.Id, bay, target.Route is { } route
            ? () => SetRouteAsync(route, ct, cause)
            : () => SendTurntableBayAsync(turntable, target, ct, cause));
    }

    private Task SendTurntableBayAsync(TurntableConfig turntable, TurntableBay target, CancellationToken ct, EventCause? cause) {
        var conn = turntable.Connection!;
        var address = target.Address!.Value;
        var expected = CauseBook.Turnout(conn, address);
        _causes.Expect(expected, cause, CauseBook.StateOf(target.State));
        return Withdrawn(expected, cause, () => SendTurnoutAsync(Connection(conn), "", address, target.State, ct, $"turntable '{turntable.Id}' bay {target.Number} (accessory {address})"));
    }

    /// <summary>
    /// The send; when it fails, its expected cause is withdrawn (<see cref="CauseBook.Withdraw"/>). Started inside the try, so a
    /// failure before the send itself (no connection, no light service) withdraws it too.
    /// </summary>
    private async Task Withdrawn(CauseBook.StateTarget target, EventCause? cause, Func<Task> send) {
        try {
            await send().ConfigureAwait(false);
        } catch {
            _causes.Withdraw(target, cause);
            throw;
        }
    }

    private static async Task SentOrUnexpectedAsync(Turntables.TurntableTracker tracker, string id, int bay, Func<Task> send) {
        try {
            await send().ConfigureAwait(false);
        } catch {
            tracker.Unexpect(id, bay);
            throw;
        }
    }

    /// <summary>Every configured route, in config order.</summary>
    public IReadOnlyList<RouteConfig> Routes() => Current.Config.Routes;

    /// <summary>The route's state as last worked out; <see cref="RouteState.Inactive"/> for an unknown route.</summary>
    public RouteState RouteStateOf(string routeId) {
        ArgumentNullException.ThrowIfNull(routeId);
        lock (_routeGate) return Current.Routes.State(routeId);
    }

    /// <summary>
    /// Sets a route: marks it <see cref="RouteState.Setting"/>, commands each of its turnouts in list order as
    /// <see cref="SetTurnoutAsync"/> does, waiting the route's step (<see cref="RouteConfig.StepMs"/>, else
    /// <see cref="RailwayConfig.RouteStepMs"/>) between commands but not after the last, then clears Setting. The route and
    /// its step are taken as they are at the call: an edit meanwhile never changes what is sent. A turnout the edit renames
    /// is sent under its new id (the same hardware); one it removes fails, also when the same edit gives its id to another
    /// turnout. A route removed by an edit stops, also when the same edit renames another route into its id. A failed command is published
    /// as <see cref="CommandFailed"/> and the rest carry on. Completes once every command has been sent or has failed.
    /// <para>
    /// A route has one running sequence. Setting it again cancels the one running, waits for it to stop, and starts again;
    /// Setting is cleared only once, by the last. A sequence is also cancelled when an edit removes its route (it then
    /// sends nothing more and publishes nothing for the gone id), and by <see cref="StopAsync"/>; the call then completes
    /// without an error. An edit that renames the route moves its state to the new id. A stop or an edit that cancels
    /// the sequence waits for a turnout send in flight at most <see cref="TurnoutSendTimeout"/>: then that turnout is unknown
    /// and the sequence stops; the call still completes without an error, as the stop, the edit or the new setting is not
    /// its caller's doing.
    /// </para>
    /// <para>
    /// A turnout send of the sequence itself unanswered for <see cref="TurnoutSendTimeout"/> (on <see cref="Time"/>) is given
    /// up: the turnout is unknown, a warning is logged, the sequence sends nothing more, and the call throws
    /// <see cref="TurnoutSendTimeoutException"/>.
    /// </para>
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown route.</exception>
    /// <exception cref="ObjectDisposedException">the service has been stopped or disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; the sequence stops.</exception>
    /// <exception cref="TurnoutSendTimeoutException">a turnout send of the sequence went unanswered for 5 s.</exception>
    /// <param name="cause">Who asked. The route's own events (its state, its turnouts) say the route caused them, not who asked.</param>
    public async Task SetRouteAsync(string routeId, CancellationToken ct = default, EventCause? cause = null) {
        ArgumentNullException.ThrowIfNull(routeId);
        RouteRun run;
        RouteRun? prior;
        RouteConfig route;
        RailwayConfig config;
        lock (_blockGate) { // an edit can't remove or rename the route between finding it and registering the run
            ObjectDisposedException.ThrowIf(!Running, this);
            config = Current.Config;
            route = config.Routes.FirstOrDefault(r => string.Equals(r.Id, routeId, StringComparison.Ordinal))
                    ?? throw new UnknownEntityException($"unknown route '{routeId}'");
            prior = _routeRuns.GetValueOrDefault(route.Id);
            run = new RouteRun(route.Id, route.Turnouts.Select(t => t.Turnout), CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token));
            _routeRuns[route.Id] = run;
        }
        _causes.Expect(CauseBook.Route(route.Id), new EventCause(EventCause.Route, route.Id));
        var allSent = await RunRouteAsync(run, prior, route, TimeSpan.FromMilliseconds(route.StepMs ?? config.RouteStepMs), config).ConfigureAwait(false);
        if (run.TimedOut is { } timedOut) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(timedOut);
        if (!allSent) ct.ThrowIfCancellationRequested(); // a cancel after the last command was sent changes nothing: the route was set
    }

    /// <summary>The sequence of <see cref="SetRouteAsync"/>. Runs outside every lock; never throws. True when every command was sent (or failed).</summary>
    /// <remarks>Each turnout is sent to the hardware it named at the start, under its id now (see <see cref="RouteRun.Turnouts"/>);
    /// one an edit removed fails as a <see cref="CommandFailed"/>.</remarks>
    private async Task<bool> RunRouteAsync(RouteRun run, RouteRun? prior, RouteConfig route, TimeSpan step, RailwayConfig config) {
        var ct = run.Cts.Token;
        var allSent = false;
        try {
            if (prior != null) {
                prior.Cancel();
                lock (run) run.Prior = prior; // a stop or an edit stopping this run gives up the prior's send too
                await Task.WhenAny(prior.Done.Task, run.Abandoned.Task).ConfigureAwait(false);
                lock (run) run.Prior = null;
            }
            if (ct.IsCancellationRequested) return false;
            SetRouteSetting(run, true);
            for (var i = 0; i < route.Turnouts.Count; i++) {
                if (i > 0 && step > TimeSpan.Zero) await Task.Delay(step, Time, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                var turnout = route.Turnouts[i];
                // The connection the turnout was on at the start, for a failure; its connection now once found.
                var connection = TurnoutConnection(config, turnout.Turnout);
                try {
                    string? id;
                    Layout layout;
                    IReadOnlyDictionary<string, IConnection> connections;
                    // Only the run that is the route's now sends: a superseded or removed run's ids are no longer moved by
                    // edits (RekeyRouteRuns), so they could name other hardware. The id, the layout and the connections are
                    // taken together, as one edit left them; nothing else is done under the lock (no connection lock).
                    lock (_blockGate) {
                        if (!_routeRuns.TryGetValue(run.Id, out var current) || !ReferenceEquals(current, run)) return false;
                        (id, layout, connections) = (run.Turnouts[i], Current, Connections);
                    }
                    if (id is null) throw new UnknownEntityException($"turnout '{turnout.Turnout}' was removed");
                    connection = TurnoutConnection(layout.Config, id);
                    var (conn, address) = layout.Resolver.Turnout(id);
                    var target = Connection(conn, connections, layout);
                    var state = turnout.State() ?? throw new InvalidOperationException($"position must be normal or thrown, got '{turnout.Position}'");
                    _causes.Expect(CauseBook.Turnout(conn, address), new EventCause(EventCause.Route, run.Id), CauseBook.StateOf(state));
                    var send = target.GetService<ITurnoutService>().SetTurnoutAsync(address, state, ct);
                    if (!send.IsCompleted) {
                        var sending = new TurnoutSend(target, id, address, send);
                        lock (run) run.Sending = sending;
                        using (var bound = new SendBound(Time))
                            await Task.WhenAny(send, run.Abandoned.Task, bound.Elapsed).ConfigureAwait(false);
                        lock (run) run.Sending = null;
                        if (!send.IsCompleted) { // one that completed meanwhile was sent
                            // Given up by a stop or an edit, which made the turnout unknown: the caller sent nothing else.
                            if (run.Abandoned.Task.IsCompleted) throw new OperationCanceledException(ct);
                            var timedOut = GiveUp(sending);
                            // Cancelled meanwhile (superseded, stopped, removed, the caller): the cancel decides.
                            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                            throw timedOut;
                        }
                    }
                    await send.ConfigureAwait(false);
                } catch (Exception ex) when (ex is not TurnoutSendTimeoutException && (ex is not OperationCanceledException || !ct.IsCancellationRequested)) {
                    string routeNow, turnoutNow;
                    lock (_blockGate) (routeNow, turnoutNow) = (run.Id, run.Turnouts[i] ?? turnout.Turnout);
                    Failed(connection, $"route {routeNow} turnout {turnoutNow}", ex);
                }
            }
            allSent = true;
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // superseded, removed by an edit, stopped, or the caller cancelled
        } catch (TurnoutSendTimeoutException ex) {
            run.TimedOut = ex; // the run's own send gave up (logged by GiveUp): the sequence stops, its caller gets the error
        } catch (Exception ex) {
            _logger.Error(ex, "Route {Route}: setting failed", route.Id);
        } finally {
            try {
                SetRouteSetting(run, false, finished: true);
            } catch (Exception ex) {
                _logger.Error(ex, "Route {Route}: clearing setting failed", route.Id);
            }
            run.Done.TrySetResult();
            run.Cts.Dispose();
        }
        return allSent;
    }

    private static string TurnoutConnection(RailwayConfig config, string turnoutId) =>
        config.Turnouts.FirstOrDefault(t => string.Equals(t.Id, turnoutId, StringComparison.Ordinal))?.Connection ?? "";

    /// <summary>
    /// Marks <paramref name="run"/>'s route as being set, or no longer, and publishes the change, while the run is still
    /// the route's (not superseded, and its route not removed). <paramref name="finished"/>: the run is also dropped.
    /// Under <see cref="_blockGate"/> (the layout can't be swapped) and the turnout tracker's lock, which orders every
    /// route change: <see cref="TurnoutPositionChanged"/> and the route changes it causes are published under it.
    /// </summary>
    private void SetRouteSetting(RouteRun run, bool setting, bool finished = false) {
        lock (_blockGate) {
            if (!_routeRuns.TryGetValue(run.Id, out var current) || !ReferenceEquals(current, run)) return;
            if (finished) _routeRuns.Remove(run.Id);
            var layout = Current;
            layout.Turnouts.Serialised(() => {
                IReadOnlyList<RouteStateChanged> changes;
                lock (_routeGate) changes = layout.Routes.SetSetting(run.Id, setting);
                foreach (var change in changes) Publish(this, change);
            });
        }
    }

    /// <summary>
    /// Moves each running sequence to its route's id after the batch of <paramref name="identity"/>, and takes out those whose
    /// route the batch removed (even when its id was given to another route); returns them for the caller to cancel outside
    /// the lock. A kept sequence's turnouts follow their items (so a swap through a spare id swaps); one the batch removed
    /// becomes null, and so fails, even when its id was given to other points. Caller holds <see cref="_blockGate"/>.
    /// </summary>
    private List<RouteRun> RekeyRouteRuns(IdentityMap identity) {
        var runs = _routeRuns.Values.ToList();
        _routeRuns.Clear(); // all out before any back in, so ids can swap
        var removed = new List<RouteRun>();
        foreach (var run in runs) {
            if (identity.NewId(ConfigKind.Routes, run.Id) is { } id) {
                run.Id = id;
                _routeRuns[id] = run;
                for (var i = 0; i < run.Turnouts.Length; i++)
                    if (run.Turnouts[i] is { } t) run.Turnouts[i] = identity.NewId(ConfigKind.Turnouts, t);
            } else {
                removed.Add(run);
            }
        }
        return removed;
    }

    /// <summary>Cancels every running route sequence and waits for each to stop. Outside every lock.</summary>
    private Task StopRoutesAsync() {
        List<RouteRun> runs;
        lock (_blockGate) runs = _routeRuns.Values.ToList();
        return StopRouteRunsAsync(runs);
    }

    private static RouteRun? PriorOf(RouteRun run) {
        lock (run) return run.Prior;
    }

    /// <summary>
    /// Cancels each run, and the earlier runs of its route it is still waiting for, and waits for all to stop, at most
    /// <see cref="TurnoutSendTimeout"/> (on <see cref="Time"/>): a run still waiting for a turnout send then gives it up
    /// (<see cref="GiveUp"/>: the turnout is unknown) and stops. Outside every lock.
    /// </summary>
    private async Task StopRouteRunsAsync(IReadOnlyList<RouteRun> stopping) {
        // With the runs they superseded and are still waiting for: those were cancelled already, but may be stuck in a send.
        var runs = new List<RouteRun>();
        foreach (var r in stopping)
            for (var run = r; run != null && !runs.Contains(run); run = PriorOf(run)) runs.Add(run);
        foreach (var run in runs) run.Cancel();
        var stopped = Task.WhenAll(runs.Select(r => r.Done.Task));
        if (await WithinSendBound(stopped).ConfigureAwait(false)) return;
        foreach (var run in runs) {
            TurnoutSend? sending;
            lock (run) sending = run.Sending;
            if (sending is { Send.IsCompleted: false } && !run.Done.Task.IsCompleted) GiveUp(sending);
            run.Abandoned.TrySetResult();
        }
        await stopped.ConfigureAwait(false);
    }

    /// <summary>Sets a light; a configured light with <c>Invert</c> is sent the opposite state.</summary>
    public Task SetLightAsync(string idOrRaw, bool on, CancellationToken ct = default, EventCause? cause = null) {
        var (conn, address, invert) = Current.Resolver.Light(idOrRaw);
        _causes.Expect(CauseBook.Light(conn, address), cause, CauseBook.StateOf(on));
        return Withdrawn(CauseBook.Light(conn, address), cause, () => Connection(conn).GetService<ILightService>().SetLightAsync(address, on ^ invert, ct));
    }

    /// <summary>Sends <paramref name="aspect"/> to a raw <c>connection:address</c> signal decoder.</summary>
    public Task SetRawAspectAsync(string raw, byte aspect, CancellationToken ct = default) {
        var (conn, address) = Current.Resolver.Raw(raw, EntityResolver.SignalKind);
        return Connection(conn).GetService<ISignalService>().SetAspectAsync(address, aspect, ct);
    }

    /// <summary>
    /// Holds a signal mast at an aspect of its signal system (name matched case-insensitively) until
    /// <see cref="ReleaseSignalAsync"/>: sets it on every head, then publishes <see cref="SignalChanged"/> with the aspect
    /// name as written in the system and <c>Held</c> true. Completes once that has been sent; if sending fails the
    /// exception propagates, and a rule-driven layout keeps the hold and sends it when the mast's connection is back.
    /// Works on any mast; a mast without rules is always held. When any mast has rules, a hold made before
    /// <see cref="StartAsync"/> is applied (and the call completes) when the rules first run. A hold that meets an
    /// <see cref="ApplyConfigAsync"/> replacing the rule engine is made again on the new one.
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown mast, or its system has no such aspect (nothing is held).</exception>
    public async Task SetSignalAsync(string mastId, string aspect, CancellationToken ct = default, EventCause? cause = null) {
        _causes.Expect(CauseBook.Signal(mastId), cause);
        while (true) {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var engine = Current.Engine;
            if (engine == null) {
                await _signals.SetAspectAsync(mastId, aspect, ct, held: true).ConfigureAwait(false);
                return;
            }
            var name = _signals.AspectName(mastId, aspect);
            try {
                await engine.HoldAsync(mastId, name, ct).ConfigureAwait(false);
                return;
            } catch (ObjectDisposedException) when (Running) {
                await WhenEngineSwappedAsync(ct).ConfigureAwait(false); // an apply replaced the engine
                if (ReferenceEquals(Current.Engine, engine)) throw; // it failed before replacing it: don't spin
            }
        }
    }

    /// <summary>
    /// Returns a held mast to its rules: it is evaluated at once and its dependants follow. Completes once it has been
    /// sent (a send failure propagates; the mast is sent when its connection is back). A mast without rules stays as set.
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public async Task ReleaseSignalAsync(string mastId, CancellationToken ct = default, EventCause? cause = null) {
        _causes.Expect(CauseBook.Signal(mastId), cause);
        while (true) {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var engine = Current.Engine;
            if (engine == null) {
                MastConfigFor(mastId);
                return;
            }
            try {
                await engine.ReleaseAsync(mastId, ct).ConfigureAwait(false);
                return;
            } catch (ObjectDisposedException) when (Running) {
                await WhenEngineSwappedAsync(ct).ConfigureAwait(false); // an apply replaced the engine
                if (ReferenceEquals(Current.Engine, engine)) throw; // it failed before replacing it: don't spin
            }
        }
    }

    /// <summary>Neither stopped nor disposed: an engine that was disposed was replaced by an apply.</summary>
    private bool Running => Volatile.Read(ref _stopped) == 0 && Volatile.Read(ref _disposed) == 0;

    /// <summary>Completes once the latest <see cref="ApplyConfigAsync"/> has replaced the rule engine and masts (or failed to). Doesn't
    /// wait for the rest of it: a hold must not wait for a connection to open.</summary>
    private Task WhenEngineSwappedAsync(CancellationToken ct) => Volatile.Read(ref _engineSwap).WaitAsync(ct);

    /// <summary>Why a mast shows what it shows: the rule and slot values, or that it is held. A mast without rules is
    /// always held, with no reason.</summary>
    /// <exception cref="UnknownEntityException">unknown mast.</exception>
    public SignalExplanation ExplainSignal(string mastId) => Current.Engine?.Explain(mastId) ?? WithoutRules(MastConfigFor(mastId));

    /// <summary>Every configured mast, in config order (see <see cref="ExplainSignal"/>).</summary>
    public IReadOnlyList<SignalExplanation> Signals() =>
        Current.Engine?.All() ?? Current.Config.Signals.DistinctBy(m => m.Id, StringComparer.Ordinal).Select(WithoutRules).ToList();

    /// <summary>
    /// The generated table for a pattern of a loaded rule book (see <see cref="Rules.RuleTable"/>). Signal slots
    /// take the book's own aspects, as for a pattern not bound to a particular mast.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such book, or the book has no such pattern.</exception>
    public RuleTableResult RuleTable(string book, string pattern) {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(pattern);
        if (!Current.Rules.TryGetBook(book, out var found)) throw new UnknownEntityException($"no rule book called '{book}'");
        if (!found.Patterns.TryGetValue(pattern, out var compiled)) {
            throw new UnknownEntityException($"rule book '{found.Name}' has no pattern '{pattern}'");
        }
        var aspects = found.Aspects.Values.Select(a => a.Name).ToList();
        return Rules.RuleTable.Build(compiled, found, _ => aspects, _ => found.StopAspect);
    }

    /// <summary>Tests: completes once every startup set begun on a first Connected so far has ended.</summary>
    internal Task WhenStartupSetsDoneAsync() => Task.WhenAll(_startupSets.Values);

    /// <summary>Tests: completes once the rule engine has processed everything queued so far (at once without rules).</summary>
    internal Task WhenSignalsIdleAsync() => Current.Engine?.WhenIdleAsync() ?? Task.CompletedTask;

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
        return Current.Config.Signals.FirstOrDefault(m => string.Equals(m.Id, mastId, StringComparison.Ordinal))
               ?? throw new UnknownEntityException($"no signal called '{mastId}'");
    }

    /// <summary>The longest train tag, after trimming.</summary>
    public const int MaxBlockTag = 12;

    /// <summary>
    /// Sets the train tag a block shows, trimmed (null or blank clears it), and publishes <see cref="BlockTagChanged"/>.
    /// Returns the tag now held. The tag is held while the service runs: a rename keeps it, a removal drops it.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such block.</exception>
    /// <exception cref="FormatException">the trimmed tag is longer than <see cref="MaxBlockTag"/>.</exception>
    public Task<string?> SetBlockTagAsync(string blockId, string? tag, CancellationToken ct = default, EventCause? cause = null) {
        ArgumentNullException.ThrowIfNull(blockId);
        ct.ThrowIfCancellationRequested();
        Current.Resolver.BlockSensors(blockId); // throws for an unknown block
        var trimmed = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        if (trimmed is { Length: > MaxBlockTag }) throw new FormatException($"tag must be at most {MaxBlockTag} characters");
        Publish(this, new BlockTagChanged(blockId, trimmed) { Cause = cause });
        return Task.FromResult(trimmed);
    }

    /// <summary>
    /// Simulator only: sets every sensor of a block, so occupancy flows back through the normal sensor events.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such block.</exception>
    /// <exception cref="InvalidOperationException">a sensor of the block is not on a simulator connection (nothing is changed).</exception>
    public Task SetSimBlockAsync(string blockId, bool occupied, CancellationToken ct = default) {
        var controls = new List<(ISimulatorControl Control, int Number)>();
        var resolver = Current.Resolver;
        foreach (var sensorId in resolver.BlockSensors(blockId)) {
            ISimulatorControl? control = null;
            var (conn, number) = resolver.SensorLocation(sensorId);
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

    /// <summary>What an event is about, for <see cref="CauseBook.Stamp"/>. Reads the layout without a lock.</summary>
    private IEnumerable<CauseBook.StateTarget> TargetsOf(RailwayEvent e) {
        switch (e) {
            case TurnoutChanged t:          return [CauseBook.Turnout(t.Connection, t.Address)];
            case TurnoutPositionChanged t:  return TurnoutTarget(t.TurnoutId);
            case TurnoutFeedbackMismatch t: return TurnoutTarget(t.TurnoutId);
            case LightChanged l:            return [CauseBook.Light(l.Connection, l.Address)];
            case LocoStateChanged l:        return [CauseBook.Loco(l.Connection, l.Address)];
            case PowerChanged p:            return [CauseBook.Connection(p.Connection)];
            case SignalChanged s:           return [CauseBook.Signal(s.MastId)];
            case SignalStateChanged s:      return [CauseBook.Signal(s.MastId)];
            case RouteStateChanged r:       return [CauseBook.Route(r.RouteId)];
            default:                        return [];
        }
    }

    private IEnumerable<CauseBook.StateTarget> TurnoutTarget(string id) {
        try {
            var (conn, address) = Current.Resolver.Turnout(id);
            return [CauseBook.Turnout(conn, address)];
        } catch (Exception ex) when (ex is UnknownEntityException or ArgumentException or InvalidOperationException) {
            return []; // removed meanwhile
        }
    }

    private (string Connection, DCCAddress Address) ResolveLoco(string locoIdOrAddress) {
        var (conn, address) = Current.Resolver.Loco(locoIdOrAddress);
        _commanded.TryAdd((conn.ToLowerInvariant(), address.Address, address.AddressType), address);
        return (conn, address);
    }

    /// <exception cref="UnknownEntityException">not a configured connection.</exception>
    /// <exception cref="ConnectionUnavailableException">configured but could not be created, or not started yet.</exception>
    private IConnection Connection(string name) => Connection(name, Connections, Current);

    // ---- for the programming desk --------------------------------------------------------------

    /// <inheritdoc cref="Connection(string)"/>
    internal IConnection ConnectionNamed(string name) => Connection(name);

    /// <summary>A connection's name as the config has it (its case, and its name now after a rename); <paramref name="name"/> when not configured.</summary>
    internal string ConnectionId(string name) => Current.Resolver.Canonical(name) ?? name;

    /// <summary>A loco's connection and address, by id or address (as the throttle commands take it).</summary>
    internal (string Connection, DCCAddress Address) LocoNamed(string locoIdOrAddress) => Current.Resolver.Loco(locoIdOrAddress);

    /// <summary>The layout's default throttle connection, by its configured name; null when none is set.</summary>
    internal string? DefaultThrottleConnection =>
        Current.Config.DefaultThrottleConnection is { } d ? Current.Resolver.Canonical(d) ?? d : null;

    internal void PublishEvent(RailwayEvent e) => Publish(this, e);

    /// <summary><see cref="Connection(string)"/> from a snapshot of the connections and the layout taken together.</summary>
    private IConnection Connection(string name, IReadOnlyDictionary<string, IConnection> connections, Layout layout) {
        if (connections.TryGetValue(name, out var conn)) return conn;
        var canonical = layout.Resolver.Canonical(name) ?? throw new UnknownEntityException($"no connection called '{name}'");
        var reason = _createErrors.GetValueOrDefault(canonical) ?? "service not started";
        throw new ConnectionUnavailableException(canonical, State.Connection(canonical), reason);
    }

    private static async Task<List<(string Connection, Exception Error)>> RunEachAsync(IEnumerable<KeyValuePair<string, IConnection>> targets,
                                                                                    Func<IConnection, Task> action) {
        var errors = new List<(string, Exception)>();
        var running = targets.Select(async c => {
            try {
                await Task.Run(() => action(c.Value)).ConfigureAwait(false);
            } catch (Exception ex) {
                lock (errors) errors.Add((c.Key, ex));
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
