using System.Globalization;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>How the roster is ordered.</summary>
public enum RosterSort { Name, Road, Address, Id }

/// <summary>The roster: the locos searched, narrowed by tag and status, and sorted.</summary>
public static class Roster {
    /// <summary>
    /// The locos where every word of <paramref name="search"/> (trimmed, ignoring case) is found in one of: the id, name, road,
    /// number, owner, era, status, a tag, a function label, or the address as digits; with <paramref name="tag"/> among their tags
    /// and <paramref name="status"/> their status (each ignoring case; null or blank: any). Ties of any sort fall back to the id.
    /// </summary>
    public static IReadOnlyList<LocoConfig> Query(ConfigSnapshot c, string? search, string? tag, string? status, RosterSort sort) {
        ArgumentNullException.ThrowIfNull(c);
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        tag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        var shown = c.Locos.Where(l =>
            (tag is null || (l.Tags ?? []).Any(t => string.Equals(t.Trim(), tag, StringComparison.OrdinalIgnoreCase)))
            && (status is null || string.Equals(l.Status?.Trim(), status, StringComparison.OrdinalIgnoreCase))
            && words.All(w => Fields(l).Any(f => f.Contains(w, StringComparison.OrdinalIgnoreCase))));
        return shown.Order(Comparer(sort)).ToList();
    }

    /// <summary>Every tag of the roster, once (ignoring case, the first spelling met), sorted naturally.</summary>
    public static IReadOnlyList<string> Tags(ConfigSnapshot c) => Distinct(c.Locos.SelectMany(l => l.Tags ?? []));

    /// <summary>Every status of the roster, once (ignoring case, the first spelling met), sorted naturally.</summary>
    public static IReadOnlyList<string> Statuses(ConfigSnapshot c) => Distinct(c.Locos.Select(l => l.Status));

    private static IReadOnlyList<string> Distinct(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())
            .DistinctBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Order(Comparer<string>.Create(Board.CompareNatural)).ToList();

    private static IEnumerable<string> Fields(LocoConfig l) {
        yield return l.Id;
        yield return l.Address.ToString(CultureInfo.InvariantCulture);
        foreach (var f in new[] { l.Name, l.Road, l.RoadNumber, l.Owner, l.Era, l.Status }) {
            if (f is not null) yield return f;
        }
        foreach (var t in l.Tags ?? []) yield return t;
        foreach (var f in l.Functions ?? []) yield return f.Label;
    }

    private static IComparer<LocoConfig> Comparer(RosterSort sort) => Comparer<LocoConfig>.Create((a, b) => {
        var first = sort switch {
            RosterSort.Name    => Natural(a.Name.OrNull() ?? a.Id, b.Name.OrNull() ?? b.Id),
            RosterSort.Road    => ThenNumber(a, b),
            RosterSort.Address => a.Address.CompareTo(b.Address),
            _                  => 0
        };
        return first != 0 ? first : Board.CompareNatural(a.Id, b.Id);
    });

    /// <summary>By road, then number, naturally; a loco with no road after every one with a road.</summary>
    private static int ThenNumber(LocoConfig a, LocoConfig b) {
        var road = NullsLast(a.Road.OrNull(), b.Road.OrNull());
        return road != 0 ? road : NullsLast(a.RoadNumber.OrNull(), b.RoadNumber.OrNull());
    }

    private static int NullsLast(string? a, string? b) =>
        (a, b) switch {
            (null, null) => 0,
            (null, _)    => 1,
            (_, null)    => -1,
            _            => Natural(a, b)
        };

    private static int Natural(string a, string b) => Board.CompareNatural(a.Trim(), b.Trim()) is var n && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase) ? 0 : n;

    private static string? OrNull(this string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
