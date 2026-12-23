using DCCRailway.Service.Config;
using DCCRailway.Web.State;

namespace DCCRailway.Web.Components.Throttle;

/// <summary>One page of function keys: its title and always 8 slots (null: past the loco's last key).</summary>
public sealed record FunctionPage(string Title, IReadOnlyList<LocoFunction?> Slots);

/// <summary>
/// A loco's keys cut into pages of 8 (§1c): Favourites first (the ★ keys, 8 a page, in number order), then F0–F7, F8–F15, … to
/// the loco's highest key; a loco with fewer keys has fewer pages, a station to F68 more. A number in range the loco does not
/// name is a key all the same, labelled by its number.
/// </summary>
public static class FunctionPaging {
    public const int PerPage = 8;

    public static IReadOnlyList<FunctionPage> Pages(LocoConfig loco) {
        var keys = Cab.Functions(loco);
        var pages = new List<FunctionPage>();
        var favourites = keys.Where(f => f.Favourite).ToList();
        for (var i = 0; i < favourites.Count; i += PerPage) {
            pages.Add(new FunctionPage(i == 0 ? "Favourites" : $"Favourites {i / PerPage + 1}", Slots(favourites.Skip(i).Take(PerPage))));
        }
        if (keys.Count == 0) return pages;
        var byNumber = keys.ToDictionary(f => f.Number);
        var last = keys.Max(f => f.Number);
        for (var first = 0; first <= last; first += PerPage) {
            var end = Math.Min(first + PerPage - 1, last);
            var range = Enumerable.Range(first, end - first + 1).Select(n => byNumber.TryGetValue(n, out var f) ? f : new LocoFunction(n, $"F{n}")).ToList();
            pages.Add(new FunctionPage($"F{first}–F{end}", Slots(range)));
        }
        return pages;
    }

    /// <summary>Whether the loco names this key (a number in range it does not name is drawn quieter).</summary>
    public static bool Named(LocoFunction key, LocoConfig loco) => Cab.Functions(loco).Any(f => f.Number == key.Number);

    private static List<LocoFunction?> Slots(IEnumerable<LocoFunction> keys) {
        var slots = keys.Cast<LocoFunction?>().ToList();
        while (slots.Count < PerPage) slots.Add(null);
        return slots;
    }
}
