using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using DCCRailway.Controller.Adapters;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>Routes about the server itself rather than the layout's config: the recent events, the machine's serial ports and
/// plugins, and testing a connection without touching the railway.</summary>
public static class SystemEndpoints {
    /// <summary>How long a connection test waits for the connect.</summary>
    public static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    /// <summary>One connection test at a time per server: a second, while one runs, is 503.</summary>
    internal sealed class TestGate {
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    /// <summary>The number of events a history reply carries when no <c>limit</c> is given.</summary>
    public const int DefaultHistoryLimit = 500;

    public static void Map(IEndpointRouteBuilder api) {
        api.MapGet("/api/events/history", History).Produces<EventHistoryReply>().ProducesErrors(StatusCodes.Status400BadRequest);
        api.MapGet("/api/system/ports", Ports).Produces<SerialPortsReply>();
        api.MapGet("/api/system/plugins", Plugins).Produces<PluginsReply>();
        api.MapGet("/api/server/addresses", Addresses).Produces<ServerAddressesReply>();
        api.MapPost("/api/connections/test", TestAsync).Reads<ConnectionConfig>().Produces<ConnectionTestReply>()
            .ProducesErrors(StatusCodes.Status400BadRequest, StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// <c>?since=n</c>: the events numbered after n (the first <c>limit</c>); none: the latest <c>limit</c>. Events the API does
    /// not carry are left out (their numbers are skipped). Reads only the sequence's own history: no railway lock.
    /// </summary>
    private static IResult History(HttpRequest request, EventSequence sequence) {
        long? since = null;
        if (request.Query.TryGetValue("since", out var sinceText)) {
            if (!long.TryParse(sinceText, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) {
                return ApiResults.Problem(StatusCodes.Status400BadRequest, "since must be 0 or more");
            }
            since = n;
        }
        var limit = DefaultHistoryLimit;
        if (request.Query.TryGetValue("limit", out var limitText)
            && (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > EventSequence.HistoryCapacity)) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, $"limit must be 1 to {EventSequence.HistoryCapacity}");
        }

        var (latest, oldest, missed, events) = sequence.History(since, limit);
        var messages = new List<JsonElement>(events.Count);
        foreach (var (seq, e) in events) {
            string json;
            try {
                json = ApiJson.Event(e, seq);
            } catch (ArgumentException) {
                continue; // an event the API does not carry
            }
            using var doc = JsonDocument.Parse(json);
            messages.Add(doc.RootElement.Clone());
        }
        return ApiResults.Json(StatusCodes.Status200OK, new EventHistoryReply(latest, oldest, missed, messages, sequence.Run));
    }

    private static IResult Ports(RequestSeams seams) {
        IReadOnlyList<string> names;
        try {
            names = seams.PortNames?.Invoke() ?? SerialAdapter.PortNames;
        } catch (Exception) {
            names = []; // a machine whose ports cannot be listed has none to offer
        }
        return ApiResults.Json(StatusCodes.Status200OK, new SerialPortsReply(names.Order(StringComparer.Ordinal).ToList()));
    }

    private static IResult Plugins(ConnectionPluginRegistry registry) {
        var plugins = registry.Plugins.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new PluginDescription(p.Name, p.Aliases, p.Adapters, p.Services.Select(ConfigValidator.ServiceName).ToList(), p.Simulator, p.ListenOnly))
            .ToList();
        return ApiResults.Json(StatusCodes.Status200OK, new PluginsReply(plugins));
    }

    /// <summary>
    /// Opens the connection in the body on its own and closes it again: never a running connection's port, never with pollers,
    /// never more than one at a time. It sends no command and changes no config. Every outcome is a 200 with what happened.
    /// </summary>
    private static async Task<IResult> TestAsync(HttpRequest request, ConfigStore store, ConnectionPluginRegistry registry, RequestSeams seams,
                                                  TestGate gate, CancellationToken ct) {
        var (body, error) = await ApiResults.ReadJsonAsync(request, ct);
        if (error is not null) return error;
        ConnectionConfig? connection;
        try {
            connection = body.ValueKind == JsonValueKind.Object ? body.Deserialize<ConnectionConfig>(ApiJson.Options) : null;
        } catch (JsonException ex) {
            return ApiResults.Problem(StatusCodes.Status400BadRequest, $"not a connection: {ex.Message}");
        }
        if (connection is null) return ApiResults.Problem(StatusCodes.Status400BadRequest, "not a connection: the body must be a JSON object");
        if (!gate.Gate.Wait(0)) return ApiResults.Problem(StatusCodes.Status503ServiceUnavailable, "a connection test is already running");
        try {
            // Held is judged on the body as sent (its pollers included, as the running one has them); the test opens without polling.
            return ApiResults.Json(StatusCodes.Status200OK,
                await HeldByAsync(store, registry, connection, ct) ?? await OpenAsync(connection with { Pollers = [], NoPolling = true }, registry, seams, ct));
        } finally {
            gate.Gate.Release();
        }
    }

    /// <summary>
    /// The reply when a running connection already holds the body's port (compared ignoring case); null when none does. The
    /// port is not opened again. Only the running connection's own settings (its id, plugin, adapter and options, as they run)
    /// are said to work, by its state; any other settings on that port were not tried, and say so.
    /// </summary>
    private static async Task<ConnectionTestReply?> HeldByAsync(ConfigStore store, ConnectionPluginRegistry registry, ConnectionConfig connection,
                                                              CancellationToken ct) {
        if (Holds(registry, connection) is not { Length: > 0 } wanted) return null;
        var port = Device(wanted);
        var service = store.Service;
        var running = service.Connections;
        foreach (var c in store.Config.Connections) {
            if (!running.ContainsKey(c.Id) || Holds(registry, c) is not { Length: > 0 } theirs || !string.Equals(Device(theirs), port, StringComparison.OrdinalIgnoreCase)) continue;
            var state = service.State.Connection(c.Id);
            var reason = state == ConnectionState.Connected ? null : service.State.ConnectionReason(c.Id);
            var held = $"in use by connection '{c.Id}', which is {state.ToString().ToLowerInvariant()}" + (reason is null ? "" : $": {reason}");
            if (!SameSettings(registry, c, connection)) {
                // Another connection's settings on this port cannot be tried; the same connection's unsaved edit is tested as it runs.
                if (!string.Equals(c.Id, connection.Id, StringComparison.OrdinalIgnoreCase) || state != ConnectionState.Connected) {
                    return new ConnectionTestReply(false, $"Not tested: the port is {held}", null);
                }
                return await Checked(running[c.Id], $"Tested as it runs, without your unsaved changes (save them to try them): {held}", null, ct).ConfigureAwait(false)
                       with { AsRunning = true };
            }
            if (state != ConnectionState.Connected) return new ConnectionTestReply(false, "I" + held[1..], null);
            return await Checked(running[c.Id], "I" + held[1..], null, ct).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>
    /// A port as the device it opens: on a Mac /dev/tty.X and /dev/cu.X are two names of one serial device (one open holds
    /// both), so both are /dev/X here. Any other name is itself.
    /// </summary>
    internal static string Device(string port) {
        var p = port.Trim();
        foreach (var name in (string[])["/dev/tty.", "/dev/cu."]) {
            if (p.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return "/dev/" + p[name.Length..];
        }
        return p;
    }

    /// <summary>
    /// The device a connection holds: its plugin's settings say (<see cref="IConnectionSettings.Holds"/>); when they say none, or
    /// cannot be read, its old <c>adapter.port</c>.
    /// </summary>
    private static string? Holds(ConnectionPluginRegistry registry, ConnectionConfig connection) {
        try {
            if (registry.Settings(connection)?.Holds is { Length: > 0 } held) return held;
        } catch (Exception ex) when (ex is FormatException or ArgumentException) {
            // unreadable settings or an unknown plugin: only the old field can say
        }
        return connection.Adapter?.Port;
    }

    /// <summary>
    /// The body is the running connection as it runs: the same id and plugin (any case), the same plugin settings, adapter (port
    /// any case) and options.
    /// </summary>
    private static bool SameSettings(ConnectionPluginRegistry registry, ConnectionConfig running, ConnectionConfig body) {
        static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (!Same(running.Id, body.Id) || !Same(running.Plugin, body.Plugin)) return false;
        if (SettingsJson(registry, running) is not { } r || r != SettingsJson(registry, body)) return false;
        if (running.Adapter is null != body.Adapter is null) return false;
        if (running.Adapter is { } a && body.Adapter is { } b && (!Same(a.Port, b.Port) || a with { Port = b.Port } != b)) return false;
        return running.Options.Count == body.Options.Count
               && running.Options.All(kv => body.Options.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    /// <summary>The settings as the plugin reads them, as JSON ("" for a plugin with none); null when they cannot be read.</summary>
    private static string? SettingsJson(ConnectionPluginRegistry registry, ConnectionConfig connection) {
        try {
            return registry.Settings(connection) is { } settings ? JsonSerializer.Serialize(settings, settings.GetType(), ApiJson.ConfigOptions) : "";
        } catch (Exception ex) when (ex is FormatException or ArgumentException) {
            return null;
        }
    }

    private static async Task<ConnectionTestReply> OpenAsync(ConnectionConfig config, ConnectionPluginRegistry registry, RequestSeams seams,
                                                             CancellationToken ct) {
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bound.CancelAfter(seams.ConnectionTestTimeout ?? TestTimeout);
        var watch = Stopwatch.StartNew();
        try {
            if (seams.ConnectionTest is { } seam) {
                await seam(config, bound.Token).ConfigureAwait(false);
            } else {
                return await ConnectAsync(config, registry, watch, bound.Token).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) when (bound.IsCancellationRequested && !ct.IsCancellationRequested) {
            return new ConnectionTestReply(false, $"No answer within {TestTimeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s", null);
        } catch (ArgumentException ex) {
            return new ConnectionTestReply(false, Message(ex), null);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return new ConnectionTestReply(false, $"Could not connect: {ex.Message}", null);
        }
        var ms = (int)watch.ElapsedMilliseconds;
        return new ConnectionTestReply(true, $"Connected in {ms} ms", ms);
    }

    /// <summary>
    /// The test's answer for a connection that is connected: one that can ask its command station something
    /// (<see cref="IConnectionCheck"/>) is asked, and works only if it answers; any other is said to work as connected.
    /// </summary>
    internal static async Task<ConnectionTestReply> Checked(IConnection connection, string connected, int? ms, CancellationToken ct) {
        if (connection is not IConnectionCheck check) return new ConnectionTestReply(true, connected, ms);
        try {
            return new ConnectionTestReply(true, $"{connected}; {await check.CheckAsync(ct).ConfigureAwait(false)}", ms);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            // refused, or the connection went away between the state check and the question
            return new ConnectionTestReply(false, $"{connected}, but {ex.Message}", null);
        }
    }

    /// <summary>Creates, connects, disconnects and disposes the connection; returns why it did not connect, or null when it did.</summary>
    /// <exception cref="ArgumentException">the plugin refused the config.</exception>
    private static async Task<ConnectionTestReply> ConnectAsync(ConnectionConfig config, ConnectionPluginRegistry registry, Stopwatch watch,
                                                               CancellationToken ct) {
        var connection = registry.Create(config);
        string? reason = null;
        void OnEvent(object? _, RailwayEvent e) {
            if (e is ConnectionStateChanged { Reason: { } r }) Volatile.Write(ref reason, r);
        }
        connection.EventRaised += OnEvent;
        try {
            // A failed open does not throw: the connection says Faulted (and would retry; disconnecting stops that).
            await connection.ConnectAsync(ct).ConfigureAwait(false);
            if (connection.State != ConnectionState.Connected) {
                return new ConnectionTestReply(false, $"Could not connect: {Volatile.Read(ref reason) ?? connection.State.ToString().ToLowerInvariant()}", null);
            }
            var ms = (int)watch.ElapsedMilliseconds;
            return await Checked(connection, $"Connected in {ms} ms", ms, ct).ConfigureAwait(false);
        } finally {
            connection.EventRaised -= OnEvent;
            try {
                await connection.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            } catch (Exception) {
                // the test's answer stands; closing is best effort
            }
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Without .NET's " (Parameter 'x')" suffix.</summary>
    private static string Message(ArgumentException ex) {
        var message = ex.Message;
        return message.IndexOf(" (Parameter '", StringComparison.Ordinal) is var cut and >= 0 ? message[..cut] : message;
    }

    /// <summary>
    /// The addresses a phone could open for the full app and the throttle port, and the throttle token. Main port only: the
    /// throttle port does not map it. Never loopback: a server on localhost only answers with none.
    /// </summary>
    private static IResult Addresses(IServer server, IServiceProvider services) {
        var machine = ServerAddresses.Machine();
        var app = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var throttle = services.GetService<ThrottleListener>();
        return ApiResults.Json(StatusCodes.Status200OK, new ServerAddressesReply(ServerAddresses.Reachable(app, machine),
            throttle is null ? [] : ServerAddresses.Reachable(throttle.Urls, machine), throttle?.Token, ThrottlePort: throttle is not null));
    }
}
