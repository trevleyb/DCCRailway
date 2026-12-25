using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Import;

/// <summary>
/// Sorts an importer's items against the running config: an id the kind does not have is new; an existing item is merged with
/// the proposed one (keeping the fields the importer does not set) and is changed if that differs, else only counted as
/// unchanged. An id that another kind holds is still new: the checker reports it when the batch is applied.
/// </summary>
public sealed class ImportPlanner(RailwayConfig config) {
    private readonly List<ImportItem> _items = [];
    private int _unchanged;

    /// <summary>Offers one item. <paramref name="merge"/>(existing, proposed) is the existing item with the importer's fields replaced.</summary>
    public void Offer<T>(ConfigKind kind, T proposed, Func<T, T, T> merge, string id, string? name, string? area, string? address) where T : class {
        var existing = Existing<T>(kind, id);
        if (existing is null) {
            _items.Add(new ImportItem(kind, id, name, area, address, ImportChange.New, Json(proposed)));
            return;
        }
        var merged = Json(merge(existing, proposed));
        if (merged.GetRawText() == Json(existing).GetRawText()) _unchanged++;
        else _items.Add(new ImportItem(kind, id, name, area, address, ImportChange.Changed, merged));
    }

    public ImportProposal Build(string format, IReadOnlyList<ImportSkipped> skipped, IReadOnlyList<ImportNotice> notices) =>
        new(format, [.. _items], _unchanged, skipped, notices);

    private T? Existing<T>(ConfigKind kind, string id) where T : class {
        IEnumerable<object> list = kind switch {
            ConfigKind.Turnouts => config.Turnouts,
            ConfigKind.Lights   => config.Lights,
            ConfigKind.Sensors  => config.Sensors,
            ConfigKind.Blocks   => config.Blocks,
            ConfigKind.Locos    => config.Locos,
            ConfigKind.Lines    => config.Lines,
            ConfigKind.Panels   => config.Panels,
            ConfigKind.Routes   => config.Routes,
            ConfigKind.Signals  => config.Signals,
            ConfigKind.SignalSystems => config.SignalSystems,
            _                   => throw new ArgumentOutOfRangeException(nameof(kind), kind, "not an importable kind")
        };
        return list.OfType<T>().FirstOrDefault(item => string.Equals(IdOf(item), id, StringComparison.Ordinal));
    }

    private static string IdOf(object item) => item switch {
        AddressedConfig a => a.Id,
        SensorConfig s    => s.Id,
        BlockConfig b     => b.Id,
        LocoConfig l      => l.Id,
        LineConfig l      => l.Id,
        PanelConfig p     => p.Id,
        RouteConfig r     => r.Id,
        MastConfig m      => m.Id,
        SignalSystemConfig s => s.Id,
        _                 => ""
    };

    private static JsonElement Json<T>(T item) => JsonSerializer.SerializeToElement(item, ApiJson.Options);
}
