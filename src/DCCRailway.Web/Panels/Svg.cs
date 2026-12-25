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

    /// <summary>The plan's label size, in user units: the concept's 13 px, as the plan is drawn one unit to a pixel (R11).</summary>
    public const double MinFont = 13;

    /// <summary>A route's name on its pill: the concept's 14 px.</summary>
    public const double PillFont = 14;

    /// <summary>
    /// About how wide a run of text is in Barlow Semi Condensed Bold at <paramref name="size"/> (the plan's face), from rough
    /// character widths in em, each a little over the face's own, so a fitted box is never too tight.
    /// </summary>
    public static double TextWidth(string text, double size) => Math.Round(text.Sum(Em) * size, 2);

    private static double Em(char c) => c switch {
        ' ' => 0.24,
        'i' or 'l' or 'j' or 't' or 'f' or 'r' or 'I' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' => 0.3,
        'm' or 'w' => 0.76,
        'M' or 'W' => 0.82,
        '…' => 0.8,
        >= '\u2E80' => 1.0, // R13: CJK and other wide letters: a whole em
        _ when char.IsUpper(c) => 0.57,
        _ => 0.49,
    };

    /// <summary><paramref name="text"/>, cut with "…" until it is at most <paramref name="width"/> wide at <paramref name="size"/>.</summary>
    public static string Fit(string text, double size, double width) {
        if (TextWidth(text, size) <= width) return text;
        for (var n = text.Length - 1; n > 0; n--)
            if (TextWidth(text[..n] + "…", size) <= width) return text[..n] + "…";
        return "…";
    }

    /// <summary>A number as SVG wants it: invariant, at most two decimals.</summary>
    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A piece's opacity attribute: null (left out) when it has none or is fully opaque.</summary>
    public static string? Opacity(double? opacity) => opacity is { } o && o < 1 ? N(Math.Max(0, o)) : null;
}
