using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace DCCRailway.Server.Test;

/// <summary>The throttle session routes: <c>/api/throttles…</c>.</summary>
[TestFixture]
public class ThrottleEndpointTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = (await BodyAsync(response))["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    private static (string?, string?) CauseOf(JsonObject message) => ((string?)message["cause"]!["kind"], (string?)message["cause"]!["id"]);

    /// <summary>Opens a session named <paramref name="name"/> and returns its id.</summary>
    internal static async Task<string> OpenAsync(HttpClient http, string name) {
        var response = await http.PostAsync("/api/throttles", Json($$"""{"name":"{{name}}"}"""));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (string)(await BodyAsync(response))["session"]!;
    }

    internal static async Task TakeAsync(HttpClient http, string session, string loco) {
        var response = await http.PostAsync($"/api/throttles/{session}/locos/{loco}", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private static async Task<ClientWebSocket> ConnectAsync(ServerFixture server) {
        var socket = server.CreateWebSocket();
        using var cts = new CancellationTokenSource(Wait);
        await socket.ConnectAsync(server.WebSocketUri("/api/events"), cts.Token);
        return socket;
    }

    private static async Task<JsonObject> ReceiveObjectAsync(ClientWebSocket socket, CancellationToken ct) {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (true) {
            var result = await socket.ReceiveAsync(buffer, ct);
            Assert.That(result.MessageType, Is.Not.EqualTo(WebSocketMessageType.Close), "the server closed the socket");
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return JsonNode.Parse(Encoding.UTF8.GetString(message.ToArray()))!.AsObject();
        }
    }

    /// <summary>Reads messages until one matches (bounded by <paramref name="within"/>); null when none did.</summary>
    private static async Task<JsonObject?> ReceiveUntilAsync(ClientWebSocket socket, Func<JsonObject, bool> match, TimeSpan? within = null) {
        using var cts = new CancellationTokenSource(within ?? Wait);
        try {
            while (true) {
                var message = await ReceiveObjectAsync(socket, cts.Token);
                if (match(message)) return message;
            }
        } catch (OperationCanceledException) {
            return null;
        }
    }

    private static bool IsLoco(JsonObject m, int speed) => (string?)m["type"] == "LocoStateChanged" && (int?)m["speed"] == speed;

    [Test]
    public async Task A_session_ended_by_another_client_is_410_was_ended() {
        await using var server = await ServerFixture.StartAsync();
        var opened = await server.Http.PostAsync("/api/throttles", Json("""{"name":"Kitchen phone"}"""));
        var session = (string)System.Text.Json.Nodes.JsonNode.Parse(await opened.Content.ReadAsStringAsync())!["session"]!;
        Assert.That((await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await server.Http.DeleteAsync($"/api/throttles/{session}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        foreach (var response in new[] {
                     await server.Http.PostAsync($"/api/throttles/{session}/heartbeat", null),
                     await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9", null),
                     await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":1}""")),
                     await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/stop", null)
                 }) {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Gone), response.RequestMessage!.RequestUri!.ToString());
            Assert.That(await ErrorAsync(response), Is.EqualTo($"throttle session '{session}' was ended; open a new one to drive again"));
        }
    }

    [Test]
    public async Task A_throttle_opens_takes_a_loco_and_drives_it() {
        await using var server = await ServerFixture.StartAsync();

        var opened = await server.Http.PostAsync("/api/throttles", Json("""{"name":"Trevor's phone"}"""));
        Assert.That(opened.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var reply = await BodyAsync(opened);
        Assert.That(((string?)reply["name"], (int?)reply["heartbeatMs"], (int?)reply["graceMs"]), Is.EqualTo(("Trevor's phone", (int?)1000, (int?)3000)));
        var session = (string)reply["session"]!;
        var taken = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9", null);
        Assert.That((string?)(await BodyAsync(taken))["locos"]![0], Is.EqualTo("gp9"));

        var speed = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":30,"direction":"fwd"}"""));

        Assert.That(speed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await speed.Content.ReadAsStringAsync());
        Assert.That(((string?)(await BodyAsync(speed))["loco"], (int?)(await BodyAsync(speed))["speed"]), Is.EqualTo(("gp9", (int?)30)));
        var list = await BodyAsync(await server.Http.GetAsync("/api/throttles"));
        Assert.That((string?)list["sessions"]![0]!["session"], Is.EqualTo(session));
        var state = await BodyAsync(await server.Http.GetAsync("/api/state"));
        Assert.That((string?)state["throttles"]![0]!["locos"]![0], Is.EqualTo("gp9"));
        using var cts = new CancellationTokenSource(Wait);
        while ((int?)state["locos"]!.AsArray().Single(l => (string?)l!["id"] == "gp9")!["speed"] != 30) {
            await Task.Delay(20, cts.Token);
            state = await BodyAsync(await server.Http.GetAsync("/api/state"));
        }
    }

    [Test]
    public async Task Every_client_sees_a_session_s_speed_change_including_the_sender() {
        await using var server = await ServerFixture.StartAsync();
        using var sender = await ConnectAsync(server);
        using var other = await ConnectAsync(server);
        var session = await OpenAsync(server.Http, "Trevor's phone");
        await TakeAsync(server.Http, session, "gp9");

        var sent = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":20}"""));
        Assert.That(sent.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        foreach (var socket in new[] { sender, other }) {
            var seen = await ReceiveUntilAsync(socket, m => IsLoco(m, 20));
            Assert.That(seen, Is.Not.Null, "every client hears the change");
            Assert.That(CauseOf(seen!), Is.EqualTo(("client", "Trevor's phone")));
        }
    }

    [Test]
    public async Task Both_clients_see_sessions_open_take_and_end() {
        await using var server = await ServerFixture.StartAsync();
        using var a = await ConnectAsync(server);
        using var b = await ConnectAsync(server);

        var session = await OpenAsync(server.Http, "A");
        await TakeAsync(server.Http, session, "gp9");
        var ended = await server.Http.DeleteAsync($"/api/throttles/{session}");
        Assert.That(ended.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        foreach (var socket in new[] { a, b }) {
            var closed = await ReceiveUntilAsync(socket, m => (string?)m["type"] == "ThrottleSessionChanged" && (bool?)m["open"] == false);
            Assert.That(closed, Is.Not.Null);
            Assert.That(((string?)closed!["session"], (string?)closed["reason"], (string?)closed["locos"]![0]), Is.EqualTo((session, "ended", "gp9")));
        }
    }

    [Test]
    public async Task A_command_for_a_loco_the_session_does_not_hold_is_409_and_sends_nothing() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        var session = await OpenAsync(server.Http, "Trevor's phone");

        var refused = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":15}"""));

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorAsync(refused), Is.EqualTo("throttle 'Trevor's phone' does not hold loco 'gp9'; take it first"));
        Assert.That(await ReceiveUntilAsync(socket, m => IsLoco(m, 15), TimeSpan.FromMilliseconds(500)), Is.Null);
    }

    [Test]
    public async Task An_unknown_session_is_404_with_open_a_new_one() {
        await using var server = await ServerFixture.StartAsync();

        foreach (var response in new[] {
                     await server.Http.PostAsync("/api/throttles/nope/heartbeat", null),
                     await server.Http.PostAsync("/api/throttles/nope/locos/gp9", null),
                     await server.Http.DeleteAsync("/api/throttles/nope/locos/gp9"),
                     await server.Http.PostAsync("/api/throttles/nope/locos/gp9/speed", Json("""{"speed":1}""")),
                     await server.Http.PostAsync("/api/throttles/nope/locos/gp9/stop", null),
                     await server.Http.DeleteAsync("/api/throttles/nope"),
                 }) {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), response.RequestMessage!.RequestUri!.ToString());
            Assert.That(await ErrorAsync(response), Is.EqualTo("no throttle session 'nope'; open a new one"));
        }
    }

    [Test]
    public async Task An_unknown_loco_is_404() {
        await using var server = await ServerFixture.StartAsync();
        var session = await OpenAsync(server.Http, "A");

        var response = await server.Http.PostAsync($"/api/throttles/{session}/locos/nope", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ErrorAsync(response), Is.EqualTo("no loco called 'nope'"));
    }

    [TestCase("""{"name":""}""")]
    [TestCase("""{"name":"   "}""")]
    [TestCase("""{}""")]
    [TestCase("""not json""")]
    public async Task A_bad_name_is_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.PostAsync("/api/throttles", Json(body));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task A_bad_speed_or_function_is_400_as_on_the_sessionless_route() {
        await using var server = await ServerFixture.StartAsync();
        var session = await OpenAsync(server.Http, "A");
        await TakeAsync(server.Http, session, "gp9");

        var speed = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":127}"""));
        var plain = await server.Http.PostAsync("/api/locos/gp9/speed", Json("""{"speed":127}"""));
        var function = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/function", Json("""{"function":29,"on":true}"""));

        Assert.That(speed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorAsync(speed), Is.EqualTo(await ErrorAsync(plain)));
        Assert.That(function.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task A_function_and_a_stop_go_through_the_session() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        var session = await OpenAsync(server.Http, "A");
        await TakeAsync(server.Http, session, "gp9");
        await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":40}"""));

        var function = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/function", Json("""{"function":"bell","on":true}"""));
        var stop = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/stop", null);

        Assert.That(function.StatusCode, Is.EqualTo(HttpStatusCode.OK), await function.Content.ReadAsStringAsync());
        Assert.That((string?)(await BodyAsync(function))["function"], Is.EqualTo("bell"));
        Assert.That(stop.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await ReceiveUntilAsync(socket, m => IsLoco(m, 0) && (bool?)m["functions"]!["1"] == true), Is.Not.Null);
    }

    [Test]
    public async Task Releasing_the_last_holder_stops_the_loco_and_answers_the_session() {
        await using var server = await ServerFixture.StartAsync();
        using var socket = await ConnectAsync(server);
        var session = await OpenAsync(server.Http, "A");
        await TakeAsync(server.Http, session, "gp9");
        await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":40}"""));

        var released = await server.Http.DeleteAsync($"/api/throttles/{session}/locos/gp9");

        Assert.That(released.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await BodyAsync(released))["locos"]!.AsArray(), Is.Empty);
        var stopped = await ReceiveUntilAsync(socket, m => IsLoco(m, 0));
        Assert.That(CauseOf(stopped!), Is.EqualTo(("session", "A")));
    }

    [Test]
    public async Task Heartbeats_are_answered_while_the_layout_restarts() {
        await using var server = await ServerFixture.StartAsync();
        var session = await OpenAsync(server.Http, "A");
        await TakeAsync(server.Http, session, "gp9");
        var entered = new TaskCompletionSource();
        var go = new TaskCompletionSource();
        server.Store.RestartHook = async () => {
            entered.TrySetResult();
            await go.Task;
        };
        var restart = server.Http.PostAsync("/api/config/restart", null);
        await entered.Task.WaitAsync(Wait);
        try {
            var beat = await server.Http.PostAsync($"/api/throttles/{session}/heartbeat", null);
            var speed = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":10}"""));

            Assert.That(beat.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(speed.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        } finally {
            go.TrySetResult();
            await restart.WaitAsync(Wait);
        }
    }

    [Test]
    public async Task The_routes_are_in_the_openapi_document() {
        await using var server = await ServerFixture.StartAsync();

        var paths = (await BodyAsync(await server.Http.GetAsync("/openapi/v1.json")))["paths"]!.AsObject();

        Assert.That(paths.Select(p => p.Key), Is.SupersetOf(new[] {
            "/api/throttles", "/api/throttles/{session}", "/api/throttles/{session}/heartbeat", "/api/throttles/{session}/locos/{loco}",
            "/api/throttles/{session}/locos/{loco}/speed", "/api/throttles/{session}/locos/{loco}/function", "/api/throttles/{session}/locos/{loco}/stop"
        }));
    }
}
