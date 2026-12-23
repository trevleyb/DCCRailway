using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>A loco's badge (Roster, throttles): its road number, else its address, in one of six fixed colours by its place in the roster.</summary>
public static class LocoBadges {
    /// <summary>How many badge colours dcc.css has (<c>.dcc-badge--0</c> to <c>--5</c>).</summary>
    public const int Colours = 6;

    public static string Text(LocoConfig loco) => string.IsNullOrWhiteSpace(loco.RoadNumber) ? loco.Address.ToString() : loco.RoadNumber.Trim();

    /// <summary>The loco's colour (0 to 5): its first place among <paramref name="locos"/>; 0 when it is not there.</summary>
    public static int Colour(IReadOnlyList<LocoConfig> locos, string id) {
        for (var i = 0; i < locos.Count; i++) if (locos[i].Id == id) return i % Colours;
        return 0;
    }
}
