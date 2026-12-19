using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.Panels;

/// <summary>The layout's panels as Run trains shows them, read from the snapshot every time.</summary>
public static class PanelList {
    /// <summary>The panels: the whole-layout drawing first (Plan settings chooses it), then by <c>order</c> (none last), then by id.</summary>
    public static IReadOnlyList<PanelConfig> Ordered(RailwaySnapshot s) =>
        [.. (s.Config.Panels ?? []).OrderBy(p => p.Id != s.Config.Display?.WholeLayout).ThenBy(p => p.Order is null).ThenBy(p => p.Order)
                                   .ThenBy(p => p.Id, StringComparer.Ordinal)];

    /// <summary>The panel called <paramref name="id"/>, else the first; null only when the layout has none.</summary>
    public static PanelConfig? Find(RailwaySnapshot s, string? id) {
        var panels = Ordered(s);
        return panels.FirstOrDefault(p => p.Id == id) ?? panels.FirstOrDefault();
    }
}
