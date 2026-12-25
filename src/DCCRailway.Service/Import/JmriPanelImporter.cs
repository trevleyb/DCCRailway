using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// A JMRI panel file (<c>jmri-panel</c>), the <c>&lt;layout-config&gt;</c> JMRI stores its tables and panels in. Turnouts, sensors
/// and lights on the layout's hardware are proposed on the chosen connection, by JMRI system name, as the DCCPanelController
/// import does (that file is made from this one, so the two give the same items); ones internal to JMRI are skipped. An NCE
/// sensor ("NS") becomes its AIU cab and pin. Blocks keep their detector, and routes their turnouts, found by system or user
/// name. Signal masts become signals (see JmriPanelSignals.cs). Each Layout Editor drawing becomes a panel (see the other part of
/// this class). The file may come as a zip with the signal system's appearance files (the Import page sends one when they are
/// added; a zip of the JMRI profile folder works too). A DTD is ignored and never read.
/// </summary>
public sealed partial class JmriPanelImporter : IImporter {
    public const string Prefix = "not a JMRI panel file";
    public const string WholeLayoutNotice = "is the whole layout: choose it as the whole-layout drawing in Plan settings";
    public const string NoTurnoutsReason = "none of its turnouts could be imported";
    private const string NoAddressReason = "it has no DCC address";
    public const string ListedTwiceReason = "the file lists it twice: the first is imported";
    public const string NoFileNameReason = "its name has no letter or digit to name its panel file";
    public const string SameFileReason = "another drawing's name gives the same panel file: the first is imported";

    public string Format => Importers.JmriPanel;

    /// <summary>The most a zip may unpack to: a JMRI profile folder is far smaller.</summary>
    private const long MostUnzipped = 200_000_000;

    public ImportProposal Propose(Stream file, RailwayConfig config, string? connection) {
        var (document, appearances) = Unpack(file);
        var root = document.Root is { Name.LocalName: "layout-config" } r
            ? r
            : throw new ImportFormatException($"{Prefix}: it is not a JMRI <layout-config> document");

        var f = new JmriFile(root, config);
        var masts = PlanMasts(f);
        // A double-turnout head's turnouts are its lamps: by the names the heads give, their system names and addresses.
        var lampAddresses = new Dictionary<string, int>(StringComparer.Ordinal);
        var lampTurnouts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var named in masts.SelectMany(m => m.Heads).SelectMany(h => new[] { h.Green, h.Red }).OfType<string>()) {
            if (f.FileId(ConfigKind.Turnouts, named) is not { } id) continue;
            var m = SystemName().Match(id);
            if (!m.Success || m.Groups["type"].Value != "T" || !int.TryParse(m.Groups["n"].Value, out var address) || address < 1) continue;
            lampAddresses[named] = address;
            lampTurnouts.Add(id);
        }
        string? conn = null;
        string Conn() => conn ??= ImportConnection.Resolve(config, connection);

        // Sensors first, so blocks and turnouts know which of them are imported.
        foreach (var e in f.Once(ConfigKind.Sensors, f.Items("sensors", "sensor"))) {
            if (Hardware(e, 'S', ConfigKind.Sensors, f) is not { } number) continue;
            var (area, name) = NameParts.Split(e.User, number);
            var nce = e.Id.StartsWith("NS", StringComparison.Ordinal);
            var aiu = nce ? $"{number / 16 + 1}:{number % 16 + 1}" : null;
            var sensor = new SensorConfig(e.Id, Conn(), nce ? null : number, aiu) { Name = name, Area = area };
            f.Planner.Offer(ConfigKind.Sensors, sensor, ImportMerge.Sensor, e.Id, name, area, aiu ?? number.ToString());
            f.SensorIds.Add(e.Id);
        }

        var lostDetector = new List<string>();
        foreach (var (id, user, detector) in f.Blocks()) {
            var (area, name) = NameParts.Split(user, null);
            IReadOnlyList<string> sensors = [];
            if (detector is not null) {
                if (f.Resolve(ConfigKind.Sensors, detector) is { } s) sensors = [s];
                else lostDetector.Add(id);
            }
            f.Planner.Offer(ConfigKind.Blocks, new BlockConfig(id, sensors) { Name = name, Area = area }, ImportMerge.Block, id, name, area, null);
            f.BlockIds.Add(id);
        }
        if (lostDetector.Count > 0) f.Notices.Add(ImportMerge.LostDetectorNotice(lostDetector));

        var lamps = new List<string>();
        var twoSensors = new List<string>();
        var inverted = new List<string>();
        var lostFeedback = new List<string>();
        foreach (var e in f.Once(ConfigKind.Turnouts, f.Items("turnouts", "turnout"))) {
            if (lampTurnouts.Contains(e.Id)) {
                f.Skipped.Add(new ImportSkipped(ConfigKind.Turnouts, e.Id, e.User, LampTurnoutReason));
                continue;
            }
            if (Hardware(e, 'T', ConfigKind.Turnouts, f) is not { } address) continue;
            var (area, name) = NameParts.Split(e.User, address);
            var feedback = (string?)e.Element.Attribute("feedback");
            string? sensor = null;
            if (feedback == "ONESENSOR" && (string?)e.Element.Attribute("sensor1") is { } s1) {
                sensor = f.Resolve(ConfigKind.Sensors, s1);
                if (sensor is null) lostFeedback.Add(e.Id);
            }
            if (feedback == "TWOSENSOR") twoSensors.Add(e.Id);
            if (string.Equals((string?)e.Element.Attribute("inverted"), "true", StringComparison.OrdinalIgnoreCase)) inverted.Add(e.Id);
            var turnout = new TurnoutConfig(e.Id, Conn(), address, Startup: "none", Feedback: sensor) { Name = name, Area = area };
            f.Planner.Offer(ConfigKind.Turnouts, turnout, ImportMerge.Turnout, e.Id, name, area, address.ToString());
            f.TurnoutIds.Add(e.Id);
            if (ImportMerge.IsYardSignal(e.User)) lamps.Add(e.Id);
        }
        if (lamps.Count > 0) f.Notices.Add(ImportMerge.LampsNotice(lamps));
        if (twoSensors.Count > 0) {
            f.Notices.Add(new ImportNotice($"{twoSensors.Count} turnouts use two feedback sensors in JMRI: set their feedback on Accessories", ConfigKind.Turnouts, twoSensors));
        }
        if (lostFeedback.Count > 0) {
            f.Notices.Add(new ImportNotice($"{lostFeedback.Count} turnouts lose their feedback sensor, which is not imported: set it on Accessories",
                ConfigKind.Turnouts, lostFeedback));
        }
        if (inverted.Count > 0) {
            f.Notices.Add(new ImportNotice($"{inverted.Count} turnouts are inverted in JMRI: check which way they throw", ConfigKind.Turnouts, inverted));
        }

        foreach (var e in f.Once(ConfigKind.Lights, f.Items("lights", "light"))) {
            if (Hardware(e, 'L', ConfigKind.Lights, f) is not { } address) continue;
            var (area, name) = NameParts.Split(e.User, address);
            var light = new LightConfig(e.Id, Conn(), address) { Name = name, Area = area };
            f.Planner.Offer(ConfigKind.Lights, light, ImportMerge.Light, e.Id, name, area, address.ToString());
        }

        if (f.Systems.Count > 1) {
            f.Notices.Add(new ImportNotice(
                $"the file uses more than one hardware system ({string.Join(", ", f.Systems.Order(StringComparer.Ordinal))}): all are put on the one connection chosen, where their addresses can clash",
                ConfigKind.Turnouts, []));
        }

        ProposeRoutes(f);

        ProposeMasts(f, masts, appearances, Conn, lampAddresses);
        var stillTurnouts = config.Turnouts.Where(t => lampTurnouts.Contains(t.Id)).Select(t => t.Id).ToList();
        if (stillTurnouts.Count > 0) {
            f.Notices.Add(new ImportNotice($"{stillTurnouts.Count} turnouts in the layout light signal lamps now: remove them on Accessories",
                ConfigKind.Turnouts, stillTurnouts));
        }

        ProposeDrawings(f);

        return f.Planner.Build(Format, f.Skipped, f.Notices);
    }

    private static void ProposeRoutes(JmriFile f) {
        var dropped = 0;
        var droppedIn = new List<string>();
        var withSensors = new List<string>();
        foreach (var e in f.Once(ConfigKind.Routes, f.Items("routes", "route"))) {
            var turnouts = new List<RouteTurnout>();
            var lost = 0;
            foreach (var o in e.Element.Elements("routeOutputTurnout")) {
                var id = (string?)o.Attribute("systemName") is { } named ? f.Resolve(ConfigKind.Turnouts, named) : null;
                var position = ((string?)o.Attribute("state"))?.Trim().ToUpperInvariant() switch { "CLOSED" => "normal", "THROWN" => "thrown", _ => null };
                if (id is null || position is null) { lost++; continue; }
                if (turnouts.All(t => t.Turnout != id)) turnouts.Add(new RouteTurnout(id, position));
            }
            if (e.Element.Elements("routeOutputSensor").Any() || e.Element.Elements("routeSensor").Any()) withSensors.Add(e.Id);
            if (turnouts.Count == 0) {
                f.Skipped.Add(new ImportSkipped(ConfigKind.Routes, e.Id, e.User, NoTurnoutsReason));
                continue;
            }
            if (lost > 0) { dropped += lost; droppedIn.Add(e.Id); }
            var (area, name) = NameParts.Split(e.User, null);
            f.Planner.Offer(ConfigKind.Routes, new RouteConfig(e.Id, turnouts) { Name = name, Area = area }, ImportMerge.Route, e.Id, name, area, null);
        }
        if (dropped > 0) {
            f.Notices.Add(new ImportNotice(
                $"{dropped} turnouts left out of {droppedIn.Count} routes: they are not imported, or JMRI sets them to neither closed nor thrown",
                ConfigKind.Routes, droppedIn));
        }
        if (withSensors.Count > 0) {
            f.Notices.Add(new ImportNotice($"{withSensors.Count} routes also set or are set by sensors in JMRI: that part was not imported", ConfigKind.Routes, withSensors));
        }
    }

    /// <summary>The DCC number of a turnout, sensor or light (<paramref name="type"/> T, S or L) on the layout's hardware; null (and skipped) for an internal or unnumbered one.</summary>
    private static int? Hardware(Entry e, char type, ConfigKind kind, JmriFile f) {
        if (e.Id.StartsWith('I')) { f.Skipped.Add(new(kind, e.Id, e.User, DccPanelImporter.InternalReason)); return null; }
        var m = SystemName().Match(e.Id);
        if (!m.Success || m.Groups["type"].Value[0] != type || !int.TryParse(m.Groups["n"].Value, out var n) || n < 1) {
            f.Skipped.Add(new(kind, e.Id, e.User, NoAddressReason));
            return null;
        }
        f.Systems.Add(m.Groups["system"].Value);
        return n;
    }

    /// <summary>
    /// The panel file and the appearance files that came with it. A zip (as the Import page sends, or of a JMRI profile folder)
    /// holds the panel file, the <c>&lt;layout-config&gt;</c> nearest its top, and appearance files by
    /// "{system folder}/{type}", or "/{type}" when not in a folder; anything else is the panel file alone.
    /// </summary>
    private static (XDocument Panel, Dictionary<string, Appearances> Appearances) Unpack(Stream file) {
        using var buffer = new MemoryStream();
        file.CopyTo(buffer);
        buffer.Position = 0;
        var head = buffer.Length >= 4 ? buffer.GetBuffer()[..4] : [];
        if (head is not [0x50, 0x4B, 0x03, 0x04]) return (Read(buffer), []);

        ZipArchive zip;
        try {
            zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true);
        } catch (InvalidDataException ex) {
            throw new ImportFormatException($"{Prefix}: the zip cannot be read: {ex.Message}");
        }
        using (zip) {
            var appearances = new Dictionary<string, Appearances>(StringComparer.Ordinal);
            var panels = new List<(int Depth, string Path, XDocument Doc)>();
            long total = 0;
            foreach (var entry in zip.Entries) {
                if (!entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                total += entry.Length;
                if (total > MostUnzipped) throw new ImportFormatException($"{Prefix}: the zip unpacks to more than 200 MB");
                var parts = entry.FullName.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var name = parts[^1];
                var appearance = AppearanceFile().Match(name);
                var panelLike = !appearance.Success && !name.StartsWith("._", StringComparison.Ordinal);
                if (!appearance.Success && !panelLike) continue;
                XDocument doc;
                try {
                    using var s = entry.Open();
                    doc = Read(s);
                } catch (ImportFormatException) {
                    continue; // not XML JMRI wrote: another file of the profile
                }
                if (appearance.Success) {
                    if (ReadAppearances(doc) is { } table) appearances.TryAdd($"{(parts.Length > 1 ? parts[^2] : "")}/{appearance.Groups["type"].Value}", table);
                } else if (doc.Root?.Name.LocalName == "layout-config") {
                    panels.Add((parts.Length, entry.FullName, doc));
                }
            }
            if (panels.Count == 0) throw new ImportFormatException($"{Prefix}: the zip has no panel file (a JMRI <layout-config> document)");
            var top = panels.Min(p => p.Depth);
            var nearest = panels.Where(p => p.Depth == top).ToList();
            var panel = nearest.Count == 1 ? nearest[0]
                : nearest.Where(p => p.Path.EndsWith("/panel.xml", StringComparison.OrdinalIgnoreCase) || p.Path == "panel.xml").ToList() is [var one] ? one
                : throw new ImportFormatException($"{Prefix}: the zip has more than one panel file: {string.Join(", ", nearest.Select(p => p.Path))}");
            return (panel.Doc, appearances);
        }
    }

    private static XDocument Read(Stream file) {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        try {
            using var reader = XmlReader.Create(file, settings);
            return XDocument.Load(reader);
        } catch (XmlException ex) {
            throw new ImportFormatException($"{Prefix}: {ex.Message}");
        }
    }

    /// <summary>One named JMRI item: its system name (the id), its user name and its element.</summary>
    private sealed record Entry(string Id, string? User, XElement Element) {
        public static Entry? Of(XElement e) {
            var id = (e.Element("systemName")?.Value ?? (string?)e.Attribute("systemName"))?.Trim();
            if (string.IsNullOrEmpty(id)) return null;
            var user = (e.Element("userName")?.Value ?? (string?)e.Attribute("userName"))?.Trim();
            return new Entry(id, string.IsNullOrEmpty(user) ? null : user, e);
        }
    }

    /// <summary>
    /// What one import of one file knows: the proposal being built, the ids of each kind in the layout or the batch, and the
    /// file's names. The importer is shared, so this lives for one <see cref="Propose"/> call.
    /// </summary>
    private sealed class JmriFile {
        private readonly XElement _root;

        public XElement Root => _root;
        private readonly Dictionary<ConfigKind, Dictionary<string, string>> _bySystem = [];
        private readonly Dictionary<ConfigKind, Dictionary<string, string?>> _byUser = []; // null: more than one item has the name

        public JmriFile(XElement root, RailwayConfig config) {
            _root = root;
            Config = config;
            Planner = new ImportPlanner(config);
            SensorIds = config.Sensors.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            TurnoutIds = config.Turnouts.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            BlockIds = config.Blocks.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            Index(ConfigKind.Sensors, Items("sensors", "sensor"));
            Index(ConfigKind.Turnouts, Items("turnouts", "turnout"));
            Index(ConfigKind.Blocks, Items("blocks", "block"));
        }

        public RailwayConfig Config { get; }
        public ImportPlanner Planner { get; }
        public List<ImportSkipped> Skipped { get; } = [];
        public List<ImportNotice> Notices { get; } = [];
        public HashSet<string> SensorIds { get; }
        public HashSet<string> TurnoutIds { get; }
        public HashSet<string> BlockIds { get; }

        /// <summary>The hardware systems the file's items are on (the letters before T, S or L: "N", "L").</summary>
        public HashSet<string> Systems { get; } = new(StringComparer.Ordinal);

        /// <summary>Each system name once, the first time the file lists it; a later one is skipped, said why.</summary>
        public IEnumerable<Entry> Once(ConfigKind kind, IEnumerable<Entry> entries) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries) {
                if (seen.Add(e.Id)) yield return e;
                else Skipped.Add(new ImportSkipped(kind, e.Id, e.User, ListedTwiceReason));
            }
        }

        public IEnumerable<Entry> Items(string list, string item) =>
            _root.Elements(list).SelectMany(l => l.Elements(item)).Select(Entry.Of).OfType<Entry>();

        /// <summary>The file's blocks, each once (JMRI lists a block twice: once named, once with its paths), in file order.</summary>
        public IEnumerable<(string Id, string? User, string? Detector)> Blocks() {
            var seen = new Dictionary<string, (string? User, string? Detector)>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var e in Items("blocks", "block")) {
                var detector = e.Element.Element("occupancysensor")?.Value.Trim();
                if (string.IsNullOrEmpty(detector)) detector = null;
                if (!seen.TryGetValue(e.Id, out var had)) { order.Add(e.Id); had = (null, null); }
                seen[e.Id] = (had.User ?? e.User, had.Detector ?? detector);
            }
            return order.Select(id => (id, seen[id].User, seen[id].Detector));
        }

        /// <summary>
        /// The id of the <paramref name="kind"/> item <paramref name="name"/> means, if the layout has it or the batch adds it: a
        /// system name first, then a user name (one that several items share means none), then an id the layout already has.
        /// </summary>
        public string? Resolve(ConfigKind kind, string name) {
            var text = name.Trim();
            if (text.Length == 0) return null;
            var known = kind switch { ConfigKind.Sensors => SensorIds, ConfigKind.Turnouts => TurnoutIds, ConfigKind.Blocks => BlockIds, _ => null };
            if (known is null) return null;
            string? id = null;
            if (_bySystem.TryGetValue(kind, out var sys) && sys.TryGetValue(text, out var s)) id = s;
            else if (_byUser.TryGetValue(kind, out var users) && users.TryGetValue(text, out var u)) id = u;
            else id = text;
            return id is not null && known.Contains(id) ? id : null;
        }

        /// <summary>The file's system name for the <paramref name="kind"/> item <paramref name="name"/> means (a system name, or a user name only one item has), imported or not.</summary>
        public string? FileId(ConfigKind kind, string name) {
            var text = name.Trim();
            if (_bySystem.TryGetValue(kind, out var sys) && sys.TryGetValue(text, out var s)) return s;
            return _byUser.TryGetValue(kind, out var users) && users.TryGetValue(text, out var u) ? u : null;
        }

        private void Index(ConfigKind kind, IEnumerable<Entry> entries) {
            var sys = _bySystem[kind] = new Dictionary<string, string>(StringComparer.Ordinal);
            var users = _byUser[kind] = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var e in entries) {
                sys[e.Id] = e.Id;
                if (e.User is not { } user) continue;
                users[user] = users.TryGetValue(user, out var had) && had != e.Id ? null : e.Id;
            }
        }
    }

    [GeneratedRegex(@"^appearance-(?<type>[^.]+)\.xml$", RegexOptions.IgnoreCase)]
    private static partial Regex AppearanceFile();

    [GeneratedRegex(@"^(?<system>[A-HJ-Z][A-Z0-9]*?)(?<type>[TSL])(?<n>\d+)$")]
    private static partial Regex SystemName();
}
