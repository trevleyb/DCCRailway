using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DCCRailway.Service.Config;

/// <summary>
/// The colour maths behind a style: a style names only an accent and a background, and the rest is worked out here so text stays
/// readable. Colours are <c>#RRGGBB</c>; results are upper case. Contrast is WCAG 2's. Nothing is ever black: dark ink is slate.
/// </summary>
public static class StyleColours {
    /// <summary>The app's text colour, used where black would be.</summary>
    public const string Slate = "#15202E";

    public const string White = "#FFFFFF";

    /// <summary>Dark mode's base: a dark slate, never black. A style's background tints it.</summary>
    public const string Night = "#0F1722";

    /// <summary>Dark mode's text and muted text.</summary>
    public const string NightText = "#E6EBF2", NightMuted = "#A3AFBF";

    /// <summary>The contrast text needs to read easily.</summary>
    public const double Readable = 4.5;

    /// <summary>True for <c>#</c> and exactly six hex digits, either case.</summary>
    public static bool IsHex([NotNullWhen(true)] string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.AsSpan(1).ContainsAnyExcept("0123456789abcdefABCDEF") is false;

    public static (int R, int G, int B) Rgb(string hex) {
        if (!IsHex(hex)) throw new ArgumentException($"not a colour: '{hex}'", nameof(hex));
        int Part(int i) => int.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (Part(1), Part(3), Part(5));
    }

    /// <summary><paramref name="a"/> moved <paramref name="t"/> of the way to <paramref name="b"/>, each channel rounded half away from zero.</summary>
    public static string Mix(string a, string b, double t) {
        var (r1, g1, b1) = Rgb(a);
        var (r2, g2, b2) = Rgb(b);
        static int Channel(int x, int y, double t) => (int)Math.Clamp(Math.Round(x + (y - x) * t, MidpointRounding.AwayFromZero), 0, 255);
        return Hex(Channel(r1, r2, t), Channel(g1, g2, t), Channel(b1, b2, t));
    }

    public static string Hex(int r, int g, int b) => string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{b:X2}");

    /// <summary>WCAG 2 contrast ratio, 1 to 21.</summary>
    public static double Contrast(string a, string b) {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(string hex) {
        var (r, g, b) = Rgb(hex);
        static double Lin(int v) {
            var c = v / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    /// <summary>Muted text, the weakest text a page draws on its background.</summary>
    public const string Muted = "#526072";

    /// <summary>How well the page's text reads on <paramref name="background"/>: its muted text, the weaker of the two.</summary>
    public static double TextContrast(string background) => Math.Min(Contrast(Muted, background), Contrast(Slate, background));

    /// <summary>The ink for text on the accent: white, unless slate contrasts more.</summary>
    public static string InkOn(string accent) => Contrast(White, accent) >= Contrast(Slate, accent) ? White : Slate;

    /// <summary>How well <see cref="InkOn"/> reads on the accent.</summary>
    public static double InkContrast(string accent) => Contrast(InkOn(accent), accent);

    /// <summary>The accent as a text colour on white: darkened toward slate, 12% at a time, until its contrast is at least 4.6.</summary>
    public static string TextShade(string accent) {
        var text = accent.ToUpperInvariant();
        for (var i = 0; i < 40 && Contrast(text, White) < 4.6; i++) text = Mix(text, Slate, 0.12);
        return text;
    }

    /// <summary>The accent as a text colour on a dark <paramref name="background"/>: lightened toward white, 12% at a time, until
    /// its contrast is at least 4.6.</summary>
    public static string TextShadeOn(string accent, string background) {
        var text = accent.ToUpperInvariant();
        for (var i = 0; i < 40 && Contrast(text, background) < 4.6; i++) text = Mix(text, White, 0.12);
        return text;
    }

    /// <summary>A contrast for people, rounded down to one decimal ("4.1"), so one just short of 4.5 never reads as 4.5.</summary>
    public static string Ratio(double contrast) =>
        (Math.Floor(contrast * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture);
}
