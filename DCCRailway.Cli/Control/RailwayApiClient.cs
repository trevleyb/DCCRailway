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
using Serilog;

namespace DCCRailway.Cli.Control;

/// <summary>
/// A railway behind a <c>dcc-server</c>: commands and edits go over REST, and state is read from a <see cref="StateMirror"/>
/// kept current by the server's event stream (<c>/api/events</c>), so reads never wait on the network. After each command or
/// edit it waits (at most <see cref="CatchUpWait"/>) until the mirror has caught up with the server's state as it was when the
/// command finished, so a read that follows shows what the command did, as it does in-process.
/// </summary>
/// <remarks>
/// <para>
/// When the server is lost (the stream ends or a request cannot connect), it raises
/// <c>ConnectionStateChanged("server", Faulted, "server unavailable")</c>, marks the mirror stale (every state unknown), fails
/// commands with <c>server unavailable</c>, and reconnects every <see cref="RetryInterval"/>; the stream's first snapshot then
/// replaces the mirror and it raises <c>ConnectionStateChanged("server", Connected)</c>. A stream closed because this client
/// fell behind (1013) reconnects at once.
/// </para>
/// <para>Errors map back to what the in-process control throws: 404 is an <see cref="UnknownEntityException"/>, 504 a
/// <see cref="TurnoutSendTimeoutException"/>; a refused edit (400, 404, 409, 422, 503) is an <see cref="EditResult"/> carrying the
/// server's errors and warnings. The token is sent as <c>Authorization: Bearer</c> and never printed or logged.</para>
/// </remarks>
public sealed class RailwayApiClient : IRailwayControl {
    /// <summary>The connection name of the events this client raises about the server itself.</summary>
    public const string ServerConnection = "server";

    /// <summary>How often a lost server is tried again.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    /// <summary>The longest a command waits for the mirror to catch up with the server.</summary>
    public static readonly TimeSpan CatchUpWait = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private const string RefusedTokenText = "the server refused the token (give it with --token or DCC_TOKEN)";

    private readonly Uri _events;
    private readonly string? _token;
    private readonly HttpClient _http;
    private readonly StateMirror _mirror = new();
    private readonly CancellationTokenSource _disposed = new();
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _subscribersGate = new();
    private Channel<RailwayEvent>[] _subscribers = [];
    private ClientWebSocket? _socket;
    private int _available; // 1 while the stream is up and has sent its snapshot
    private Task _stream = Task.CompletedTask;

    private RailwayApiClient(Uri server, string? token) {
        var root = server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
        _token = string.IsNullOrEmpty(token) ? null : token;
        _http = new HttpClient { BaseAddress = root, Timeout = RequestTimeout };
        if (_token is not null) _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        _events = new UriBuilder(new Uri(root, "api/events")) { Scheme = root.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" }.Uri;
    }

    /// <summary>Connects to the server at <paramref name="server"/> and waits for its first snapshot.</summary>
    /// <exception cref="InvalidOperationException">the server cannot be reached, or refused the token.</exception>
    public static async Task<RailwayApiClient> ConnectAsync(Uri server, string? token, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(server);
        var client = new RailwayApiClient(server, token);
        client._stream = Task.Run(() => client.RunStreamAsync(client._disposed.Token), CancellationToken.None);
        try {
            await client._connected.Task.WaitAsync(ct).ConfigureAwait(false);
            return client;
        } catch (Exception ex) {
            await client.DisposeAsync().ConfigureAwait(false);
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            throw new InvalidOperationException($"cannot reach the server at {server}: {ex.Message}", ex);
        }
    }

    /// <summary>True while the server is connected and the mirror is current.</summary>
    public bool Available => Volatile.Read(ref _available) == 1;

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

    // ---- commands

    public Task SetPowerAsync(bool on, string? connection, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, "api/power", new { on, connection }, ct);

    public Task SetLocoSpeedAsync(string loco, int speed, DCCDirection? direction, CancellationToken ct) {
        var text = direction switch {
            null                 => null,
            DCCDirection.Forward => "fwd",
            DCCDirection.Reverse => "rev",
            _                    => throw new ArgumentOutOfRangeException(nameof(direction), direction, "direction must be fwd or rev")
        };
        return CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/speed", new { speed, direction = text }, ct);
    }

    public Task SetLocoFunctionAsync(string loco, string function, bool on, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/function", new { function, on }, ct);

    public Task StopLocoAsync(string loco, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/locos/{Escape(loco)}/stop", null, ct);

    /// <summary>The failures are the reply's <c>failures</c>.</summary>
    public async Task<IReadOnlyList<CommandFailed>> EmergencyStopAllAsync(bool cutPower, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, "api/estop", new { cutPower }, ct).ConfigureAwait(false);
        if (!body.TryGetProperty("failures", out var failures) || failures.ValueKind != JsonValueKind.Array) return [];
        return failures.EnumerateArray()
            .Select(f => new CommandFailed(Text(f, "connection"), Text(f, "command"), Text(f, "error")))
            .ToList();
    }

    public Task SetTurnoutAsync(string turnout, DCCTurnoutState state, CancellationToken ct) {
        var position = state switch {
            DCCTurnoutState.Closed => "normal",
            DCCTurnoutState.Thrown => "thrown",
            _                      => throw new ArgumentOutOfRangeException(nameof(state), state, "a turnout is set normal or thrown")
        };
        return CommandAsync(HttpMethod.Post, $"api/turnouts/{Escape(turnout)}/position", new { position }, ct);
    }

    public Task SetLightAsync(string light, bool on, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/lights/{Escape(light)}/state", new { on }, ct);

    public Task SetSignalAsync(string mast, string aspect, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/signals/{Escape(mast)}/hold", new { aspect }, ct);

    public Task ReleaseSignalAsync(string mast, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/signals/{Escape(mast)}/release", null, ct);

    public Task SetRawAspectAsync(string target, byte aspect, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/signals/raw/{Escape(target)}/aspect", new { aspect = (int)aspect }, ct);

    public Task SetRouteAsync(string route, CancellationToken ct) => CommandAsync(HttpMethod.Post, $"api/routes/{Escape(route)}/set", null, ct);

    public Task ResetTurnoutsAsync(string? connection, CancellationToken ct) => CommandAsync(HttpMethod.Post, "api/turnouts/reset", new { connection }, ct);

    // ---- simulator

    public Task SetSimBlockAsync(string block, bool occupied, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/sim/blocks/{Escape(block)}", new { occupied }, ct);

    public async Task<string> SetSimSensorAsync(string sensor, string? connection, bool on, CancellationToken ct) {
        var body = await CommandAsync(HttpMethod.Post, $"api/sim/sensors/{Escape(sensor)}", new { on, connection }, ct).ConfigureAwait(false);
        return Text(body, "connection");
    }

    public Task InjectFaultAsync(string connection, string reason, CancellationToken ct) =>
        CommandAsync(HttpMethod.Post, $"api/sim/connections/{Escape(connection)}/fault", new { reason }, ct);

    // ---- edits

    /// <summary>
    /// A batch of adds, updates, removes and renames goes as one <c>/api/config/edits</c> batch; a rule book or the settings
    /// go on their own (<c>/api/rules/{book}</c>, <c>/api/config/settings</c>).
    /// </summary>
    public Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit> edits, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits is [ConfigEdit.SetRuleBook book]) {
            return book.Text is null
                ? EditCallAsync(HttpMethod.Delete, $"api/rules/{Escape(book.Name)}", null, ct)
                : EditCallAsync(HttpMethod.Put, $"api/rules/{Escape(book.Name)}", new StringContent(book.Text, Encoding.UTF8, "text/plain"), ct);
        }
        if (edits is [ConfigEdit.SetSettings settings]) return EditCallAsync(HttpMethod.Put, "api/config/settings", Json(settings.Item), ct);
        var batch = edits.Select(e => e switch {
            ConfigEdit.Add a    => (object)new { op = "add", kind = ApiJson.KindPath(a.Kind), item = a.Item },
            ConfigEdit.Update u => new { op = "update", kind = ApiJson.KindPath(u.Kind), id = u.Id, item = u.Item },
            ConfigEdit.Remove r => new { op = "remove", kind = ApiJson.KindPath(r.Kind), id = r.Id },
            ConfigEdit.Rename r => new { op = "rename", kind = ApiJson.KindPath(r.Kind), id = r.OldId, newId = r.NewId },
            _                   => throw new NotSupportedException($"{e.GetType().Name} cannot be batched with other edits")
        }).ToList();
        return EditCallAsync(HttpMethod.Post, "api/config/edits", Json(batch), ct);
    }

    public Task<EditResult> RestartAsync(CancellationToken ct) => EditCallAsync(HttpMethod.Post, "api/config/restart", null, ct);

    public Task<EditResult> SaveAllAsync(CancellationToken ct) => EditCallAsync(HttpMethod.Post, "api/config/save", null, ct);

    // ---- events

    /// <summary>
    /// Every event the stream brings from now on, after the mirror has applied it, plus <see cref="ServiceRestarted"/> for a
    /// restart and the client's own <see cref="ServerConnection"/> events. Ends when <paramref name="ct"/> is cancelled or the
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
    /// Waits until the mirror shows the server's state as it is now (see <see cref="StateMirror.CatchUpAsync"/>). Every
    /// command and edit does this before it returns.
    /// </summary>
    /// <returns>True when the mirror caught up; false when it gave up waiting.</returns>
    public async Task<bool> CatchUpAsync(CancellationToken ct) {
        var since = _mirror.Position;
        var target = await GetStateAsync(ct).ConfigureAwait(false);
        if (await _mirror.CatchUpAsync(target, since, CatchUpWait, ct).ConfigureAwait(false)) return true;
        Log.Debug("The state mirror did not catch up with the server within {Wait}", CatchUpWait);
        return false;
    }

    // ---- the event stream

    /// <summary>Keeps the stream connected until disposed: reconnects at once after a 1013, else every <see cref="RetryInterval"/>.</summary>
    private async Task RunStreamAsync(CancellationToken ct) {
        while (!ct.IsCancellationRequested) {
            var overloaded = false;
            ClientWebSocket? socket = null;
            try {
                socket = new ClientWebSocket();
                socket.Options.CollectHttpResponseDetails = true;
                if (_token is not null) socket.Options.SetRequestHeader("Authorization", "Bearer " + _token);
                await socket.ConnectAsync(_events, ct).ConfigureAwait(false);
                Volatile.Write(ref _socket, socket);
                overloaded = await ReadStreamAsync(socket, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return;
            } catch (Exception ex) {
                if (!_connected.Task.IsCompleted) {
                    _connected.TrySetException(socket?.HttpStatusCode == HttpStatusCode.Unauthorized ? new InvalidOperationException(RefusedTokenText, ex) : ex);
                    return;
                }
                Log.Debug(ex, "Server event stream lost: {Reason}", ex.Message);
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
                Log.Warning("Server dropped this client's event stream (too far behind); reconnecting");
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

    /// <summary>Reads the stream until it ends. Returns true when the server closed it because this client fell behind (1013).</summary>
    private async Task<bool> ReadStreamAsync(ClientWebSocket socket, CancellationToken ct) {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true) {
            var result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return (int?)socket.CloseStatus == 1013;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            await HandleAsync(text, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleAsync(string text, CancellationToken ct) {
        var message = JsonNode.Parse(text) as JsonObject;
        var type = message?["type"] is JsonValue value && value.TryGetValue<string>(out var name) ? name : null;
        switch (type) {
            case "snapshot":
                var snapshot = message!["snapshot"].Deserialize<RailwaySnapshot>(ApiJson.Options)
                               ?? throw new JsonException("a snapshot message without its snapshot");
                _mirror.Replace(snapshot);
                if (Interlocked.Exchange(ref _available, 1) == 0 && !_connected.TrySetResult()) {
                    Publish(new ConnectionStateChanged(ServerConnection, ConnectionState.Connected, null));
                }
                return;
            case "restarted":
                Publish(new ServiceRestarted()); // the snapshot that follows replaces the mirror
                return;
        }
        RailwayEvent? e;
        try {
            e = ApiJson.ParseEvent(text);
        } catch (JsonException ex) {
            Log.Warning(ex, "Ignored an event the client could not read");
            return;
        }
        if (e is null) return; // a message this client does not know
        if (e is ConfigChanged) {
            // The new config (and the state rekeyed to it) is not in the event: take the server's state. Awaited here, outside
            // the mirror's lock; later frames wait in the socket.
            _mirror.Replace(await GetStateAsync(ct).ConfigureAwait(false));
        } else {
            _mirror.Apply(e);
        }
        Publish(e);
    }

    /// <summary>The server is lost: say so once, and show every state as unknown until it is back.</summary>
    private void Unavailable() {
        if (Interlocked.Exchange(ref _available, 0) == 0) return;
        _mirror.MarkStale();
        Publish(new ConnectionStateChanged(ServerConnection, ConnectionState.Faulted, StateMirror.UnavailableText));
    }

    // ---- HTTP

    private async Task<RailwaySnapshot> GetStateAsync(CancellationToken ct) {
        var (status, text) = await SendAsync(HttpMethod.Get, "api/state", null, ct).ConfigureAwait(false);
        if (status != HttpStatusCode.OK) throw ErrorOf(status, text);
        return JsonSerializer.Deserialize<RailwaySnapshot>(text, ApiJson.Options) ?? throw new JsonException("an empty state");
    }

    /// <summary>A command: the reply body on success (after the mirror caught up, when <paramref name="catchUp"/>); else the error it maps to.</summary>
    private async Task<JsonElement> CommandAsync(HttpMethod method, string path, object? body, CancellationToken ct, bool catchUp = true) {
        var (status, text) = await SendAsync(method, path, body is null ? null : Json(body), ct).ConfigureAwait(false);
        if ((int)status is < 200 or > 299) throw ErrorOf(status, text);
        if (catchUp) await CatchUpAsync(ct).ConfigureAwait(false);
        return ParseOrEmpty(text);
    }

    /// <summary>An edit, restart or save: applied with the reply's warnings, or refused with the server's errors and warnings.</summary>
    private async Task<EditResult> EditCallAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct) {
        var (status, text) = await SendAsync(method, path, content, ct).ConfigureAwait(false);
        if ((int)status is >= 200 and <= 299) {
            await CatchUpAsync(ct).ConfigureAwait(false);
            return new EditResult(true, [], Strings(ParseOrEmpty(text), "warnings"));
        }
        var failure = status switch {
            HttpStatusCode.BadRequest                  => EditFailure.Malformed,
            HttpStatusCode.NotFound                    => EditFailure.NotFound,
            HttpStatusCode.Conflict                    => EditFailure.DiskChanged,
            HttpStatusCode.ServiceUnavailable          => EditFailure.RestartRequired,
            HttpStatusCode.UnprocessableEntity         => EditFailure.Rejected,
            _                                          => EditFailure.None
        };
        var problem = ParseOrEmpty(text);
        var errors = Strings(problem, "errors");
        if (failure == EditFailure.None || errors.Count == 0) throw ErrorOf(status, text);
        return new EditResult(false, errors, Strings(problem, "warnings")) { Failure = failure };
    }

    /// <summary>
    /// Sends one request. While the server is unavailable, and when it cannot be reached, throws <c>server unavailable</c>;
    /// a request that cannot connect also drops the stream, so it reconnects and the mirror is replaced.
    /// </summary>
    private async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct) {
        ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
        if (!Available) throw new InvalidOperationException(StateMirror.UnavailableText);
        try {
            using var request = new HttpRequestMessage(method, path) { Content = content };
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        } catch (HttpRequestException ex) {
            Log.Debug(ex, "Server request {Method} {Path} failed: {Reason}", method, path, ex.Message);
            Unavailable();
            Volatile.Read(ref _socket)?.Abort();
            throw new InvalidOperationException(StateMirror.UnavailableText, ex);
        } catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) {
            throw new InvalidOperationException($"the server did not answer within {RequestTimeout.TotalSeconds:0} s", ex);
        }
    }

    /// <summary>The exception the in-process control throws for the same failure, with the server's message.</summary>
    private static Exception ErrorOf(HttpStatusCode status, string text) {
        var errors = Strings(ParseOrEmpty(text), "errors");
        var message = errors.Count > 0 ? string.Join("; ", errors) : $"the server answered {(int)status} {status}";
        return status switch {
            HttpStatusCode.NotFound       => new UnknownEntityException(message),
            HttpStatusCode.GatewayTimeout => new TurnoutSendTimeoutException(TurnoutOf(message)),
            HttpStatusCode.Unauthorized   => new InvalidOperationException(RefusedTokenText),
            _                             => new InvalidOperationException(message)
        };
    }

    /// <summary>The turnout id in the server's timeout text (<c>turnout 'id' did not answer…</c>), so the rebuilt exception says the same.</summary>
    private static string TurnoutOf(string message) {
        var start = message.IndexOf('\'');
        var end = start < 0 ? -1 : message.IndexOf('\'', start + 1);
        return end > start ? message[(start + 1)..end] : message;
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

    private static IReadOnlyList<string> Strings(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];

    private static string Text(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body, body.GetType(), ApiJson.Options), Encoding.UTF8, "application/json");

    private static string Escape(string segment) => Uri.EscapeDataString(segment);

    public async ValueTask DisposeAsync() {
        if (_disposed.IsCancellationRequested) return;
        await _disposed.CancelAsync().ConfigureAwait(false);
        Volatile.Read(ref _socket)?.Abort();
        try {
            await _stream.ConfigureAwait(false);
        } catch (Exception ex) {
            Log.Debug(ex, "Server event stream ended with an error");
        }
        Channel<RailwayEvent>[] subscribers;
        lock (_subscribersGate) subscribers = _subscribers;
        foreach (var s in subscribers) s.Writer.TryComplete();
        _http.Dispose();
    }
}
