using System.Globalization;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>
/// A style as the CSS custom properties every page is drawn with. The style names an accent and a background; the rest is worked
/// out (<see cref="StyleColours"/>) as the look design sets it; text on the accent and on the background is checked (a warning).
/// dcc.css holds Cobalt's tokens as its defaults, for the moment before this device's pick is known.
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
    /// <summary>The lamps (on, off, not known) and amber: the same in every style, light and dark (2026-12-23 prototype).</summary>
    private const string LampOn = "#1F9D55", LampOff = "#D42F1E", LampUnknown = "#A3ADBB", AmberTint = "#FDF3DC", NightAmberTint = "#3B2F12";
    /// <summary>The heading bar: this near-black with a little of the accent (the prototype's four bars come within 12 a channel).</summary>
    private const string TopbarBase = "#1C201C";

    /// <summary>The style's tokens, name to value, in a fixed order: its light set, or with <paramref name="dark"/> its dark set.
    /// Each set also names its <c>color-scheme</c>, so the browser's own controls match.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Of(StyleConfig style, bool dark = false) {
        ArgumentNullException.ThrowIfNull(style);
        var accent = style.Accent.ToUpperInvariant();
        var bg = style.Background.ToUpperInvariant();
        var metro = style.Map == Styles.Metro;
        var r = style.Radius ?? Styles.DefaultRadius;
        var (red, green, blue) = StyleColours.Rgb(accent);
        // the light set's exact colours, when the style gives them (the built-ins carry the prototype's); dark is always worked out
        var shades = dark ? null : style.Shades;
        string Night(string shade) => StyleColours.Mix(shade, bg, 0.06);
        var panel = dark ? Night("#17212E") : StyleColours.White;
        var soft = StyleColours.Mix(accent, dark ? panel : StyleColours.White, dark ? 0.78 : 0.88);
        var lines = shades?.Track ?? (dark ? NightLinesTrack : LinesTrack);
        var softTrack = shades?.TrackSoft ?? (dark ? NightSoftTrack : SoftTrack);
        // the prototype's tinted buttons and selected fills: a darker edge, a selected fill and its ink, a soft edge
        var onBg = dark ? StyleColours.Mix(accent, panel, 0.6) : StyleColours.Mix(accent, StyleColours.White, 0.81);
        var edge = dark ? StyleColours.TextShadeOn(accent, soft) : Readable(StyleColours.Mix(accent, "#000000", 0.26), soft);
        var onInk = dark ? StyleColours.TextShadeOn(accent, onBg) : Readable(StyleColours.Mix(accent, "#000000", 0.44), onBg);
        return [
            new("--dcc-accent", accent),
            new("--dcc-accent-ink", StyleColours.InkOn(accent)),
            // in dark the soft fill is lighter than the panel, so accent text is made to read on it (and so on the panel too)
            new("--dcc-accent-text", dark ? StyleColours.TextShadeOn(accent, soft) : StyleColours.TextShade(accent)),
            new("--dcc-soft", shades?.Soft ?? soft),
            new("--dcc-bg", dark ? Night(StyleColours.Night) : bg),
            new("--dcc-map-bg", dark ? Night("#131C27") : StyleColours.Mix(bg, StyleColours.White, 0.75)),
            new("--dcc-panel", panel),
            new("--dcc-panel-2", dark ? Night("#1E2A39") : StyleColours.Mix(bg, StyleColours.White, 0.5)),
            new("--dcc-line", dark ? "#3B4859" : StyleColours.Mix(bg, StyleColours.Slate, 0.12)),
            new("--dcc-text", dark ? StyleColours.NightText : StyleColours.Slate),
            new("--dcc-muted", dark ? StyleColours.NightMuted : Muted),
            new("--dcc-track-west", metro ? (style.TrackWest ?? Styles.DefaultTrackWest).ToUpperInvariant() : lines),
            new("--dcc-track-east", metro ? (style.TrackEast ?? accent).ToUpperInvariant() : lines),
            new("--dcc-track-soft", softTrack),
            // a metro map: the layout's two mains in the style's colours, every other line soft (PieceLook.PlanSlot)
            .. (metro ? (KeyValuePair<string, string>[]) [
                new("--dcc-plan-accent", "transparent"), // R11: a metro map colours whole lines, so no stripe
                new("--dcc-plan-main-1", (style.TrackWest ?? Styles.DefaultTrackWest).ToUpperInvariant()),
                new("--dcc-plan-main-2", (style.TrackEast ?? accent).ToUpperInvariant()),
                new("--dcc-plan-other", dark ? NightMetroOther : softTrack),
            ] : []),
            new("--dcc-accent-edge", shades?.Edge ?? edge),
            new("--dcc-on-bg", shades?.OnBg ?? onBg),
            new("--dcc-on-ink", shades?.OnInk ?? onInk),
            new("--dcc-soft-edge", shades?.SoftEdge ?? (dark ? StyleColours.Mix(accent, panel, 0.45) : StyleColours.Mix(accent, StyleColours.White, 0.62))),
            new("--dcc-topbar", shades?.Topbar ?? (dark ? Night("#0B1118") : StyleColours.Mix(TopbarBase, accent, 0.12))),
            new("--dcc-track", shades?.Track ?? (metro ? accent : lines)),
            new("--dcc-card", shades?.Card ?? (dark ? panel : StyleColours.Mix(StyleColours.White, bg, 0.2))),
            new("--dcc-lamp-on", LampOn),
            new("--dcc-lamp-off", LampOff),
            new("--dcc-lamp-unknown", LampUnknown),
            new("--dcc-amber", Amber),
            new("--dcc-amber-tint", dark ? NightAmberTint : AmberTint),
            // the shared parts' plain buttons, segments and fields, and the good and bad tints (final review of R1: dark too)
            new("--dcc-btn", dark ? Night("#273445") : "#F3F5F8"),
            new("--dcc-btn-edge", dark ? "#56667D" : "#B9C2CF"),
            new("--dcc-btn-ink", dark ? StyleColours.NightText : "#263243"),
            new("--dcc-input-bg", dark ? Night("#131C27") : StyleColours.White),
            new("--dcc-good-tint", dark ? "#173A28" : "#E6F5EC"),
            new("--dcc-good-ink", dark ? "#86DBA8" : "#146B39"),
            new("--dcc-bad-tint", dark ? "#47201B" : "#FDECEA"),
            new("--dcc-bad-ink", dark ? "#F6AFA5" : "#A82113"),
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
            new("--dcc-heading-spacing", style.CapitalHeadings ?? false ? "0.04em" : "normal"),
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

    /// <summary><paramref name="ink"/>, darkened in steps until it reads at 4.5 to 1 on <paramref name="fill"/>.</summary>
    private static string Readable(string ink, string fill) {
        for (var i = 0; i < 20 && StyleColours.Contrast(ink, fill) < 4.5; i++) ink = StyleColours.Mix(ink, "#000000", 0.08);
        return ink;
    }

    private static string Px(int n) => n.ToString(CultureInfo.InvariantCulture) + "px";
}
