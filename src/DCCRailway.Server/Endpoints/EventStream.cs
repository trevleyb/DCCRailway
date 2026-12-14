using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// <c>/api/events</c>, a WebSocket: first <c>{"type":"snapshot","snapshot":{…}}</c>, then one message per event
/// (<see cref="ApiJson.Event(DCCRailway.Controller.Connections.Events.RailwayEvent, long?)"/>, with its <c>seq</c>, see <see cref="EventSequence"/>; an event the API does not carry goes as <c>{"type":"seq","seq":n}</c>, so the numbers have no gaps). After a restart, <c>{"type":"restarted"}</c> and a fresh snapshot; after a restart that failed once the old service was stopped, <c>{"type":"restartRequired","reason":"..."}</c>, also straight after the first snapshot of a client that connects while no service runs because of one (neither carries a <c>seq</c>). When nothing has been sent for <see cref="HeartbeatInterval"/>, <c>{"type":"heartbeat"}</c> (no <c>seq</c>; not an event). Each client has a queue
/// of <see cref="QueueCapacity"/> messages; a client that lets it fill is dropped with close code <see cref="Overloaded"/>.
/// The railway never waits for a client, and the stream takes no railway lock.
/// </summary>
public static class EventStream {
    internal const int QueueCapacity = 1000;

    /// <summary>Close code for a client whose queue overflowed ("try again later"); it reconnects and gets a fresh snapshot.</summary>
    internal const WebSocketCloseStatus Overloaded = (WebSocketCloseStatus)1013;

    /// <summary>The longest a close waits for a send in flight and the close frame before the socket is aborted.</summary>
    internal static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the stream may send nothing before it sends <c>{"type":"heartbeat"}</c> (no <c>seq</c>, not an event): a
    /// client that hears nothing for longer than this and a margin knows the link is dead, which a browser cannot learn from a ping.
    /// </summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);

    /// <summary>Test seams, one set per server (a singleton in its services).</summary>
    /// Set by a test thread and read by server threads, so every one is a volatile field.
    internal sealed class Seams {
        private Func<Task>? _beforeSend;
        private Action<RailwayService>? _subscribed;
        private Func<Task>? _beforeFirstSnapshot;
        private TimeSpan? _heartbeatInterval;

        /// <summary>Replaces <see cref="EventStream.HeartbeatInterval"/> (read each time the sender waits).</summary>
        public TimeSpan? HeartbeatInterval {
            get { lock (this) return _heartbeatInterval; }
            set { lock (this) _heartbeatInterval = value; }
        }

        /// <summary>Awaited before every socket send: to back a client's sends up as a socket that is not read does.</summary>
        public Func<Task>? BeforeSend {
            get => Volatile.Read(ref _beforeSend);
            set => Volatile.Write(ref _beforeSend, value);
        }

        /// <summary>
        /// Called once a client has subscribed to a service and before its events are read, under the client's lock: to
        /// publish an event that is then waiting when the reading starts.
        /// </summary>
        public Action<RailwayService>? Subscribed {
            get => Volatile.Read(ref _subscribed);
            set => Volatile.Write(ref _subscribed, value);
        }

        /// <summary>
        /// Awaited on connect after the client follows restarts and before it subscribes and queues its first snapshot: to land
        /// a restart in between.
        /// </summary>
        public Func<Task>? BeforeFirstSnapshot {
            get => Volatile.Read(ref _beforeFirstSnapshot);
            set => Volatile.Write(ref _beforeFirstSnapshot, value);
        }
    }

    public static void Map(IEndpointRouteBuilder api, ILogger logger) => api.Map("/api/events", context => RunAsync(context, logger));

    private static async Task RunAsync(HttpContext context, ILogger logger) {
        if (!context.WebSockets.IsWebSocketRequest) {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var store = context.RequestServices.GetRequiredService<ConfigStore>();
        var lifetime = context.RequestServices.GetRequiredService<IHostApplicationLifetime>();
        var seams = context.RequestServices.GetRequiredService<Seams>();
        var sequence = context.RequestServices.GetRequiredService<EventSequence>();
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var client = new Client(socket, store, sequence, seams, logger);
        await using var stopping = lifetime.ApplicationStopping.Register(() => client.RequestClose(WebSocketCloseStatus.EndpointUnavailable));
        await client.RunAsync();
    }

    private enum Kind { Event, Snapshot, Restarted, RestartRequired }

    private readonly record struct Outgoing(Kind Kind, string? Json = null);

    /// <summary>One connected socket: a pump per service subscription fills the queue; one sender empties it onto the socket.</summary>
    private sealed class Client : IDisposable {
        private static readonly byte[] HeartbeatMessage = Encoding.UTF8.GetBytes("""{"type":"heartbeat"}""");
        private static readonly byte[] RestartedMessage = Encoding.UTF8.GetBytes("""{"type":"restarted"}""");

        private readonly WebSocket _socket;
        private readonly ConfigStore _store;
        private readonly EventSequence _sequence;
        private readonly Seams _seams;
        private readonly ILogger _logger;
        private readonly Channel<Outgoing> _queue;
        private long _lastSend = Stopwatch.GetTimestamp(); // monotonic, so a clock step cannot silence heartbeats; the sender's alone
        private readonly TaskCompletionSource<WebSocketCloseStatus> _close = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The stream's own leaf lock: guards which subscription may enqueue, so no event of a replaced service follows "restarted".
        private readonly Lock _sync = new();
        private RailwayService? _service;
        private CancellationTokenSource? _subscription;
        private bool _started; // the first snapshot is queued
        private bool _disposed;

        public Client(WebSocket socket, ConfigStore store, EventSequence sequence, Seams seams, ILogger logger) {
            _socket = socket;
            _store = store;
            _sequence = sequence;
            _seams = seams;
            _logger = logger;
            // DropWrite, never Wait: a full queue never holds up the pump; the dropped message drops the client instead.
            // No synchronous continuations: a write under _sync must never run the sender (a socket send) inline.
            _queue = Channel.CreateBounded<Outgoing>(
                new BoundedChannelOptions(QueueCapacity) {
                    FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true, AllowSynchronousContinuations = false
                },
                _ => Overflowed());
        }

        /// <summary>Asks the client to close with <paramref name="status"/>; the first request wins. Never blocks.</summary>
        public void RequestClose(WebSocketCloseStatus status) {
            if (_close.TrySetResult(status)) _queue.Writer.TryComplete();
        }

        public async Task RunAsync() {
            // Subscribe first, then the snapshot (taken by the sender when it reaches the marker): an event already in the
            // snapshot may be sent again, but none is lost.
            _store.ServiceReplaced += OnServiceReplaced;
            _store.RestartFailed += OnRestartFailed;
            if (_seams.BeforeFirstSnapshot is { } hook) await hook().ConfigureAwait(false);
            CancellationTokenSource? replaced;
            lock (_sync) {
                // The store's service now: a restart before this lock was skipped by OnServiceReplaced, and its new service is
                // already the store's (set before ServiceReplaced is raised, which took this lock before us).
                replaced = Attach(_store.Service);
                _queue.Writer.TryWrite(new Outgoing(Kind.Snapshot));
                // A restart that failed before this client came: it would otherwise not hear that no service runs.
                // - A restart failing around this lock: the store sets RestartFailure before raising RestartFailed. If this
                //   lock comes first, _started is set by the time OnRestartFailed takes the lock, so the event tells the
                //   client; if it comes after the field is set, this reads it (and the event may tell it again: the same
                //   marker, harmless).
                // - A restart succeeding around this lock: the store clears RestartFailure before it publishes the new
                //   service. So a client that attaches to the new service never reads the old failure; one that reads the
                //   cleared failure but attaches to the old service is moved on by OnServiceReplaced ("restarted", snapshot).
                if (_store.RestartFailure is { } failure) _queue.Writer.TryWrite(new Outgoing(Kind.RestartRequired, RestartRequiredJson(failure)));
                _started = true;
            }
            replaced?.Cancel();

            // The receive ends at the client's close frame or when the connection ends (this method returning ends it); it never throws.
            _ = ReceiveAsync();
            var sending = SendAsync();
            var status = await _close.Task.ConfigureAwait(false);
            if (status == Overloaded) _logger.Warning("Event client dropped: more than {Capacity} messages queued", QueueCapacity);

            using var budget = new CancellationTokenSource(CloseWait);
            try {
                await sending.WaitAsync(budget.Token).ConfigureAwait(false); // the send in flight, if the client takes it
                if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived) {
                    await _socket.CloseOutputAsync(status, null, budget.Token).ConfigureAwait(false);
                }
            } catch (Exception) { // timed out, or the socket broke
                _socket.Abort(); // a stuck or broken client: nothing more is owed to it
            }
        }

        /// <summary>Takes in the client's messages (it sends none that matter) until its close frame or a broken socket.</summary>
        private async Task ReceiveAsync() {
            var buffer = new byte[1024];
            try {
                while (true) {
                    var result = await _socket.ReceiveAsync(buffer, CancellationToken.None).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) {
                        RequestClose(WebSocketCloseStatus.NormalClosure);
                        return;
                    }
                }
            } catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or OperationCanceledException) {
                RequestClose(WebSocketCloseStatus.NormalClosure); // already gone: the close send fails and the socket is aborted
            }
        }

        /// <summary>Empties the queue onto the socket until a close is requested.</summary>
        private async Task SendAsync() {
            try {
                while (await WaitForItemOrIdleAsync().ConfigureAwait(false)) {
                    while (!_close.Task.IsCompleted && _queue.Reader.TryRead(out var item)) {
                        switch (item.Kind) {
                            case Kind.Event or Kind.RestartRequired:
                                await SendTextAsync(Encoding.UTF8.GetBytes(item.Json!)).ConfigureAwait(false);
                                break;
                            case Kind.Restarted:
                                await SendTextAsync(RestartedMessage).ConfigureAwait(false);
                                await SendSnapshotAsync().ConfigureAwait(false);
                                break;
                            case Kind.Snapshot:
                                await SendSnapshotAsync().ConfigureAwait(false);
                                break;
                        }
                    }
                    if (_close.Task.IsCompleted) return;
                }
            } catch (Exception ex) {
                if (ex is not (WebSocketException or IOException or ObjectDisposedException)) _logger.Error(ex, "Event stream send failed");
                RequestClose(WebSocketCloseStatus.InternalServerError); // the close send then fails too and the socket is aborted
            }
        }

        /// <summary>
        /// Waits for a queued item (true) or the queue's completion (false). When the stream has sent nothing for the heartbeat
        /// interval it sends a heartbeat first, here on the sender, so it can never interleave with another frame.
        /// </summary>
        private async Task<bool> WaitForItemOrIdleAsync() {
            while (true) {
                var interval = _seams.HeartbeatInterval ?? HeartbeatInterval;
                var idle = interval - Stopwatch.GetElapsedTime(_lastSend);
                if (idle <= TimeSpan.Zero) {
                    await SendTextAsync(HeartbeatMessage).ConfigureAwait(false);
                    continue;
                }
                using var timer = new CancellationTokenSource(idle);
                try {
                    return await _queue.Reader.WaitToReadAsync(timer.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    // idle for the interval: loop to send the heartbeat
                }
                if (_close.Task.IsCompleted) return false;
            }
        }

        // Taken here, on the sender, with no stream lock held (it takes service locks, such as _routeGate); the marker that
        // asked for it was queued after the subscription, so the snapshot is never older than the events that follow it.
        private Task SendSnapshotAsync() {
            var message = new { type = "snapshot", snapshot = _sequence.Snapshot() };
            return SendTextAsync(JsonSerializer.SerializeToUtf8Bytes(message, ApiJson.Options));
        }

        private async Task SendTextAsync(byte[] utf8) {
            if (_seams.BeforeSend is { } hook) await hook().ConfigureAwait(false);
            await _socket.SendAsync(utf8, WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
            _lastSend = Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// A restart replaced the service: follow the new one, then "restarted" and a fresh snapshot. Only enqueues.
        /// Ignored for a client whose first snapshot is not queued yet: <see cref="RunAsync"/> then subscribes to the store's
        /// new service and queues the first snapshot in one step, so the first frame stays the snapshot, no event comes
        /// before it, and no "restarted" is sent for a restart that ended before it. Also ignored when already following
        /// <paramref name="next"/>.
        /// </summary>
        private void OnServiceReplaced(object? sender, RailwayService next) {
            CancellationTokenSource? replaced;
            lock (_sync) {
                if (!_started || ReferenceEquals(next, _service)) return;
                replaced = Attach(next);
                _queue.Writer.TryWrite(new Outgoing(Kind.Restarted));
            }
            replaced?.Cancel();
        }

        /// <summary>
        /// A restart failed once the old service was stopped: tell the client, which would otherwise hear nothing more until a
        /// restart succeeds. Only enqueues. Ignored before the first snapshot is queued: <see cref="RunAsync"/> then sends it
        /// after that snapshot, from <see cref="ConfigStore.RestartFailure"/>.
        /// </summary>
        private void OnRestartFailed(object? sender, string reason) {
            var json = RestartRequiredJson(reason);
            lock (_sync) {
                if (!_started) return;
                _queue.Writer.TryWrite(new Outgoing(Kind.RestartRequired, json));
            }
        }

        private static string RestartRequiredJson(string reason) => JsonSerializer.Serialize(new { type = "restartRequired", reason }, ApiJson.Options);

        /// <summary>
        /// Caller holds <see cref="_sync"/>. Subscribes to <paramref name="service"/> (at the call, so nothing after is missed)
        /// and makes it the only subscription that may enqueue. Returns the old subscription for the caller to cancel outside the lock.
        /// </summary>
        private CancellationTokenSource? Attach(RailwayService service) {
            if (_disposed || ReferenceEquals(service, _service)) return null;
            var old = _subscription;
            var subscription = new CancellationTokenSource();
            _service = service;
            _subscription = subscription;
            var events = service.ReadEventsAsync(subscription.Token);
            _seams.Subscribed?.Invoke(service);
            _ = PumpAsync(events, subscription);
            return old;
        }

        /// <summary>Moves one subscription's events into the queue. Never waits on the client: a full queue drops the client.</summary>
        private async Task PumpAsync(IAsyncEnumerable<RailwayEvent> events, CancellationTokenSource subscription) {
            // Off the caller's lock before reading: an event already waiting would otherwise be queued here, synchronously
            // (the lock is re-entrant), ahead of the snapshot or "restarted" marker the caller queues next.
            await Task.Yield();
            try {
                await foreach (var e in events.ConfigureAwait(false)) {
                    string json;
                    try {
                        json = ApiJson.Event(e, _sequence.NumberOf(e));
                    } catch (ArgumentException) {
                        // An event the API does not carry: its number still goes, so the client sees no gap in the sequence.
                        if (_sequence.NumberOf(e) is not { } skipped) continue;
                        json = $$"""{"type":"seq","seq":{{skipped}}}""";
                    }
                    lock (_sync) {
                        if (!ReferenceEquals(subscription, _subscription)) return; // the service was replaced
                        _queue.Writer.TryWrite(new Outgoing(Kind.Event, json));
                    }
                }
            } catch (OperationCanceledException) {
                // replaced or closed
            } catch (Exception ex) {
                _logger.Error(ex, "Event stream subscription failed");
                RequestClose(WebSocketCloseStatus.InternalServerError);
            }
        }

        private void Overflowed() => RequestClose(Overloaded);

        public void Dispose() {
            _store.ServiceReplaced -= OnServiceReplaced;
            _store.RestartFailed -= OnRestartFailed;
            CancellationTokenSource? subscription;
            lock (_sync) {
                _disposed = true;
                subscription = _subscription;
                _subscription = null;
            }
            subscription?.Cancel();
            _queue.Writer.TryComplete();
        }
    }
}
