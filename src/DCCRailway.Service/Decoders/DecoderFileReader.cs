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

    /// <summary>Parsed files, by full path: the shared include files are read once.</summary>
    private static readonly ConcurrentDictionary<(string Path, DateTime Written), XElement> Parsed = new();

    /// <summary>The decoder families and models a file holds (it reads no variables). A file that is not a decoder holds none.</summary>
    public static IReadOnlyList<DecoderInfo> Models(string file, string folder, IReadOnlyDictionary<string, int> manufacturerIds) {
        var root = Load(file);
        var stem = Path.GetFileNameWithoutExtension(file);
        var models = new List<DecoderInfo>();
        foreach (var family in Children(Child(root, "decoder"), "family")) {
            var mfg = (string?)family.Attribute("mfg") ?? "";
            int? mfgId = manufacturerIds.TryGetValue(mfg, out var id) ? id : null;
            foreach (var model in Children(family, "model")) {
                if ((string?)model.Attribute("model") is not { Length: > 0 } name) continue;
                models.Add(new DecoderInfo($"{stem}:{name}", mfg, mfgId, (string?)family.Attribute("name") ?? "", name,
                    Int(family.Attribute("lowVersionID")), Int(family.Attribute("highVersionID"))));
            }
        }
        return models;
    }

    /// <summary>Every setting <paramref name="model"/> has, in file order (includes in place); what cannot be shown is counted in <c>LeftOut</c>.</summary>
    /// <exception cref="UnknownEntityException">the file has no such model.</exception>
    public static DecoderDefinition Read(string file, string folder, string model, IReadOnlyDictionary<string, int> manufacturerIds) {
        var info = Models(file, folder, manufacturerIds).FirstOrDefault(m => m.Model == model)
                   ?? throw new UnknownEntityException($"no decoder model '{model}' in {Path.GetFileName(file)}");
        var settings = new List<DecoderSetting>();
        var leftOut = 0;
        var root = Load(file);
        var top = Path.GetFullPath(folder);
        foreach (var variables in Children(Child(root, "decoder"), "variables")) Walk(variables, file, 0);
        return new DecoderDefinition(info, settings, leftOut);

        void Walk(XElement parent, string from, int depth) {
            foreach (var e in parent.Elements()) {
                if (!ForModel(e, model)) continue;
                switch (e.Name.LocalName) {
                    case "variable":
                        if (Setting(e) is { } setting) settings.Add(setting);
                        else leftOut++;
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
                            included = Load(path);
                        } catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) {
                            leftOut++;
                            break;
                        }
                        if (included.Name.LocalName == "variable") Walk(new XElement("variables", included), path, depth + 1);
                        else Walk(included, path, depth + 1);
                        break;
                }
            }
        }
    }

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
        var full = Path.GetFullPath(path);
        return full.StartsWith(top.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : null;
    }

    private static bool ForModel(XElement e, string model) {
        if ((string?)e.Attribute("include") is { } include && !Names(include).Contains(model)) return false;
        if ((string?)e.Attribute("exclude") is { } exclude && Names(exclude).Contains(model)) return false;
        return true;
    }

    private static HashSet<string> Names(string list) =>
        list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    /// <summary>A variable as a setting; null when it cannot be shown (see the plan's "Left out").</summary>
    private static DecoderSetting? Setting(XElement v) {
        if (!int.TryParse((string?)v.Attribute("CV"), NumberStyles.None, CultureInfo.InvariantCulture, out var cv) || cv is < 1 or > 1024) return null;
        var mask = (string?)v.Attribute("mask") ?? "VVVVVVVV";
        if (!DecoderValues.Usable(mask)) return null;
        var value = v.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Val", StringComparison.Ordinal));
        if (value is null) return null;
        var label = English(v, "label");
        var item = (string?)v.Attribute("item") ?? label ?? $"CV {cv}";
        label ??= item;
        var comment = English(v, "comment") ?? (string?)v.Attribute("comment");
        var dflt = Int(v.Attribute("default"));
        var readOnly = string.Equals((string?)v.Attribute("readOnly"), "yes", StringComparison.OrdinalIgnoreCase);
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
                foreach (var choice in value.Descendants().Where(e => e.Name.LocalName == "enumChoice")) {
                    var position = choices.Count;
                    choices.Add(new DecoderChoice(Int(choice.Attribute("value")) ?? position, (string?)choice.Attribute("choice") ?? English(choice, "choice") ?? $"{position}"));
                }
                if (choices.Count == 0) return null;
                return new DecoderSetting(item, label, DecoderSetting.Choice, [cv], mask, choices.Min(c => c.Value), choices.Max(c => c.Value), dflt, choices,
                    comment, null, readOnly);
            case "shortAddressVal":
                return new DecoderSetting(item, label, DecoderSetting.ShortAddress, [cv], "VVVVVVVV", 1, 127, dflt, [], comment, null, readOnly);
            case "longAddressVal":
                return cv >= 1024 ? null : new DecoderSetting(item, label, DecoderSetting.LongAddress, [cv, cv + 1], "VVVVVVVV", 1, 10239, dflt, [], comment, null, readOnly);
            case "splitVal":
                if (Int(value.Attribute("highCV")) is not { } high || high is < 1 or > 1024 || high == cv) return null;
                if ((Int(value.Attribute("factor")) ?? 1) != 1 || (Int(value.Attribute("offset")) ?? 0) != 0) return null;
                var upper = (string?)value.Attribute("upperMask") ?? "VVVVVVVV";
                if (!DecoderValues.Usable(upper)) return null;
                var bits = DecoderValues.Width(mask) + DecoderValues.Width(upper);
                return new DecoderSetting(item, label, DecoderSetting.Split, [cv, high], mask, 0, (1 << bits) - 1, dflt, [], comment, upper, readOnly);
            default:
                return null;
        }
    }

    /// <summary>The child element's text with no <c>xml:lang</c> (the English one); null when there is none.</summary>
    private static string? English(XElement e, string name) =>
        e.Elements().FirstOrDefault(c => c.Name.LocalName == name && c.Attribute(Xml + "lang") is null)?.Value.Trim() is { Length: > 0 } text ? text : null;

    private static int? Int(XAttribute? a) =>
        a is not null && int.TryParse(a.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(c => c.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement? e, string name) => e?.Elements().Where(c => c.Name.LocalName == name) ?? [];

    private static XElement Load(string path) {
        var full = Path.GetFullPath(path);
        return Parsed.GetOrAdd((full, File.GetLastWriteTimeUtc(full)), key => {
            using var reader = XmlReader.Create(key.Path, Safe);
            return XDocument.Load(reader).Root ?? new XElement("empty");
        });
    }
}
