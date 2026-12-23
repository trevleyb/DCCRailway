using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.Panels;

/// <summary>
/// Numbers on the plan: the id a turnout, block or signal shows beside its piece, or null. An item shows its id when its own
/// <c>showLabel</c> says so, else when the layout's <c>display.showLabels</c> does (shown when neither is set). An item the layout
/// does not have shows nothing; its piece's own name already says it is missing.
/// </summary>
public static class PanelLabels {
    public static string? Turnout(RailwaySnapshot? s, PieceConfig piece) => Turnout(s, piece.Turnout);

    /// <summary>The number turnout <paramref name="id"/> shows on the plan, or null.</summary>
    public static string? Turnout(RailwaySnapshot? s, string? id) =>
        s is not null && id is not null && s.Config.Turnouts.FirstOrDefault(t => t.Id == id) is { } t && Shows(s, t.ShowLabel) ? id : null;

    public static string? Block(RailwaySnapshot? s, string blockId) =>
        s is not null && s.Config.Blocks.FirstOrDefault(b => b.Id == blockId) is { } b && Shows(s, b.ShowLabel) ? blockId : null;

    public static string? Signal(RailwaySnapshot? s, PieceConfig piece) =>
        s is not null && piece.Signal is { } id && s.Config.Signals.FirstOrDefault(m => m.Id == id) is { } m && Shows(s, m.ShowLabel) ? id : null;

    private static bool Shows(RailwaySnapshot s, bool? own) => own ?? s.Config.Display?.ShowLabels ?? DisplayConfig.Defaults.ShowLabels ?? true;
}
