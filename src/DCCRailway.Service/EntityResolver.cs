using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using Serilog;

namespace DCCRailway.Service;

/// <summary>
/// Resolves names to (connection, address) and back. A name is an entity id of the right kind or a raw
/// <c>connection:address</c>; locos may also be a bare number on the default throttle connection.
/// Ids are case-sensitive; connection names are not. Immutable after construction, so thread-safe.
/// </summary>
internal sealed class EntityResolver {
    internal const string LocoKind = "loco";
    internal const string TurnoutKind = "turnout";
    internal const string LightKind = "light";
    internal const string SensorKind = "sensor";
    internal const string SignalKind = "signal";
    internal const string BlockKind = "block";

    private readonly Dictionary<string, string> _connections = new(StringComparer.OrdinalIgnoreCase); // any case → configured name
    private readonly string? _defaultThrottle;
    private readonly Dictionary<string, string> _kindById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TurnoutConfig> _turnouts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LightConfig> _lights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocoConfig> _locos = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SensorConfig> _sensors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BlockConfig> _blocks = new(StringComparer.Ordinal);

    // Reverse maps for filling EntityId on events. Connection keys are lower-cased.
    private readonly Dictionary<(string Connection, string Kind, int Address), string> _idByAddress = new();
    private readonly Dictionary<(string Connection, int Address, DCCAddressType Type), string> _locoIdByAddress = new();
    private readonly HashSet<(string Connection, int Address)> _invertedLights = [];

    public EntityResolver(RailwayConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        foreach (var c in config.Connections) _connections.TryAdd(c.Name, c.Name);
        _defaultThrottle = config.DefaultThrottleConnection is { } d ? Canonical(d) ?? d : null;

        foreach (var l in config.Locos) {
            AddId(l.Id, LocoKind);
            _locos.TryAdd(l.Id, l);
            if (LocoConnection(l) is { } conn) _locoIdByAddress.TryAdd((Lower(conn), l.Address, l.DccAddress().AddressType), l.Id);
        }
        foreach (var t in config.Turnouts) {
            AddId(t.Id, TurnoutKind);
            _turnouts.TryAdd(t.Id, t);
            _idByAddress.TryAdd((Lower(t.Connection), TurnoutKind, t.Address), t.Id);
        }
        foreach (var l in config.Lights) {
            AddId(l.Id, LightKind);
            _lights.TryAdd(l.Id, l);
            _idByAddress.TryAdd((Lower(l.Connection), LightKind, l.Address), l.Id);
            if (l.Invert) _invertedLights.Add((Lower(l.Connection), l.Address));
        }
        foreach (var s in config.Sensors) {
            AddId(s.Id, SensorKind);
            _sensors.TryAdd(s.Id, s);
            try {
                _idByAddress.TryAdd((Lower(s.Connection), SensorKind, ConfigLoader.SensorNumber(s)), s.Id);
            } catch (FormatException ex) {
                logger.Warning("{Reason}", ex.Message);
            }
        }
        foreach (var b in config.Blocks) {
            AddId(b.Id, BlockKind);
            _blocks.TryAdd(b.Id, b);
        }
        foreach (var m in config.Signals) {
            AddId(m.Id, SignalKind);
            foreach (var head in m.Heads) {
                if (string.Equals(head.Driver, ConfigValidator.AspectDecoder, StringComparison.OrdinalIgnoreCase) && head.Address is { } a) {
                    _idByAddress.TryAdd((Lower(head.Connection), SignalKind, a), m.Id);
                }
                // Lamp outputs are light addresses; a configured light at the same address wins (added first).
                foreach (var lamp in head.Lamps?.Values ?? []) _idByAddress.TryAdd((Lower(head.Connection), LightKind, lamp), m.Id);
            }
        }
    }

    public IEnumerable<LocoConfig> Locos => _locos.Values;

    /// <summary>The sensor ids of a configured block.</summary>
    /// <exception cref="UnknownEntityException">no such block.</exception>
    public IReadOnlyList<string> BlockSensors(string blockId) =>
        _blocks.TryGetValue(blockId, out var b) ? b.Sensors : throw new UnknownEntityException($"no block called '{blockId}'");

    /// <summary>(connection, number) of a configured sensor.</summary>
    /// <exception cref="KeyNotFoundException">no such sensor.</exception>
    /// <exception cref="FormatException">the sensor has neither a number nor a valid aiu.</exception>
    public (string Connection, int Number) SensorLocation(string sensorId) {
        var s = _sensors[sensorId];
        return (Canonical(s.Connection) ?? s.Connection, ConfigLoader.SensorNumber(s));
    }

    /// <summary>Distinct numbers of the configured sensors (and turnout feedback pins) on <paramref name="connection"/> (any case); unresolvable sensors are skipped.</summary>
    public IReadOnlyList<int> SensorNumbers(string connection) {
        var numbers = new List<int>();
        // A turnout's "cab:pin" feedback is a sensor too, even when no sensor is configured for it.
        foreach (var t in _turnouts.Values) {
            if (string.Equals(t.Connection, connection, StringComparison.OrdinalIgnoreCase) && t.Feedback is { } f && !_sensors.ContainsKey(f)
                && ConfigLoader.TryParseAiu(f, out var cab, out var pin) && ConfigLoader.AiuNumber(cab, pin) is var n && !numbers.Contains(n)) {
                numbers.Add(n);
            }
        }
        foreach (var s in _sensors.Values) {
            if (!string.Equals(s.Connection, connection, StringComparison.OrdinalIgnoreCase)) continue;
            try {
                var number = ConfigLoader.SensorNumber(s);
                if (!numbers.Contains(number)) numbers.Add(number);
            } catch (FormatException) {
                // reported by config validation
            }
        }
        return numbers;
    }

    /// <summary>Configured connection name for <paramref name="name"/> (any case), or null.</summary>
    public string? Canonical(string name) => _connections.GetValueOrDefault(name);

    /// <summary>The connection a configured loco runs on: its own, else the default throttle connection.</summary>
    public string? LocoConnection(LocoConfig loco) => loco.Connection is { } c ? Canonical(c) ?? c : _defaultThrottle;

    public static DCCAddressType TypeFor(int address) => address < 128 ? DCCAddressType.Short : DCCAddressType.Long;

    public static DCCAddress LocoAddress(int address) => new(address, TypeFor(address));

    public (string Connection, int Address) Turnout(string idOrRaw) {
        if (_turnouts.TryGetValue(idOrRaw, out var t)) return (Canonical(t.Connection) ?? t.Connection, t.Address);
        return Raw(idOrRaw, TurnoutKind);
    }

    /// <summary>Resolves a light; <c>Invert</c> is false for raw addresses.</summary>
    public (string Connection, int Address, bool Invert) Light(string idOrRaw) {
        if (_lights.TryGetValue(idOrRaw, out var l)) return (Canonical(l.Connection) ?? l.Connection, l.Address, l.Invert);
        var (conn, address) = Raw(idOrRaw, LightKind);
        return (conn, address, false);
    }

    /// <summary>True when (connection, address) is a configured light with <c>Invert</c>.</summary>
    /// <summary>True when a light (or a signal's lamp) is configured at <paramref name="address"/> on <paramref name="connection"/>.</summary>
    public bool IsLight(string connection, int address) => Lookup(connection, LightKind, address) is not null;

    public bool IsInvertedLight(string connection, int address) => _invertedLights.Contains((Lower(connection), address));

    public const int MinLocoAddress = 1;

    /// <summary>A loco's address when it has none yet (0, the DCC broadcast address, is never a loco's): allowed in the roster, never driven.</summary>
    public const int NoLocoAddress = 0;
    public const int MaxLocoAddress = 9999;

    public (string Connection, DCCAddress Address) Loco(string idOrAddress) {
        ArgumentNullException.ThrowIfNull(idOrAddress);
        if (_locos.TryGetValue(idOrAddress, out var loco)) {
            if (loco.Address == NoLocoAddress) throw new UnknownEntityException($"loco '{loco.Id}' has no DCC address yet: give it one on its page");
            var conn = LocoConnection(loco)
                       ?? throw new UnknownEntityException($"loco '{loco.Id}' has no connection and no defaultThrottleConnection is set");
            CheckLoco(loco.Address);
            return (conn, loco.DccAddress());
        }
        if (TryNumber(idOrAddress.Trim(), out var number)) {
            var conn = _defaultThrottle
                       ?? throw new UnknownEntityException($"no defaultThrottleConnection is set; use a loco id or 'connection:{number}'");
            return (conn, LocoAddress(CheckLoco(number)));
        }
        var (rawConn, address) = Raw(idOrAddress, LocoKind);
        return (rawConn, LocoAddress(CheckLoco(address)));
    }

    // 0 is the DCC broadcast address: never a loco.
    internal static int CheckLoco(int address) => address is >= MinLocoAddress and <= MaxLocoAddress
        ? address
        : throw new UnknownEntityException($"loco address must be {MinLocoAddress}-{MaxLocoAddress}, got {address}");

    /// <summary>Resolves a raw <c>connection:address</c> for <paramref name="kind"/>.</summary>
    public (string Connection, int Address) Raw(string raw, string kind) {
        ArgumentNullException.ThrowIfNull(raw);
        if (_kindById.TryGetValue(raw, out var actual) && actual != kind) {
            throw new UnknownEntityException($"'{raw}' is {Article(actual)} {actual}, not {Article(kind)} {kind}");
        }
        var colon = raw.LastIndexOf(':');
        if (colon <= 0 || !TryNumber(raw[(colon + 1)..].Trim(), out var address)) {
            throw new UnknownEntityException($"no {kind} called '{raw}'");
        }
        var name = raw[..colon].Trim();
        var conn = Canonical(name) ?? throw new UnknownEntityException($"no connection called '{name}'");
        return (conn, address);
    }

    /// <summary>The configured entity id for the address an event refers to, or null.</summary>
    public string? EntityIdFor(RailwayEvent e) => e switch {
        TurnoutChanged t   => Lookup(t.Connection, TurnoutKind, t.Address),
        LightChanged l     => Lookup(l.Connection, LightKind, l.Address),
        SensorChanged s    => Lookup(s.Connection, SensorKind, s.Number),
        SignalAspectSent a => Lookup(a.Connection, SignalKind, a.Address),
        LocoStateChanged l => _locoIdByAddress.GetValueOrDefault((Lower(l.Connection), l.Address.Address, l.Address.AddressType)),
        _                  => null
    };

    private string? Lookup(string connection, string kind, int address) =>
        _idByAddress.GetValueOrDefault((Lower(connection), kind, address));

    private void AddId(string id, string kind) => _kindById.TryAdd(id, kind);

    private static string Lower(string s) => s.ToLowerInvariant();

    private static string Article(string kind) => kind is "" ? "a" : "aeiou".Contains(kind[0]) ? "an" : "a";

    private static bool TryNumber(string s, out int n) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);
}
