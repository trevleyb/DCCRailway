namespace DCCRailway.Web.Panels;

/// <summary>
/// How big a panel is drawn on Run trains and Status (2026-12-26): <see cref="Fit"/>, the whole drawing in the space there is;
/// <see cref="Width"/>, as wide as the page, scrolling down; or a percentage, 100% being one drawing unit to a CSS pixel (48 px a
/// column). Kept on the device as "fit", "width" or the number.
/// </summary>
public readonly record struct PanelZoom(PanelZoom.Kind Mode, int Percent) {
    public enum Kind { Fit, Width, Percent }

    /// <summary>The percentages zoom in and out go through.</summary>
    public static readonly IReadOnlyList<int> Steps = [25, 33, 50, 67, 75, 90, 100, 125, 150, 200, 300];

    public static readonly PanelZoom Fit = new(Kind.Fit, 100);
    public static readonly PanelZoom Width = new(Kind.Width, 100);

    /// <summary>A percentage, kept between the smallest and largest steps.</summary>
    public static PanelZoom Of(int percent) => new(Kind.Percent, Math.Clamp(percent, Steps[0], Steps[^1]));

    /// <summary>What the device kept; Fit when nothing, or nothing readable, was.</summary>
    public static PanelZoom Parse(string? kept) => kept switch {
        "width" => Width,
        _ when int.TryParse(kept, out var n) => Of(n),
        _ => Fit
    };

    /// <summary>One step larger. From a fit, <paramref name="drawn"/> is the size it is drawn at now (1 is 100%).</summary>
    public PanelZoom In(double drawn) {
        var now = Mode == Kind.Percent ? Percent : drawn * 100;
        return Of(Steps.FirstOrDefault(s => s > now + 0.5, Steps[^1]));
    }

    /// <summary>One step smaller. From a fit, <paramref name="drawn"/> is the size it is drawn at now (1 is 100%).</summary>
    public PanelZoom Out(double drawn) {
        var now = Mode == Kind.Percent ? Percent : drawn * 100;
        return Of(Steps.LastOrDefault(s => s < now - 0.5, Steps[0]));
    }

    /// <summary>On the zoom bar: Fit, Width, or "67%".</summary>
    public string Words => Mode switch { Kind.Fit => "Fit", Kind.Width => "Width", _ => $"{Percent}%" };

    /// <summary>As the device keeps it.</summary>
    public override string ToString() => Mode switch { Kind.Fit => "fit", Kind.Width => "width", _ => Percent.ToString(System.Globalization.CultureInfo.InvariantCulture) };
}
