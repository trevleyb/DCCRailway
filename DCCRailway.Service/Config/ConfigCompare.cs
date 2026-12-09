using DCCRailway.Controller.Connections.Config;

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

    /// <summary>True when the two masts have the same contents (see the remarks): <see cref="SameHardware"/> and the same rules.</summary>
    public static bool SameMast(MastConfig a, MastConfig b) =>
        SameHardware(a, b) && SameEntries(a.Rules, b.Rules, StringComparer.Ordinal);

    /// <summary>True when the two masts have the same id, system and heads: what their drivers are made from. Rules aside.</summary>
    public static bool SameHardware(MastConfig a, MastConfig b) {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id && a.System == b.System
               && a.Heads.Count == b.Heads.Count && a.Heads.Zip(b.Heads).All(h => SameHead(h.First, h.Second));
    }

    /// <summary>
    /// True when a mast shows the same on its hardware for every aspect: <see cref="SameHardware"/> once
    /// <paramref name="old"/> is <see cref="Renamed(MastConfig, IReadOnlyList{RenameRecord})"/>, and its signal system
    /// (a system or a rule book as a system; null when there is none) defines the same aspects. When false the mast needs
    /// a new driver and a resend.
    /// </summary>
    public static bool SameDriver(MastConfig old, SignalSystemConfig? oldSystem, MastConfig next, SignalSystemConfig? nextSystem,
                                  IReadOnlyList<RenameRecord> renames) =>
        SameHardware(Renamed(old, renames), next) && SameAspects(oldSystem, nextSystem);

    /// <summary>The two systems define the same aspects, heads and lamp states (their ids aside; a rename keeps a system).</summary>
    public static bool SameAspects(SignalSystemConfig? a, SignalSystemConfig? b) {
        if (a is null || b is null) return a is null && b is null;
        var lamps = Comparer<string>(StringComparer.Ordinal);                    // lamp → state
        var heads = Comparer<IReadOnlyDictionary<string, string>>(lamps);       // head → lamps
        return SameEntries(a.Aspects, b.Aspects, heads);                         // aspect → heads
    }

    /// <summary>
    /// True when the two connections are configured alike apart from their ids: the same plugin, adapter, pollers (in
    /// order), stop-on-disconnect and options. Such a connection can keep running under a new id.
    /// </summary>
    public static bool SameConnection(ConnectionConfig a, ConnectionConfig b) {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Plugin == b.Plugin && a.Adapter == b.Adapter && a.Pollers.SequenceEqual(b.Pollers)
               && a.StopOnDisconnect == b.StopOnDisconnect && SameEntries(a.Options, b.Options, StringComparer.Ordinal);
    }

    /// <summary>Dictionaries compared by their entries, values by <paramref name="values"/>.</summary>
    private static IEqualityComparer<IReadOnlyDictionary<string, T>> Comparer<T>(IEqualityComparer<T> values) =>
        EqualityComparer<IReadOnlyDictionary<string, T>>.Create((x, y) => SameEntries(x, y, values), _ => 0);

    private static bool SameHead(HeadConfig a, HeadConfig b) =>
        a.Name == b.Name && a.Driver == b.Driver && string.Equals(a.Connection, b.Connection, StringComparison.OrdinalIgnoreCase)
        && a.Address == b.Address && a.FlashPeriodMs == b.FlashPeriodMs && a.Style == b.Style
        && SameEntries(a.Aspects, b.Aspects, EqualityComparer<int>.Default) && SameEntries(a.Lamps, b.Lamps, EqualityComparer<int>.Default);

    private static bool SameEntries<T>(IReadOnlyDictionary<string, T>? a, IReadOnlyDictionary<string, T>? b, IEqualityComparer<T> values) {
        if (a is null || b is null) return a is null && b is null;
        return a.Count == b.Count && a.All(e => b.TryGetValue(e.Key, out var v) && values.Equals(e.Value, v));
    }
}
