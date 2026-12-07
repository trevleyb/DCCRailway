using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Signals;

namespace DCCRailway.Service.Config;

public static class ConfigValidator {
    public const string AspectDecoder = "aspect-decoder";
    public const string LampOutputs = "lamp-outputs";

    /// <param name="signalDrivers">Known signal drivers; null for just the built-ins. Aspect mappings are only checked for built-ins.</param>
    public static IReadOnlyList<string> Validate(RailwayConfig c, ConnectionPluginRegistry plugins, SignalDriverRegistry? signalDrivers = null) {
        var errors = new List<string>();

        var connections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var conn in c.Connections) {
            if (!connections.Add(conn.Name)) errors.Add($"duplicate connection name '{conn.Name}'");
            if (!plugins.TryGet(conn.Plugin, out _)) errors.Add($"connection '{conn.Name}': unknown plugin '{conn.Plugin}'");
        }

        if (c.DefaultThrottleConnection is { } d && !connections.Contains(d)) {
            errors.Add($"defaultThrottleConnection: unknown connection '{d}'");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        void CheckId(string id) {
            if (!ids.Add(id)) errors.Add($"duplicate id '{id}'");
        }
        void CheckConnection(string kind, string id, string? conn) {
            if (conn is not null && !connections.Contains(conn)) errors.Add($"{kind} '{id}': unknown connection '{conn}'");
        }

        foreach (var l in c.Locos) { CheckId(l.Id); CheckConnection("loco", l.Id, l.Connection); }
        foreach (var t in c.Turnouts) { CheckId(t.Id); CheckConnection("turnout", t.Id, t.Connection); }
        foreach (var l in c.Lights) { CheckId(l.Id); CheckConnection("light", l.Id, l.Connection); }
        foreach (var s in c.Sensors) { CheckId(s.Id); CheckConnection("sensor", s.Id, s.Connection); }
        foreach (var b in c.Blocks) CheckId(b.Id);
        foreach (var m in c.Signals) CheckId(m.Id);

        var sensorIds = c.Sensors.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var b in c.Blocks) {
            foreach (var s in b.Sensors) {
                if (!sensorIds.Contains(s)) errors.Add($"block '{b.Id}': unknown sensor '{s}'");
            }
        }

        var systems = c.SignalSystems.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var mast in c.Signals) {
            systems.TryGetValue(mast.System, out var system);
            if (system is null) errors.Add($"signal '{mast.Id}': unknown system '{mast.System}'");

            foreach (var head in mast.Heads) {
                CheckConnection("signal", mast.Id, head.Connection);
                var builtIn = string.Equals(head.Driver, AspectDecoder, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(head.Driver, LampOutputs, StringComparison.OrdinalIgnoreCase);
                if (!(signalDrivers?.Contains(head.Driver) ?? builtIn)) {
                    errors.Add($"signal '{mast.Id}' head '{head.Name}': unknown driver '{head.Driver}'");
                    continue;
                }
                if (system is null || !builtIn) continue;

                foreach (var (aspect, heads) in system.Aspects) {
                    if (string.Equals(head.Driver, AspectDecoder, StringComparison.OrdinalIgnoreCase)) {
                        if (head.Aspects is null || !head.Aspects.ContainsKey(aspect)) {
                            errors.Add($"signal '{mast.Id}' head '{head.Name}': no mapping for aspect '{aspect}'");
                        }
                    } else if (heads.TryGetValue(head.Name, out var lampStates)
                               && lampStates.Keys.Any(lamp => head.Lamps is null || !head.Lamps.ContainsKey(lamp))) {
                        errors.Add($"signal '{mast.Id}' head '{head.Name}': no mapping for aspect '{aspect}'");
                    }
                }
            }
        }

        return errors;
    }
}
