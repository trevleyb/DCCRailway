using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DCCRailway.Cli.Shell;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Cli.Control;

/// <summary>
/// The railway in this process. Built on a <see cref="ConfigStore"/>, it edits through the store and follows the store's
/// service when a restart replaces it. Built on a bare <see cref="RailwayService"/>, its config version stays 0 and edits,
/// restarts, saves and turnout resets throw.
/// </summary>
/// <remarks>
/// It does not own what it wraps: the caller stops and disposes the store or service. Disposing it only stops its event
/// streams following restarts (each then ends with its service).
/// </remarks>
public sealed class InProcessControl : IRailwayControl {
    internal const string NoStoreText = "this shell has no config to edit (run it with 'dcc run <config>')";

    private readonly ConfigStore? _store;
    private readonly RailwayService? _bare;
    private readonly CancellationTokenSource _disposed = new();

    public InProcessControl(ConfigStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public InProcessControl(RailwayService service) => _bare = service ?? throw new ArgumentNullException(nameof(service));

    /// <summary>The store's current service, or the bare one.</summary>
    private RailwayService Service => _store?.Service ?? _bare!;

    private ConfigStore Store() => _store ?? throw new InvalidOperationException(NoStoreText);

    // ---- reads

    public RailwayConfig Config => Service.Config;

    public RailwaySnapshot Snapshot() => _store is { } store ? RailwaySnapshots.Of(store) : RailwaySnapshots.Of(_bare!, 0);

    public Task<SignalExplanation> ExplainSignalAsync(string mast, CancellationToken ct) {
        try {
            return Task.FromResult(Service.ExplainSignal(mast));
        } catch (Exception ex) {
            return Task.FromException<SignalExplanation>(ex);
        }
    }

    public IReadOnlyList<SignalExplanation> Signals() => Service.Signals();

    public Task<RuleTableResult> RuleTableAsync(string book, string pattern, CancellationToken ct) {
        try {
            return Task.FromResult(Service.RuleTable(book, pattern));
        } catch (Exception ex) {
            return Task.FromException<RuleTableResult>(ex);
        }
    }

    public Task<string?> RuleBookTextAsync(string book, CancellationToken ct) {
        var c = Service.Config;
        return Task.FromResult(c.RuleBookFiles.TryGetValue(book, out var path) && c.RuleBookTexts.TryGetValue(path, out var text) ? text : null);
    }

    public Task<SignalCatalog> SignalCatalogAsync(CancellationToken ct) {
        try {
            return Task.FromResult(SignalCatalogs.Of(Service.Config));
        } catch (Exception ex) {
            return Task.FromException<SignalCatalog>(ex);
        }
    }

    public RouteState RouteStateOf(string route) => Service.RouteStateOf(route);

    public IReadOnlyList<string> ConnectionNames => Service.Connections.Keys.ToList();

    public bool HasSimulator => Service.Connections.Values.Any(c => c.TryGetService<ISimulatorControl>(out _));

    // ---- commands

    public Task SetPowerAsync(bool on, string? connection, CancellationToken ct) => Service.SetPowerAsync(on, connection, ct);

    public Task SetLocoSpeedAsync(string loco, int speed, DCCDirection? direction, CancellationToken ct) =>
        Service.SetLocoSpeedAsync(loco, speed, direction, ct);

    public Task SetLocoFunctionAsync(string loco, string function, bool on, CancellationToken ct) => Service.SetLocoFunctionAsync(loco, function, on, ct);

    public Task StopLocoAsync(string loco, CancellationToken ct) => Service.StopLocoAsync(loco, ct);

    /// <summary>Collects the service's <see cref="CommandFailed"/> events raised while the e-stop runs (the handler only adds to a list).</summary>
    public async Task<IReadOnlyList<CommandFailed>> EmergencyStopAllAsync(bool cutPower, CancellationToken ct) {
        var service = Service;
        var failures = new List<CommandFailed>();
        void OnEvent(object? _, RailwayEvent e) {
            if (e is CommandFailed f) lock (failures) failures.Add(f);
        }
        service.EventRaised += OnEvent;
        try {
            await service.EmergencyStopAllAsync(cutPower, ct).ConfigureAwait(false);
        } finally {
            service.EventRaised -= OnEvent;
        }
        lock (failures) return failures.ToArray();
    }

    public Task SetTurnoutAsync(string turnout, DCCTurnoutState state, CancellationToken ct) => Service.SetTurnoutAsync(turnout, state, ct);

    public Task SetLightAsync(string light, bool on, CancellationToken ct) => Service.SetLightAsync(light, on, ct);

    public Task<string?> SetBlockTagAsync(string block, string? tag, CancellationToken ct) => Service.SetBlockTagAsync(block, tag, ct);

    public Task SetSignalAsync(string mast, string aspect, CancellationToken ct) => Service.SetSignalAsync(mast, aspect, ct);

    public Task ReleaseSignalAsync(string mast, CancellationToken ct) => Service.ReleaseSignalAsync(mast, ct);

    public Task SetRawAspectAsync(string target, byte aspect, CancellationToken ct) => Service.SetRawAspectAsync(target, aspect, ct);

    public Task SetRouteAsync(string route, CancellationToken ct) => Service.SetRouteAsync(route, ct);

    public Task TurnTurntableAsync(string turntable, int bay, CancellationToken ct) => Service.TurnTurntableAsync(turntable, bay, ct);

    /// <summary>Through the store, so it never runs during an edit or restart.</summary>
    public Task ResetTurnoutsAsync(string? connection, CancellationToken ct) => Store().ResetTurnoutsAsync(connection, ct);

    // ---- simulator

    public Task SetSimBlockAsync(string block, bool occupied, CancellationToken ct) => Service.SetSimBlockAsync(block, occupied, ct);

    public Task<string> SetSimSensorAsync(string sensor, string? connection, bool on, CancellationToken ct) {
        try {
            var service = Service;
            int number;
            if (ShellCommandParser.TryCabPin(sensor, out number)) {
                connection ??= service.Connections.Values.FirstOrDefault(c => c.TryGetService<ISimulatorControl>(out _))?.Name
                               ?? throw new InvalidOperationException("no simulator connection is running");
            } else {
                var configured = service.Config.Sensors.FirstOrDefault(x => x.Id == sensor)
                                 ?? throw new UnknownEntityException($"no sensor called '{sensor}' (use a sensor id or cab:pin)");
                connection = configured.Connection;
                number = ConfigLoader.SensorNumber(configured);
            }
            Simulator(service, connection).SetSensor(number, on);
            return Task.FromResult(connection);
        } catch (Exception ex) {
            return Task.FromException<string>(ex);
        }
    }

    public Task InjectFaultAsync(string connection, string reason, CancellationToken ct) {
        try {
            Simulator(Service, connection).InjectFault(reason);
            return Task.CompletedTask;
        } catch (Exception ex) {
            return Task.FromException(ex);
        }
    }

    private static ISimulatorControl Simulator(RailwayService service, string connection) {
        if (!service.Connections.TryGetValue(connection, out var conn)) {
            if (service.Config.Connections.Any(c => string.Equals(c.Name, connection, StringComparison.OrdinalIgnoreCase))) {
                throw new InvalidOperationException($"connection '{connection}' is not running");
            }
            throw new UnknownEntityException($"no connection called '{connection}'");
        }
        return conn.TryGetService<ISimulatorControl>(out var control)
            ? control
            : throw new InvalidOperationException($"connection '{conn.Name}' is not a simulator");
    }

    // ---- edits

    public Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> edits, CancellationToken ct) => Store().EditAsync(edits, ct);

    public Task<EditResult> RestartAsync(CancellationToken ct) => Store().RestartAsync(ct);

    public Task<EditResult> SaveAllAsync(CancellationToken ct) => Store().SaveAllAsync(ct);

    // ---- events

    public IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct) {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        if (_store is not { } store) return _bare!.ReadEventsAsync(ct);

        // The replacing services, each subscribed as soon as the store raises ServiceReplaced. The handler only enqueues
        // (the store is busy restarting); it is attached before the current service is read, so no restart is missed.
        var replacements = Channel.CreateUnbounded<(RailwayService Service, IAsyncEnumerable<RailwayEvent> Events)>();
        void OnReplaced(object? _, RailwayService next) => replacements.Writer.TryWrite((next, next.ReadEventsAsync(ct)));
        store.ServiceReplaced += OnReplaced;
        // Covers a stream never enumerated, and disposal: unhooks, and ends the stream once its service ends.
        var registration = _disposed.Token.Register(() => {
            store.ServiceReplaced -= OnReplaced;
            replacements.Writer.TryComplete();
        });
        var current = store.Service;
        return FollowAsync(store, current, current.ReadEventsAsync(ct), replacements.Reader, OnReplaced, registration, ct);
    }

    private static async IAsyncEnumerable<RailwayEvent> FollowAsync(ConfigStore store, RailwayService current, IAsyncEnumerable<RailwayEvent> events,
        ChannelReader<(RailwayService Service, IAsyncEnumerable<RailwayEvent> Events)> replacements, EventHandler<RailwayService> onReplaced,
        CancellationTokenRegistration registration, [EnumeratorCancellation] CancellationToken ct) {
        try {
            while (true) {
                await foreach (var e in events.ConfigureAwait(false)) yield return e;
                // This service has ended (a restart disposed it): carry on with the one that replaced it.
                (RailwayService Service, IAsyncEnumerable<RailwayEvent> Events) next;
                do {
                    if (!await replacements.WaitToReadAsync(ct).ConfigureAwait(false)) yield break; // disposed
                    next = await replacements.ReadAsync(ct).ConfigureAwait(false);
                } while (ReferenceEquals(next.Service, current)); // already reading it
                (current, events) = next;
                yield return new ServiceRestarted();
            }
        } finally {
            store.ServiceReplaced -= onReplaced;
            await registration.DisposeAsync().ConfigureAwait(false);
        }
    }

    public ValueTask DisposeAsync() {
        if (!_disposed.IsCancellationRequested) _disposed.Cancel();
        return ValueTask.CompletedTask;
    }
}
