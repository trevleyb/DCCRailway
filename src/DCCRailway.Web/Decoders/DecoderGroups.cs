using DCCRailway.Service.Api;

namespace DCCRailway.Web.Decoders;

/// <summary>
/// A decoder's settings in the groups the decoder page lists down its left (prototype §9), worked out from each setting's
/// first CV by what the NMRA gives that CV, and for lights and sound by the setting's words: a maker's own CVs fall in
/// Advanced. Groups keep the file's order inside them; a group with no setting is left out.
/// </summary>
public static class DecoderGroups {
    public const string All = "All settings";

    private static readonly string[] Order = ["Address and basics", "Speed and motion", "Lights", "Sound", "Function keys", "Consist", "Advanced"];

    private static readonly string[] LightWords = ["light", "lamp", "beacon", "lantern", "flash"];

    public static IReadOnlyList<(string Name, IReadOnlyList<DecoderSetting> Settings)> Of(IReadOnlyList<DecoderSetting> settings) =>
        settings.GroupBy(GroupOf)
                .OrderBy(g => Array.IndexOf(Order, g.Key))
                .Select(g => (g.Key, (IReadOnlyList<DecoderSetting>)g.ToList()))
                .ToList();

    /// <summary>The group <paramref name="s"/> goes in.</summary>
    public static string GroupOf(DecoderSetting s) {
        if (Says(s, "sound", "volume")) return "Sound";
        if (Says(s, LightWords)) return "Lights";
        return s.Cvs.Count == 0 ? "Advanced" : s.Cvs[0] switch {
            1 or 17 or 18 or 7 or 8 or 29 or 105 or 106                                          => "Address and basics",
            2 or 3 or 4 or 5 or 6 or 9 or 10 or 23 or 24 or 25 or 47 or 48 or (>= 65 and <= 95) => "Speed and motion",
            >= 33 and <= 46                                                                     => "Function keys",
            19 or 21 or 22                                                                      => "Consist",
            _                                                                                   => "Advanced"
        };
    }

    private static bool Says(DecoderSetting s, params string[] words) => words.Any(w => s.Label.Contains(w, StringComparison.OrdinalIgnoreCase));
}
