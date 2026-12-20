using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>
/// One row of an import's preview: the item the server proposed, whether it is kept, and the name and area as the user has them
/// (as proposed until changed).
/// </summary>
public sealed record ImportRow(ImportItem Item, bool Included, string? Name, string? Area) {
    /// <summary>
    /// The row as proposed: kept, with the name and area the item will have. Those are read from the item itself, which is what
    /// is sent: a roster's loco names none in the proposal, but a changed one keeps the name the user gave it.
    /// </summary>
    public static ImportRow Of(ImportItem item) {
        ArgumentNullException.ThrowIfNull(item);
        return new ImportRow(item, true, Text(item.Item, "name") ?? item.Name, Text(item.Item, "area") ?? item.Area);
    }

    private static string? Text(System.Text.Json.JsonElement item, string name) =>
        item.ValueKind == System.Text.Json.JsonValueKind.Object && item.TryGetProperty(name, out var v)
            && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;

    /// <summary>The row's key: an id is unique only within its kind.</summary>
    public (ConfigKind Kind, string Id) Key => (Item.Kind, Item.Id);
}

/// <summary>
/// The import page's rules, worked out without any UI: the edits the kept rows make, and a refusal's messages sorted onto the
/// rows they are about. Pure logic — no rendering, no I/O.
/// </summary>
public static class ImportRows {
    /// <summary>
    /// The kept rows' edits, in order: a new item is added, a changed one updated by its id. Each is the proposed item with the
    /// row's name and area (trimmed; blank leaves the property out). A loco, line or panel has no area, so it never gains one.
    /// </summary>
    public static IReadOnlyList<ConfigEdit> Edits(IEnumerable<ImportRow> rows) {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r.Included).Select(Edit).ToList();
    }

    private static ConfigEdit Edit(ImportRow row) {
        var item = JsonNode.Parse(row.Item.Item.GetRawText())!.AsObject();
        if (HasName(row.Item.Kind)) Set(item, "name", row.Name);
        if (HasArea(row.Item.Kind)) Set(item, "area", row.Area);
        var json = JsonSerializer.SerializeToElement(item);
        return row.Item.Change == ImportChange.Changed
            ? new ConfigEdit.Update(row.Item.Kind, row.Item.Id, json)
            : new ConfigEdit.Add(row.Item.Kind, json);
    }

    private static void Set(JsonObject item, string name, string? value) {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) item.Remove(name);
        else item[name] = text;
    }

    /// <summary>
    /// A result's error texts sorted onto <paramref name="rows"/>: a message is a row's when its id is the row's id and its kind is
    /// the row kind's path name or null. The rest are <c>Others</c>, in order. A result with no
    /// <see cref="EditResult.ErrorItems"/> (an older server) puts every error in <c>Others</c>.
    /// </summary>
    public static (IReadOnlyDictionary<(ConfigKind Kind, string Id), IReadOnlyList<string>> ByRow, IReadOnlyList<string> Others)
        Messages(EditResult result, IEnumerable<ImportRow> rows) {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(rows);
        var byRow = new Dictionary<(ConfigKind Kind, string Id), IReadOnlyList<string>>();
        if (result.ErrorItems.Count == 0) return (byRow, result.Errors);

        var keys = rows.Select(r => r.Key).ToList();
        var lists = new Dictionary<(ConfigKind, string), List<string>>();
        var others = new List<string>();
        foreach (var m in result.ErrorItems) {
            var key = m.Id is null ? (ConfigKind?)null : keys.Where(k => k.Id == m.Id && (m.Kind is null || m.Kind == ApiJson.KindPath(k.Kind)))
                .Select(k => (ConfigKind?)k.Kind).FirstOrDefault();
            if (key is { } kind) {
                if (!lists.TryGetValue((kind, m.Id!), out var list)) lists[(kind, m.Id!)] = list = [];
                list.Add(m.Text);
            } else {
                others.Add(m.Text);
            }
        }
        foreach (var (key, list) in lists) byRow[key] = list;
        return (byRow, others);
    }

    /// <summary>Whether items of <paramref name="kind"/> have an area: every importable kind but locos, lines and panels.</summary>
    public static bool HasArea(ConfigKind kind) => kind is not (ConfigKind.Locos or ConfigKind.Lines or ConfigKind.Panels or ConfigKind.SignalSystems);

    /// <summary>Whether items of <paramref name="kind"/> have a name: a signal system has none (its id is its name).</summary>
    public static bool HasName(ConfigKind kind) => kind is not ConfigKind.SignalSystems;

    /// <summary>What a row's kind is called on the page.</summary>
    public static string Noun(ConfigKind kind) => kind switch {
        ConfigKind.Turnouts => "Turnout",
        ConfigKind.Lights   => "Light",
        ConfigKind.Sensors  => "Sensor",
        ConfigKind.Blocks   => "Block",
        ConfigKind.Signals  => "Signal",
        ConfigKind.Routes   => "Route",
        ConfigKind.Locos    => "Loco",
        ConfigKind.Lines    => "Line",
        ConfigKind.Panels   => "Panel",
        ConfigKind.SignalSystems => "Signal system",
        _                   => ApiJson.KindPath(kind)
    };
}
