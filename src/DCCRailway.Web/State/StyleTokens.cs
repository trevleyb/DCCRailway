using System.Globalization;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>
/// A style as the CSS custom properties every page is drawn with. The style names an accent and a background; the rest is worked
/// out (<see cref="StyleColours"/>) as the look design sets it; text on the accent and on the background is checked (a warning).
/// fascia.css holds Cobalt's tokens as its defaults, for the moment before this device's pick is known.
/// </summary>
public static class StyleTokens {
    private const string LinesTrack = "#3F4E63", SoftTrack = "#A9B4C4", Muted = StyleColours.Muted;
    private const string Shadow = "0 1px 2px rgba(21, 32, 46, 0.06), 0 8px 24px rgba(21, 32, 46, 0.06)";

    /// <summary>The style's tokens, name to value, in a fixed order.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Of(StyleConfig style) {
        ArgumentNullException.ThrowIfNull(style);
        var accent = style.Accent.ToUpperInvariant();
        var bg = style.Background.ToUpperInvariant();
        var metro = style.Map == Styles.Metro;
        var r = style.Radius ?? Styles.DefaultRadius;
        var (red, green, blue) = StyleColours.Rgb(accent);
        return [
            new("--dcc-accent", accent),
            new("--dcc-accent-ink", StyleColours.InkOn(accent)),
            new("--dcc-accent-text", StyleColours.TextShade(accent)),
            new("--dcc-soft", StyleColours.Mix(accent, StyleColours.White, 0.88)),
            new("--dcc-bg", bg),
            new("--dcc-map-bg", StyleColours.Mix(bg, StyleColours.White, 0.75)),
            new("--dcc-panel", StyleColours.White),
            new("--dcc-panel-2", StyleColours.Mix(bg, StyleColours.White, 0.5)),
            new("--dcc-line", StyleColours.Mix(bg, StyleColours.Slate, 0.12)),
            new("--dcc-text", StyleColours.Slate),
            new("--dcc-muted", Muted),
            new("--dcc-track-west", metro ? (style.TrackWest ?? Styles.DefaultTrackWest).ToUpperInvariant() : LinesTrack),
            new("--dcc-track-east", metro ? (style.TrackEast ?? accent).ToUpperInvariant() : LinesTrack),
            new("--dcc-track-soft", SoftTrack),
            new("--dcc-radius", Px(r)),
            new("--dcc-radius-big", Px(r + 4)),
            new("--dcc-shadow", style.Shadows ?? true ? Shadow : "none"),
            new("--dcc-glow", style.Glow ?? true ? $"drop-shadow(0 0 7px rgba({red}, {green}, {blue}, 0.45))" : "none"),
            new("--dcc-heading-case", style.CapitalHeadings ?? false ? "uppercase" : "none"),
            new("--dcc-heading-spacing", style.CapitalHeadings ?? false ? "1px" : "normal"),
        ];
    }

    /// <summary>The tokens as a rule for the whole page: <c>:root{--dcc-accent:#2952E3;…}</c>.</summary>
    public static string Css(StyleConfig style) => ":root{" + Inline(style) + "}";

    /// <summary>The tokens as declarations for a <c>style</c> attribute, so one element (a preview) shows another style.</summary>
    public static string Inline(StyleConfig style) => string.Concat(Of(style).Select(kv => $"{kv.Key}:{kv.Value};"));

    private static string Px(int n) => n.ToString(CultureInfo.InvariantCulture) + "px";
}
