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
/// <para>
/// The masts and systems are one snapshot, replaced whole by <see cref="ReconfigureAsync"/>. A set that waited for its
/// mast while the snapshot was replaced looks the mast up again in the new one.
/// </para>
/// </remarks>
public sealed class SignalMastController : IAsyncDisposable {
    /// <summary>The masts and systems, and each mast's gate. Never changed once published; replaced whole.</summary>
    private sealed record Layout(Dictionary<string, MastConfig> Masts, Dictionary<string, SignalSystemConfig> Systems,
        Dictionary<string, SemaphoreSlim> Gates);

    private Layout _layout;
    private readonly SemaphoreSlim _reconfigure = new(1, 1);
    private readonly SignalDriverRegistry _drivers;
    private readonly Func<string, IConnection> _connection;
    private readonly TimeProvider _time;
    private readonly Action<RailwayEvent> _publish;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<(string Mast, int Head), Lazy<ISignalDriver>> _active = new();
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
        _layout = NewLayout(systems, masts, _ => new SemaphoreSlim(1, 1));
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
        while (true) {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var layout = Volatile.Read(ref _layout);
            var (mast, system, name, heads) = Find(layout, mastId, aspect);

            var gate = layout.Gates[mast.Id];
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                if (!ReferenceEquals(layout, Volatile.Read(ref _layout))) continue; // reconfigured meanwhile: look it up again
                // Resolve every head before sending anything, so a bad head or missing connection changes nothing.
                var work = new List<(ISignalDriver Driver, HeadAppearance Appearance)>();
                for (var i = 0; i < mast.Heads.Count; i++) {
                    work.Add((await DriverAsync(mast, i).ConfigureAwait(false), Appearance(system, mast.Heads[i], heads)));
                }
                await Task.WhenAll(work.Select(async w => await w.Driver.ApplyAsync(name, w.Appearance, ct).ConfigureAwait(false)))
                    .ConfigureAwait(false);
                _publish(new SignalChanged(mast.Id, name) { EntityId = mast.Id, Held = held, Reason = reason });
                return;
            } finally {
                gate.Release();
            }
        }
    }

    /// <summary>
    /// Replaces the systems and masts. A mast the batch of <paramref name="identity"/> kept whose driver is unchanged
    /// (<see cref="ConfigCompare.SameDriver"/>: the same heads and system once moved to the ids after the batch, and the
    /// system defines the same aspects) keeps its drivers (under its new id), so nothing is resent and flashing carries on; a
    /// change to its rules alone keeps them too.
    /// Any other changed mast's drivers are stopped (its flashing ends) and it gets new ones on its next set; a removed
    /// mast's drivers are stopped. Nothing is sent.
    /// Waits for sets in progress on the changed, renamed and removed masts; sets that start later use the new config.
    /// </summary>
    /// <param name="newConnections">Connections that are new instances (matched by the set's own comparer): a mast with a
    /// head on one of them gets new drivers, as its old ones drive the instance that was closed.</param>
    public async Task ReconfigureAsync(IEnumerable<SignalSystemConfig> systems, IEnumerable<MastConfig> masts,
                                       IdentityMap identity, IReadOnlySet<string>? newConnections = null) {
        ArgumentNullException.ThrowIfNull(systems);
        ArgumentNullException.ThrowIfNull(masts);
        ArgumentNullException.ThrowIfNull(identity);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _reconfigure.WaitAsync().ConfigureAwait(false);
        try {
            var old = Volatile.Read(ref _layout);
            var next = new Dictionary<string, MastConfig>(StringComparer.Ordinal);
            foreach (var m in masts) next.TryAdd(m.Id, m);
            var kept = new Dictionary<string, string>(StringComparer.Ordinal);   // new id → old id: same drivers, same gate
            var stopped = new List<string>();                                     // old ids whose drivers stop
            var nextSystems = new Dictionary<string, SignalSystemConfig>(StringComparer.Ordinal);
            foreach (var s in systems) nextSystems.TryAdd(s.Id, s);
            foreach (var (id, mast) in old.Masts) {
                if (identity.NewId(ConfigKind.Signals, id) is { } newId && next.TryGetValue(newId, out var now)
                    && ConfigCompare.SameDriver(mast, old.Systems.GetValueOrDefault(mast.System), now, nextSystems.GetValueOrDefault(now.System), identity)
                    && !now.Heads.Any(h => newConnections?.Contains(h.Connection) == true))
                    kept[now.Id] = id;
                else stopped.Add(id);
            }
            var layout = NewLayout(nextSystems.Values, next.Values, id => kept.TryGetValue(id, out var was) ? old.Gates[was] : new SemaphoreSlim(1, 1));

            // Wait out sets in progress on every mast whose drivers move or stop, then publish the new layout: sets
            // waiting on these gates see it and look their mast up again.
            var moved = kept.Where(k => k.Key != k.Value).ToList();
            var gates = moved.Select(k => k.Value).Concat(stopped).Select(id => old.Gates[id]).ToList();
            var taken = new List<SemaphoreSlim>();
            try {
                foreach (var gate in gates) {
                    await gate.WaitAsync().ConfigureAwait(false);
                    taken.Add(gate);
                }
                Volatile.Write(ref _layout, layout);

                // Take every moving and stopping driver out first, so a rename onto an id another mast had (a swap) can't
                // mix them up; then put the moved ones back under their new ids and stop the rest.
                var moving = new List<((string, int) To, Lazy<ISignalDriver> Driver)>();
                foreach (var (to, from) in moved) {
                    for (var i = 0; i < old.Masts[from].Heads.Count; i++) {
                        if (_active.TryRemove((from, i), out var lazy)) moving.Add(((to, i), lazy));
                    }
                }
                var stopping = new List<((string, int) Key, Lazy<ISignalDriver> Driver)>();
                foreach (var id in stopped) {
                    for (var i = 0; i < old.Masts[id].Heads.Count; i++) {
                        if (_active.TryRemove((id, i), out var lazy)) stopping.Add(((id, i), lazy));
                    }
                }
                foreach (var (to, lazy) in moving) _active[to] = lazy;
                foreach (var (key, lazy) in stopping.Where(s => s.Driver.IsValueCreated)) {
                    await DisposeQuietlyAsync(key, lazy.Value).ConfigureAwait(false);
                }
            } finally {
                foreach (var gate in taken) gate.Release();
            }
        } finally {
            _reconfigure.Release();
        }
    }

    private static Layout NewLayout(IEnumerable<SignalSystemConfig> systems, IEnumerable<MastConfig> masts, Func<string, SemaphoreSlim> gate) {
        var layout = new Layout(new Dictionary<string, MastConfig>(StringComparer.Ordinal),
            new Dictionary<string, SignalSystemConfig>(StringComparer.Ordinal), new Dictionary<string, SemaphoreSlim>(StringComparer.Ordinal));
        foreach (var s in systems) layout.Systems.TryAdd(s.Id, s);
        foreach (var m in masts) {
            if (layout.Masts.TryAdd(m.Id, m)) layout.Gates[m.Id] = gate(m.Id);
        }
        return layout;
    }

    /// <summary>The aspect's name as written in the mast's signal system (matched as <see cref="SetAspectAsync"/> does).</summary>
    /// <exception cref="UnknownEntityException">unknown mast, or the mast's system has no such aspect.</exception>
    public string AspectName(string mastId, string aspect) => Find(Volatile.Read(ref _layout), mastId, aspect).Name;

    private static (MastConfig Mast, SignalSystemConfig System, string Name, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Heads) Find(
        Layout layout, string mastId, string aspect) {
        ArgumentNullException.ThrowIfNull(mastId);
        ArgumentNullException.ThrowIfNull(aspect);
        if (!layout.Masts.TryGetValue(mastId, out var mast)) throw new UnknownEntityException($"no signal called '{mastId}'");
        if (!layout.Systems.TryGetValue(mast.System, out var system)) {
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
