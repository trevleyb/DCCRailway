using System.Collections.Concurrent;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Service.Signals;

/// <summary>
/// Sets masts to named aspects of their user-defined signal system: works out each head's appearance and hands it to
/// the head's driver, then publishes <see cref="SignalChanged"/>. Drivers are created on first use of a head and
/// disposed by <see cref="StopAsync"/> / <see cref="DisposeAsync"/>.
/// </summary>
/// <remarks>
/// Calls for one mast are serialised by a per-mast semaphore (taken only here, never by an event handler, so it may be
/// held across connection calls): the mast ends up showing the aspect of the last call to acquire it, and
/// <see cref="SignalChanged"/> events come out in that same order. Different masts run concurrently, and the heads of
/// one mast are applied concurrently. No other lock is held while a driver runs.
/// </remarks>
public sealed class SignalMastController : IAsyncDisposable {
    private readonly Dictionary<string, MastConfig> _masts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SignalSystemConfig> _systems = new(StringComparer.Ordinal);
    private readonly SignalDriverRegistry _drivers;
    private readonly Func<string, IConnection> _connection;
    private readonly TimeProvider _time;
    private readonly Action<RailwayEvent> _publish;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<(string Mast, int Head), Lazy<ISignalDriver>> _active = new();
    private readonly Dictionary<string, SemaphoreSlim> _mastGates = new(StringComparer.Ordinal);
    private int _disposed;

    /// <param name="connection">Connection by name; throws when it is unknown or unavailable.</param>
    /// <param name="publish">Receives <see cref="SignalChanged"/> once every head of a mast has been applied.</param>
    public SignalMastController(IEnumerable<SignalSystemConfig> systems, IEnumerable<MastConfig> masts, SignalDriverRegistry drivers,
                                Func<string, IConnection> connection, TimeProvider time, Action<RailwayEvent> publish, ILogger logger) {
        ArgumentNullException.ThrowIfNull(systems);
        ArgumentNullException.ThrowIfNull(masts);
        ArgumentNullException.ThrowIfNull(drivers);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(publish);
        ArgumentNullException.ThrowIfNull(logger);
        foreach (var s in systems) _systems.TryAdd(s.Id, s);
        foreach (var m in masts) {
            if (_masts.TryAdd(m.Id, m)) _mastGates[m.Id] = new SemaphoreSlim(1, 1);
        }
        _drivers = drivers;
        _connection = connection;
        _time = time;
        _publish = publish;
        _logger = logger;
    }

    /// <summary>
    /// Applies <paramref name="aspect"/> (matched case-insensitively) to every head of the mast, then publishes
    /// <see cref="SignalChanged"/> with the aspect name as written in the system, <paramref name="held"/> and
    /// <paramref name="reason"/>. If a head fails the exception propagates and nothing is published.
    /// </summary>
    /// <exception cref="UnknownEntityException">unknown mast, or the mast's system has no such aspect.</exception>
    /// <exception cref="InvalidOperationException">the aspect asks a searchlight head for two lit lamps (nothing is sent).</exception>
    public async Task SetAspectAsync(string mastId, string aspect, CancellationToken ct, bool held = false, string? reason = null) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var (mast, system, name, heads) = Find(mastId, aspect);

        var gate = _mastGates[mast.Id];
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            // Resolve every head before sending anything, so a bad head or missing connection changes nothing.
            var work = new List<(ISignalDriver Driver, HeadAppearance Appearance)>();
            for (var i = 0; i < mast.Heads.Count; i++) {
                work.Add((await DriverAsync(mast, i).ConfigureAwait(false), Appearance(system, mast.Heads[i], heads)));
            }
            await Task.WhenAll(work.Select(async w => await w.Driver.ApplyAsync(name, w.Appearance, ct).ConfigureAwait(false)))
                .ConfigureAwait(false);
            _publish(new SignalChanged(mast.Id, name) { EntityId = mast.Id, Held = held, Reason = reason });
        } finally {
            gate.Release();
        }
    }

    /// <summary>The aspect's name as written in the mast's signal system (matched as <see cref="SetAspectAsync"/> does).</summary>
    /// <exception cref="UnknownEntityException">unknown mast, or the mast's system has no such aspect.</exception>
    public string AspectName(string mastId, string aspect) => Find(mastId, aspect).Name;

    private (MastConfig Mast, SignalSystemConfig System, string Name, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Heads) Find(
        string mastId, string aspect) {
        ArgumentNullException.ThrowIfNull(mastId);
        ArgumentNullException.ThrowIfNull(aspect);
        if (!_masts.TryGetValue(mastId, out var mast)) throw new UnknownEntityException($"no signal called '{mastId}'");
        if (!_systems.TryGetValue(mast.System, out var system)) {
            throw new UnknownEntityException($"signal '{mastId}': unknown system '{mast.System}'");
        }
        var (name, heads) = FindAspect(system, aspect)
                            ?? throw new UnknownEntityException($"signal '{mastId}' has no aspect '{aspect}' (system '{system.Id}')");
        return (mast, system, name, heads);
    }

    /// <summary>
    /// Stops every driver (ends flashing). Drivers are re-created if a mast is set again. A driver still being created
    /// is skipped here; its creator disposes it (controller disposed) or tracks it again for the next stop.
    /// </summary>
    public async Task StopAsync() {
        foreach (var key in _active.Keys.ToArray()) {
            if (!_active.TryRemove(key, out var lazy) || !lazy.IsValueCreated) continue;
            await DisposeQuietlyAsync(key, lazy.Value).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await StopAsync().ConfigureAwait(false);
    }

    private async Task<ISignalDriver> DriverAsync(MastConfig mast, int index) {
        var key = (mast.Id, index);
        var lazy = _active.GetOrAdd(key, _ => new Lazy<ISignalDriver>(() => {
            var head = mast.Heads[index];
            return _drivers.Create(head, _connection(head.Connection), _time);
        }));
        ISignalDriver driver;
        try {
            driver = lazy.Value;
        } catch {
            _active.TryRemove(new KeyValuePair<(string, int), Lazy<ISignalDriver>>(key, lazy)); // retry next time
            throw;
        }

        // StopAsync skips drivers still being created. If it ran meanwhile, this driver is no longer tracked:
        // dispose it when the controller is disposed, otherwise track it again so the next stop disposes it.
        if (Volatile.Read(ref _disposed) != 0) {
            _active.TryRemove(new KeyValuePair<(string, int), Lazy<ISignalDriver>>(key, lazy));
            await DisposeQuietlyAsync(key, driver).ConfigureAwait(false);
            throw new ObjectDisposedException(nameof(SignalMastController));
        }
        if (!_active.TryGetValue(key, out var current) || !ReferenceEquals(current, lazy)) {
            if (!_active.TryAdd(key, lazy)) {
                // another call already created a replacement; ours is surplus
                await DisposeQuietlyAsync(key, driver).ConfigureAwait(false);
                return await DriverAsync(mast, index).ConfigureAwait(false);
            }
        }
        return driver;
    }

    private async Task DisposeQuietlyAsync((string Mast, int Head) key, ISignalDriver driver) {
        try {
            await driver.DisposeAsync().ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.Warning(ex, "Signal {Mast} head {Head}: driver dispose failed", key.Mast, key.Head);
        }
    }

    private static (string Name, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Heads)? FindAspect(
        SignalSystemConfig system, string aspect) {
        // An exact name first; otherwise case-insensitively with whitespace collapsed (as rule books match aspect names).
        // Either way the name is returned as written in the system.
        foreach (var (name, heads) in system.Aspects) {
            if (string.Equals(name, aspect, StringComparison.Ordinal)) return (name, heads);
        }
        foreach (var (name, heads) in system.Aspects) {
            if (AspectNameComparer.Instance.Equals(name, aspect)) return (name, heads);
        }
        return null;
    }

    /// <summary>Every lamp the head is known to have is listed; lamps this aspect does not mention are Off.</summary>
    /// <exception cref="InvalidOperationException">a searchlight head would light more than one lamp.</exception>
    private static HeadAppearance Appearance(SignalSystemConfig system, HeadConfig head,
                                             IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> aspectHeads) {
        var lamps = new Dictionary<string, LampState>(StringComparer.OrdinalIgnoreCase);
        foreach (var lamp in head.Lamps?.Keys ?? []) lamps.TryAdd(lamp, LampState.Off);
        foreach (var heads in system.Aspects.Values) {
            foreach (var lamp in LampsFor(heads, head.Name)?.Keys ?? []) lamps.TryAdd(lamp, LampState.Off);
        }
        var lit = new List<string>();
        foreach (var (lamp, state) in LampsFor(aspectHeads, head.Name) ?? new Dictionary<string, string>()) {
            lamps[lamp] = ParseLamp(state) ?? throw new InvalidOperationException(
                $"signal system '{system.Id}' head '{head.Name}' lamp '{lamp}': state must be on, off or flash, got '{state}'");
            if (lamps[lamp] != LampState.Off) lit.Add(lamp);
        }
        // config check reports this for every aspect a mast can show, so it only happens with an unchecked config.
        if (head.IsSearchlight && lit.Count > 1) {
            throw new InvalidOperationException(
                $"signal head '{head.Name}' is a searchlight (one colour at a time), but this aspect lights {string.Join(" and ", lit)}");
        }
        return new HeadAppearance(lamps);
    }

    private static IReadOnlyDictionary<string, string>? LampsFor(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> heads, string head) {
        if (heads.TryGetValue(head, out var exact)) return exact;
        foreach (var (name, lamps) in heads) {
            if (string.Equals(name, head, StringComparison.OrdinalIgnoreCase)) return lamps;
        }
        return null;
    }

    internal static LampState? ParseLamp(string? state) => state?.Trim().ToLowerInvariant() switch {
        "on"    => LampState.On,
        "off"   => LampState.Off,
        "flash" => LampState.Flash,
        _       => null
    };
}
