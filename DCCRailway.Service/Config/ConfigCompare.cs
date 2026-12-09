namespace DCCRailway.Service.Config;

/// <summary>
/// Compares an entry of the previous config with its entry in the next one, for carrying running state across a
/// rebuild: the old entry has a batch's renames applied first (<see cref="Renamed(MastConfig, IReadOnlyList{RenameRecord})"/>),
/// so an entry that was only renamed, or whose references were, compares as unchanged.
/// </summary>
/// <remarks>
/// Records compare their collection members by reference, so <see cref="SameMast"/> compares them structurally instead:
/// lists in order, dictionaries by their entries (order ignored). Ids of connections compare without case.
/// </remarks>
public static class ConfigCompare {
    /// <summary>The id <paramref name="id"/> of <paramref name="kind"/> has after <paramref name="renames"/>, applied in order.</summary>
    public static string NewId(IReadOnlyList<RenameRecord> renames, ConfigKind kind, string id) {
        ArgumentNullException.ThrowIfNull(renames);
        ArgumentNullException.ThrowIfNull(id);
        var comparer = ReferenceMap.IdComparer(kind);
        foreach (var r in renames)
            if (r.Kind == kind && comparer.Equals(r.OldId, id)) id = r.NewId;
        return id;
    }

    /// <summary>The mast as the renames leave it: its own id and every reference in it rewritten.</summary>
    public static MastConfig Renamed(MastConfig mast, IReadOnlyList<RenameRecord> renames) {
        ArgumentNullException.ThrowIfNull(mast);
        var c = Rewrite(new RailwayConfig { Signals = [mast] }, renames);
        return c.Signals[0] with { Id = NewId(renames, ConfigKind.Signals, mast.Id) };
    }

    /// <summary>The turnout as the renames leave it: its own id and every reference in it rewritten.</summary>
    public static TurnoutConfig Renamed(TurnoutConfig turnout, IReadOnlyList<RenameRecord> renames) {
        ArgumentNullException.ThrowIfNull(turnout);
        var c = Rewrite(new RailwayConfig { Turnouts = [turnout] }, renames);
        return c.Turnouts[0] with { Id = NewId(renames, ConfigKind.Turnouts, turnout.Id) };
    }

    private static RailwayConfig Rewrite(RailwayConfig c, IReadOnlyList<RenameRecord> renames) {
        ArgumentNullException.ThrowIfNull(renames);
        return renames.Aggregate(c, ReferenceMap.RewriteAll);
    }

    /// <summary>True when the two masts have the same contents (see the remarks).</summary>
    public static bool SameMast(MastConfig a, MastConfig b) {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id && a.System == b.System && SameEntries(a.Rules, b.Rules, StringComparer.Ordinal)
               && a.Heads.Count == b.Heads.Count && a.Heads.Zip(b.Heads).All(h => SameHead(h.First, h.Second));
    }

    private static bool SameHead(HeadConfig a, HeadConfig b) =>
        a.Name == b.Name && a.Driver == b.Driver && string.Equals(a.Connection, b.Connection, StringComparison.OrdinalIgnoreCase)
        && a.Address == b.Address && a.FlashPeriodMs == b.FlashPeriodMs && a.Style == b.Style
        && SameEntries(a.Aspects, b.Aspects, EqualityComparer<int>.Default) && SameEntries(a.Lamps, b.Lamps, EqualityComparer<int>.Default);

    private static bool SameEntries<T>(IReadOnlyDictionary<string, T>? a, IReadOnlyDictionary<string, T>? b, IEqualityComparer<T> values) {
        if (a is null || b is null) return a is null && b is null;
        return a.Count == b.Count && a.All(e => b.TryGetValue(e.Key, out var v) && values.Equals(e.Value, v));
    }
}
