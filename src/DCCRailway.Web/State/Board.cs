using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Service.Api;
using DCCRailway.Service.Routes;

namespace DCCRailway.Web.State;

/// <summary>One configured item on the Status board: its kind, id, and the name and area the config gives it (null when it has none).</summary>
public sealed record BoardItem(StateKind Kind, string Id, string? Name, string? Area);

/// <summary>The items of one area; <paramref name="Area"/> is null for "No area", and <paramref name="Title"/> is the spelling shown.</summary>
public sealed record AreaGroup(string? Area, string Title, IReadOnlyList<BoardItem> Items);

/// <summary>The Status board's rules (grouping, order, search, what needs attention), kept apart from rendering so they can be tested.</summary>
public static class Board {
    private const string NoArea = "No area";

    /// <summary>The kinds the board groups by area: the only ones an area filter can show (sensors are not on the board).</summary>
    private static readonly StateKind[] AreaKinds = [StateKind.Turnout, StateKind.Light, StateKind.Block, StateKind.Signal, StateKind.Route];

    /// <summary>One item per configured item of <paramref name="kind"/>, in config order, with its name and area from the config.</summary>
    public static IReadOnlyList<BoardItem> Items(RailwaySnapshot s, StateKind kind) {
        var c = s.Config;
        return kind switch {
            StateKind.Connection => c.Connections.Select(x => new BoardItem(kind, x.Id, null, null)).ToList(),
            StateKind.Loco       => c.Locos.Select(x => new BoardItem(kind, x.Id, x.Name, null)).ToList(),
            StateKind.Turnout    => c.Turnouts.Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            StateKind.Light      => c.Lights.Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            StateKind.Sensor     => c.Sensors.Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            StateKind.Block      => c.Blocks.Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            StateKind.Signal     => c.Signals.Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            StateKind.Route      => c.Routes.Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            StateKind.Turntable  => (c.Turntables ?? []).Select(x => new BoardItem(kind, x.Id, x.Name, x.Area)).ToList(),
            _                    => []
        };
    }

    /// <summary>
    /// The items grouped by area: areas are trimmed and compared ignoring case, the title is the first spelling met, groups
    /// are in natural order of title with "No area" last, and the items of a group are in natural order of id.
    /// </summary>
    public static IReadOnlyList<AreaGroup> Group(IEnumerable<BoardItem> items) {
        var byArea = new Dictionary<string, (string Title, List<BoardItem> Items)>(StringComparer.OrdinalIgnoreCase);
        List<BoardItem> none = [];
        foreach (var item in items) {
            var area = Trimmed(item.Area);
            if (area is null) {
                none.Add(item);
            } else if (byArea.TryGetValue(area, out var g)) {
                g.Items.Add(item);
            } else {
                byArea[area] = (area, [item]);
            }
        }
        var groups = byArea.Values
            .OrderBy(g => g.Title, Comparer<string>.Create(CompareNatural))
            .Select(g => new AreaGroup(g.Title, g.Title, Sorted(g.Items))).ToList();
        if (none.Count > 0) groups.Add(new AreaGroup(null, NoArea, Sorted(none)));
        return groups;
    }

    /// <summary>Every area of the kinds the board groups by area, one per area (the first spelling met), in natural order.</summary>
    public static IReadOnlyList<string> Areas(RailwaySnapshot s) =>
        Group(AreaKinds.SelectMany(k => Items(s, k))).Where(g => g.Area is not null).Select(g => g.Title).ToList();

    /// <summary>True when every whitespace-separated word of <paramref name="search"/> is in the id, the name or the area, ignoring case; an empty search matches all.</summary>
    public static bool Matches(BoardItem item, string? search) {
        if (string.IsNullOrWhiteSpace(search)) return true;
        foreach (var word in search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) {
            if (!Contains(item.Id, word) && !Contains(item.Name, word) && !Contains(item.Area, word)) return false;
        }
        return true;
    }

    /// <summary>
    /// True when the item's state is not known, or it has not got where it was sent (a turnout), is held or out of step (a signal),
    /// has no power (a connection) or is being set (a route). Normal running (occupied, thrown, set, on) is not attention, and a loco
    /// never needs it. An item with no snapshot entry (around a config change) does not. Connection ids match ignoring case, as
    /// the chips match them.
    /// </summary>
    public static bool NeedsAttention(RailwaySnapshot s, BoardItem item) {
        switch (item.Kind) {
            case StateKind.Connection: {
                var x = s.Connections.FirstOrDefault(c => string.Equals(c.Id, item.Id, StringComparison.OrdinalIgnoreCase));
                return x is not null && (x.State != ConnectionState.Connected || x.Power != true);
            }
            case StateKind.Turnout: {
                var x = s.Turnouts.FirstOrDefault(t => t.Id == item.Id);
                return x is not null && (x.Position == DCCTurnoutState.Unknown ||
                                         (x.Commanded is { } cmd && cmd != DCCTurnoutState.Unknown && cmd != x.Position));
            }
            case StateKind.Light:
                return s.Lights.FirstOrDefault(l => l.Id == item.Id) is { On: null };
            case StateKind.Sensor: {
                var x = s.Sensors.FirstOrDefault(c => c.Id == item.Id);
                return x is not null && (x.Active is null || x.Invalid);
            }
            case StateKind.Block:
                return s.Blocks.FirstOrDefault(b => b.Id == item.Id) is { Occupied: null };
            case StateKind.Signal: {
                var x = s.Signals.FirstOrDefault(g => g.Id == item.Id);
                return x is not null && (x.Aspect is null || x.Held || !x.InStep);
            }
            case StateKind.Route:
                return s.Routes.FirstOrDefault(r => r.Id == item.Id) is { State: RouteState.Setting };
            default:
                return false;
        }
    }

    /// <summary>
    /// A total order on ids: digit runs compare as numbers (leading zeros and length beyond a long do not matter), the rest
    /// ordinally ignoring case; strings equal under that compare ordinally, so the order is stable.
    /// </summary>
    public static int CompareNatural(string a, string b) {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length) {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j])) {
                var ie = i; while (ie < a.Length && char.IsAsciiDigit(a[ie])) ie++;
                var je = j; while (je < b.Length && char.IsAsciiDigit(b[je])) je++;
                var x = a.AsSpan(i, ie - i).TrimStart('0');
                var y = b.AsSpan(j, je - j).TrimStart('0');
                var byLength = x.Length.CompareTo(y.Length);
                if (byLength != 0) return byLength;
                var byDigits = x.CompareTo(y, StringComparison.Ordinal);
                if (byDigits != 0) return byDigits;
                i = ie; j = je;
            } else {
                var byChar = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (byChar != 0) return byChar;
                i++; j++;
            }
        }
        var rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(a, b);
    }

    private static string? Trimmed(string? area) => string.IsNullOrWhiteSpace(area) ? null : area.Trim();

    private static List<BoardItem> Sorted(List<BoardItem> items) => items.OrderBy(i => i.Id, Comparer<string>.Create(CompareNatural)).ToList();

    private static bool Contains(string? text, string word) => text is not null && text.Contains(word, StringComparison.OrdinalIgnoreCase);
}
