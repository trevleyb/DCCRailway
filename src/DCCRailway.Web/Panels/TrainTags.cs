using DCCRailway.Service.Api;

namespace DCCRailway.Web.Panels;

/// <summary>Which loco a train tag on the plan drives: tags are free text, so only one that names a loco or a train drives one.</summary>
public static class TrainTags {
    /// <summary>
    /// The loco tag <paramref name="tag"/> drives: the loco with that id; else the first loco of the train with that id, when the
    /// layout has that loco; else null. Ids are matched exactly, as everywhere else.
    /// </summary>
    public static string? Loco(ConfigSnapshot c, string tag) {
        if (c.Locos.Any(l => l.Id == tag)) return tag;
        return c.Trains?.FirstOrDefault(t => t.Id == tag)?.Locos.FirstOrDefault() is { } first && c.Locos.Any(l => l.Id == first) ? first : null;
    }
}
