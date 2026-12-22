using System.Globalization;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>
/// A style as the CSS custom properties every page is drawn with. The style names an accent and a background; the rest is worked
/// out (<see cref="StyleColours"/>) as the look design sets it; text on the accent and on the background is checked (a warning).
/// fascia.css holds Cobalt's tokens as its defaults, for the moment before this device's pick is known.
/// Each style also has a dark set, worked out from the same two colours: the style's background tints a dark slate, so a warm style
/// stays warm. Its mode says which set the page gets: light, dark, or both, the dark one inside a prefers-color-scheme query, so the
/// page follows the device with no code running.
/// </summary>
public static class StyleTokens {
    private const string LinesTrack = "#3F4E63", SoftTrack = "#A9B4C4", Muted = StyleColours.Muted;
    private const string Shadow = "0 1px 2px rgba(21, 32, 46, 0.06), 0 8px 24px rgba(21, 32, 46, 0.06)";
    private const string NightShadow = "0 1px 2px rgba(0, 0, 0, 0.5), 0 8px 24px rgba(0, 0, 0, 0.35)";
    private const string NightLinesTrack = "#B4BFCD", NightSoftTrack = "#4C5A6B";
    /// <summary>A metro map's other track in dark: 3.4 to 1 on the dark map, where the soft track is a faint 2.1.</summary>
    private const string NightMetroOther = "#6B7A8C";
    private const string Stop = "#D42F1E", Amber = "#F2B230";

    /// <summary>The style's tokens, name to value, in a fixed order: its light set, or with <paramref name="dark"/> its dark set.
    /// Each set also names its <c>color-scheme</c>, so the browser's own controls match.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Of(StyleConfig style, bool dark = false) {
        ArgumentNullException.ThrowIfNull(style);
        var accent = style.Accent.ToUpperInvariant();
        var bg = style.Background.ToUpperInvariant();
        var metro = style.Map == Styles.Metro;
        var r = style.Radius ?? Styles.DefaultRadius;
        var (red, green, blue) = StyleColours.Rgb(accent);
        string Night(string shade) => StyleColours.Mix(shade, bg, 0.06);
        var panel = dark ? Night("#17212E") : StyleColours.White;
        var soft = StyleColours.Mix(accent, dark ? panel : StyleColours.White, dark ? 0.78 : 0.88);
        var lines = dark ? NightLinesTrack : LinesTrack;
        return [
            new("--dcc-accent", accent),
            new("--dcc-accent-ink", StyleColours.InkOn(accent)),
            // in dark the soft fill is lighter than the panel, so accent text is made to read on it (and so on the panel too)
            new("--dcc-accent-text", dark ? StyleColours.TextShadeOn(accent, soft) : StyleColours.TextShade(accent)),
            new("--dcc-soft", soft),
            new("--dcc-bg", dark ? Night(StyleColours.Night) : bg),
            new("--dcc-map-bg", dark ? Night("#131C27") : StyleColours.Mix(bg, StyleColours.White, 0.75)),
            new("--dcc-panel", panel),
            new("--dcc-panel-2", dark ? Night("#1E2A39") : StyleColours.Mix(bg, StyleColours.White, 0.5)),
            new("--dcc-line", dark ? "#3B4859" : StyleColours.Mix(bg, StyleColours.Slate, 0.12)),
            new("--dcc-text", dark ? StyleColours.NightText : StyleColours.Slate),
            new("--dcc-muted", dark ? StyleColours.NightMuted : Muted),
            new("--dcc-track-west", metro ? (style.TrackWest ?? Styles.DefaultTrackWest).ToUpperInvariant() : lines),
            new("--dcc-track-east", metro ? (style.TrackEast ?? accent).ToUpperInvariant() : lines),
            new("--dcc-track-soft", dark ? NightSoftTrack : SoftTrack),
            // a metro map: the layout's two mains in the style's colours, every other line soft (PieceLook.PlanSlot)
            .. (metro ? (KeyValuePair<string, string>[]) [
                new("--dcc-plan-main-1", (style.TrackWest ?? Styles.DefaultTrackWest).ToUpperInvariant()),
                new("--dcc-plan-main-2", (style.TrackEast ?? accent).ToUpperInvariant()),
                new("--dcc-plan-other", dark ? NightMetroOther : SoftTrack),
            ] : []),
            new("--dcc-occupied-tint", dark ? "#3B2F12" : "#FCF0D6"),
            new("--dcc-occupied-border", Amber),
            new("--dcc-stop", Stop),
            new("--dcc-error", dark ? "#FF8A7A" : "#C2291F"),
            new("--dcc-good", dark ? "#6FCF8E" : "#1A7038"), // success in words ("Works"): never the accent, which may be orange
            new("--dcc-stop-tint", dark ? "#3D1A16" : "#FBE3E1"),
            new("--dcc-radius", Px(r)),
            new("--dcc-radius-big", Px(r + 4)),
            new("--dcc-shadow", style.Shadows ?? true ? dark ? NightShadow : Shadow : "none"),
            new("--dcc-glow", style.Glow ?? true ? $"drop-shadow(0 0 7px rgba({red}, {green}, {blue}, 0.45))" : "none"),
            new("--dcc-heading-case", style.CapitalHeadings ?? false ? "uppercase" : "none"),
            new("--dcc-heading-spacing", style.CapitalHeadings ?? false ? "1px" : "normal"),
            new("color-scheme", dark ? "dark" : "light"),
        ];
    }

    /// <summary>The tokens as rules for the whole page, as the style's mode says: light <c>:root{…}</c>; dark, the same with the
    /// dark set; or following the device, the light set then the dark set in <c>@media (prefers-color-scheme: dark)</c>.</summary>
    public static string Css(StyleConfig style) => Styles.ModeOf(style) switch {
        Styles.Dark => ":root{" + Inline(style, true) + "}",
        Styles.Device => ":root{" + Inline(style) + "}@media (prefers-color-scheme: dark){:root{" + Inline(style, true) + "}}",
        _ => ":root{" + Inline(style) + "}",
    };

    /// <summary>The tokens as declarations for a <c>style</c> attribute, so one element (a preview) shows another style.</summary>
    public static string Inline(StyleConfig style, bool dark = false) => string.Concat(Of(style, dark).Select(kv => $"{kv.Key}:{kv.Value};"));

    private static string Px(int n) => n.ToString(CultureInfo.InvariantCulture) + "px";
}
