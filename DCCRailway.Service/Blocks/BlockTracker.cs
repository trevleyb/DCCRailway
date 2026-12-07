using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Blocks;

/// <summary>
/// Derives block occupancy from sensor events: a block is occupied when any of its sensors is active. A block's state
/// is unknown until the first event for one of its sensors; from then on only changes are reported.
/// Thread-safe; <see cref="Apply"/> is fast and non-blocking (short private lock), so it may run on a connection's event thread.
/// </summary>
public sealed class BlockTracker {
    private readonly Dictionary<(string Connection, int Number), List<string>> _blocksBySensor = new();
    private readonly Dictionary<string, List<(string Connection, int Number)>> _sensorsByBlock = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Connection, int Number), bool> _active = new();
    private readonly Dictionary<string, bool> _published = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public BlockTracker(IEnumerable<BlockConfig> blocks, Func<string, (string Connection, int Number)> sensorLocation) {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(sensorLocation);
        foreach (var block in blocks) {
            if (_sensorsByBlock.ContainsKey(block.Id)) continue;
            var sensors = new List<(string, int)>();
            _sensorsByBlock[block.Id] = sensors;
            foreach (var sensorId in block.Sensors) {
                (string Connection, int Number) loc;
                try {
                    loc = sensorLocation(sensorId);
                } catch (Exception ex) when (ex is FormatException or KeyNotFoundException or UnknownEntityException) {
                    continue; // unresolvable sensors are reported by config validation, not here
                }
                var key = (loc.Connection.ToLowerInvariant(), loc.Number);
                if (sensors.Contains(key)) continue;
                sensors.Add(key);
                if (!_blocksBySensor.TryGetValue(key, out var list)) _blocksBySensor[key] = list = [];
                list.Add(block.Id);
            }
        }
    }

    /// <summary>Returns a <see cref="BlockChanged"/> for each block whose derived state changed (or was first learned). Ignores sensors in no block.</summary>
    public IEnumerable<BlockChanged> Apply(SensorChanged e) {
        ArgumentNullException.ThrowIfNull(e);
        var key = (e.Connection.ToLowerInvariant(), e.Number);
        List<BlockChanged>? changes = null;
        lock (_gate) {
            if (!_blocksBySensor.TryGetValue(key, out var blocks)) return [];
            _active[key] = e.Active;
            foreach (var id in blocks) {
                var occupied = _sensorsByBlock[id].Any(s => _active.GetValueOrDefault(s));
                if (_published.TryGetValue(id, out var last) && last == occupied) continue;
                _published[id] = occupied;
                (changes ??= []).Add(new BlockChanged(id, occupied));
            }
        }
        return changes ?? [];
    }
}
