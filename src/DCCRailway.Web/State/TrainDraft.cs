using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>A loco or car that can still go into a train: its kind (<see cref="ConfigKind.Locos"/> or <see cref="ConfigKind.Stock"/>),
/// its id and the words to show for it.</summary>
public sealed record TrainPart(ConfigKind Kind, string Id, string? Name, string? Detail);

/// <summary>
/// The steps of building a train, each giving a new <see cref="TrainConfig"/>: a loco goes among the locos (lead first), a
/// car among the cars (in order). Ids the layout no longer has are kept until removed, so nothing silently drops out.
/// </summary>
public static class TrainDraft {
    /// <summary>Adds <paramref name="id"/> at the end of its list; already there, the train is unchanged.</summary>
    public static TrainConfig Add(TrainConfig t, ConfigKind kind, string id) => AddBefore(t, kind, id, null);

    /// <summary>Adds <paramref name="id"/> before <paramref name="beforeId"/> (at the end when none or not found).</summary>
    public static TrainConfig AddBefore(TrainConfig t, ConfigKind kind, string id, string? beforeId) =>
        List(t, kind).Contains(id) ? t : With(t, kind, Insert(List(t, kind), id, beforeId));

    /// <summary>Moves <paramref name="id"/> to just before <paramref name="beforeId"/> (to the end when none).</summary>
    public static TrainConfig MoveBefore(TrainConfig t, ConfigKind kind, string id, string? beforeId) {
        var list = List(t, kind);
        if (!list.Contains(id) || id == beforeId) return t;
        return With(t, kind, Insert(list.Where(x => x != id).ToList(), id, beforeId));
    }

    /// <summary>Moves <paramref name="id"/> by <paramref name="delta"/> places (-1 up, 1 down), stopping at the ends.</summary>
    public static TrainConfig Move(TrainConfig t, ConfigKind kind, string id, int delta) {
        var list = List(t, kind).ToList();
        var at = list.IndexOf(id);
        var to = Math.Clamp(at + delta, 0, list.Count - 1);
        if (at < 0 || to == at) return t;
        list.RemoveAt(at);
        list.Insert(to, id);
        return With(t, kind, list);
    }

    /// <summary>Takes <paramref name="id"/> out of its list.</summary>
    public static TrainConfig Remove(TrainConfig t, ConfigKind kind, string id) => With(t, kind, List(t, kind).Where(x => x != id).ToList());

    /// <summary>
    /// The locos, then the cars, in the layout's order, that are in neither <paramref name="draft"/> nor any other train
    /// (<paramref name="editingId"/> is the train being edited, whose saved lists are the draft's own), matching every word of
    /// <paramref name="search"/> in the id, name, road, number or type.
    /// </summary>
    public static IReadOnlyList<TrainPart> Available(ConfigSnapshot c, TrainConfig draft, string? editingId, string? search) {
        var others = (c.Trains ?? []).Where(t => t.Id != editingId).ToList();
        var takenLocos = others.SelectMany(t => t.Locos).Concat(draft.Locos).ToHashSet();
        var takenCars = others.SelectMany(t => t.Stock).Concat(draft.Stock).ToHashSet();
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parts = c.Locos.Where(l => !takenLocos.Contains(l.Id)).Select(l => new TrainPart(ConfigKind.Locos, l.Id, l.Name, Join(l.Road, l.RoadNumber)))
            .Concat((c.Stock ?? []).Where(s => !takenCars.Contains(s.Id)).Select(s => new TrainPart(ConfigKind.Stock, s.Id, s.Name, Join(s.Type, Join(s.Road, s.RoadNumber)))));
        return parts.Where(p => words.All(w => $"{p.Id} {p.Name} {p.Detail}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private static string? Join(string? a, string? b) =>
        string.Join(" ", new[] { a, b }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } s ? s : null;

    private static IReadOnlyList<string> List(TrainConfig t, ConfigKind kind) => kind == ConfigKind.Locos ? t.Locos : t.Stock;

    private static TrainConfig With(TrainConfig t, ConfigKind kind, IReadOnlyList<string> list) =>
        kind == ConfigKind.Locos ? t with { Locos = list } : t with { Stock = list };

    private static List<string> Insert(IReadOnlyList<string> list, string id, string? beforeId) {
        var result = list.ToList();
        var at = beforeId is null ? -1 : result.IndexOf(beforeId);
        result.Insert(at < 0 ? result.Count : at, id);
        return result;
    }
}
