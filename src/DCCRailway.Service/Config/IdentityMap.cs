namespace DCCRailway.Service.Config;

/// <summary>
/// Which item in a config is which item in the one before it, found by following items through an edit batch rather than
/// by comparing id text. An id removed and reused by another item is a different item, so no state may carry across it.
/// Rule books are not items and are not in the map. Connection ids compare without case; other kinds exactly.
/// </summary>
public sealed class IdentityMap {
    private readonly Dictionary<ConfigKind, Dictionary<string, string>> _toOld;
    private readonly Dictionary<ConfigKind, Dictionary<string, string>> _toNew;

    /// <summary>One entry per item in the result: the id it had before the batch (null if the batch added it) and its id now.</summary>
    internal IdentityMap(IReadOnlyDictionary<ConfigKind, List<(string? Old, string New)>> items) {
        _toOld = [];
        _toNew = [];
        foreach (var kind in Enum.GetValues<ConfigKind>()) {
            var comparer = ReferenceMap.IdComparer(kind);
            var toOld = new Dictionary<string, string>(comparer);
            var toNew = new Dictionary<string, string>(comparer);
            if (items.TryGetValue(kind, out var list)) {
                foreach (var (oldId, newId) in list) {
                    if (oldId is null) continue;
                    toOld[newId] = oldId;
                    toNew[oldId] = newId;
                }
            }
            _toOld[kind] = toOld;
            _toNew[kind] = toNew;
        }
    }

    private IdentityMap(Dictionary<ConfigKind, Dictionary<string, string>> toOld, Dictionary<ConfigKind, Dictionary<string, string>> toNew) {
        _toOld = toOld;
        _toNew = toNew;
    }

    /// <summary>The id the item now called <paramref name="newId"/> had before the batch; null if the batch added it.</summary>
    public string? OldId(ConfigKind kind, string newId) => _toOld[kind].GetValueOrDefault(newId);

    /// <summary>The id the item that was called <paramref name="oldId"/> has now; null if the batch removed it.</summary>
    public string? NewId(ConfigKind kind, string oldId) => _toNew[kind].GetValueOrDefault(oldId);

    /// <summary>The map that undoes this one: from the config after the batch back to the one before it (a rollback).</summary>
    public IdentityMap Reversed() => new(_toNew, _toOld);

    /// <summary>
    /// An id made from <paramref name="id"/> that names no item: for state of an item the batch removed, so it can never be
    /// matched to another item. See <see cref="NamesNothing"/>.
    /// </summary>
    internal static string Nothing(string id) => "\0" + id;

    /// <summary>True for an id made by <see cref="Nothing"/>.</summary>
    internal static bool NamesNothing(string id) => id.StartsWith('\0');

    /// <summary>The map of no edits: every id is itself.</summary>
    public static IdentityMap Unchanged(RailwayConfig c) {
        ArgumentNullException.ThrowIfNull(c);
        return new IdentityMap(Enum.GetValues<ConfigKind>().ToDictionary(k => k,
            k => ConfigEdits.Items(c, k).Select(i => ((string?)ConfigEdits.IdOf(i), ConfigEdits.IdOf(i))).ToList()));
    }
}
