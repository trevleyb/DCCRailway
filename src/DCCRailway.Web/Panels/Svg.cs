using System.Globalization;

namespace DCCRailway.Web.Panels;

/// <summary>
/// What the panel's SVG is written with: numbers in the invariant culture, and colours as the style's tokens, so the plan follows
/// the style and its dark mode (presentation attributes take <c>var()</c>). Quiet is the one fixed grey: it reads on both.
/// </summary>
public static class Svg {
    public const string Surface = "var(--dcc-panel)";
    public const string Ink = "var(--dcc-text)";
    public const string Muted = "var(--dcc-muted)";
    public const string UnknownInk = "var(--dcc-muted)";     // the muted grey: amber is kept for occupied
    public const string UnknownTint = "var(--dcc-panel-2)";
    public const string ActiveBorder = "var(--dcc-accent)";
    public const string Accent = "var(--dcc-accent)";
    public const string Quiet = "#7A8697";                   // a closed turnout's ring, a block not known: a mid grey, light or dark

    /// <summary>The smallest font size, in user units: 13 px at the narrowest scale (40 px for a 48-unit column).</summary>
    public const double MinFont = 16;

    /// <summary>A number as SVG wants it: invariant, at most two decimals.</summary>
    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A piece's opacity attribute: null (left out) when it has none or is fully opaque.</summary>
    public static string? Opacity(double? opacity) => opacity is { } o && o < 1 ? N(Math.Max(0, o)) : null;
}
