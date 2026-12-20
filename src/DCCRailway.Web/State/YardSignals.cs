using System.Text.Json;
using System.Text.RegularExpressions;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Panels;

namespace DCCRailway.Web.State;

/// <summary>
/// Turnouts that are really signal lamps (DCCPanelController's "Yard Signal" turnouts, one per lamp, named
/// "Track 2 - Exit East - Red") made into signals: the turnouts with the same name before the colour, and the same area, become one
/// mast with one head, <c>main</c>, driven by lamp outputs on the turnouts' connection, a lamp per colour on that turnout's address.
/// Each set of colours has a signal system, <c>yard-red-green</c>: Clear (green), Approach (yellow), Stop (red), added once when
/// the layout lacks it. Pure logic — no rendering, no I/O.
/// </summary>
public static partial class YardSignals {
    private static readonly string[] Colours = ["red", "yellow", "green", "amber", "white", "blue", "lunar"];

    /// <summary>
    /// <paramref name="rows"/> with each named turnout row whose name ends in " - {colour}" replaced: the first of each mast by the
    /// mast's row, with a new system row just before the first mast that needs it, and the rest left out. Others stay as they are.
    /// </summary>
    public static IReadOnlyList<ImportRow> Convert(IReadOnlyList<ImportRow> rows, IReadOnlyCollection<string> turnoutIds, ConfigSnapshot c) {
        var lamps = new Dictionary<int, (string Mast, string Colour, TurnoutConfig Turnout)>();
        for (var i = 0; i < rows.Count; i++) {
            var row = rows[i];
            if (row.Item.Kind != ConfigKind.Turnouts || !turnoutIds.Contains(row.Item.Id)) continue;
            if (ColourEnd().Match(row.Name ?? "") is not { Success: true } m) continue;
            var colour = m.Groups["colour"].Value.ToLowerInvariant();
            if (!Colours.Contains(colour)) continue;
            var turnout = JsonSerializer.Deserialize<TurnoutConfig>(row.Item.Item.GetRawText(), ApiJson.Options)!;
            lamps[i] = (m.Groups["rest"].Value.Trim(), colour, turnout);
        }
        var groups = lamps.GroupBy(l => (l.Value.Mast, Area: rows[l.Key].Area?.Trim()))
                          .ToDictionary(g => g.Min(l => l.Key), g => g.OrderBy(l => Array.IndexOf(Colours, l.Value.Colour)).ToList());

        var taken = new HashSet<string>(rows.Select(r => r.Item.Id), StringComparer.Ordinal);
        var systems = c.SignalSystems.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var result = new List<ImportRow>();
        for (var i = 0; i < rows.Count; i++) {
            if (groups.TryGetValue(i, out var group)) {
                var (rest, _, first) = group[0].Value;
                var colours = group.Select(l => l.Value.Colour).Distinct().ToList();
                var system = "yard-" + string.Join('-', colours);
                if (systems.Add(system)) result.Add(Row(ConfigKind.SignalSystems, system, null, null, System(system, colours)));
                var id = RouteIds.Free(c, "yard-" + Slug(rest), taken);
                taken.Add(id);
                var head = new HeadConfig("main", "lamp-outputs", first.Connection, null, null,
                    group.GroupBy(l => l.Value.Colour).ToDictionary(g => g.Key, g => g.First().Value.Turnout.Address));
                var area = rows[i].Area?.Trim() is { Length: > 0 } a ? a : null;
                result.Add(Row(ConfigKind.Signals, id, rest, area, new MastConfig(id, system, [head]) { Name = rest, Area = area }));
            } else if (!lamps.ContainsKey(i)) {
                result.Add(rows[i]);
            }
        }
        return result;
    }

    private static ImportRow Row<T>(ConfigKind kind, string id, string? name, string? area, T item) =>
        ImportRow.Of(new ImportItem(kind, id, name, area, null, ImportChange.New, JsonSerializer.SerializeToElement(item, ApiJson.Options)));

    /// <summary>Clear (green), Approach (yellow) and Stop (red), each naming every lamp; without those, one aspect per colour.</summary>
    private static SignalSystemConfig System(string id, IReadOnlyList<string> colours) {
        var aspects = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal);
        void Add(string name, string lit) =>
            aspects[name] = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["main"] = colours.ToDictionary(l => l, l => l == lit ? "on" : "off") };
        foreach (var (colour, name) in new[] { ("green", "Clear"), ("yellow", "Approach"), ("red", "Stop") })
            if (colours.Contains(colour)) Add(name, colour);
        if (aspects.Count == 0)
            foreach (var colour in colours) Add($"{char.ToUpperInvariant(colour[0])}{colour[1..]} on", colour);
        return new SignalSystemConfig(id, aspects);
    }

    private static string Slug(string text) =>
        string.Join('-', Regex.Split(text.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 0));

    [GeneratedRegex(@"^(?<rest>.+?)\s+-\s+(?<colour>[A-Za-z]+)\s*$")]
    private static partial Regex ColourEnd();
}
