using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>
/// The rules an editing form follows, worked out without any UI: which <see cref="ConfigEdit"/>s a save should send, who refers
/// to an item (so a remove can warn), the rows of a numbered range, and which checker messages belong to the item being edited.
/// Pure logic — no rendering, no I/O.
/// </summary>
public static class Edits {
    /// <summary>The item as the API takes it: its own fields, camelCase, nulls left out.</summary>
    public static JsonElement Item<T>(T item) => JsonSerializer.SerializeToElement(item, ApiJson.Options);

    /// <summary>
    /// Whether two items are the same, by the JSON text the API would take. Records that hold lists compare their lists by
    /// reference, not by content, so this is how a form tells whether an item has really changed.
    /// </summary>
    public static bool Same<T>(T? a, T? b) {
        if (a is null) return b is null;
        if (b is null) return false;
        return Item(a).GetRawText() == Item(b).GetRawText();
    }

    /// <summary>
    /// The edits a save of <paramref name="item"/> (which already carries <paramref name="newId"/>) should send:
    /// an add when it is new (<paramref name="originalId"/> is null) or the original no longer <paramref name="exists"/>;
    /// an update when the id is unchanged; a rename then an update under the new id when the id changed.
    /// </summary>
    public static IReadOnlyList<ConfigEdit> Save<T>(ConfigKind kind, string? originalId, string newId, T item, bool exists) {
        if (originalId is null || !exists) return [new ConfigEdit.Add(kind, Item(item))];
        if (string.Equals(originalId, newId, StringComparison.Ordinal)) return [new ConfigEdit.Update(kind, newId, Item(item))];
        return [new ConfigEdit.Rename(kind, originalId, newId), new ConfigEdit.Update(kind, newId, Item(item))];
    }

    /// <summary>
    /// Who refers to the item <paramref name="id"/> of <paramref name="kind"/>, in config order, as text for people:
    /// <list type="bullet">
    /// <item>a turnout: <c>route {id}</c> for each route that sets it, then <c>signal {id}</c> for each mast whose rules bind it;</item>
    /// <item>a sensor: <c>block {id}</c> for each block it belongs to, then <c>turnout {id} (feedback)</c> for each turnout it reports;</item>
    /// <item>a block or a signal: <c>signal {id}</c> for each mast whose rules bind it;</item>
    /// <item>a route: <c>turntable {id} bay {n}</c> for each bay that sets it;</item>
    /// <item>a loco or a car: <c>train {id}</c> for each train it is in;</item>
    /// <item>a connection: each loco, turnout, light, sensor, signal head and turntable on it, then the default throttle connection;</item>
    /// <item>a light: none.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<string> UsesOf(ConfigSnapshot c, ConfigKind kind, string id) {
        ArgumentNullException.ThrowIfNull(c);
        var uses = new List<string>();
        switch (kind) {
            case ConfigKind.Turnouts:
                uses.AddRange(c.Routes.Where(r => r.Turnouts.Any(t => Is(t.Turnout, id))).Select(r => $"route {r.Id}"));
                uses.AddRange(MastsBinding(c, id).Select(m => $"signal {m.Id}"));
                break;
            case ConfigKind.Sensors:
                uses.AddRange(c.Blocks.Where(b => b.Sensors.Any(s => Is(s, id))).Select(b => $"block {b.Id}"));
                uses.AddRange(c.Turnouts.Where(t => Is(t.Feedback, id)).Select(t => $"turnout {t.Id} (feedback)"));
                break;
            case ConfigKind.Blocks:
            case ConfigKind.Signals:
                uses.AddRange(MastsBinding(c, id).Select(m => $"signal {m.Id}"));
                break;
            case ConfigKind.Routes:
                uses.AddRange((c.Turntables ?? []).SelectMany(t => t.Bays.Where(b => Is(b.Route, id)).Select(b => $"turntable {t.Id} bay {b.Number}")));
                break;
            case ConfigKind.Locos:
                uses.AddRange((c.Trains ?? []).Where(t => t.Locos.Any(l => Is(l, id))).Select(t => $"train {t.Id}"));
                break;
            case ConfigKind.Stock:
                uses.AddRange((c.Trains ?? []).Where(t => t.Stock.Any(s => Is(s, id))).Select(t => $"train {t.Id}"));
                break;
            case ConfigKind.Connections:
                uses.AddRange(c.Locos.Where(l => Is(l.Connection, id)).Select(l => $"loco {l.Id}"));
                uses.AddRange(c.Turnouts.Where(t => Is(t.Connection, id)).Select(t => $"turnout {t.Id}"));
                uses.AddRange(c.Lights.Where(l => Is(l.Connection, id)).Select(l => $"light {l.Id}"));
                uses.AddRange(c.Sensors.Where(s => Is(s.Connection, id)).Select(s => $"sensor {s.Id}"));
                uses.AddRange(c.Signals.SelectMany(m => m.Heads.Where(h => Is(h.Connection, id)).Select(h => $"signal {m.Id} (head {h.Name})")));
                uses.AddRange((c.Turntables ?? []).Where(t => Is(t.Connection, id)).Select(t => $"turntable {t.Id}"));
                if (Is(c.DefaultThrottleConnection, id)) uses.Add("the default throttle connection");
                break;
        }
        return uses;
    }

    /// <summary>The masts whose rules bind <paramref name="id"/>: a value other than the <c>pattern</c> key equals it exactly.</summary>
    private static IEnumerable<MastConfig> MastsBinding(ConfigSnapshot c, string id) =>
        c.Signals.Where(m => m.Rules is not null
            && m.Rules.Any(kv => !string.Equals(kv.Key, MastConfig.PatternKey, StringComparison.Ordinal) && Is(kv.Value, id)));

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>One row of a numbered range: its id, its address, and its name (null when there is no name pattern).</summary>
    public sealed record RangeRow(string Id, int Address, string? Name);

    /// <summary>A range's rows, or the reason it cannot be made (then <see cref="Rows"/> is empty).</summary>
    public sealed record RangePlan(IReadOnlyList<RangeRow> Rows, string? Problem);

    /// <summary>
    /// The rows of a numbered range: row <c>i</c> has number <paramref name="firstNumber"/> + i and address
    /// <paramref name="firstAddress"/> + i, with every <c>#</c> in the id and name patterns replaced by the number. When the
    /// range cannot be made, <see cref="RangePlan.Problem"/> says why and no rows are returned.
    /// </summary>
    public static RangePlan Range(string idPattern, int firstNumber, int firstAddress, int count, string? namePattern) {
        ArgumentNullException.ThrowIfNull(idPattern);
        if (!idPattern.Contains('#')) return new RangePlan([], "Put a # in the id where the number goes");
        if (count is < 1 or > 500) return new RangePlan([], "Add between 1 and 500 at a time");
        if (firstAddress < 1) return new RangePlan([], "Addresses start at 1");

        var rows = new List<RangeRow>(count);
        for (var i = 0; i < count; i++) {
            var number = (firstNumber + i).ToString();
            var id = idPattern.Replace("#", number);
            var name = namePattern?.Replace("#", number);
            rows.Add(new RangeRow(id, firstAddress + i, name));
        }
        return new RangePlan(rows, null);
    }

    /// <summary>
    /// A result's error texts split into those of <paramref name="kind"/> (the checker's name for it, as "railway" for the
    /// settings) and the rest, each in config order. A result with no <see cref="EditResult.ErrorItems"/> puts every error in
    /// <c>Others</c>.
    /// </summary>
    public static (IReadOnlyList<string> Mine, IReadOnlyList<string> Others) MessagesOfKind(EditResult r, string kind) {
        ArgumentNullException.ThrowIfNull(r);
        if (r.ErrorItems.Count == 0) return ([], r.Errors);
        var mine = r.ErrorItems.Where(m => string.Equals(m.Kind, kind, StringComparison.Ordinal)).Select(m => m.Text).ToList();
        var others = r.ErrorItems.Where(m => !string.Equals(m.Kind, kind, StringComparison.Ordinal)).Select(m => m.Text).ToList();
        return (mine, others);
    }

    /// <summary>
    /// A result's error texts split into those about the item being edited (<paramref name="ids"/> of <paramref name="kind"/>)
    /// and the rest, each in config order. A message is the item's own when its id is one of <paramref name="ids"/> and its kind
    /// is <paramref name="kind"/>'s path name or null. A result with no <see cref="EditResult.ErrorItems"/> (an older server)
    /// puts every error in <c>Others</c>.
    /// </summary>
    public static (IReadOnlyList<string> Mine, IReadOnlyList<string> Others) MessagesFor(EditResult r, ConfigKind kind, IReadOnlyCollection<string> ids) {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(ids);
        if (r.ErrorItems.Count == 0) return ([], r.Errors);

        var path = ApiJson.KindPath(kind);
        var mine = new List<string>();
        var others = new List<string>();
        foreach (var m in r.ErrorItems) {
            var isMine = m.Id is not null && ids.Contains(m.Id)
                && (m.Kind is null || string.Equals(m.Kind, path, StringComparison.Ordinal));
            (isMine ? mine : others).Add(m.Text);
        }
        return (mine, others);
    }
}
