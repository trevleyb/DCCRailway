using System.Text.Json;
using System.Text.RegularExpressions;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// A DCCPanelController file (<c>dcc-panel</c>): one JSON document with <c>Turnouts</c>, <c>Lights</c>, <c>Sensors</c>,
/// <c>Blocks</c>, <c>Signals</c> and <c>Routes</c>, each entry a JMRI system name (<c>Id</c>), a <c>Name</c> and a
/// <c>DccAddress</c>. Turnouts, lights and sensors on the layout's hardware are proposed on the chosen connection; ones internal
/// to JMRI (an id starting "I") are skipped. An NCE sensor ("NS") becomes its AIU cab and pin. Blocks keep their sensor when it
/// is imported or already there. Signals and routes are skipped: the file has no heads or signal system for a signal, and no
/// turnouts for a route. Its panels become panels (see the other part of this class).
/// </summary>
public sealed partial class DccPanelImporter : IImporter {
    public const string InternalReason = "it is internal to JMRI: nothing on the layout answers it";
    public const string SignalReason = "the file has no signal system or heads for it: add it on Accessories, under Signals";
    public const string RouteReason = "the file names the route but not its turnouts: add it on Routes";
    private const string NoAddressReason = "it has no DCC address";
    private const string Prefix = "not a DCCPanelController file";

    private static readonly string[] Lists = ["Turnouts", "Blocks", "Sensors", "Signals", "Lights", "Routes", "Panels"];

    public string Format => Importers.DccPanel;

    public ImportProposal Propose(Stream file, RailwayConfig config, string? connection) {
        using var doc = Read(file);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !Lists.Any(l => root.TryGetProperty(l, out var v) && v.ValueKind == JsonValueKind.Array)) {
            throw new ImportFormatException($"{Prefix}: it lists no turnouts, blocks, sensors, signals, lights, routes or panels");
        }

        var planner = new ImportPlanner(config);
        var skipped = new List<ImportSkipped>();
        var notices = new List<ImportNotice>();
        string? conn = null;
        string Conn() => conn ??= ImportConnection.Resolve(config, connection);

        // Sensors first, so a block knows which of them are imported.
        var sensorIds = config.Sensors.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var e in Entries(root, "Sensors")) {
            if (e.Internal) { skipped.Add(new(ConfigKind.Sensors, e.Id, e.RawName, InternalReason)); continue; }
            if (e.Address < 0) { skipped.Add(new(ConfigKind.Sensors, e.Id, e.RawName, NoAddressReason)); continue; }
            var (area, name) = NameParts.Split(e.RawName, e.Address);
            var nce = e.Id.StartsWith("NS", StringComparison.Ordinal);
            var aiu = nce ? $"{e.Address / 16 + 1}:{e.Address % 16 + 1}" : null;
            var sensor = new SensorConfig(e.Id, Conn(), nce ? null : e.Address, aiu) { Name = name, Area = area };
            planner.Offer(ConfigKind.Sensors, sensor,
                (old, p) => old with { Connection = p.Connection, Number = p.Number, Aiu = p.Aiu, Name = p.Name, Area = p.Area },
                e.Id, name, area, aiu ?? e.Address.ToString());
            sensorIds.Add(e.Id);
        }

        var blockIds = config.Blocks.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var lostDetector = new List<string>();
        foreach (var e in Entries(root, "Blocks")) {
            var (area, name) = NameParts.Split(e.RawName, null);
            var sensor = e.Element.TryGetProperty("Sensor", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()!.Trim() : "";
            IReadOnlyList<string> sensors = [];
            if (sensor.Length > 0) {
                if (sensorIds.Contains(sensor)) sensors = [sensor];
                else lostDetector.Add(e.Id);
            }
            var block = new BlockConfig(e.Id, sensors) { Name = name, Area = area };
            blockIds.Add(e.Id);
            // A detector the file does not give is kept: the user may have assigned one since the last import.
            planner.Offer(ConfigKind.Blocks, block, (old, p) => old with { Sensors = p.Sensors.Count > 0 ? p.Sensors : old.Sensors, Name = p.Name, Area = p.Area },
                e.Id, name, area, null);
        }
        if (lostDetector.Count > 0) {
            notices.Add(new ImportNotice(lostDetector.Count == 1
                ? "1 block lost its detector: its sensor was not imported"
                : $"{lostDetector.Count} blocks lost their detector: their sensors were not imported", ConfigKind.Blocks, lostDetector));
        }

        var turnoutIds = config.Turnouts.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var lamps = new List<string>();
        foreach (var e in Entries(root, "Turnouts")) {
            if (Hardware(e, ConfigKind.Turnouts, skipped) is not { } address) continue;
            var (area, name) = NameParts.Split(e.RawName, address);
            var turnout = new TurnoutConfig(e.Id, Conn(), address, Startup: "none") { Name = name, Area = area };
            planner.Offer(ConfigKind.Turnouts, turnout,
                (old, p) => old with { Connection = p.Connection, Address = p.Address, Name = p.Name, Area = p.Area },
                e.Id, name, area, address.ToString());
            turnoutIds.Add(e.Id);
            if (YardSignal().IsMatch(e.RawName ?? "")) lamps.Add(e.Id);
        }
        if (lamps.Count > 0) notices.Add(new ImportNotice($"{lamps.Count} turnouts named Yard Signal look like signal lamps", ConfigKind.Turnouts, lamps));

        foreach (var e in Entries(root, "Lights")) {
            if (Hardware(e, ConfigKind.Lights, skipped) is not { } address) continue;
            var (area, name) = NameParts.Split(e.RawName, address);
            var light = new LightConfig(e.Id, Conn(), address) { Name = name, Area = area };
            planner.Offer(ConfigKind.Lights, light,
                (old, p) => old with { Connection = p.Connection, Address = p.Address, Name = p.Name, Area = p.Area },
                e.Id, name, area, address.ToString());
        }

        foreach (var e in Entries(root, "Signals")) skipped.Add(new(ConfigKind.Signals, e.Id, e.RawName, SignalReason));
        foreach (var e in Entries(root, "Routes")) skipped.Add(new(ConfigKind.Routes, e.Id, e.RawName, RouteReason));

        ProposePanels(root, planner, notices, turnoutIds, blockIds);

        return planner.Build(Format, skipped, notices);
    }

    /// <summary>The address of a turnout or light the layout's hardware answers; null (and skipped) for an internal or unaddressed one.</summary>
    private static int? Hardware(Entry e, ConfigKind kind, List<ImportSkipped> skipped) {
        if (e.Internal) { skipped.Add(new(kind, e.Id, e.RawName, InternalReason)); return null; }
        if (e.Address < 1) { skipped.Add(new(kind, e.Id, e.RawName, NoAddressReason)); return null; }
        return e.Address;
    }

    private static JsonDocument Read(Stream file) {
        try {
            return JsonDocument.Parse(file, new JsonDocumentOptions { AllowTrailingCommas = true });
        } catch (JsonException ex) {
            throw new ImportFormatException($"{Prefix}: {ex.Message}");
        }
    }

    private sealed record Entry(string Id, string? RawName, int Address, JsonElement Element) {
        public bool Internal => Id.StartsWith('I');
    }

    private static IEnumerable<Entry> Entries(JsonElement root, string list) {
        if (!root.TryGetProperty(list, out var items) || items.ValueKind != JsonValueKind.Array) yield break;
        foreach (var e in items.EnumerateArray()) {
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString()!.Trim() is not { Length: > 0 } text) continue;
            var name = e.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var address = e.TryGetProperty("DccAddress", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out var v) ? v : -1;
            yield return new Entry(text, name, address, e);
        }
    }

    [GeneratedRegex(@"yard[\s-]*signal", RegexOptions.IgnoreCase)]
    private static partial Regex YardSignal();
}
