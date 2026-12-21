using System.Text.Json;
using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Service.Config;

/// <summary>
/// Compares an entry of the previous config with its entry in the next one, for carrying running state across a
/// rebuild: the old entry is first moved to the ids the batch's items have after it (<see cref="Renamed(MastConfig, IdentityMap)"/>),
/// so an entry that was only renamed, or whose references were, compares as unchanged.
/// </summary>
/// <remarks>
/// Records compare their collection members by reference, so <see cref="SameMast"/> compares them structurally instead:
/// lists in order, dictionaries by their entries (order ignored). Ids of connections compare without case.
/// </remarks>
public static class ConfigCompare {
    /// <summary>
    /// The mast as the batch leaves it: its id and every reference in it moved to the id its item has now
    /// (<see cref="Forward"/>). For a mast the batch kept.
    /// </summary>
    public static MastConfig Renamed(MastConfig mast, IdentityMap identity) {
        ArgumentNullException.ThrowIfNull(mast);
        var c = Forward(new RailwayConfig { Signals = [mast] }, identity);
        return c.Signals[0] with { Id = identity.NewId(ConfigKind.Signals, mast.Id) ?? mast.Id };
    }

    /// <summary>
    /// The turnout as the batch leaves it: its id and every reference in it moved to the id its item has now
    /// (<see cref="Forward"/>). For a turnout the batch kept.
    /// </summary>
    public static TurnoutConfig Renamed(TurnoutConfig turnout, IdentityMap identity) {
        ArgumentNullException.ThrowIfNull(turnout);
        var c = Forward(new RailwayConfig { Turnouts = [turnout] }, identity);
        return c.Turnouts[0] with { Id = identity.NewId(ConfigKind.Turnouts, turnout.Id) ?? turnout.Id };
    }

    /// <summary>
    /// <paramref name="c"/> (part of the config before a batch) with every reference moved to the id its item has after the
    /// batch, all at once, so ids can swap. A reference to an item the batch removed names nothing afterwards, even when
    /// its id was given to another item. A rule slot names a block, turnout or signal by id alone, so each is looked up; a
    /// system the map doesn't have is a rule book (not an item) and is kept.
    /// </summary>
    private static RailwayConfig Forward(RailwayConfig c, IdentityMap identity) {
        ArgumentNullException.ThrowIfNull(identity);
        var moves = new List<(ConfigKind Kind, string Id, string? Now)>();
        foreach (var (kind, id, _) in ReferenceMap.References(c)) {
            if (moves.Any(m => m.Kind == kind && ReferenceMap.IdComparer(kind).Equals(m.Id, id))) continue;
            var now = Now(kind, id);
            if (now is null || !string.Equals(now, id, StringComparison.Ordinal)) moves.Add((kind, id, now));
        }
        // Each through a spare id that names nothing; a removed item's reference stays on its spare.
        var renames = moves.Select(m => new RenameRecord(m.Kind, m.Id, Spare(m.Kind, m.Id)))
                           .Concat(moves.Where(m => m.Now is not null).Select(m => new RenameRecord(m.Kind, Spare(m.Kind, m.Id), m.Now!)));
        return renames.Aggregate(c, ReferenceMap.RewriteAll);

        string? Now(ConfigKind kind, string id) => kind switch {
            ConfigKind.Blocks or ConfigKind.Turnouts or ConfigKind.Signals =>
                identity.NewId(ConfigKind.Blocks, id) ?? identity.NewId(ConfigKind.Turnouts, id) ?? identity.NewId(ConfigKind.Signals, id),
            ConfigKind.SignalSystems => identity.NewId(kind, id) ?? id,
            _ => identity.NewId(kind, id)
        };

        static string Spare(ConfigKind kind, string id) => IdentityMap.Nothing($"{kind}\0{id}");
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
    /// <paramref name="old"/> is <see cref="Renamed(MastConfig, IdentityMap)"/>, and its signal system
    /// (a system or a rule book as a system; null when there is none) defines the same aspects. When false the mast needs
    /// a new driver and a resend.
    /// </summary>
    public static bool SameDriver(MastConfig old, SignalSystemConfig? oldSystem, MastConfig next, SignalSystemConfig? nextSystem,
                                  IdentityMap identity) =>
        SameHardware(Renamed(old, identity), next) && SameAspects(oldSystem, nextSystem);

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
               && a.StopOnDisconnect == b.StopOnDisconnect && SameEntries(a.Options, b.Options, StringComparer.Ordinal)
               && SameJson(a.Settings, b.Settings);
    }

    /// <summary>Settings compared as JSON values: a file's indented copy and the web app's compact one are the same.</summary>
    private static bool SameJson(JsonElement? a, JsonElement? b) =>
        a is { } x && b is { } y ? JsonElement.DeepEquals(x, y) : a is null && b is null;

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
