using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Blocks;

/// <summary>
/// Derives block occupancy from sensor events. Occupied as soon as any known sensor is active; clear only when every
/// sensor is known and inactive; otherwise unknown. Nothing is published until a block's state first becomes known;
/// from then on only changes are reported (including a return to unknown via <see cref="ForgetConnection"/>).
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
        lock (_gate) {
            if (!_blocksBySensor.TryGetValue(key, out var blocks)) return [];
            _active[key] = e.Active;
            return Reevaluate(blocks);
        }
    }

    /// <summary>
    /// Recomputes every block from <paramref name="state"/>'s sensor values (after a rebuild, before live events) and
    /// returns a <see cref="BlockChanged"/> for each block whose state differs from the one <paramref name="state"/> holds:
    /// a new block that is known, or a block whose state changed (to unknown, <c>null</c>, too). Publish them as live ones.
    /// </summary>
    public IEnumerable<BlockChanged> Prime(StateStore state) {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate) {
            foreach (var key in _blocksBySensor.Keys) {
                if (state.Sensor(key.Connection, key.Number) is { } active) _active[key] = active;
                else _active.Remove(key);
            }
            foreach (var id in _sensorsByBlock.Keys) {
                if (state.Block(id) is { } known) _published[id] = known;
                else _published.Remove(id);
            }
            return Reevaluate(_sensorsByBlock.Keys);
        }
    }

    /// <summary>
    /// Drops every sensor value on <paramref name="connection"/> (it is no longer trustworthy) and returns the blocks
    /// whose state changed as a result, typically to unknown (<c>null</c>).
    /// </summary>
    public IEnumerable<BlockChanged> ForgetConnection(string connection) {
        ArgumentNullException.ThrowIfNull(connection);
        var name = connection.ToLowerInvariant();
        lock (_gate) {
            var forgotten = _active.Keys.Where(k => k.Connection == name).ToList();
            if (forgotten.Count == 0) return [];
            foreach (var k in forgotten) _active.Remove(k);
            return Reevaluate(forgotten.SelectMany(k => _blocksBySensor[k]).Distinct());
        }
    }

    // Caller holds _gate.
    private List<BlockChanged> Reevaluate(IEnumerable<string> blockIds) {
        List<BlockChanged> changes = [];
        foreach (var id in blockIds) {
            var state = StateOf(_sensorsByBlock[id]);
            var last = _published.TryGetValue(id, out var v) ? v : (bool?)null;
            if (last == state) continue;
            if (state is { } known) _published[id] = known;
            else _published.Remove(id);
            changes.Add(new BlockChanged(id, state));
        }
        return changes;
    }

    private bool? StateOf(List<(string Connection, int Number)> sensors) {
        var allKnown = true;
        foreach (var s in sensors) {
            if (!_active.TryGetValue(s, out var active)) allKnown = false;
            else if (active) return true;
        }
        return allKnown ? false : null;
    }
}
