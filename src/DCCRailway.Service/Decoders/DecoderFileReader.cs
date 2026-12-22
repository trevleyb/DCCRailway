using System.Collections.Concurrent;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using DCCRailway.Service.Api;

namespace DCCRailway.Service.Decoders;

/// <summary>
/// Reads JMRI decoder definition files (the user's own copy; none ship with the app). Includes are followed by this code only,
/// inside the decoder folder: <c>http://jmri.org/xml/decoders/&lt;path&gt;</c> is <c>&lt;folder&gt;/&lt;path&gt;</c>, a relative one is
/// beside the including file, and anything else (another site, outside the folder, deeper than <see cref="MaxDepth"/>) is left
/// out. Nothing is fetched from the network and no DTD is read.
/// </summary>
public static class DecoderFileReader {
    public const int MaxDepth = 8;
    private const string JmriDecoders = "jmri.org/xml/decoders/";
    private static readonly XNamespace Xml = XNamespace.Xml;

    private static readonly XmlReaderSettings Safe = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true };

    /// <summary>Parsed include files, by full path, each replaced when its file changes. Decoder files themselves are not kept.</summary>
    private static readonly ConcurrentDictionary<string, (DateTime Written, XElement Root)> Includes = new(StringComparer.Ordinal);

    /// <summary>A model, with the names JMRI's include/exclude lists may use for it: the model, its product ids and its family.</summary>
    private sealed record Entry(DecoderInfo Info, IReadOnlySet<string> Names);

    /// <summary>The decoder families and models a file holds, read forward-only up to its variables (nothing kept). A file that is not a decoder holds none.</summary>
    public static IReadOnlyList<DecoderInfo> Models(string file, string folder, IReadOnlyDictionary<string, int> manufacturerIds) =>
        Entries(file, manufacturerIds).Select(e => e.Info).ToList();

    private static List<Entry> Entries(string file, IReadOnlyDictionary<string, int> manufacturerIds) {
        var stem = Path.GetFileNameWithoutExtension(file);
        var entries = new List<Entry>();
        using var reader = XmlReader.Create(file, Safe);
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "decoder-config") return entries;
        string family = "", mfg = "";
        int? familyLow = null, familyHigh = null;
        string[] familyIds = [];
        while (reader.Read()) {
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.LocalName is "variables" or "programming" or "pane" or "resets") break;
            if (reader.LocalName == "family") {
                family = reader.GetAttribute("name") ?? "";
                mfg = reader.GetAttribute("mfg") ?? "";
                familyLow = Int(reader.GetAttribute("lowVersionID"));
                familyHigh = Int(reader.GetAttribute("highVersionID"));
                familyIds = Split(reader.GetAttribute("productID"));
            } else if (reader.LocalName == "model" && reader.GetAttribute("model") is { Length: > 0 } name) {
                int? mfgId = manufacturerIds.TryGetValue(mfg, out var id) ? id : null;
                // A model's own version range replaces its family's, as in JMRI.
                var ownLow = Int(reader.GetAttribute("lowVersionID"));
                var ownHigh = Int(reader.GetAttribute("highVersionID"));
                var (low, high) = ownLow is not null || ownHigh is not null ? (ownLow ?? ownHigh, ownHigh ?? ownLow) : (familyLow, familyHigh);
                var names = new HashSet<string>(StringComparer.Ordinal) { name };
                if (family.Length > 0) names.Add(family);
                names.UnionWith(familyIds);
                names.UnionWith(Split(reader.GetAttribute("productID")));
                entries.Add(new Entry(new DecoderInfo($"{stem}:{name}", mfg, mfgId, family, name, low, high), names));
            }
        }
        return entries;
    }

    /// <summary>Every setting <paramref name="model"/> has, in file order (includes in place); what cannot be shown is counted in <c>LeftOut</c>.</summary>
    /// <exception cref="UnknownEntityException">the file has no such model.</exception>
    public static DecoderDefinition Read(string file, string folder, string model, IReadOnlyDictionary<string, int> manufacturerIds) {
        var entry = Entries(file, manufacturerIds).FirstOrDefault(m => m.Info.Model == model)
                    ?? throw new UnknownEntityException($"no decoder model '{model}' in {Path.GetFileName(file)}");
        var names = entry.Names;
        var settings = new List<DecoderSetting>();
        var leftOut = 0;
        XElement root;
        using (var reader = XmlReader.Create(file, Safe)) root = XDocument.Load(reader).Root ?? new XElement("empty");
        var top = RealPath(folder) ?? Path.GetFullPath(folder);
        foreach (var variables in Children(Child(root, "decoder"), "variables").Where(v => ForModel(v, names))) Walk(variables, file, 0);
        return new DecoderDefinition(entry.Info, settings, leftOut);

        void Walk(XElement parent, string from, int depth) {
            foreach (var e in parent.Elements()) {
                if (!ForModel(e, names)) continue;
                switch (e.Name.LocalName) {
                    case "variable":
                        if (Setting(e, names) is { } setting) settings.Add(setting);
                        else leftOut++;
                        break;
                    case "variables":
                        Walk(e, from, depth);
                        break;
                    case "ivariable":
                        leftOut++;
                        break;
                    case "include" when e.Name.Namespace == "http://www.w3.org/2001/XInclude":
                        if (depth >= MaxDepth || Resolve((string?)e.Attribute("href"), from, top) is not { } path || !File.Exists(path)) {
                            leftOut++;
                            break;
                        }
                        XElement included;
                        try {
                            included = Include(path);
                        } catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) {
                            leftOut++;
                            break;
                        }
                        if (!ForModel(included, names)) break;
                        if (included.Name.LocalName == "variable") Walk(new XElement("variables", included), path, depth + 1);
                        else Walk(included, path, depth + 1);
                        break;
                }
            }
        }
    }

    /// <summary>Whether an include file is held parsed (for tests).</summary>
    internal static bool IsCached(string path) => Includes.ContainsKey(RealPath(path) ?? Path.GetFullPath(path));

    /// <summary>How many parsed copies of a file are held: 0 or 1 (for tests).</summary>
    internal static int CachedCount(string path) => IsCached(path) ? 1 : 0;

    private static string[] Split(string? list) =>
        list?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <summary>The file an include names, inside <paramref name="top"/>; null when it is elsewhere.</summary>
    private static string? Resolve(string? href, string from, string top) {
        if (string.IsNullOrWhiteSpace(href)) return null;
        string path;
        var at = href.IndexOf(JmriDecoders, StringComparison.OrdinalIgnoreCase);
        if (href.Contains("://", StringComparison.Ordinal)) {
            if (at < 0 || !(href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) return null;
            var host = href[(href.IndexOf("://", StringComparison.Ordinal) + 3)..];
            if (!host.StartsWith(JmriDecoders, StringComparison.OrdinalIgnoreCase)) return null;
            path = Path.Combine(top, host[JmriDecoders.Length..]);
        } else {
            path = Path.Combine(Path.GetDirectoryName(from)!, href);
        }
        // Where it really is: a link in the folder (to the file, or to a folder on its way) may lead outside it.
        return RealPath(path) is { } real && real.StartsWith(top.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? real
            : null;
    }

    /// <summary>
    /// <paramref name="path"/> with every link on it followed (a file or folder not there yet is taken as it is); null when a link
    /// cannot be followed (a loop, or no access).
    /// </summary>
    internal static string? RealPath(string path) {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        try {
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)) {
                var next = Path.Combine(current, part);
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                if (info.Exists && info.LinkTarget is not null) {
                    if (info.ResolveLinkTarget(returnFinalTarget: true) is not { } target) return null;
                    next = RealPath(target.FullName);
                    if (next is null) return null;
                }
                current = next;
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
        return current;
    }

    /// <summary>
    /// JMRI's include/exclude lists: a token may be the model's name, one of its product ids or its family's name (as JMRI's
    /// <c>DecoderFile.isIncluded</c>); an include with none of them, or an exclude with any, keeps the element from this model.
    /// </summary>
    private static bool ForModel(XElement e, IReadOnlySet<string> names) {
        if ((string?)e.Attribute("include") is { } include && !Split(include).Any(names.Contains)) return false;
        if ((string?)e.Attribute("exclude") is { } exclude && Split(exclude).Any(names.Contains)) return false;
        return true;
    }

    /// <summary>A variable as a setting for the model named by <paramref name="names"/>; null when it cannot be shown (see the plan's "Left out").</summary>
    private static DecoderSetting? Setting(XElement v, IReadOnlySet<string> names) {
        var value = v.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Val", StringComparison.Ordinal));
        if (value is null) return null;
        if (value.Name.LocalName == "splitVal" && ((string?)v.Attribute("CV"))?.Contains(',', StringComparison.Ordinal) == true) return ListedSplit(v, value);
        if (!int.TryParse((string?)v.Attribute("CV"), NumberStyles.None, CultureInfo.InvariantCulture, out var cv) || cv is < 1 or > 1024) return null;
        var mask = (string?)v.Attribute("mask") ?? "VVVVVVVV";
        if (!DecoderValues.Usable(mask)) return null;
        var (item, label, comment, dflt, readOnly) = Words(v, $"CV {cv}");
        var full = (1 << DecoderValues.Width(mask)) - 1;
        switch (value.Name.LocalName) {
            case "decVal":
            case "hexVal":
                var kind = value.Name.LocalName == "decVal" ? DecoderSetting.Number : DecoderSetting.Hex;
                var min = Int(value.Attribute("min")) ?? 0;
                var max = Math.Min(Int(value.Attribute("max")) ?? full, full);
                return min > max ? null : new DecoderSetting(item, label, kind, [cv], mask, min, max, dflt, [], comment, null, readOnly);
            case "enumVal":
                var choices = new List<DecoderChoice>();
                var next = 0;
                foreach (var choice in value.Descendants().Where(e => e.Name.LocalName == "enumChoice")) {
                    // As JMRI: a choice (or group) not for this model is skipped and not counted; one with no value is one more than
                    // the choice before it (0 for the first), counting one dropped below as too wide.
                    if (!choice.AncestorsAndSelf().TakeWhile(e => e != value).All(e => ForModel(e, names))) continue;
                    var number = Int(choice.Attribute("value")) ?? next;
                    next = number + 1;
                    if (number < 0 || number > full) continue; // its bits do not fit the mask: written, it would be cut off to another value
                    choices.Add(new DecoderChoice(number, (string?)choice.Attribute("choice") ?? English(choice, "choice") ?? $"{number}"));
                }
                if (choices.Count == 0) return null;
                return new DecoderSetting(item, label, DecoderSetting.Choice, [cv], mask, choices.Min(c => c.Value), choices.Max(c => c.Value), dflt, choices,
                    comment, null, readOnly);
            case "shortAddressVal":
                return new DecoderSetting(item, label, DecoderSetting.ShortAddress, [cv], "VVVVVVVV", 1, 127, dflt, [], comment, null, readOnly);
            case "longAddressVal":
                return cv >= 1024 ? null : new DecoderSetting(item, label, DecoderSetting.LongAddress, [cv, cv + 1], "VVVVVVVV", 1, 10239, dflt, [], comment, null, readOnly);
            case "splitVal":
                if (Int(value.Attribute("highCV")) is not { } high) return null;
                return Split(v, value, cv, high, mask, (string?)value.Attribute("upperMask") ?? "VVVVVVVV");
            default:
                return null;
        }
    }

    /// <summary>
    /// A split value in JMRI's list form: <c>CV="13,14"</c> with one mask each (<c>mask="VVVVVVVV XXXXXVVV"</c>, or none for whole
    /// CVs), the first CV the low bits. Two CVs only; more, or masks not one per CV, are left out.
    /// </summary>
    private static DecoderSetting? ListedSplit(XElement v, XElement value) {
        var cvs = Split((string?)v.Attribute("CV")).Select(c => int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).ToList();
        if (cvs.Count != 2) return null;
        var masks = ((string?)v.Attribute("mask"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? ["VVVVVVVV", "VVVVVVVV"];
        return masks.Length == 2 ? Split(v, value, cvs[0], cvs[1], masks[0], masks[1]) : null;
    }

    /// <summary>
    /// A value across a low and a high CV. Shown as JMRI shows it: the CVs' value times <c>factor</c> plus <c>offset</c>; its own
    /// <c>min</c> and <c>max</c> are in those shown units, kept to what the bits can hold and to the factor's steps (only
    /// <c>offset + k × factor</c> can be written, and the field steps from its min). The default is the variable's: JMRI reads none
    /// from <c>splitVal</c>.
    /// </summary>
    private static DecoderSetting? Split(XElement v, XElement value, int low, int high, string mask, string upper) {
        if (low is < 1 or > 1024 || high is < 1 or > 1024 || high == low) return null;
        if (!DecoderValues.Usable(mask) || !DecoderValues.Usable(upper)) return null;
        var factor = Int(value.Attribute("factor")) ?? 1;
        var offset = Int(value.Attribute("offset")) ?? 0;
        if (factor < 1) return null;
        var bits = DecoderValues.Width(mask) + DecoderValues.Width(upper);
        long steps = Math.Min((1L << bits) - 1, ((long)int.MaxValue - offset) / factor); // a huge factor: as many steps as an int holds
        var (lowest, highest) = ((long)offset, steps * factor + offset);
        var min = Math.Max((long?)Int(value.Attribute("min")) ?? lowest, lowest);
        var max = Math.Min((long?)Int(value.Attribute("max")) ?? highest, highest);
        min = offset + (min - offset + factor - 1) / factor * factor; // up to a step (min - offset is not negative here)
        max = offset + (max - offset) / factor * factor;              // down to one
        if (min > max) return null;
        var (item, label, comment, dflt, readOnly) = Words(v, $"CV {low}");
        return new DecoderSetting(item, label, DecoderSetting.Split, [low, high], mask, (int)min, (int)max, dflt, [], comment, upper, readOnly, factor, offset);
    }

    /// <summary>A variable's item, label, comment, default and whether it is read-only.</summary>
    private static (string Item, string Label, string? Comment, int? Default, bool ReadOnly) Words(XElement v, string fallback) {
        var label = English(v, "label") ?? ((string?)v.Attribute("label") is { Length: > 0 } attribute ? attribute.Trim() : null);
        var item = (string?)v.Attribute("item") ?? label ?? fallback;
        return (item, label ?? item, English(v, "comment") ?? (string?)v.Attribute("comment"), Int(v.Attribute("default")),
            string.Equals((string?)v.Attribute("readOnly"), "yes", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The child element's text with no <c>xml:lang</c> (the English one); null when there is none.</summary>
    private static string? English(XElement e, string name) =>
        e.Elements().FirstOrDefault(c => c.Name.LocalName == name && c.Attribute(Xml + "lang") is null)?.Value.Trim() is { Length: > 0 } text ? text : null;

    private static int? Int(XAttribute? a) => Int(a?.Value);

    private static int? Int(string? text) =>
        text is not null && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(c => c.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement? e, string name) => e?.Elements().Where(c => c.Name.LocalName == name) ?? [];

    private static XElement Include(string path) {
        var full = Path.GetFullPath(path);
        var written = File.GetLastWriteTimeUtc(full);
        if (Includes.TryGetValue(full, out var held) && held.Written == written) return held.Root;
        XElement root;
        using (var reader = XmlReader.Create(full, Safe)) root = XDocument.Load(reader).Root ?? new XElement("empty");
        Includes[full] = (written, root);
        return root;
    }
}
