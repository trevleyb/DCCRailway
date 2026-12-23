using DCCRailway.Controller.Connections.Config;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Turnouts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DCCRailway.Controller.Connections.Programming;

namespace DCCRailway.Client;

/// <summary>
/// A railway behind a <c>dcc-server</c>: commands and edits go over REST, and state is read from a <see cref="StateMirror"/>
/// kept current by the server's event stream (<c>/api/events</c>), so reads never wait on the network. After each command or
/// edit it waits (at most <see cref="CatchUpWait"/>) until the mirror has caught up with the server's state as it was when the
/// command finished, so a read that follows shows what the command did, as it does in-process.
/// </summary>
/// <remarks>
/// <para>
/// When the server is lost (the stream ends or a request cannot connect), it raises
/// <c>ConnectionStateChanged("(server)", Faulted, "server unavailable")</c>, marks the mirror stale (every state unknown), fails
/// commands with <c>server unavailable</c>, and reconnects every <see cref="RetryInterval"/>; the stream's first snapshot then
/// replaces the mirror and it raises <c>ConnectionStateChanged("(server)", Connected)</c>. A stream closed because this client
/// fell behind (1013) reconnects at once.
/// </para>
/// <para>
/// After a server restart it raises <see cref="ServiceRestarted"/> only once the new service's snapshot is in the mirror, and
/// from the server's <c>restarted</c> until then the mirror is stale (every state unknown), so no reader takes the old
/// service's state for the new one's.
/// </para>
/// <para>Errors map back to what the in-process control throws: 404 is an <see cref="UnknownEntityException"/>, 504 a
/// <see cref="TurnoutSendTimeoutException"/>; 401 (the token refused) is an <see cref="UnauthorizedException"/>; a refused edit (400, 404, 409, 422, 503) is an <see cref="EditResult"/> carrying the
/// server's errors and warnings. The token is sent as <c>Authorization: Bearer</c> and never printed or logged.</para>
/// </remarks>
public sealed class RailwayApiClient : IRailwayControl, IRailwayServer {
    /// <summary>
    /// The connection name of the events this client raises about the server itself; in brackets so it cannot be taken for a
    /// configured connection (a layout may well have one called "server").
    /// </summary>
    public const string ServerConnection = "(server)";

    /// <summary>How often a lost server is tried again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    /// <summary>The longest a command waits for the mirror to catch up with the server.</summary>
    public static readonly TimeSpan CatchUpWait = TimeSpan.FromSeconds(2);

    /// <summary>The longest a command or read waits for its reply (the server bounds its own waits at 5 s); after it the server is unavailable.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The longest an edit, restart or save, or a sequence of sends (route set, reset turnouts), waits for its reply: opening a
    /// connection on real hardware can take a while, and a route's steps add up. After it the request fails (the change may have
    /// been applied), but the server is not counted as lost: the stream's keep-alive says that.
    /// </summary>
    public static readonly TimeSpan EditTimeout = TimeSpan.FromMinutes(2);

    /// <summary>This client's <see cref="EditTimeout"/> (a test seam).</summary>
    internal TimeSpan EditWait { get; set; } = EditTimeout;

    /// <summary>How often the event stream is pinged, and how long a ping waits for its answer before the server counts as lost.</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the stream may deliver no frame at all (a heartbeat counts) before it is treated as lost. The server sends
    /// one every 5 s when idle. This is the only check a browser has: it cannot ping, so there it counts from the start. Elsewhere the
    /// keep-alive ping already notices a dead server, and an older server sends no heartbeat: the limit counts only once the stream
    /// has sent one, so an idle stream from such a server is not dropped every 12 s.
    /// </summary>
    public static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(12);

    /// <summary>This client's <see cref="SilenceLimit"/> (a test seam).</summary>
    internal TimeSpan SilenceWait { get; set; } = SilenceLimit;

    /// <summary>Whether <see cref="SilenceLimit"/> counts before the stream's first heartbeat: only in a browser (a test seam).</summary>
    internal bool SilenceArmedAtStart { get; set; } = OperatingSystem.IsBrowser();

    private const string RefusedTokenText = "the server refused the token (give it with --token or DCC_TOKEN)";

    private readonly Uri _events;
    private readonly string? _token;
    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly StateMirror _mirror = new();
    private readonly CancellationTokenSource _disposed = new();
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _subscribersGate = new();
    private Channel<RailwayEvent>[] _subscribers = [];
    private ClientWebSocket? _socket;
    private int _available; // 1 while the stream is up and has sent its snapshot
    private int _disposing;
    private int _snapshots;
    private string? _restartReason;
    private bool _restartPending; // "restarted" came and the snapshot after it has not yet been applied (the stream's task only)

    /// <summary>How many snapshots the stream has sent: one per connect, and one per restart (a test seam).</summary>
    internal int Snapshots => Volatile.Read(ref _snapshots);
    private Task _stream = Task.CompletedTask;

    /// <summary>The header naming the client; the server gives its commands' events this name as their cause.</summary>
    public const string ClientHeader = "X-Dcc-Client";

    /// <summary>The name this client gives the server (<c>dcc</c>, <c>web app</c>); null: none.</summary>
    public string? ClientName { get; }

    private RailwayApiClient(Uri server, string? token, ILogger logger, HttpMessageHandler? handler, string? clientName) {
        var root = server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
        _token = string.IsNullOrEmpty(token) ? null : token;
        _logger = logger;
        // A handler given by the caller stays the caller's: disposing this client leaves it alone.
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = root;
        _http.Timeout = Timeout.InfiniteTimeSpan; // each request has its own bound
        if (_token is not null) _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        ClientName = string.IsNullOrWhiteSpace(clientName) ? null : clientName.Trim();
        if (ClientName is not null) _http.DefaultRequestHeaders.Add(ClientHeader, ClientName);
        _events = new UriBuilder(new Uri(root, "api/events")) { Scheme = root.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" }.Uri;
    }

    /// <summary>Connects to the server at <paramref name="server"/> and waits for its first snapshot.</summary>
    /// <param name="logger">Where the client logs (never the token); none when null.</param>
    /// <param name="handler">The handler REST requests go through (a browser's, or a test's); when null, the framework's default.
    /// The event stream does not use it.</param>
    /// <param name="clientName">The name the client gives the server on every request (<see cref="ClientHeader"/>); none when null.</param>
    /// <exception cref="UnauthorizedException">the server refused the token (never in a browser, whose WebSocket cannot say so).</exception>
    /// <exception cref="InvalidOperationException">the server cannot be reached.</exception>
    public static async Task<RailwayApiClient> ConnectAsync(Uri server, string? token, CancellationToken ct, ILogger? logger = null,
                                                            HttpMessageHandler? handler = null, string? clientName = null) {
        ArgumentNullException.ThrowIfNull(server);
        var client = new RailwayApiClient(server, token, logger ?? NullLogger.Instance, handler, clientName);
        client._stream = Task.Run(() => client.RunStreamAsync(client._disposed.Token), CancellationToken.None);
        try {
            await client._connected.Task.WaitAsync(ct).ConfigureAwait(false);
            return client;
        } catch (Exception ex) {
            await client.DisposeAsync().ConfigureAwait(false);
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            var message = $"cannot reach the server at {Shown(server)}: {ex.Message}";
            throw ex is UnauthorizedException ? new UnauthorizedException(message, ex) : new InvalidOperationException(message, ex);
        }
    }

    /// <summary><paramref name="server"/> as it may be printed: without a query or user info, where a token could be.</summary>
    public static string Shown(Uri server) => server.GetLeftPart(UriPartial.Path);

    /// <summary>True while the server is connected and the mirror is current.</summary>
    public bool Available => Volatile.Read(ref _available) == 1;

    /// <summary>
    /// Why the server is waiting for a restart (a restart failed once the old service was stopped, so no service runs), as its
    /// <see cref="RestartRequired"/> said it; null otherwise. Kept so a reader that subscribes late (after the event) still
    /// knows. Cleared by the stream's next snapshot; a server still waiting says so again straight after it.
    /// </summary>
    public string? RestartReason => Volatile.Read(ref _restartReason);

    // ---- reads (local)

    public RailwayConfig Config => _mirror.Config;

    public RailwaySnapshot Snapshot() => _mirror.Snapshot();

    public IReadOnlyList<SignalExplanation> Signals() => _mirror.Signals();

    public RouteState RouteStateOf(string route) => _mirror.RouteStateOf(route);

    /// <summary>The configured connections (the server runs every one it can).</summary>
    public IReadOnlyList<string> ConnectionNames => _mirror.Config.Connections.Select(c => c.Name).ToList();

    /// <summary>True when a configured connection uses the simulator plugin.</summary>
    public bool HasSimulator => _mirror.Config.Connections.Any(c => string.Equals(c.Plugin, "Simulator", StringComparison.OrdinalIgnoreCase));

    // ---- reads (server)

    public async Task<SignalExplanation> ExplainSignalAsync(string mast, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, $"api/signals/{Escape(mast)}/why", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<SignalExplanation>(ApiJson.Options)!;
    }

    public async Task<RuleTableResult> RuleTableAsync(string book, string pattern, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, $"api/rules/{Escape(book)}/{Escape(pattern)}/table", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<RuleTableResult>(ApiJson.Options)!;
    }

    public async Task<string?> RuleBookTextAsync(string book, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(book);
        var reply = await SendAsync(HttpMethod.Get, $"api/rules/{Escape(book)}", null, ct).ConfigureAwait(false);
        if (reply.Status == HttpStatusCode.NotFound) return null;
        if (!reply.Ok) throw ErrorOf(reply);
        return reply.Text;
    }

    public async Task<SignalCatalog> SignalCatalogAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/signal-catalog", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<SignalCatalog>(ApiJson.Options)!;
    }

    // ---- the server's own

    public async Task<EventHistory> EventHistoryAsync(long? since, int limit, CancellationToken ct) {
        var query = since is { } n ? $"?since={n.ToString(System.Globalization.CultureInfo.InvariantCulture)}&limit={limit.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
                                   : $"?limit={limit.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        var body = await CommandAsync(HttpMethod.Get, "api/events/history" + query, null, ct, catchUp: false).ConfigureAwait(false);
        var reply = body.Deserialize<EventHistoryReply>(ApiJson.Options)!;
        var events = new List<HistoryEntry>(reply.Events.Count);
        foreach (var message in reply.Events) {
            if (ApiJson.ParseEvent(message.GetRawText(), out var seq) is { } e && seq is { } number) events.Add(new HistoryEntry(number, e));
        }
        return new EventHistory(reply.Latest, reply.Oldest, reply.Missed, events, reply.Run);
    }

    public async Task<SettingsBody> SettingsAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/config/settings", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<SettingsBody>(ApiJson.Options)!;
    }

    public async Task<IReadOnlyList<string>> SerialPortsAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/system/ports", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<SerialPortsReply>(ApiJson.Options)!.Ports;
    }

    public async Task<IReadOnlyList<PluginDescription>> PluginsAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/system/plugins", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<PluginsReply>(ApiJson.Options)!.Plugins;
    }

    public Task<byte[]?> LocoImageAsync(string loco, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        return ImageAsync($"api/locos/{Escape(loco)}/image", ct);
    }

    public Task<byte[]?> StockImageAsync(string stock, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(stock);
        return ImageAsync($"api/stock/{Escape(stock)}/image", ct);
    }

    private async Task<byte[]?> ImageAsync(string path, CancellationToken ct) {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        if (!Available) throw new InvalidOperationException(StateMirror.UnavailableText);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(EditWait); // a picture can be 5 MB
        try {
            using var response = await _http.GetAsync(path, wait.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) {
                throw ErrorOf(new Reply(response.StatusCode, await response.Content.ReadAsStringAsync(wait.Token).ConfigureAwait(false), null));
            }
            return await response.Content.ReadAsByteArrayAsync(wait.Token).ConfigureAwait(false);
        } catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested)) {
            throw new InvalidOperationException($"the picture could not be read: {ex.Message}", ex);
        }
    }

    public async Task<LocoImageReply> SetLocoImageAsync(string loco, byte[] bytes, string contentType, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(bytes);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var reply = await SendAsync(HttpMethod.Put, $"api/locos/{Escape(loco)}/image", content, ct, longBound: true).ConfigureAwait(false);
        return ImageReply(reply);
    }

    public async Task<LocoImageReply> RemoveLocoImageAsync(string loco, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        var reply = await SendAsync(HttpMethod.Delete, $"api/locos/{Escape(loco)}/image", null, ct, longBound: true).ConfigureAwait(false);
        return ImageReply(reply);
    }

    public async Task<StockImageReply> SetStockImageAsync(string stock, byte[] bytes, string contentType, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(bytes);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var reply = await SendAsync(HttpMethod.Put, $"api/stock/{Escape(stock)}/image", content, ct, longBound: true).ConfigureAwait(false);
        return ImageReply<StockImageReply>(reply);
    }

    public async Task<StockImageReply> RemoveStockImageAsync(string stock, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(stock);
        var reply = await SendAsync(HttpMethod.Delete, $"api/stock/{Escape(stock)}/image", null, ct, longBound: true).ConfigureAwait(false);
        return ImageReply<StockImageReply>(reply);
    }

    /// <summary>A picture write's reply; a refusal of any kind (a missing loco included) throws with the server's words.</summary>
    private static LocoImageReply ImageReply(Reply reply) => ImageReply<LocoImageReply>(reply);

    private static T ImageReply<T>(Reply reply) where T : class {
        if (!reply.Ok) {
            var error = ErrorOf(reply);
            throw error is UnknownEntityException ? new InvalidOperationException(error.Message) : error;
        }
        return ReadAs<T>(reply.Text)!;
    }

    public async Task<ImportProposal> ProposeImportAsync(string format, byte[] file, string? connection, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(file);
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var path = $"api/import/{Escape(format)}" + (connection is null ? "" : $"?connection={Uri.EscapeDataString(connection)}");
        var reply = await SendAsync(HttpMethod.Post, path, content, ct, longBound: true).ConfigureAwait(false);
        if (!reply.Ok) throw ErrorOf(reply);
        return ReadAs<ImportProposal>(reply.Text)!;
    }

    public async Task<(string FileName, byte[] Bytes)> ExportConfigAsync(CancellationToken ct) {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        if (!Available) throw new InvalidOperationException(StateMirror.UnavailableText);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(EditWait);
        try {
            using var response = await _http.GetAsync("api/config/export", wait.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                throw ErrorOf(new Reply(response.StatusCode, await response.Content.ReadAsStringAsync(wait.Token).ConfigureAwait(false), null));
            }
            var name = response.Content.Headers.ContentDisposition?.FileName?.Trim('"') is { Length: > 0 } n ? n : "layout.zip";
            return (name, await response.Content.ReadAsByteArrayAsync(wait.Token).ConfigureAwait(false));
        } catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested)) {
            throw new InvalidOperationException($"the backup could not be read: {ex.Message}", ex);
        }
    }

    public async Task<LayoutsReply> LayoutsAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/layouts", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<LayoutsReply>(ApiJson.Options)!;
    }

    public async Task<LayoutInfo> CreateLayoutAsync(NewLayoutRequest request, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(request);
        var reply = await SendAsync(HttpMethod.Post, "api/layouts", Json(request), ct, longBound: true).ConfigureAwait(false);
        // Every refusal, a missing source included, is said in the server's words.
        if (!reply.Ok) {
            var error = ErrorOf(reply);
            throw error is UnknownEntityException ? new InvalidOperationException(error.Message) : error;
        }
        return ReadAs<LayoutInfo>(reply.Text)!;
    }

    public Task<EditResult> SwitchLayoutAsync(string folder, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(folder);
        return EditCallAsync(HttpMethod.Post, "api/layouts/switch", Json(new SwitchLayoutRequest(folder)), ct);
    }

    // ---- decoder programming: a session can take a while (each CV a second or more on real hardware), so the long bound.

    public async Task<CvReply> ReadCvsAsync(IReadOnlyList<int> cvs, string? connection, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(cvs);
        var body = await CommandAsync(HttpMethod.Post, "api/programming/read", new CvReadRequest(cvs, connection), ct, longBound: true).ConfigureAwait(false);
        return body.Deserialize<CvReply>(ApiJson.Options)!;
    }

    public async Task<CvReply> WriteCvsAsync(IReadOnlyList<CvValue> writes, string? connection, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(writes);
        var body = await CommandAsync(HttpMethod.Post, "api/programming/write", new CvWriteRequest(writes, connection), ct, longBound: true).ConfigureAwait(false);
        return body.Deserialize<CvReply>(ApiJson.Options)!;
    }

    public async Task<CvMainReply> WriteCvsOnMainAsync(string loco, IReadOnlyList<CvValue> writes, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(writes);
        var body = await CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/cvs", new CvMainRequest(writes), ct, longBound: true).ConfigureAwait(false);
        return body.Deserialize<CvMainReply>(ApiJson.Options)!;
    }

    // ---- decoder definitions and saved copies

    public async Task<DecodersReply> DecodersAsync(int? manufacturer, int? version, CancellationToken ct) {
        var query = manufacturer is { } m ? $"?manufacturer={m}" + (version is { } v ? $"&version={v}" : "") : "";
        var body = await CommandAsync(HttpMethod.Get, "api/decoders" + query, null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<DecodersReply>(ApiJson.Options)!;
    }

    public async Task<DecoderDefinition> DecoderDefinitionAsync(string id, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(id);
        var body = await CommandAsync(HttpMethod.Get, $"api/decoders/definition?id={Uri.EscapeDataString(id)}", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<DecoderDefinition>(ApiJson.Options)!;
    }

    public async Task<IReadOnlyList<CvSnapshotSummary>> CvSnapshotsAsync(string loco, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        var body = await CommandAsync(HttpMethod.Get, $"api/locos/{Escape(loco)}/cv-snapshots", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<CvSnapshotSummary[]>(ApiJson.Options)!;
    }

    public async Task<CvSnapshot> CvSnapshotAsync(string loco, string name, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(name);
        var body = await CommandAsync(HttpMethod.Get, $"api/locos/{Escape(loco)}/cv-snapshots/{Escape(name)}", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<CvSnapshot>(ApiJson.Options)!;
    }

    public async Task<CvSnapshot> SaveCvSnapshotAsync(string loco, CvSnapshotRequest request, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(request);
        var body = await CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/cv-snapshots", request, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<CvSnapshot>(ApiJson.Options)!;
    }

    public async Task DeleteCvSnapshotAsync(string loco, string name, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(name);
        await CommandAsync(HttpMethod.Delete, $"api/locos/{Escape(loco)}/cv-snapshots/{Escape(name)}", null, ct, catchUp: false).ConfigureAwait(false);
    }

    public Task<JsonElement> PluginCallAsync(HttpMethod method, string path, object? body, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(path);
        if (!path.StartsWith("api/connections/", StringComparison.Ordinal) && !path.StartsWith("api/plugins/", StringComparison.Ordinal)) {
            throw new ArgumentException($"'{path}' is not a plugin's endpoint (api/connections/… or api/plugins/…)", nameof(path));
        }
        return CommandAsync(method, path, body, ct, catchUp: false, longBound: true);
    }

    public async Task<ConnectionTestReply> TestConnectionAsync(ConnectionConfig connection, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(connection);
        // The server waits up to 5 s for the connect: the long bound.
        var body = await CommandAsync(HttpMethod.Post, "api/connections/test", connection, ct, catchUp: false, longBound: true).ConfigureAwait(false);
        return body.Deserialize<ConnectionTestReply>(ApiJson.Options)!;
    }

    // ---- throttle sessions

    public async Task<ThrottleSessionReply> OpenThrottleAsync(string name, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(name);
        var body = await CommandAsync(HttpMethod.Post, "api/throttles", new OpenThrottleRequest(name), ct).ConfigureAwait(false);
        return body.Deserialize<ThrottleSessionReply>(ApiJson.Options)!;
    }

    public async Task<bool> ThrottleHeartbeatAsync(string session, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(session);
        var reply = await SendAsync(HttpMethod.Post, $"api/throttles/{Escape(session)}/heartbeat", null, ct).ConfigureAwait(false);
        if (reply.Status == HttpStatusCode.NotFound) return false;
        if (!reply.Ok) throw ErrorOf(reply);
        return true;
    }

    public Task EndThrottleAsync(string session, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(session);
        return CommandAsync(HttpMethod.Delete, $"api/throttles/{Escape(session)}", null, ct);
    }

    public async Task<ThrottleSessionSnapshot> TakeLocoAsync(string session, string loco, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, SessionLoco(session, loco), null, ct).ConfigureAwait(false);
        return body.Deserialize<ThrottleSessionSnapshot>(ApiJson.Options)!;
    }

    public async Task<ThrottleSessionSnapshot> ReleaseLocoAsync(string session, string loco, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Delete, SessionLoco(session, loco), null, ct).ConfigureAwait(false);
        return body.Deserialize<ThrottleSessionSnapshot>(ApiJson.Options)!;
    }

    public Task ThrottleSpeedAsync(string session, string loco, int speed, string? direction, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, SessionLoco(session, loco) + "/speed", new LocoSpeedRequest(speed, direction), ct);

    public Task ThrottleDriveAsync(string session, string loco, int speed, string? direction, int momentum, string brake, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, SessionLoco(session, loco) + "/drive", new LocoDriveRequest(speed, direction, momentum, brake), ct);

    public Task ThrottleFunctionAsync(string session, string loco, int function, bool on, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, SessionLoco(session, loco) + "/function", new LocoFunctionRequest(JsonSerializer.SerializeToElement(function), on), ct);

    public Task ThrottleStopAsync(string session, string loco, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, SessionLoco(session, loco) + "/stop", null, ct);

    public async Task<IReadOnlyList<ThrottleSessionSnapshot>> ThrottlesAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/throttles", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<ThrottlesReply>(ApiJson.Options)!.Sessions;
    }

    public async Task<ServerAddressesReply> ServerAddressesAsync(CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Get, "api/server/addresses", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<ServerAddressesReply>(ApiJson.Options)!;
    }

    private static string SessionLoco(string session, string loco) {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(loco);
        return $"api/throttles/{Escape(session)}/locos/{Escape(loco)}";
    }

    // ---- commands

    /// <summary>A power command that failed on some connections throws the text the in-process railway gives (<c>power on failed on …</c>).</summary>
    public async Task SetPowerAsync(bool on, string? connection, CancellationToken ct) {
        var reply = await SendAsync(HttpMethod.Post, "api/power", Json(new PowerRequest(on, connection)), ct).ConfigureAwait(false);
        if (reply.Status == HttpStatusCode.ServiceUnavailable && ReadAs<PowerFailedProblem>(reply.Text) is { Failures: { } failures }) {
            await CatchUpAsync(reply, ct).ConfigureAwait(false); // the connections that did change
            var detail = string.Join("; ", failures.Select(f => $"{f.Connection}: {f.Error}"));
            throw new InvalidOperationException($"power {(on ? "on" : "off")} failed on {detail}");
        }
        await FinishCommandAsync(reply, ct).ConfigureAwait(false);
    }

    public Task SetLocoSpeedAsync(string loco, int speed, DCCDirection? direction, CancellationToken ct) {
        var text = direction switch {
            null                 => null,
            DCCDirection.Forward => "fwd",
            DCCDirection.Reverse => "rev",
            _                    => throw new ArgumentOutOfRangeException(nameof(direction), direction, "direction must be fwd or rev")
        };
        return CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/speed", new LocoSpeedRequest(speed, text), ct);
    }

    public Task SetLocoFunctionAsync(string loco, string function, bool on, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/function", new LocoFunctionRequest(JsonSerializer.SerializeToElement(function), on), ct);

    public Task StopLocoAsync(string loco, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/stop", null, ct);

    /// <summary>The failures are the reply's <c>failures</c>.</summary>
    public async Task<IReadOnlyList<CommandFailed>> EmergencyStopAllAsync(bool cutPower, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, "api/estop", new EStopRequest(cutPower), ct).ConfigureAwait(false);
        if (ReadAs<EStopReply>(body) is not { Failures: { } failures }) return [];
        return failures.Select(f => new CommandFailed(f.Connection ?? "", f.Command ?? "", f.Error ?? "")).ToList();
    }

    public Task SetTurnoutAsync(string turnout, DCCTurnoutState state, CancellationToken ct) {
        var position = state switch {
            DCCTurnoutState.Closed => "normal",
            DCCTurnoutState.Thrown => "thrown",
            _                      => throw new ArgumentOutOfRangeException(nameof(state), state, "a turnout is set normal or thrown")
        };
        return CommandAsync(HttpMethod.Post, $"api/turnouts/{Escape(turnout)}/position", new TurnoutPositionRequest(position), ct);
    }

    public Task SetLightAsync(string light, bool on, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/lights/{Escape(light)}/state", new LightStateRequest(on), ct);

    public async Task<string?> SetBlockTagAsync(string block, string? tag, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, $"api/blocks/{Escape(block)}/tag", new BlockTagRequest(tag), ct).ConfigureAwait(false);
        return body.Deserialize<BlockTagReply>(ApiJson.Options)!.Tag;
    }

    public Task SetSignalAsync(string mast, string aspect, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/signals/{Escape(mast)}/hold", new SignalHoldRequest(aspect), ct);

    public Task ReleaseSignalAsync(string mast, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/signals/{Escape(mast)}/release", null, ct);

    public Task SetRawAspectAsync(string target, byte aspect, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/signals/raw/{Escape(target)}/aspect", new RawAspectRequest(aspect), ct);

    /// <summary>A sequence of sends: the long bound (<see cref="EditWait"/>), as an edit has.</summary>
    public Task SetRouteAsync(string route, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/routes/{Escape(route)}/set", null, ct, longBound: true);

    /// <summary>A bay with a route is a route set: the long bound, as <see cref="SetRouteAsync"/>.</summary>
    public Task TurnTurntableAsync(string turntable, int bay, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/turntables/{Escape(turntable)}/turn", new TurnBody(bay), ct, longBound: true);

    /// <summary>What setting <paramref name="route"/> would do, without moving anything (<c>?rehearse=true</c>).</summary>
    public async Task<DCCRailway.Service.Routes.RouteRehearsal> RehearseRouteAsync(string route, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, $"api/routes/{Escape(route)}/set?rehearse=true", null, ct, catchUp: false).ConfigureAwait(false);
        return body.Deserialize<DCCRailway.Service.Routes.RouteRehearsal>(ApiJson.Options)!;
    }

    /// <summary>A sequence of sends: the long bound (<see cref="EditWait"/>), as an edit has.</summary>
    public Task ResetTurnoutsAsync(string? connection, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, "api/turnouts/reset", new ResetTurnoutsRequest(connection), ct, longBound: true);

    // ---- simulator

    public Task SetSimBlockAsync(string block, bool occupied, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/sim/blocks/{Escape(block)}", new SimBlockRequest(occupied), ct);

    public async Task<string> SetSimSensorAsync(string sensor, string? connection, bool on, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, $"api/sim/sensors/{Escape(sensor)}", new SimSensorRequest(on, connection), ct).ConfigureAwait(false);
        return ReadAs<SimSensorReply>(body)?.Connection ?? "";
    }

    public Task InjectFaultAsync(string connection, string reason, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/sim/connections/{Escape(connection)}/fault", new SimFaultRequest(reason), ct);

    // ---- edits

    /// <summary>Every edit goes as one <c>/api/config/edits</c> batch, whose reply carries the checker's warnings.</summary>
    public Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> edits, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(edits);
        var batch = edits.Select(e => e switch {
            ConfigEdit.Add a         => new EditRequest("add", ApiJson.KindPath(a.Kind), null, a.Item, null),
            ConfigEdit.Update u      => new EditRequest("update", ApiJson.KindPath(u.Kind), u.Id, u.Item, null),
            ConfigEdit.Remove r      => new EditRequest("remove", ApiJson.KindPath(r.Kind), r.Id, null, null),
            ConfigEdit.Rename r      => new EditRequest("rename", ApiJson.KindPath(r.Kind), r.OldId, null, r.NewId),
            ConfigEdit.SetRuleBook b => b.Text is null ? new EditRequest("removeRuleBook", null, b.Name, null, null) : new EditRequest("setRuleBook", null, b.Name, null, null, b.Text),
            ConfigEdit.SetSettings x => new EditRequest("setSettings", null, null, x.Item, null),
            ConfigEdit.SetDisplay d  => new EditRequest("setDisplay", null, null, d.Item, null),
            _                        => throw new NotSupportedException($"{e.GetType().Name} has no API form")
        }).ToList();
        return EditCallAsync(HttpMethod.Post, "api/config/edits", Json(batch), ct);
    }

    public Task<EditResult> RestartAsync(CancellationToken ct) => EditCallAsync(HttpMethod.Post, "api/config/restart", null, ct);

    public Task<EditResult> SaveAllAsync(CancellationToken ct) => EditCallAsync(HttpMethod.Post, "api/config/save", null, ct);

    // ---- events

    /// <summary>
    /// Every event the stream brings from now on, after the mirror has applied it, plus <see cref="ServiceRestarted"/> for a
    /// restart, <see cref="RestartRequired"/> for a restart that failed, and the client's own <see cref="ServerConnection"/> events. Ends when <paramref name="ct"/> is cancelled or the
    /// client is disposed.
    /// </summary>
    public IAsyncEnumerable<RailwayEvent> ReadEventsAsync(CancellationToken ct) {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        var channel = Channel.CreateUnbounded<RailwayEvent>(new UnboundedChannelOptions { SingleReader = true });
        lock (_subscribersGate) _subscribers = [.._subscribers, channel];
        if (_disposed.IsCancellationRequested) channel.Writer.TryComplete();
        return ReadAsync(channel, ct);
    }

    private async IAsyncEnumerable<RailwayEvent> ReadAsync(Channel<RailwayEvent> channel, [EnumeratorCancellation] CancellationToken ct) {
        try {
            await foreach (var e in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) yield return e;
        } finally {
            lock (_subscribersGate) _subscribers = _subscribers.Where(c => c != channel).ToArray();
        }
    }

    /// <summary>Hands an event to every reader. Only enqueues.</summary>
    private void Publish(RailwayEvent e) {
        Channel<RailwayEvent>[] subscribers;
        lock (_subscribersGate) subscribers = _subscribers;
        foreach (var s in subscribers) s.Writer.TryWrite(e);
    }

    /// <summary>
    /// Waits until the mirror has seen everything up to the server's state now: fetches it, waits for the mirror to reach its
    /// sequence number (at most <see cref="CatchUpWait"/>), then takes its config if newer.
    /// </summary>
    /// <returns>True when the mirror got there; false when it gave up waiting.</returns>
    public async Task<bool> CatchUpAsync(CancellationToken ct) {
        var target = await GetStateAsync(ct).ConfigureAwait(false);
        var reached = await _mirror.WaitForAsync(target.Seq, CatchUpWait, ct).ConfigureAwait(false);
        if (reached) _mirror.TakeConfig(target);
        return reached;
    }

    /// <summary>Waits until the mirror has seen every event up to the number <paramref name="reply"/> carried (at most <see cref="CatchUpWait"/>).</summary>
    private async Task CatchUpAsync(Reply reply, CancellationToken ct) {
        if (reply.Seq is not { } seq) return;
        if (!await _mirror.WaitForAsync(seq, CatchUpWait, ct).ConfigureAwait(false)) {
            _logger.LogDebug("The state mirror did not reach event {Seq} within {Wait}", seq, CatchUpWait);
        }
    }

    // ---- the event stream

    /// <summary>Keeps the stream connected until disposed: reconnects at once after a 1013, else every <see cref="RetryInterval"/>.</summary>
    private async Task RunStreamAsync(CancellationToken ct) {
        while (!ct.IsCancellationRequested) {
            var overloaded = false;
            ClientWebSocket? socket = null;
            try {
                socket = new ClientWebSocket();
                // A browser's WebSocket supports none of these options (and no headers: the token goes in the query, see EventsUri).
                if (!OperatingSystem.IsBrowser()) {
                    if (_token is not null) socket.Options.SetRequestHeader("Authorization", "Bearer " + _token);
                    socket.Options.CollectHttpResponseDetails = true;
                    // A server that stops answering without closing (power or network lost) is noticed within twice this.
                    socket.Options.KeepAliveInterval = KeepAlive;
                    socket.Options.KeepAliveTimeout = KeepAlive;
                }
                using (var connectWait = CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                    connectWait.CancelAfter(RequestTimeout); // a server that accepts but never answers
                    try {
                        await socket.ConnectAsync(EventsUri(_events, _token, OperatingSystem.IsBrowser()), connectWait.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) {
                        throw new TimeoutException($"the server did not answer within {Describe(RequestTimeout)}", ex);
                    }
                }
                Volatile.Write(ref _socket, socket);
                overloaded = await ReadStreamAsync(socket, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return;
            } catch (Exception ex) {
                if (!_connected.Task.IsCompleted) {
                    _connected.TrySetException(!OperatingSystem.IsBrowser() && socket?.HttpStatusCode == HttpStatusCode.Unauthorized ? new UnauthorizedException(RefusedTokenText, ex) : ex);
                    return;
                }
                _logger.LogDebug(ex, "Server event stream lost: {Reason}", ex.Message);
            } finally {
                Volatile.Write(ref _socket, null);
                socket?.Dispose();
            }
            if (ct.IsCancellationRequested) return;
            if (!_connected.Task.IsCompleted) {
                _connected.TrySetException(new InvalidOperationException("the server closed the event stream"));
                return;
            }
            if (overloaded) {
                _logger.LogWarning("Server dropped this client's event stream (too far behind); reconnecting");
                continue; // a fresh snapshot replaces the mirror
            }
            Unavailable();
            try {
                await Task.Delay(RetryInterval, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                return;
            }
        }
    }

    /// <summary>
    /// The stream's address. Only in a browser, which cannot set a header on a socket, does the token go in it, as <c>?token=</c>;
    /// everywhere else it travels in the <c>Authorization</c> header, so it is never in a URL that a proxy or log could record.
    /// </summary>
    internal static Uri EventsUri(Uri events, string? token, bool isBrowser) =>
        !isBrowser || token is null ? events : new UriBuilder(events) { Query = "token=" + Uri.EscapeDataString(token) }.Uri;

    /// <summary>Reads the stream until it ends. Returns true when the server closed it because this client fell behind (1013).</summary>
    private async Task<bool> ReadStreamAsync(ClientWebSocket socket, CancellationToken ct) {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        var heartbeatSeen = false;
        while (true) {
            // Any frame, a heartbeat included, restarts the silence timer: each receive has its own. Outside a browser it is armed
            // only once this stream has sent a heartbeat (see SilenceLimit).
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (heartbeatSeen || SilenceArmedAtStart) silence.CancelAfter(SilenceWait);
            ValueWebSocketReceiveResult result;
            try {
                result = await socket.ReceiveAsync(buffer.AsMemory(), silence.Token).ConfigureAwait(false);
            } catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) {
                throw new TimeoutException($"the server sent nothing for {Describe(SilenceWait)}", ex);
            }
            if (result.MessageType == WebSocketMessageType.Close) return (int?)socket.CloseStatus == 1013;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            if (await HandleAsync(text, ct).ConfigureAwait(false)) heartbeatSeen = true;
        }
    }

    /// <summary>Applies one message from the stream. Returns true for a heartbeat (which carries nothing else).</summary>
    private async Task<bool> HandleAsync(string text, CancellationToken ct) {
        var message = JsonNode.Parse(text) as JsonObject;
        var type = message?["type"] is JsonValue value && value.TryGetValue<string>(out var name) ? name : null;
        switch (type) {
            case "heartbeat":
                return true;
            case "snapshot":
                var snapshot = message!["snapshot"].Deserialize<RailwaySnapshot>(ApiJson.Options)
                               ?? throw new JsonException("a snapshot message without its snapshot");
                _mirror.Replace(snapshot);
                Interlocked.Increment(ref _snapshots);
                Volatile.Write(ref _restartReason, null);
                if (Interlocked.Exchange(ref _available, 1) == 0 && !_connected.TrySetResult()) {
                    Publish(new ConnectionStateChanged(ServerConnection, ConnectionState.Connected, null));
                }
                if (_restartPending) {
                    // Announced only now, so whoever it wakes reads the new service's state. If the stream was lost between
                    // "restarted" and this snapshot, this is the reconnect's snapshot, and the restart is announced after Connected.
                    _restartPending = false;
                    Publish(new ServiceRestarted());
                }
                return false;
            case "restarted":
                // The old service's state is gone and the new one's snapshot follows: show nothing as known until it is in.
                _restartPending = true;
                _mirror.MarkStale();
                return false;
            case "restartRequired": // a restart failed: no service runs until one succeeds
                var required = new RestartRequired(message!["reason"] is JsonValue reason && reason.TryGetValue<string>(out var why) ? why : "restart failed");
                Volatile.Write(ref _restartReason, required.Reason);
                Publish(required);
                return false;
        }
        // Counted even when the event is not read (a "seq" frame, an event this client does not know): no gap in the sequence.
        long? seq = message?["seq"] is JsonValue seqValue && seqValue.TryGetValue<long>(out var number) ? number : null;
        RailwayEvent? e;
        try {
            e = ApiJson.ParseEvent(text, out _);
        } catch (JsonException ex) {
            _logger.LogWarning(ex, "Ignored an event the client could not read");
            e = null;
        }
        if (e is null) {
            if (seq is { } skipped) _mirror.Skip(skipped);
            return false;
        }
        if (e is ConfigChanged) {
            // The new config (and the state rekeyed to it) is not in the event: take the server's state. Awaited here, outside
            // the mirror's lock; later frames wait in the socket. Its number is counted only by that state (whose number is at
            // least this one's), so a wait for it ends once the new config is in the mirror, never before.
            _mirror.Replace(await GetStateAsync(ct).ConfigureAwait(false), sameStream: true);
        } else {
            _mirror.Apply(e, seq);
        }
        Publish(e);
        return false;
    }

    /// <summary>The server is lost: say so once, and show every state as unknown until it is back.</summary>
    private void Unavailable() {
        if (Interlocked.Exchange(ref _available, 0) == 0) return;
        _mirror.MarkStale();
        Publish(new ConnectionStateChanged(ServerConnection, ConnectionState.Faulted, StateMirror.UnavailableText));
    }

    // ---- HTTP

    /// <summary>A reply: its status, body, and the event sequence number it carried (<c>X-Dcc-Seq</c>; null without one).</summary>
    private readonly record struct Reply(HttpStatusCode Status, string Text, long? Seq) {
        public bool Ok => (int)Status is >= 200 and <= 299;
    }

    private async Task<RailwaySnapshot> GetStateAsync(CancellationToken ct) {
        var reply = await SendAsync(HttpMethod.Get, "api/state", null, ct).ConfigureAwait(false);
        if (reply.Status != HttpStatusCode.OK) throw ErrorOf(reply);
        return JsonSerializer.Deserialize<RailwaySnapshot>(reply.Text, ApiJson.Options) ?? throw new JsonException("an empty state");
    }

    /// <summary>A command: the reply body on success (after the mirror caught up, when <paramref name="catchUp"/>); else the error it maps to.</summary>
    /// <param name="longBound">A sequence of sends: waits up to <see cref="EditWait"/>, as an edit does (see <see cref="SendAsync"/>).</param>
    private async Task<JsonElement> CommandAsync(HttpMethod method, string path, object? body, CancellationToken ct, bool catchUp = true, bool longBound = false) {
        var reply = await SendAsync(method, path, body is null ? null : Json(body), ct, longBound).ConfigureAwait(false);
        if (!reply.Ok) throw ErrorOf(reply);
        if (catchUp) await CatchUpAsync(reply, ct).ConfigureAwait(false);
        return ParseOrEmpty(reply.Text);
    }

    private async Task FinishCommandAsync(Reply reply, CancellationToken ct) {
        if (!reply.Ok) throw ErrorOf(reply);
        await CatchUpAsync(reply, ct).ConfigureAwait(false);
    }

    /// <summary>An edit, restart or save: applied with the reply's warnings, or refused with the server's errors and warnings.</summary>
    private async Task<EditResult> EditCallAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct) {
        var reply = await SendAsync(method, path, content, ct, longBound: true).ConfigureAwait(false);
        if (reply.Ok) {
            var applied = ReadAs<EditApplied>(reply.Text);
            if (applied is not null) _mirror.NoteVersion(applied.Version); // a version of 0 (none sent) is never newer
            await CatchUpAsync(reply, ct).ConfigureAwait(false);
            return new EditResult(true, [], applied?.Warnings ?? []);
        }
        var problem = ReadAs<ApiProblem>(reply.Text);
        var failure = reply.Status switch {
            HttpStatusCode.BadRequest          => EditFailure.Malformed,
            HttpStatusCode.NotFound            => EditFailure.NotFound,
            HttpStatusCode.Conflict            => EditFailure.DiskChanged,
            HttpStatusCode.ServiceUnavailable  => EditFailure.RestartRequired,
            HttpStatusCode.UnprocessableEntity => EditFailure.Rejected,
            _                                  => EditFailure.None
        };
        var errors = problem?.Errors ?? [];
        if (failure == EditFailure.None || errors.Count == 0) throw ErrorOf(reply);
        // errorItems lines up with errors; an older server sends none, so each text stands alone (no kind, no id).
        var items = problem?.ErrorItems is { } sent && sent.Count == errors.Count && sent.Select(m => m.Text).SequenceEqual(errors)
            ? sent : ConfigMessage.Plain(errors);
        return EditResult.Refused(items, problem?.Warnings ?? [], failure);
    }

    /// <summary>
    /// Sends one request. While the server is unavailable, and when it cannot be reached or a command does not answer within
    /// <see cref="RequestTimeout"/>, throws <c>server unavailable</c>; such a request also marks the server unavailable and
    /// drops the stream, so it reconnects and the mirror is replaced. A <paramref name="longBound"/> request (an edit, restart
    /// or save, or a route set or reset) waits up to <see cref="EditWait"/>, and running out says so without counting the server
    /// as lost.
    /// </summary>
    private async Task<Reply> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct, bool longBound = false) {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        if (!Available) throw new InvalidOperationException(StateMirror.UnavailableText);
        var timeout = longBound ? EditWait : RequestTimeout;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(timeout);
        try {
            using var request = new HttpRequestMessage(method, path) { Content = content };
            using var response = await _http.SendAsync(request, wait.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(wait.Token).ConfigureAwait(false);
            long? seq = response.Headers.TryGetValues(SeqHeader, out var values)
                        && long.TryParse(values.FirstOrDefault(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
                ? n : null;
            return new Reply(response.StatusCode, text, seq);
        } catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && longBound) {
            _logger.LogDebug(ex, "Server request {Method} {Path} got no answer within {Timeout}", method, path, timeout);
            throw new InvalidOperationException($"the server did not answer within {Describe(timeout)}; the change may have been applied — run status", ex);
        } catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested)) {
            _logger.LogDebug(ex, "Server request {Method} {Path} failed: {Reason}", method, path, ex.Message);
            Lost();
            throw new InvalidOperationException(StateMirror.UnavailableText, ex);
        }
    }

    /// <summary>A bound as the shell says it: <c>2 min</c>, <c>10 s</c>.</summary>
    internal static string Describe(TimeSpan t) =>
        t.TotalMinutes >= 1 && t.TotalSeconds % 60 == 0
            ? $"{t.TotalMinutes.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} min"
            : $"{t.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} s";

    /// <summary>The header the server's replies carry the event sequence number in.</summary>
    private const string SeqHeader = "X-Dcc-Seq";

    /// <summary>The server stopped answering a request: unavailable, and the stream is dropped so it reconnects.</summary>
    private void Lost() {
        Unavailable();
        Volatile.Read(ref _socket)?.Abort();
    }

    /// <summary>The exception the in-process control throws for the same failure, with the server's message.</summary>
    private static Exception ErrorOf(Reply reply) {
        var errors = ReadAs<ApiProblem>(reply.Text)?.Errors ?? [];
        var message = errors.Count > 0 ? string.Join("; ", errors) : $"the server answered {(int)reply.Status} {reply.Status}";
        return reply.Status switch {
            HttpStatusCode.NotFound       => new UnknownEntityException(message),
            HttpStatusCode.Gone           => new ThrottleEndedException(message),
            // No turnout id: a send that is not a turnout's own (a turntable's bay), its message as the server wrote it.
            HttpStatusCode.GatewayTimeout => ReadAs<TurnoutTimeoutProblem>(reply.Text)?.Turnout is { Length: > 0 } id
                ? new TurnoutSendTimeoutException(id) : new TimeoutException(message),
            HttpStatusCode.Unauthorized   => new UnauthorizedException(RefusedTokenText),
            _                             => new InvalidOperationException(message)
        };
    }

    private static JsonElement ParseOrEmpty(string text) {
        if (string.IsNullOrWhiteSpace(text)) return default;
        try {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        } catch (JsonException) {
            return default; // a text reply (a rule book)
        }
    }

    /// <summary>The body read as <typeparamref name="T"/>, or null when it is empty, not JSON or not that shape (as a reply may be).</summary>
    private static T? ReadAs<T>(string text) where T : class {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try {
            return JsonSerializer.Deserialize<T>(text, ApiJson.Options);
        } catch (JsonException) {
            return null;
        }
    }

    private static T? ReadAs<T>(JsonElement body) where T : class {
        if (body.ValueKind != JsonValueKind.Object) return null;
        try {
            return body.Deserialize<T>(ApiJson.Options);
        } catch (JsonException) {
            return null;
        }
    }

    private static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body, body.GetType(), ApiJson.Options), Encoding.UTF8, "application/json");

    private static string Escape(string segment) => Uri.EscapeDataString(segment);

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposing, 1) != 0) return;
        await _disposed.CancelAsync().ConfigureAwait(false);
        Volatile.Read(ref _socket)?.Abort();
        try {
            await _stream.ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.LogDebug(ex, "Server event stream ended with an error");
        }
        Channel<RailwayEvent>[] subscribers;
        lock (_subscribersGate) subscribers = _subscribers;
        foreach (var s in subscribers) s.Writer.TryComplete();
        _http.Dispose();
    }
}
