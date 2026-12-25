using System.Text.RegularExpressions;

namespace DCCRailway.Web.State;

/// <summary>
/// A plugin's or an adapter's name as people read it: "NCEPowerCab" is "NCE Power Cab", "NCEUSBSerial" is "USB". The
/// names saved in the layout's files are unchanged; only the page spells them out.
/// </summary>
public static partial class SystemNames {
    /// <summary>"NCEPowerCab" → "NCE Power Cab", "NCEPacketAnalyser" → "NCE Packet Analyser"; a name with spaces as it is.</summary>
    public static string Plugin(string? plugin) =>
        string.IsNullOrWhiteSpace(plugin) ? "" : Known.TryGetValue(plugin, out var known) ? known : plugin.Contains(' ') ? plugin : Words().Replace(plugin, " ");

    // Names the words rule would split wrongly (ECoS, LocoNet, XpressNet are each one word).
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase) {
        ["DCCEX"] = "DCC-EX",
        ["DigitraxLocoNet"] = "Digitrax LocoNet",
        ["LenzXpressNet"] = "Lenz XpressNet",
        ["EsuECoS"] = "ESU ECoS",
        ["MarklinCS"] = "Märklin Central Station"
    };

    /// <summary>An adapter type in a connection's settings: USB, or serial; another as its words.</summary>
    public static string Adapter(string adapter) =>
        adapter.Contains("USB", StringComparison.OrdinalIgnoreCase) ? "USB"
        : adapter.EndsWith("Serial", StringComparison.OrdinalIgnoreCase) ? "serial"
        : Plugin(adapter);

    // Between a lower-case letter and a capital, and between an acronym and the capital starting the next word.
    [GeneratedRegex("(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex Words();
}
