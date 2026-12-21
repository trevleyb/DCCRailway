using System.Globalization;

namespace DCCRailway.Web.Panels;

/// <summary>What the panel's SVG is written with: numbers in the invariant culture, and the fascia's colours as plain values.</summary>
public static class Svg {
    public const string Surface = "#F7F8F4";      // --dcc-surface
    public const string Ink = "#17262B";          // --dcc-ink
    public const string ThrownTint = "#D6E6FA";   // --dcc-thrown-tint
    public const string ThrownBorder = "#1B57A0"; // --dcc-thrown-border
    public const string UnknownInk = "#526072";   // --dcc-unknown-ink (the muted grey: amber is kept for occupied)
    public const string UnknownTint = "#F6F8FB";  // --dcc-unknown-tint (Cobalt's --dcc-panel-2)
    public const string ActiveBorder = "#2E6B2A"; // --dcc-active-border

    /// <summary>The smallest font size, in user units: 13 px at the narrowest scale (40 px for a 48-unit column).</summary>
    public const double MinFont = 16;

    /// <summary>A number as SVG wants it: invariant, at most two decimals.</summary>
    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A piece's opacity attribute: null (left out) when it has none or is fully opaque.</summary>
    public static string? Opacity(double? opacity) => opacity is { } o && o < 1 ? N(Math.Max(0, o)) : null;
}
