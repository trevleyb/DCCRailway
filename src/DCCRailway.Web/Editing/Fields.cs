using DCCRailway.Service.Api;

namespace DCCRailway.Web.Editing;

/// <summary>What the fields components share: blank text saved as absent, and the layout's choices for pickers.</summary>
public static class Fields {
    /// <summary>A blank optional text is absent (null), never "": the checker refuses blank names and areas.</summary>
    public static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>The areas the layout's items already use, for suggesting an area.</summary>
    public static IReadOnlyList<string> Areas(ConfigSnapshot c) =>
        c.Turnouts.Select(t => t.Area).Concat(c.Lights.Select(l => l.Area)).Concat(c.Sensors.Select(s => s.Area))
         .Concat(c.Blocks.Select(b => b.Area)).Concat(c.Signals.Select(m => m.Area)).Concat(c.Routes.Select(r => r.Area))
         .Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim())
         .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The layout's connection ids, in config order.</summary>
    public static IReadOnlyList<string> Connections(ConfigSnapshot c) => c.Connections.Select(x => x.Id).ToList();

    /// <summary>A sensor as people read it: "sb, Yard throat", or its id when it has no name.</summary>
    public static string SensorText(ConfigSnapshot c, string id) =>
        c.Sensors.FirstOrDefault(s => s.Id == id)?.Name is { Length: > 0 } name ? $"{id}, {name}" : id;
}
