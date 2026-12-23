using System.Text.Json;

namespace DCCRailway.Service.Api;

// Wire records of the routes only the server offers (not the in-process dcc): pictures, event history, the machine's ports and
// plugins, connection tests and layouts.

/// <summary>The reply to setting or removing a loco's picture: the loco and its image path now (null: none), relative to the layout folder.</summary>
public sealed record LocoImageReply(string Loco, string? Image);

/// <summary>The reply of <c>PUT</c> and <c>DELETE /api/stock/{id}/image</c>: the piece of stock and the picture it now has (null when none).</summary>
public sealed record StockImageReply(string Stock, string? Image);

/// <summary>
/// The reply of <c>GET /api/events/history</c>. <see cref="Latest"/>: the server's last event number; <see cref="Oldest"/>: the
/// oldest kept (0: none); <see cref="Missed"/>: events after the asked-for number are no longer kept. Each of <see cref="Events"/>
/// is the message the event stream sends for it, with its <c>seq</c>, in number order. <see cref="Run"/> names the server process
/// the numbers belong to (a new one each time the server starts; a config restart or layout switch keeps it).
/// </summary>
public sealed record EventHistoryReply(long Latest, long Oldest, bool Missed, IReadOnlyList<JsonElement> Events, string? Run = null);

/// <summary>The serial ports of the machine the server runs on, sorted.</summary>
public sealed record SerialPortsReply(IReadOnlyList<string> Ports);

/// <summary>
/// A connection plugin: its name and aliases (what <c>plugin</c> may say), the <c>adapter.type</c> values it takes (none: no
/// adapter), its services as short lower-case names (power, throttle, turnout, light, signal, sensor), and whether it is a
/// simulator, which moves nothing real.
/// </summary>
public sealed record PluginDescription(string Name, IReadOnlyList<string> Aliases, IReadOnlyList<string> Adapters,
    IReadOnlyList<string> Services, bool Simulator, bool ListenOnly = false);

/// <summary>The connection plugins the server has, by name.</summary>
public sealed record PluginsReply(IReadOnlyList<PluginDescription> Plugins);

/// <summary>A connection test: whether it works, what happened in words, and how long the connect took (null: not opened).</summary>
public sealed record ConnectionTestReply(bool Ok, string Message, int? Ms) {
    /// <summary>True when the running connection was tested as it runs, without the form's unsaved changes (it holds the port).</summary>
    public bool AsRunning { get; init; }
}

/// <summary>
/// A layout folder under the server's root. <see cref="Name"/>: its <c>railway.json</c> name; <see cref="Saved"/>: the newest
/// write of its <c>*.json</c> and <c>rules/*.rules</c> (null: none); <see cref="Passes"/>: it loads; <see cref="Problem"/>: the
/// checker's first error when it does not; <see cref="Current"/>: it is the one running.
/// </summary>
public sealed record LayoutInfo(string Folder, string? Name, DateTimeOffset? Saved, bool Passes, string? Problem, bool Current) {
    /// <summary>Every problem the check found (<see cref="Problem"/> is the first); empty when it passes.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>Each connection's plugin, in file order (the page words them: "2 simulators, NCE Power Cab").</summary>
    public IReadOnlyList<string> Plugins { get; init; } = [];

    /// <summary>How many AIUs its connections read (each connection's <c>aiu</c> setting).</summary>
    public int Aius { get; init; }
}

/// <summary>The layouts the server can switch between (<see cref="CanSwitch"/> false: it was started on one folder, the only one listed).</summary>
public sealed record LayoutsReply(bool CanSwitch, string Current, IReadOnlyList<LayoutInfo> Layouts) {
    /// <summary>The folder holding the layouts; null when the server keeps one layout.</summary>
    public string? Root { get; init; }
}

/// <summary>A new layout: its folder name, its name, and the layout to copy (none: a new, empty one).</summary>
public sealed record NewLayoutRequest(string Folder, string? Name = null, string? CopyOf = null);

/// <summary>The layout folder to switch to.</summary>
public sealed record SwitchLayoutRequest(string Folder);
