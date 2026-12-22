using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.NCE.Api;
using DCCRailway.Service.Api;

namespace DCCRailway.Controller.NCE.Web;

/// <summary>Reading and writing an NCE connection's settings, shared by its settings screen and its AIU section.</summary>
internal static class NceEdit {
    /// <summary>The connection with these settings, and none of the old fields (adapter, pollers, options).</summary>
    public static ConnectionConfig With(ConnectionConfig item, NceSettings settings) => item with {
        Settings = JsonSerializer.SerializeToElement(settings, ApiJson.Options), Adapter = null, Pollers = [], Options = new Dictionary<string, string>()
    };

    /// <summary>The connection's settings however it was saved; on a setting that cannot be read, the defaults and why.</summary>
    public static (NceSettings Settings, string? Error) Read(ConnectionConfig item) {
        try {
            return (NceSettings.Read(item), null);
        } catch (FormatException ex) {
            return (new NceSettings(), ex.Message);
        }
    }

    public static bool IsUsb(NceSettings s) => string.Equals(s.Adapter, NceSettings.UsbSerial, StringComparison.OrdinalIgnoreCase);
}
