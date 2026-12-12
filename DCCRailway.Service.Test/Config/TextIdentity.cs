using DCCRailway.Service.Config;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// For tests that build the next config by hand rather than through a batch: the identity map a batch with these renames
/// would give, worked out from the ids. An item of <c>next</c> is the item of <c>previous</c> whose id the renames, in
/// order, take to its id. An id with no rename of its own that another is renamed into was removed, and the other item has
/// it now. An id a config only names (a connection a hand-built config has no entry for, say) counts as an item of it. A batch
/// replayed through <see cref="ConfigEdits.Apply"/> is the real thing; use this only where none exists.
/// </summary>
internal static class TextIdentity {
    public static IdentityMap Of(RailwayConfig previous, RailwayConfig next, params RenameRecord[] renames) =>
        Of(previous, next, (IReadOnlyList<RenameRecord>)renames);

    public static IdentityMap Of(RailwayConfig previous, RailwayConfig next, IReadOnlyList<RenameRecord> renames) =>
        new(Enum.GetValues<ConfigKind>().ToDictionary(kind => kind, kind => {
            var comparer = ReferenceMap.IdComparer(kind);
            var renamed = renames.Where(r => r.Kind == kind).Select(r => r.OldId).ToHashSet(comparer);
            var before = Ids(previous, kind, comparer);
            var takenBy = before.Where(renamed.Contains).Select(id => Follow(kind, id)).ToHashSet(comparer);
            var byNewId = new Dictionary<string, string>(comparer);
            foreach (var id in before)
                if (renamed.Contains(id) || !takenBy.Contains(id)) byNewId.TryAdd(Follow(kind, id), id);
            return Ids(next, kind, comparer).Select(id => (byNewId.GetValueOrDefault(id), id)).ToList();

            string Follow(ConfigKind k, string id) {
                foreach (var r in renames)
                    if (r.Kind == k && comparer.Equals(r.OldId, id)) id = r.NewId;
                return id;
            }
        }));

    private static List<string> Ids(RailwayConfig c, ConfigKind kind, StringComparer comparer) =>
        ConfigEdits.Items(c, kind).Select(ConfigEdits.IdOf)
                   .Concat(ReferenceMap.References(c).Where(r => r.Target == kind).Select(r => r.Id))
                   .Distinct(comparer).ToList();
}
