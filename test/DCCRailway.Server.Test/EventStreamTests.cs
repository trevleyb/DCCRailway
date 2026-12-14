using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Client;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

[TestFixture]
public class EventStreamTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<ClientWebSocket> ConnectAsync(ServerFixture server, string? bearer = null, string query = "") {
        var socket = server.CreateWebSocket(bearer);
        using var cts = new CancellationTokenSource(Wait);
        await socket.ConnectAsync(server.WebSocketUri("/api/events" + query), cts.Token);
        return socket;
    }

    /// <summary>The next text message, or null when the server closed the socket. Bounded by <see cref="Wait"/>.</summary>
    private static async Task<string?> ReceiveAsync(ClientWebSocket socket) {
        using var cts = new CancellationTokenSource(Wait);
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true) {
            var result = await socket.ReceiveAsync(buffer, cts.Token);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return Encoding.UTF8.GetString(message.ToArray());
        }
    }

    private static async Task<JsonObject> ReceiveObjectAsync(ClientWebSocket socket) {
        var text = await ReceiveAsync(socket);
        Assert.That(text, Is.Not.Null, "the server closed the socket");
        return JsonNode.Parse(text!)!.AsObject();
    }

    private static string TypeOf(JsonObject message) => (string)message["type"]!;

    /// <summary>Reads messages until one matches (bounded); returns it.</summary>
    private static async Task<JsonObject> ReceiveUntilAsync(ClientWebSocket socket, Func<JsonObject, bool> match, string what) {
        using var cts = new CancellationTokenSource(Wait);
        while (!cts.IsCancellationRequested) {
            var message = await ReceiveObjectAsync(socket);
            if (match(message)) return message;
        }
        Assert.Fail($"timed out waiting for {what}");
        return null!;
    }

    private static async Task<JsonObject> ReceiveSnapshotAsync(ClientWebSocket socket) {
        var first = await ReceiveObjectAsync(socket);
        Assert.That(TypeOf(first), Is.EqualTo("snapshot"));
        return first;
    }

    /// <summary>Reads (bounded) until the server's close frame and returns its status.</summary>
    private static async Task<WebSocketCloseStatus?> ReceiveCloseAsync(ClientWebSocket socket) {
        using var cts = new CancellationTokenSource(Wait);
        var buffer = new byte[64 * 1024];
        while (true) {
            var result = await socket.ReceiveAsync(buffer, cts.Token);
            if (result.MessageType == WebSocketMessageType.Close) return result.CloseStatus;
        }
    }

    private static bool IsSensor(JsonObject m, string entityId, bool active) =>
        TypeOf(m) == "SensorChanged" && (string?)m["entityId"] == entityId && (bool?)m["active"] == active;

    private static Task SetSensorAsync(ServerFixture server, string id, bool on) =>
        server.Http.PostAsync($"/api/sim/sensors/{id}", Json($$"""{"on":{{(on ? "true" : "false")}}}"""));

    [Test]
    public async Task Connect_GetsSnapshotThenEvents() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);

        var first = await ReceiveSnapshotAsync(socket);
        var snapshot = first["snapshot"].Deserialize<RailwaySnapshot>(ApiJson.Options)!;
        Assert.That(snapshot.ConfigVersion, Is.EqualTo(server.Store.Version));
        Assert.That(snapshot.Connections.Select(c => c.Id), Is.EquivalentTo(new[] { "sim", "simB" }));

        await SetSensorAsync(server, "A-occ", true);

        var message = await ReceiveUntilAsync(socket, m => IsSensor(m, "A-occ", true), "A-occ active");
        var e = ApiJson.ParseEvent(message.ToJsonString());
        Assert.That(e, Is.TypeOf<SensorChanged>());
    }

    [Test]
    public async Task EditThroughRest_ArrivesAsConfigChanged() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        await ReceiveSnapshotAsync(socket);

        var response = await server.Http.PostAsync("/api/turnouts", Json("""{"id":"t3","connection":"sim","address":3}"""));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var message = await ReceiveUntilAsync(socket, m => TypeOf(m) == "ConfigChanged", "ConfigChanged");
        var changed = (ConfigChanged)ApiJson.ParseEvent(message.ToJsonString())!;
        Assert.That(changed.Kinds, Does.Contain("turnouts"));
    }

    /// <summary>A restart that fails once the old service is stopped tells every client, rather than leaving it silent.</summary>
    [Test]
    public async Task FailedRestart_SendsRestartRequired() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        await ReceiveSnapshotAsync(socket);
        server.Store.StartService = _ => throw new IOException("port busy");

        var response = await server.Http.PostAsync("/api/config/restart", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        var message = await ReceiveUntilAsync(socket, m => TypeOf(m) == "restartRequired", "restartRequired");
        Assert.That((string?)message["reason"], Is.EqualTo("restart failed: port busy"));
    }

    /// <summary>
    /// A client that connects while a failed restart leaves no service running is told so straight after its snapshot; once a
    /// restart succeeds, a new client is not.
    /// </summary>
    [Test]
    public async Task ConnectingAfterAFailedRestart_SendsRestartRequiredAfterTheSnapshot() {
        await using var server = await ServerFixture.StartAsync();
        var start = server.Store.StartService;
        server.Store.StartService = _ => throw new IOException("port busy");
        var failed = await server.Http.PostAsync("/api/config/restart", null);
        Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        using (var socket = await ConnectAsync(server)) {
            await ReceiveSnapshotAsync(socket);
            var message = await ReceiveObjectAsync(socket);
            Assert.That(TypeOf(message), Is.EqualTo("restartRequired"));
            Assert.That((string?)message["reason"], Is.EqualTo("restart failed: port busy"));
        }

        server.Store.StartService = start;
        var restarted = await server.Http.PostAsync("/api/config/restart", null);
        Assert.Multiple(() => {
            Assert.That(restarted.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(server.Store.RestartFailure, Is.Null);
        });
    }

    [Test]
    public async Task Restart_SendsRestartedThenSnapshot() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        await ReceiveSnapshotAsync(socket);
        var before = server.Store.Service;

        var response = await server.Http.PostAsync("/api/config/restart", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(server.Store.Service, Is.Not.SameAs(before));

        await ReceiveUntilAsync(socket, m => TypeOf(m) == "restarted", "restarted");
        var next = await ReceiveObjectAsync(socket);
        Assert.That(TypeOf(next), Is.EqualTo("snapshot"), "the message right after restarted");
        Assert.That(next["snapshot"].Deserialize<RailwaySnapshot>(ApiJson.Options)!.ConfigVersion, Is.EqualTo(server.Store.Version));

        // Events now come from the new service.
        await SetSensorAsync(server, "A-occ", true);
        await ReceiveUntilAsync(socket, m => IsSensor(m, "A-occ", true), "A-occ active from the new service");
    }

    /// <summary>Holds every socket send of the server until the returned source is set, as a client that does not read would.</summary>
    private static TaskCompletionSource HoldSends(ServerFixture server) {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventSeams.BeforeSend = () => release.Task;
        return release;
    }

    /// <summary>
    /// Makes the next subscription find a SensorChanged for <paramref name="number"/> already waiting when it starts reading
    /// (the simulator publishes synchronously).
    /// </summary>
    private static void PublishOnNextSubscribe(ServerFixture server, int number) {
        server.EventSeams.Subscribed = service => {
            server.EventSeams.Subscribed = null;
            // On a server thread: no Assert here. Without a simulator nothing is published, and the test times out waiting.
            if (service.Connections["sim"].TryGetService<ISimulatorControl>(out var control)) control.SetSensor(number, true);
        };
    }

    private static bool IsSensorNumber(JsonObject m, int number) => TypeOf(m) == "SensorChanged" && (int?)m["number"] == number;

    [Test]
    public async Task Connect_EventWaitingAtSubscribe_SnapshotStillFirst_EventNotLost() {
        await using var server = await ServerFixture.StartAsync();
        PublishOnNextSubscribe(server, 201);

        using var socket = await ConnectAsync(server);

        await ReceiveSnapshotAsync(socket);
        await ReceiveUntilAsync(socket, m => IsSensorNumber(m, 201), "the event published at subscribe");
    }

    [Test]
    public async Task RestartDuringConnect_FirstFrameIsSnapshotOfTheNewService_NoRestarted() {
        await using var server = await ServerFixture.StartAsync();
        var before = server.Store.Service;
        server.EventSeams.BeforeFirstSnapshot = async () => {
            server.EventSeams.BeforeFirstSnapshot = null;
            await server.Store.RestartAsync(CancellationToken.None); // raises ServiceReplaced before the first snapshot is queued
        };

        using var socket = await ConnectAsync(server);

        var first = await ReceiveSnapshotAsync(socket);
        Assert.That(server.Store.Service, Is.Not.SameAs(before), "the restart ran");
        Assert.That(first["snapshot"].Deserialize<RailwaySnapshot>(ApiJson.Options)!.ConfigVersion, Is.EqualTo(server.Store.Version));

        // Events come from the new service, with no "restarted" for a restart that finished before the client's first snapshot.
        await SetSensorAsync(server, "A-occ", true);
        var message = await ReceiveObjectAsync(socket);
        while (!IsSensor(message, "A-occ", true)) {
            Assert.That(TypeOf(message), Is.Not.EqualTo("restarted"));
            message = await ReceiveObjectAsync(socket);
        }
    }

    [Test]
    public async Task Restart_EventWaitingAtSubscribe_RestartedStillFirst_EventNotLost() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        await ReceiveSnapshotAsync(socket);
        PublishOnNextSubscribe(server, 202);

        Assert.That((await server.Http.PostAsync("/api/config/restart", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Nothing of the new service comes before "restarted" and its snapshot.
        var message = await ReceiveObjectAsync(socket);
        while (TypeOf(message) != "restarted") {
            Assert.That(IsSensorNumber(message, 202), Is.False, "a new-service event arrived before restarted");
            message = await ReceiveObjectAsync(socket);
        }
        Assert.That(TypeOf(await ReceiveObjectAsync(socket)), Is.EqualTo("snapshot"));
        await ReceiveUntilAsync(socket, m => IsSensorNumber(m, 202), "the event published at subscribe");
    }

    [Test]
    public async Task StalledClient_ClosedWith1013_RailwayUnaffected() {
        // The server logs the drop when the queue overflows: the test releases the held send only after that, so it never races
        // the pump (a pump that was slow to queue the 2000 events let the sender keep up, and the queue never overflowed).
        var dropped = new DropSink();
        await using var server = await ServerFixture.StartAsync(logger: new Serilog.LoggerConfiguration().WriteTo.Sink(dropped).CreateLogger());
        // A client that never reads: the operating system's socket buffers hold megabytes, so the server's sends are held
        // back by the seam instead, as they would be once those buffers filled.
        var release = HoldSends(server);
        using var stalled = await ConnectAsync(server);

        // 2000 events straight from the simulator, on a sensor no block or signal uses.
        var sim = server.Store.Service.Connections["sim"];
        Assert.That(sim.TryGetService<ISimulatorControl>(out var control), Is.True);
        for (var i = 0; i < 2000; i++) control!.SetSensor(200, i % 2 == 0);

        // The railway does not wait for the stalled client.
        var clock = Stopwatch.StartNew();
        var turnout = await server.Http.PostAsync("/api/turnouts/t1/position", Json("""{"position":"thrown"}"""));
        clock.Stop();
        Assert.That(turnout.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));

        // Once its send in flight goes through, the client gets no more events, only the close.
        await dropped.Logged.Task.WaitAsync(Wait);
        release.SetResult();
        await ReceiveSnapshotAsync(stalled);
        Assert.That(await ReceiveCloseAsync(stalled), Is.EqualTo((WebSocketCloseStatus)1013));
    }

    /// <summary>Completes when the server logs that it dropped a client for a full queue.</summary>
    private sealed class DropSink : Serilog.Core.ILogEventSink {
        public TaskCompletionSource Logged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Emit(Serilog.Events.LogEvent logEvent) {
            if (logEvent.MessageTemplate.Text.StartsWith("Event client dropped", StringComparison.Ordinal)) Logged.TrySetResult();
        }
    }

    [Test]
    public async Task StalledClient_NeverReads_AbortedAfterCloseWait_ShutdownBounded() {
        await using var server = await ServerFixture.StartAsync();
        HoldSends(server); // never released: a send that never completes
        using var stalled = await ConnectAsync(server);

        var clock = Stopwatch.StartNew();
        await server.StopAsync().WaitAsync(TimeSpan.FromSeconds(15));

        Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(7)), "the close waits 5 s for a stuck client, then aborts it");
    }

    [Test]
    public async Task TwoClients_BothSeeEvent() {
        await using var server = await ServerFixture.StartAsync();
        using var one = await ConnectAsync(server);
        using var two = await ConnectAsync(server);
        await ReceiveSnapshotAsync(one);
        await ReceiveSnapshotAsync(two);

        await SetSensorAsync(server, "C-occ", true);

        await ReceiveUntilAsync(one, m => IsSensor(m, "C-occ", true), "C-occ on the first client");
        await ReceiveUntilAsync(two, m => IsSensor(m, "C-occ", true), "C-occ on the second client");
    }

    [Test]
    public async Task Token_RequiredOnSocket() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        using var none = server.CreateWebSocket();
        Assert.ThrowsAsync<WebSocketException>(async () => await none.ConnectAsync(server.WebSocketUri("/api/events"), CancellationToken.None));

        using var header = await ConnectAsync(server, bearer: "s3cret");
        await ReceiveSnapshotAsync(header);
        using var query = await ConnectAsync(server, query: "?token=s3cret");
        await ReceiveSnapshotAsync(query);
    }

    [Test]
    public async Task NotAWebSocket_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await server.Http.GetAsync("/api/events")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Shutdown_ClosesSocketsWith1001() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        await ReceiveSnapshotAsync(socket);

        var clock = Stopwatch.StartNew();
        var stop = server.StopAsync();

        Assert.That(await ReceiveCloseAsync(socket), Is.EqualTo(WebSocketCloseStatus.EndpointUnavailable));
        await stop.WaitAsync(Wait);
        Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(6)));
    }

    [Test]
    public async Task ClientClose_EndsCleanly() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        await ReceiveSnapshotAsync(socket);

        using var cts = new CancellationTokenSource(Wait);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", cts.Token);

        Assert.That(socket.State, Is.EqualTo(WebSocketState.Closed));
        Assert.That(socket.CloseStatus, Is.EqualTo(WebSocketCloseStatus.NormalClosure));
    }

    [Test]
    public async Task An_idle_stream_sends_a_heartbeat() {
        await using var server = await ServerFixture.StartAsync();
        server.EventSeams.HeartbeatInterval = TimeSpan.FromMilliseconds(100);
        using var socket = await ConnectAsync(server);
        Assert.That(TypeOf(await ReceiveObjectAsync(socket)), Is.EqualTo("snapshot"));
        var frame = await ReceiveObjectAsync(socket);
        Assert.Multiple(() => {
            Assert.That(TypeOf(frame), Is.EqualTo("heartbeat"));
            Assert.That(frame["seq"], Is.Null);
        });
    }

    [Test]
    public async Task The_socket_accepts_the_token_in_the_query() {
        await using var server = await ServerFixture.StartAsync(token: "s3cret&=x");
        using var socket = server.CreateWebSocket();
        await socket.ConnectAsync(server.WebSocketUri("/api/events?token=" + Uri.EscapeDataString("s3cret&=x")), CancellationToken.None);
        Assert.That(socket.State, Is.EqualTo(WebSocketState.Open));
    }

    [Test]
    public async Task Outside_a_browser_the_client_sends_the_token_as_a_header_and_not_in_the_url() {
        await using var server = await ServerFixture.StartAsync(token: "s3cret&=x");
        var authorization = "unset";
        var token = "unset";
        server.RequestSeams.BeforeRequest = context => {
            if (context.Request.Path == "/api/events") {
                authorization = context.Request.Headers.Authorization.ToString();
                token = context.Request.Query["token"].ToString();
            }
            return Task.CompletedTask;
        };
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, "s3cret&=x", CancellationToken.None).WaitAsync(Wait);
        Assert.Multiple(() => {
            Assert.That(client.Available, Is.True);
            Assert.That(authorization, Is.EqualTo("Bearer s3cret&=x"));
            Assert.That(token, Is.Empty, "no token in the query");
        });
    }

    [Test]
    public void In_a_browser_the_token_goes_in_the_query_escaped() {
        var events = new Uri("ws://host:5000/api/events");
        Assert.Multiple(() => {
            Assert.That(RailwayApiClient.EventsUri(events, "s3cret&=x", isBrowser: true).Query, Is.EqualTo("?token=s3cret%26%3Dx"));
            Assert.That(RailwayApiClient.EventsUri(events, "s3cret&=x", isBrowser: false), Is.EqualTo(events));
            Assert.That(RailwayApiClient.EventsUri(events, null, isBrowser: true), Is.EqualTo(events));
        });
    }
}
