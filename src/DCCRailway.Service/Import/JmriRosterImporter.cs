using System.Xml;
using System.Xml.Linq;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// A JMRI <c>roster.xml</c> (<c>jmri-roster</c>): one loco per <c>locomotive</c>, with its address, road, owner, function labels
/// and roster groups (as tags). Locos name no connection when the layout has a default throttle connection; else the one asked for, or the only one. Functions the
/// checker would refuse are left out and said; pictures are not imported (their paths are on the JMRI computer). A DTD (old
/// rosters have one) is ignored and never read, so no entity it declares is expanded or fetched.
/// </summary>
public sealed class JmriRosterImporter : IImporter {
    private const string Prefix = "not a JMRI roster";

    public string Format => Importers.JmriRoster;

    public Api.ImportProposal Propose(Stream file, RailwayConfig config, string? connection) {
        var doc = Read(file);
        var roster = doc.Root is { Name.LocalName: "roster-config" } root && root.Element("roster") is { } r
            ? r
            : throw new ImportFormatException($"{Prefix}: it has no <roster> list");
        var conn = ConnectionFor(config, connection);
        var planner = new ImportPlanner(config);
        var skipped = new List<Api.ImportSkipped>();
        var notices = new List<Api.ImportNotice>();

        foreach (var loco in roster.Elements("locomotive")) {
            var id = ((string?)loco.Attribute("id"))?.Trim() ?? "";
            if (id.Length == 0) continue;

            var (address, isLong) = AddressOf(loco);
            void Notice(string text) => notices.Add(new Api.ImportNotice($"loco '{id}': {text}", ConfigKind.Locos, [id]));
            if (address != EntityResolver.NoLocoAddress && address is < EntityResolver.MinLocoAddress or > EntityResolver.MaxLocoAddress) {
                skipped.Add(new Api.ImportSkipped(ConfigKind.Locos, id, null, $"its DCC address {address} is not 1 to 9999"));
                continue;
            }
            if (address == EntityResolver.NoLocoAddress) Notice("has no DCC address (0): imported, but it cannot be driven until it has one");
            var functions = FunctionsOf(loco, Notice);
            var tags = TagsOf(loco);
            if (Text(loco, "imageFilePath") is not null) Notice("its picture was not imported; add it on the loco's page");

            var note = Text(loco, "comment") ?? Blank($"{Text(loco, "mfg")} {Text(loco, "model")}".Trim());
            var proposed = new LocoConfig(id, address, conn, isLong) {
                Road = Text(loco, "roadName"), RoadNumber = Text(loco, "roadNumber"), Owner = Text(loco, "owner"),
                Functions = functions, Tags = tags, Note = note
            };
            planner.Offer(ConfigKind.Locos, proposed, Merge, id, null, null, address.ToString());
        }
        return planner.Build(Format, skipped, notices);
    }

    /// <summary>
    /// The existing loco with the roster's fields replaced, keeping what the user added: a note; tags (the roster's are added);
    /// functions the roster does not label, and each labelled one's momentary choice and icon (the roster gives the label). A
    /// roster label another of the user's functions already uses is left to the user's.
    /// </summary>
    private static LocoConfig Merge(LocoConfig old, LocoConfig p) => old with {
        Address = p.Address, Long = p.Long, Road = p.Road ?? old.Road, RoadNumber = p.RoadNumber ?? old.RoadNumber, Owner = p.Owner ?? old.Owner,
        Note = old.Note ?? p.Note,
        Tags = MergeTags(old.Tags, p.Tags),
        Functions = MergeFunctions(old.Functions, p.Functions)
    };

    private static IReadOnlyList<string>? MergeTags(IReadOnlyList<string>? old, IReadOnlyList<string>? roster) {
        var tags = new List<string>(old ?? []);
        foreach (var t in roster ?? []) if (!tags.Contains(t, StringComparer.OrdinalIgnoreCase)) tags.Add(t);
        return tags.Count > 0 ? tags : null;
    }

    private static IReadOnlyList<LocoFunction>? MergeFunctions(IReadOnlyList<LocoFunction>? old, IReadOnlyList<LocoFunction>? roster) {
        var byNumber = (old ?? []).ToDictionary(f => f.Number);
        foreach (var f in roster ?? []) {
            var clash = byNumber.Values.Any(o => o.Number != f.Number && string.Equals(o.Label.Trim(), f.Label, StringComparison.OrdinalIgnoreCase));
            if (clash) continue;
            byNumber[f.Number] = byNumber.TryGetValue(f.Number, out var mine) ? mine with { Label = f.Label } : f;
        }
        return byNumber.Count > 0 ? [.. byNumber.Values.OrderBy(f => f.Number)] : null;
    }

    /// <summary>
    /// The connection imported locos name: none when the layout has a default throttle connection (it drives them); else the one
    /// asked for (an unknown one is refused), or the only one. With several and none asked for, none.
    /// </summary>
    private static string? ConnectionFor(RailwayConfig config, string? requested) {
        if (config.DefaultThrottleConnection is not null) return null;
        if (requested is not null) return ImportConnection.Resolve(config, requested);
        return config.Connections.Count == 1 ? config.Connections[0].Id : null;
    }

    private static (int Address, bool Long) AddressOf(XElement loco) {
        if (loco.Element("locoaddress")?.Element("dcclocoaddress") is { } dcc && int.TryParse((string?)dcc.Attribute("number"), out var n)) {
            return (n, string.Equals((string?)dcc.Attribute("longaddress"), "yes", StringComparison.OrdinalIgnoreCase));
        }
        var a = int.TryParse((string?)loco.Attribute("dccAddress"), out var d) ? d : 0;
        return (a, a >= 128);
    }

    private static IReadOnlyList<LocoFunction>? FunctionsOf(XElement loco, Action<string> notice) {
        var kept = new List<LocoFunction>();
        foreach (var f in loco.Element("functionlabels")?.Elements("functionlabel") ?? []) {
            var label = f.Value.Trim();
            if (label.Length == 0 || !int.TryParse((string?)f.Attribute("num"), out var number)) continue;
            if (number > 28) { notice($"function {number} left out: functions go up to 28"); continue; }
            if (label.All(char.IsAsciiDigit)) { notice($"function {number} left out: its label '{label}' is a number"); continue; }
            if (kept.FirstOrDefault(k => string.Equals(k.Label, label, StringComparison.OrdinalIgnoreCase)) is { } same) {
                notice($"function {number} left out: its label '{label}' is already function {same.Number}");
                continue;
            }
            if (number < 0) continue;
            kept.Add(new LocoFunction(number, label, string.Equals((string?)f.Attribute("lockable"), "false", StringComparison.OrdinalIgnoreCase)));
        }
        return kept.Count > 0 ? kept : null;
    }

    private static IReadOnlyList<string>? TagsOf(XElement loco) {
        const string group = "RosterGroup:";
        var tags = new List<string>();
        foreach (var pair in loco.Element("attributepairs")?.Elements("keyvaluepair") ?? []) {
            var key = pair.Element("key")?.Value ?? "";
            if (!key.StartsWith(group, StringComparison.Ordinal) || !string.Equals(pair.Element("value")?.Value.Trim(), "yes", StringComparison.OrdinalIgnoreCase)) continue;
            var tag = key[group.Length..].Trim();
            if (tag.Length > 0 && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) tags.Add(tag);
        }
        return tags.Count > 0 ? tags : null;
    }

    private static string? Text(XElement e, string attribute) => Blank(((string?)e.Attribute(attribute))?.Trim());

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static XDocument Read(Stream file) {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        try {
            using var reader = XmlReader.Create(file, settings);
            return XDocument.Load(reader);
        } catch (XmlException ex) {
            throw new ImportFormatException($"{Prefix}: {ex.Message}");
        }
    }
}
