using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Controller.Connections.Programming;

namespace DCCRailway.Client;

/// <summary>One event of the server's history, with the number the event stream gave it.</summary>
public sealed record HistoryEntry(long Seq, RailwayEvent Event);

/// <summary>
/// The server's recent events. <see cref="Latest"/>: its last event number; <see cref="Oldest"/>: the oldest it still keeps (0:
/// none); <see cref="Missed"/>: events after the number asked for are no longer kept. <see cref="Events"/> are in number order.
/// <see cref="Run"/> names the server process the numbers belong to: a server started again numbers from 1 under a new run (null
/// from a server that does not say).
/// </summary>
public sealed record EventHistory(long Latest, long Oldest, bool Missed, IReadOnlyList<HistoryEntry> Events, string? Run = null);

/// <summary>
/// What only a server offers, beyond <see cref="IRailwayControl"/> (which the in-process <c>dcc</c> also implements): its event
/// history, the machine's serial ports and plugins, connection tests, pictures and layouts. A failing call throws with the server's
/// message.
/// </summary>
public interface IRailwayServer {
    /// <summary>The events numbered after <paramref name="since"/> (the first <paramref name="limit"/>), or with it null the latest <paramref name="limit"/>.</summary>
    Task<EventHistory> EventHistoryAsync(long? since, int limit, CancellationToken ct);

    /// <summary>The layout's settings as <c>railway.json</c> has them: its name, default throttle connection, route step and port.</summary>
    Task<SettingsBody> SettingsAsync(CancellationToken ct);

    /// <summary>The serial ports of the machine the server runs on, sorted.</summary>
    Task<IReadOnlyList<string>> SerialPortsAsync(CancellationToken ct);

    /// <summary>The server's connection plugins, by name.</summary>
    Task<IReadOnlyList<PluginDescription>> PluginsAsync(CancellationToken ct);

    /// <summary>Opens <paramref name="connection"/> on its own and closes it again (never a port a running connection holds): whether it works.</summary>
    Task<ConnectionTestReply> TestConnectionAsync(ConnectionConfig connection, CancellationToken ct);

    /// <summary>A loco's picture, as stored; null when it has none (or its file is missing).</summary>
    Task<byte[]?> LocoImageAsync(string loco, CancellationToken ct);

    /// <summary>Sets a loco's picture from <paramref name="bytes"/> of <paramref name="contentType"/> (png, jpeg, gif or webp; at most 5 MB).</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<LocoImageReply> SetLocoImageAsync(string loco, byte[] bytes, string contentType, CancellationToken ct);

    /// <summary>Clears a loco's picture.</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<LocoImageReply> RemoveLocoImageAsync(string loco, CancellationToken ct);

    /// <summary>A piece of stock's picture, as stored; null when it has none (or its file is missing).</summary>
    Task<byte[]?> StockImageAsync(string stock, CancellationToken ct);

    /// <summary>Sets a piece of stock's picture, as <see cref="SetLocoImageAsync"/> does a loco's.</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<StockImageReply> SetStockImageAsync(string stock, byte[] bytes, string contentType, CancellationToken ct);

    /// <summary>Clears a piece of stock's picture.</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<StockImageReply> RemoveStockImageAsync(string stock, CancellationToken ct);

    /// <summary>The layouts the server keeps, and which is running.</summary>
    Task<LayoutsReply> LayoutsAsync(CancellationToken ct);

    /// <summary>Makes a layout (a copy of <see cref="NewLayoutRequest.CopyOf"/>, or a new one).</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<LayoutInfo> CreateLayoutAsync(NewLayoutRequest request, CancellationToken ct);

    /// <summary>Switches the server to the layout <paramref name="folder"/>: every loco is stopped, then it loads as a restart does.</summary>
    Task<EditResult> SwitchLayoutAsync(string folder, CancellationToken ct);

    // ---- throttle sessions: a session drives only the locos it holds, and lapses when its heartbeat stops

    /// <summary>Opens a session named <paramref name="name"/> (1 to 40 characters): beat for it every <see cref="ThrottleSessionReply.HeartbeatMs"/>.</summary>
    Task<ThrottleSessionReply> OpenThrottleAsync(string name, CancellationToken ct);

    /// <summary>Keeps <paramref name="session"/> alive; false when the server no longer has it (it lapsed: open a new one).</summary>
    /// <exception cref="DCCRailway.Service.ThrottleEndedException">the session was ended on request: say so rather than open a new one.</exception>
    Task<bool> ThrottleHeartbeatAsync(string session, CancellationToken ct);

    /// <summary>Ends <paramref name="session"/>: the locos only it held are stopped.</summary>
    Task EndThrottleAsync(string session, CancellationToken ct);

    /// <summary>Takes the configured loco <paramref name="loco"/> into <paramref name="session"/>; the session as it now is.</summary>
    Task<ThrottleSessionSnapshot> TakeLocoAsync(string session, string loco, CancellationToken ct);

    /// <summary>Lets go of <paramref name="loco"/>, stopping it unless another session holds it; the session as it now is.</summary>
    Task<ThrottleSessionSnapshot> ReleaseLocoAsync(string session, string loco, CancellationToken ct);

    /// <summary>Sets a loco the session holds to <paramref name="speed"/> (0 to 126), <paramref name="direction"/> <c>fwd</c> or <c>rev</c> (null: as it is).</summary>
    /// <exception cref="InvalidOperationException">the session does not hold the loco; the message is the server's.</exception>
    Task ThrottleSpeedAsync(string session, string loco, int speed, string? direction, CancellationToken ct);

    /// <summary>
    /// Has the server ease a loco the session holds to <paramref name="speed"/> at <paramref name="momentum"/> (0 to 10) with the
    /// brake at <paramref name="brake"/> (<c>release</c>, <c>minimum</c>, <c>service</c>, <c>full</c>, <c>emergency</c>); R7a.
    /// </summary>
    /// <exception cref="InvalidOperationException">the session does not hold the loco; the message is the server's.</exception>
    Task ThrottleDriveAsync(string session, string loco, int speed, string? direction, int momentum, string brake, CancellationToken ct);

    /// <summary>Turns function <paramref name="function"/> of a loco the session holds on or off.</summary>
    Task ThrottleFunctionAsync(string session, string loco, int function, bool on, CancellationToken ct);

    /// <summary>Stops a loco the session holds (speed 0, not an emergency stop).</summary>
    Task ThrottleStopAsync(string session, string loco, CancellationToken ct);

    /// <summary>The open sessions.</summary>
    Task<IReadOnlyList<ThrottleSessionSnapshot>> ThrottlesAsync(CancellationToken ct);

    /// <summary>
    /// <c>GET /api/server/addresses</c>: the addresses a phone could open for the full app and the throttle port, and the throttle
    /// token (for "Connect a phone"). Main port only.
    /// </summary>
    Task<ServerAddressesReply> ServerAddressesAsync(CancellationToken ct);

    /// <summary>
    /// <c>POST /api/import/{format}</c>: what <paramref name="file"/> would add to or change in the layout; nothing is applied.
    /// Hardware items use <paramref name="connection"/> (null: the default, or the only one). A file the format cannot read, or an
    /// unusable connection, throws <see cref="InvalidOperationException"/> with the server's reason; an unknown format,
    /// <c>UnknownEntityException</c>. Main port only.
    /// </summary>
    Task<ImportProposal> ProposeImportAsync(string format, byte[] file, string? connection, CancellationToken ct);

    /// <summary><c>GET /api/config/export</c>: the layout's config folder as a zip, with the file name the server gives it. Main port only.</summary>
    Task<(string FileName, byte[] Bytes)> ExportConfigAsync(CancellationToken ct);

    /// <summary>
    /// <c>POST /api/programming/read</c>: reads <paramref name="cvs"/> on the programming track of <paramref name="connection"/> (null:
    /// the default, or the only one that can). A CV the decoder does not answer has an <c>Error</c>. A request refused (the track
    /// busy, a train moving) throws <see cref="InvalidOperationException"/> with the server's words. Main port only.
    /// </summary>
    Task<CvReply> ReadCvsAsync(IReadOnlyList<int> cvs, string? connection, CancellationToken ct);

    /// <summary><c>POST /api/programming/write</c>: writes on the programming track, as <see cref="ReadCvsAsync"/> reads. Main port only.</summary>
    Task<CvReply> WriteCvsAsync(IReadOnlyList<CvValue> writes, string? connection, CancellationToken ct);

    /// <summary><c>POST /api/locos/{id}/cvs</c>: writes on the main to <paramref name="loco"/>; refused with the power off. Main port only.</summary>
    Task<CvMainReply> WriteCvsOnMainAsync(string loco, IReadOnlyList<CvValue> writes, CancellationToken ct);

    /// <summary>
    /// <c>GET /api/decoders</c>: the decoders in the user's JMRI folder (with <c>Problem</c> when there is none); with
    /// <paramref name="manufacturer"/> (CV 8) and optionally <paramref name="version"/> (CV 7), those that match. Main port only.
    /// </summary>
    Task<DecodersReply> DecodersAsync(int? manufacturer, int? version, CancellationToken ct);

    /// <summary><c>GET /api/decoders/definition?id=</c>: a decoder's settings; an unknown id throws <c>UnknownEntityException</c>.</summary>
    Task<DecoderDefinition> DecoderDefinitionAsync(string id, CancellationToken ct);

    /// <summary><c>GET /api/locos/{id}/cv-snapshots</c>: the loco's saved copies, newest first.</summary>
    Task<IReadOnlyList<CvSnapshotSummary>> CvSnapshotsAsync(string loco, CancellationToken ct);

    /// <summary><c>GET /api/locos/{id}/cv-snapshots/{name}</c>: one saved copy with its values.</summary>
    Task<CvSnapshot> CvSnapshotAsync(string loco, string name, CancellationToken ct);

    /// <summary><c>POST /api/locos/{id}/cv-snapshots</c>: saves a copy; limits refused with <see cref="InvalidOperationException"/>.</summary>
    Task<CvSnapshot> SaveCvSnapshotAsync(string loco, CvSnapshotRequest request, CancellationToken ct);

    /// <summary><c>DELETE /api/locos/{id}/cv-snapshots/{name}</c>.</summary>
    Task DeleteCvSnapshotAsync(string loco, string name, CancellationToken ct);

    /// <summary>
    /// A command station plugin's own endpoint: <paramref name="path"/> is under <c>api/connections/</c> (a saved connection's)
    /// or <c>api/plugins/</c> (settings not saved yet), else <see cref="ArgumentException"/>. It may take a while (a cab bus
    /// scan): the long bound. A refusal throws <see cref="InvalidOperationException"/> with the server's words; no such
    /// connection, <c>UnknownEntityException</c>. Main port only.
    /// </summary>
    Task<System.Text.Json.JsonElement> PluginCallAsync(HttpMethod method, string path, object? body, CancellationToken ct);
}
