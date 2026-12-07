using DCCRailway.Controller.Connections;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Signals;

public enum LampState { Off, On, Flash }

/// <summary>
/// What one head shows for an aspect: every lamp the head is known to have (from its signal system and, for
/// lamp-output heads, its lamp map), with lamps the aspect does not mention set to <see cref="LampState.Off"/>.
/// Lamp names match case-insensitively.
/// </summary>
public sealed record HeadAppearance(IReadOnlyDictionary<string, LampState> Lamps);

/// <summary>
/// Turns a head appearance into commands for one kind of hardware. One instance drives one head; it is created on
/// first use and disposed when the service stops. Implementations must not block and must stop any background work
/// (e.g. flashing) on the next <see cref="ApplyAsync"/> and on dispose.
/// </summary>
public interface ISignalDriver : IAsyncDisposable {
    /// <param name="aspect">The aspect name as written in the signal system.</param>
    Task ApplyAsync(string aspect, HeadAppearance appearance, CancellationToken ct);
}

/// <summary>Signal drivers by name (case-insensitive). Built-ins: <c>aspect-decoder</c>, <c>lamp-outputs</c>. Thread-safe.</summary>
public sealed class SignalDriverRegistry {
    private readonly Dictionary<string, Func<HeadConfig, IConnection, TimeProvider, ISignalDriver>> _factories =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public SignalDriverRegistry(Serilog.ILogger? logger = null) {
        var log = logger ?? Serilog.Core.Logger.None;
        Register(ConfigValidator.AspectDecoder, (head, conn, _) => new AspectDecoderDriver(head, conn));
        Register(ConfigValidator.LampOutputs, (head, conn, time) => new LampOutputsDriver(head, conn, time, log));
    }

    /// <summary>Adds a driver, replacing any existing one with the same name.</summary>
    public void Register(string name, Func<HeadConfig, IConnection, TimeProvider, ISignalDriver> factory) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(factory);
        lock (_gate) _factories[name] = factory;
    }

    public bool Contains(string name) {
        lock (_gate) return _factories.ContainsKey(name);
    }

    /// <exception cref="InvalidOperationException">no driver called <c>head.Driver</c>.</exception>
    public ISignalDriver Create(HeadConfig head, IConnection connection, TimeProvider time) {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        Func<HeadConfig, IConnection, TimeProvider, ISignalDriver>? factory;
        lock (_gate) _factories.TryGetValue(head.Driver, out factory);
        if (factory is null) throw new InvalidOperationException($"no signal driver called '{head.Driver}'");
        return factory(head, connection, time);
    }
}
