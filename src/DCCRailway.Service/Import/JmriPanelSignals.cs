using System.Text.RegularExpressions;
using System.Xml.Linq;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// The signal masts of a JMRI panel file. A signal-head mast (<c>IF$shsm:{system}:{type}(head)(head)…</c>) becomes a signal with
/// a head per JMRI head: a DCC head ("NH$301") an aspect decoder on its address, sending for each aspect the number the head
/// gives the colour that aspect shows it; a double-turnout head lamp outputs, its green and red turnouts the lamps (and no longer
/// turnouts). A virtual mast becomes a signal with no heads. Each mast type of a signal system becomes a signal system
/// (<c>chelsea-and-balmain-double</c>), its aspects from the system's <c>appearance-{type}.xml</c> when that came with the file,
/// else a basic Stop, Approach and Clear. Signal mast logic is not imported.
/// </summary>
public sealed partial class JmriPanelImporter {
    public const string LampTurnoutReason = "it lights a lamp of a signal head: imported as part of that signal";
    public const string OtherMastReason = "this kind of JMRI mast is not imported: add it on Accessories, under Signals";
    private const string NoNameReason = "its system name does not say its signal system, type and heads";

    /// <summary>One mast type's aspects: aspect → the colour each head shows ("red", "flashyellow", "dark"), in head order.</summary>
    private sealed record Appearances(string Name, IReadOnlyList<(string Aspect, IReadOnlyList<string> Shows)> Aspects);

    /// <summary>A JMRI signal head: a DCC one (its address and colour → number) or a double-turnout one (its two turnouts' names).</summary>
    private sealed record Head(string Id, int? Address, IReadOnlyDictionary<string, int>? Numbers, string? Green, string? Red, string Kind);

    /// <summary>A mast to import, worked out before the turnouts so a lamp's turnouts are left out of them.</summary>
    private sealed record PlannedMast(Entry Entry, string System, string Type, IReadOnlyList<Head> Heads);

    private static readonly Dictionary<string, string> Defines = new(StringComparer.Ordinal) {
        ["SignalHeadStateDark"] = "dark", ["SignalHeadStateRed"] = "red", ["SignalHeadStateYellow"] = "yellow",
        ["SignalHeadStateGreen"] = "green", ["SignalHeadStateLunar"] = "lunar", ["SignalHeadStateFlashingRed"] = "flashred",
        ["SignalHeadStateFlashingYellow"] = "flashyellow", ["SignalHeadStateFlashingGreen"] = "flashgreen",
        ["SignalHeadStateFlashingLunar"] = "flashlunar"
    };

    /// <summary>The file's heads by system and user name.</summary>
    private static Dictionary<string, Head> Heads(XElement root) {
        var heads = new Dictionary<string, Head>(StringComparer.Ordinal);
        foreach (var e in root.Elements("signalheads").SelectMany(l => l.Elements("signalhead")).Select(Entry.Of).OfType<Entry>()) {
            var kind = ((string?)e.Element.Attribute("class"))?.Split('.')[^1] ?? "";
            Head head;
            if (kind.StartsWith("DccSignalHead", StringComparison.Ordinal)) {
                var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var a in e.Element.Elements("aspect")) {
                    if (Defines.TryGetValue((string?)a.Attribute("defines") ?? "", out var colour) && int.TryParse(a.Element("number")?.Value.Trim(), out var n))
                        numbers[colour] = n;
                }
                var m = HeadAddress().Match(e.Id);
                head = new Head(e.User ?? e.Id, m.Success ? int.Parse(m.Groups["n"].Value) : null, numbers, null, null, kind);
            } else if (kind.StartsWith("DoubleTurnoutSignalHead", StringComparison.Ordinal)) {
                string? Named(string which) => e.Element.Elements("turnoutname").FirstOrDefault(t => (string?)t.Attribute("defines") == which)?.Value.Trim();
                head = new Head(e.User ?? e.Id, null, null, Named("green"), Named("red"), kind);
            } else {
                head = new Head(e.User ?? e.Id, null, null, null, null, kind);
            }
            heads.TryAdd(e.Id, head);
            if (e.User is { } user) heads.TryAdd(user, head);
        }
        return heads;
    }

    /// <summary>The masts that can be imported, each once; the rest skipped, said why.</summary>
    private static List<PlannedMast> PlanMasts(JmriFile f) {
        var heads = Heads(f.Root);
        var planned = new List<PlannedMast>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in f.Root.Elements("signalmasts").SelectMany(l => l.Elements())
                           .Where(x => x.Name.LocalName.EndsWith("signalmast", StringComparison.OrdinalIgnoreCase)).Select(Entry.Of).OfType<Entry>()) {
            if (!seen.Add(e.Id)) { f.Skipped.Add(new(ConfigKind.Signals, e.Id, e.User, ListedTwiceReason)); continue; }
            var m = MastName().Match(e.Id);
            if (!m.Success) {
                f.Skipped.Add(new(ConfigKind.Signals, e.Id, e.User, e.Id.StartsWith("IF$", StringComparison.Ordinal) ? OtherMastReason : NoNameReason));
                continue;
            }
            var virtualMast = m.Groups["kind"].Value == "vsm";
            var mastHeads = new List<Head>();
            string? why = null;
            if (!virtualMast) {
                foreach (Capture c in m.Groups["head"].Captures) {
                    if (!heads.TryGetValue(c.Value.Trim(), out var head)) { why = $"its head {c.Value.Trim()} is not in the file"; break; }
                    if (head.Numbers is null && head.Green is null) { why = $"its head {head.Id} is a kind of head JMRI calls {head.Kind}, which is not imported"; break; }
                    if (head.Numbers is not null && head.Address is null) { why = $"its head {head.Id} has no DCC address"; break; }
                    mastHeads.Add(head);
                }
                if (why is null && mastHeads.Count == 0) why = "it has no heads";
            }
            if (why is not null) { f.Skipped.Add(new(ConfigKind.Signals, e.Id, e.User, why)); continue; }
            planned.Add(new PlannedMast(e, m.Groups["system"].Value, m.Groups["type"].Value, mastHeads));
        }
        return planned;
    }

    /// <summary>
    /// Proposes the systems and masts planned. <paramref name="appearances"/> holds each (system, type)'s appearance file, by
    /// "{system}/{type}" or, for a file that came without its folder, "/{type}".
    /// </summary>
    private static void ProposeMasts(JmriFile f, List<PlannedMast> planned, IReadOnlyDictionary<string, Appearances> appearances, Func<string> conn,
                                     IReadOnlyDictionary<string, int> lampAddresses) {
        var basic = new List<string>();
        var basicSystems = new SortedSet<string>(StringComparer.Ordinal);
        var systems = new Dictionary<string, (Appearances Table, bool Basic, int Heads, HashSet<int> LampHeads)>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var masts = new List<(PlannedMast Mast, string Id, string System)>();

        foreach (var p in planned) {
            var systemId = $"{Slug(p.System)}-{Slug(p.Type)}";
            if (!systems.TryGetValue(systemId, out var s)) {
                var found = appearances.GetValueOrDefault($"{p.System}/{p.Type}") ?? appearances.GetValueOrDefault($"/{p.Type}");
                s = (found ?? Basic(p.Heads.Count), found is null, p.Heads.Count, []);
                systems[systemId] = s;
            }
            if (s.Basic) { basic.Add(p.Entry.Id); basicSystems.Add(p.System); }
            for (var i = 0; i < p.Heads.Count; i++) if (p.Heads[i].Green is not null) s.LampHeads.Add(i);
            var id = p.Entry.User is { } user && ids.Add(user) ? user : p.Entry.Id;
            ids.Add(id);
            masts.Add((p, id, systemId));
        }

        var made = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (p, id, systemId) in masts) {
            var (table, _, count, lampHeads) = systems[systemId];
            var names = HeadNames(Math.Max(count, p.Heads.Count));
            var heads = new List<HeadConfig>();
            string? why = null;
            for (var i = 0; i < p.Heads.Count && why is null; i++) {
                var h = p.Heads[i];
                if (h.Numbers is { } numbers) {
                    var aspects = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var (aspect, shows) in table.Aspects) {
                        var colour = i < shows.Count ? shows[i] : "dark";
                        if (!numbers.TryGetValue(colour, out var n)) { why = $"its head {h.Id} has no aspect number for {colour}"; break; }
                        aspects[aspect] = n;
                    }
                    heads.Add(new HeadConfig(names[i], ConfigValidator.AspectDecoder, conn(), h.Address, aspects, null));
                } else {
                    var green = lampAddresses.GetValueOrDefault(h.Green ?? "", -1);
                    var red = lampAddresses.GetValueOrDefault(h.Red ?? "", -1);
                    if (green < 0 || red < 0) { why = $"its head {h.Id} names a turnout that is not in the file"; break; }
                    heads.Add(new HeadConfig(names[i], ConfigValidator.LampOutputs, conn(), null, null,
                        new Dictionary<string, int> { ["green"] = green, ["red"] = red }));
                }
            }
            if (why is not null) { f.Skipped.Add(new(ConfigKind.Signals, p.Entry.Id, p.Entry.User, why)); continue; }
            if (made.Add(systemId)) {
                var system = new SignalSystemConfig(systemId, SystemAspects(table, names, lampHeads)) { Note = $"From JMRI: {p.System}, {table.Name}" };
                f.Planner.Offer(ConfigKind.SignalSystems, system, ImportMerge.SignalSystem, systemId, null, null, null);
            }
            var (area, name) = NameParts.Split(p.Entry.User, null);
            var note = p.Entry.Element.Element("comment")?.Value.Trim() is { Length: > 0 } c ? c : null;
            var mast = new MastConfig(id, systemId, heads) { Name = name, Area = area, Note = note };
            f.Planner.Offer(ConfigKind.Signals, mast, ImportMerge.Mast, id, name, area, heads.FirstOrDefault()?.Address?.ToString());
        }

        if (basic.Count > 0) {
            var where = string.Join(", ", basicSystems.Select(s => $"resources/signals/{s}"));
            f.Notices.Add(new ImportNotice(
                $"{basic.Count} signals have a basic Stop, Approach and Clear: add the signal system's appearance files, from {where} in the JMRI profile, to import its own aspects",
                ConfigKind.Signals, basic));
        }
        var logics = f.Root.Elements("signalmastlogics").SelectMany(l => l.Elements("signalmastlogic")).Count();
        if (logics > 0) f.Notices.Add(new ImportNotice($"{logics} signal mast logics are not imported: a signal's aspect is not set from the blocks ahead", ConfigKind.Signals, []));
    }

    /// <summary>The system's aspects: every head of a mast named, lamp states only for the heads some mast lights with lamps.</summary>
    private static Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> SystemAspects(
        Appearances table, IReadOnlyList<string> names, HashSet<int> lampHeads) {
        var aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal);
        foreach (var (aspect, shows) in table.Aspects) {
            var heads = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var i in lampHeads.Order()) heads[names[i]] = Lamps(i < shows.Count ? shows[i] : "dark");
            aspects[aspect] = heads;
        }
        return aspects;
    }

    /// <summary>A double-turnout head's two lamps for a colour, as JMRI lights them: yellow is both; lunar, which it cannot show, neither.</summary>
    private static Dictionary<string, string> Lamps(string colour) {
        var flash = colour.StartsWith("flash", StringComparison.Ordinal);
        var lit = flash ? "flash" : "on";
        var (green, red) = (flash ? colour[5..] : colour) switch {
            "green" => (lit, "off"), "red" => ("off", lit), "yellow" => (lit, lit), _ => ("off", "off")
        };
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["green"] = green, ["red"] = red };
    }

    private static Appearances Basic(int heads) {
        IReadOnlyList<string> Shows(string first) => [.. Enumerable.Range(0, heads).Select(i => i == 0 ? first : "red")];
        return new Appearances("basic Stop, Approach and Clear", [("Stop", Shows("red")), ("Approach", Shows("yellow")), ("Clear", Shows("green"))]);
    }

    private static IReadOnlyList<string> HeadNames(int count) => count switch {
        <= 1 => ["main"],
        2 => ["upper", "lower"],
        3 => ["upper", "middle", "lower"],
        _ => [.. Enumerable.Range(1, count).Select(i => $"head{i}")]
    };

    /// <summary>An appearance file (<c>&lt;appearancetable&gt;</c>), or null when it is not one.</summary>
    private static Appearances? ReadAppearances(XDocument doc) {
        if (doc.Root is not { Name.LocalName: "appearancetable" } r) return null;
        var aspects = new List<(string, IReadOnlyList<string>)>();
        foreach (var a in r.Elements("appearances").SelectMany(x => x.Elements("appearance"))) {
            var name = a.Element("aspectname")?.Value.Trim();
            if (string.IsNullOrEmpty(name) || aspects.Any(x => x.Item1 == name)) continue;
            aspects.Add((name, [.. a.Elements("show").Select(s => s.Value.Trim().ToLowerInvariant())]));
        }
        return aspects.Count == 0 ? null : new Appearances(r.Element("name")?.Value.Trim() is { Length: > 0 } n ? n : "appearance file", aspects);
    }

    /// <summary>"ChelseaAndBalmain" → "chelsea-and-balmain".</summary>
    private static string Slug(string text) =>
        string.Join('-', Words().Matches(text).Select(w => w.Value.ToLowerInvariant()));

    [GeneratedRegex(@"^IF\$(?<kind>shsm|vsm):(?<system>[^:]+):(?<type>[^:(]+)(\((?<head>[^)]*)\))*$")]
    private static partial Regex MastName();

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*?H\$?(?<n>\d+)$")]
    private static partial Regex HeadAddress();

    [GeneratedRegex(@"[A-Z]?[a-z]+|[A-Z]+(?![a-z])|\d+")]
    private static partial Regex Words();
}
