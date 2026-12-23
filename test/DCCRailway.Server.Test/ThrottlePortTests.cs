using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace DCCRailway.Server.Test;

/// <summary>The throttle port: only what a driver needs, with its own token.</summary>
[TestFixture]
public class ThrottlePortTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private const string NotHere = "not available on the throttle port";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    /// <summary>The routes the throttle port serves, as the main app names them: everything else is refused there.</summary>
    private static readonly HashSet<(string Method, string Template)> Allowed = [
        ("GET", "/api/auth"), ("GET", "/api/state"), ("", "/api/events"), ("GET", "/api/locos/{id}/image"),
        ("POST", "/api/power"), ("POST", "/api/estop"), ("POST", "/api/turnouts/{id}/position"), ("POST", "/api/routes/{id}/set"),
        ("POST", "/api/turntables/{id}/turn"),
        ("POST", "/api/throttles"), ("GET", "/api/throttles"), ("POST", "/api/throttles/{session}/heartbeat"), ("DELETE", "/api/throttles/{session}"),
        ("POST", "/api/throttles/{session}/locos/{loco}"), ("DELETE", "/api/throttles/{session}/locos/{loco}"),
        ("POST", "/api/throttles/{session}/locos/{loco}/speed"), ("POST", "/api/throttles/{session}/locos/{loco}/function"),
        ("POST", "/api/throttles/{session}/locos/{loco}/stop"), ("POST", "/api/throttles/{session}/locos/{loco}/drive"),
    ];

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    private static async Task<ClientWebSocket> ConnectAsync(Uri uri, string? bearer = null) {
        var socket = new ClientWebSocket();
        if (bearer is not null) socket.Options.SetRequestHeader("Authorization", "Bearer " + bearer);
        using var cts = new CancellationTokenSource(Wait);
        await socket.ConnectAsync(uri, cts.Token);
        return socket;
    }

    private static async Task<JsonObject> ReceiveUntilAsync(ClientWebSocket socket, Func<JsonObject, bool> match) {
        using var cts = new CancellationTokenSource(Wait);
        var buffer = new byte[64 * 1024];
        while (true) {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do {
                result = await socket.ReceiveAsync(buffer, cts.Token);
                Assert.That(result.MessageType, Is.Not.EqualTo(WebSocketMessageType.Close));
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            var node = JsonNode.Parse(Encoding.UTF8.GetString(message.ToArray()))!.AsObject();
            if (match(node)) return node;
        }
    }

    [Test]
    public async Task The_throttle_port_serves_state_events_sessions_and_driving() {
        await using var server = await ServerFixture.StartAsync(throttle: true);
        var http = server.Throttle!;
        Assert.That(server.ThrottleAddress!.Port, Is.Not.EqualTo(server.BaseAddress.Port));

        Assert.That((await http.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await http.GetAsync("/api/auth")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var socket = await ConnectAsync(server.ThrottleWebSocketUri("/api/events"));
        Assert.That((string?)(await ReceiveUntilAsync(socket, _ => true))["type"], Is.EqualTo("snapshot"));
        var session = await ThrottleEndpointTests.OpenAsync(http, "visitor");
        await ThrottleEndpointTests.TakeAsync(http, session, "gp9");
        var speed = await http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":12}"""));
        Assert.That(speed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await speed.Content.ReadAsStringAsync());

        foreach (var (path, body) in new[] {
                     ("/api/routes/A-to-B/set", (string?)null), ("/api/turnouts/t1/position", """{"position":"thrown"}"""),
                     ("/api/power", """{"on":true}"""), ("/api/estop", """{"cutPower":false}""")
                 }) {
            var reply = await http.PostAsync(path, body is null ? null : Json(body));
            Assert.That((int)reply.StatusCode, Is.LessThan(300), $"{path}: {await reply.Content.ReadAsStringAsync()}");
        }
    }

    [Test]
    public async Task Every_other_route_is_refused_on_the_throttle_port() {
        await using var server = await ServerFixture.StartAsync(throttle: true);
        var refused = new List<string>();
        var wrong = new List<string>();

        foreach (var (method, template) in server.Routes.Distinct()) {
            if (!template.StartsWith("/api/", StringComparison.Ordinal) || Allowed.Contains((method, template))) continue;
            var path = template.Replace("{kind}", "turnouts");
            path = System.Text.RegularExpressions.Regex.Replace(path, @"\{[^}]+\}", "x");
            using var request = new HttpRequestMessage(new HttpMethod(method.Length == 0 ? "GET" : method), path);
            if (method is "POST" or "PUT") request.Content = Json("{}");
            var reply = await server.Throttle!.SendAsync(request);
            var route = $"{method} {template}";
            if (reply.StatusCode == HttpStatusCode.Forbidden && await ErrorAsync(reply) == NotHere) refused.Add(route);
            else wrong.Add($"{route}: {(int)reply.StatusCode}");
        }

        Assert.That(wrong, Is.Empty);
        Assert.That(refused, Has.Count.GreaterThanOrEqualTo(20), "the main app's routes were all tried");
        Assert.That(refused, Does.Contain("POST /api/config/edits").And.Contain("POST /api/layouts/switch").And.Contain("POST /api/locos/{id}/speed"));
    }

    [Test]
    public async Task The_openapi_document_and_unknown_api_paths_are_refused_and_other_paths_are_not_found() {
        await using var server = await ServerFixture.StartAsync(throttle: true);

        var openapi = await server.Throttle!.GetAsync("/openapi/v1.json");
        var unknown = await server.Throttle.GetAsync("/api/nothing/here");
        var page = await server.Throttle.GetAsync("/status");

        Assert.That((openapi.StatusCode, await ErrorAsync(openapi)), Is.EqualTo((HttpStatusCode.Forbidden, NotHere)));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task With_a_throttle_token_the_throttle_port_needs_it_or_the_main_token_and_the_main_port_refuses_it() {
        await using var server = await ServerFixture.StartAsync(token: "m", throttle: true, throttleToken: "t");

        Assert.That((await server.Throttle!.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await server.ThrottleWithToken("t").GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await server.ThrottleWithToken("m").GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await server.HttpWithToken("t").GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((bool?)JsonNode.Parse(await server.Throttle.GetStringAsync("/api/auth"))!["tokenRequired"], Is.True);
        using var socket = await ConnectAsync(new Uri(server.ThrottleWebSocketUri("/api/events") + "?token=t"));
        Assert.That(socket.State, Is.EqualTo(WebSocketState.Open));
    }

    [Test]
    public async Task Without_a_throttle_token_the_throttle_port_is_open_even_when_the_main_port_has_one() {
        await using var server = await ServerFixture.StartAsync(token: "m", throttle: true);

        Assert.That((await server.Throttle!.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await server.Http.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((bool?)JsonNode.Parse(await server.Throttle.GetStringAsync("/api/auth"))!["tokenRequired"], Is.False);
    }

    [Test]
    public async Task Events_from_either_port_reach_both_with_one_numbering() {
        await using var server = await ServerFixture.StartAsync(throttle: true);
        using var main = await ConnectAsync(server.WebSocketUri("/api/events"));
        using var throttle = await ConnectAsync(server.ThrottleWebSocketUri("/api/events"));
        var session = await ThrottleEndpointTests.OpenAsync(server.Throttle!, "visitor");
        await ThrottleEndpointTests.TakeAsync(server.Throttle!, session, "gp9");

        await server.Throttle!.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":33}"""));

        static bool Moved(JsonObject m) => (string?)m["type"] == "LocoStateChanged" && (int?)m["speed"] == 33;
        var onMain = await ReceiveUntilAsync(main, Moved);
        var onThrottle = await ReceiveUntilAsync(throttle, Moved);
        Assert.That((long?)onMain["seq"], Is.EqualTo((long?)onThrottle["seq"]).And.Not.Null);
    }

    [Test]
    public async Task A_throttle_port_in_use_stops_the_server_with_one_line() {
        using var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        var port = ((IPEndPoint)holder.LocalEndpoint).Port;

        var failure = Assert.CatchAsync(() => ServerFixture.StartAsync(throttleUrls: $"http://127.0.0.1:{port}"))!;

        Assert.That(ServerHost.BindFailure(failure, "http://127.0.0.1:1"),
            Is.EqualTo($"error: cannot listen on the throttle port {port}: it is already in use. Choose another with --throttle-port <n>, or 0 to turn it off."));
    }

    [Test]
    public async Task Stopping_the_server_closes_the_throttle_port() {
        var server = await ServerFixture.StartAsync(throttle: true);
        var port = server.ThrottleAddress!.Port;

        await server.DisposeAsync();

        using var client = new TcpClient();
        Assert.CatchAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port));
    }
    private sealed class RenderSink(List<string> lines) : Serilog.Core.ILogEventSink {
        public void Emit(Serilog.Events.LogEvent e) {
            lock (lines) lines.Add($"{e.Level} {e.RenderMessage()}");
        }
    }

    [Test]
    public async Task An_open_throttle_port_beside_a_guarded_main_port_is_warned_about() {
        var open = new List<string>();
        var guarded = new List<string>();
        Serilog.ILogger Logger(List<string> lines) => new Serilog.LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(new RenderSink(lines)).CreateLogger();

        await using (var server = await ServerFixture.StartAsync(token: "m", throttle: true, logger: Logger(open))) {
            var port = server.ThrottleAddress!.Port;
            lock (open) Assert.That(open.Where(l => l.StartsWith("Warning", StringComparison.Ordinal)), Has.One.EqualTo(
                $"Warning The throttle port {port} is open to anyone who can reach it (the main port needs a token): " +
                "give it one with --throttle-token, or turn it off with --throttle-port 0"));
        }
        await using (await ServerFixture.StartAsync(token: "m", throttle: true, throttleToken: "t", logger: Logger(guarded))) {
            lock (guarded) Assert.That(guarded, Has.None.Contains("is open to anyone"));
        }
    }

    [Test]
    public async Task The_throttle_port_does_not_give_out_addresses() {
        await using var server = await ServerFixture.StartAsync(throttle: true);

        var reply = await server.Throttle!.GetAsync("/api/server/addresses");

        Assert.That((reply.StatusCode, await ErrorAsync(reply)), Is.EqualTo((HttpStatusCode.Forbidden, NotHere)));
    }

    [Test] // R7a: the throttle port serves the main app; its front door is the driver page
    public async Task The_throttle_port_serves_the_driver_page() {
        var web = Path.Combine(Path.GetTempPath(), "dcc-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(web);
        File.WriteAllText(Path.Combine(web, "index.html"), "<html>the app</html>");
        File.WriteAllText(Path.Combine(web, "app.css"), "body{}");
        try {
            await using var server = await ServerFixture.StartAsync(throttle: true, webRoot: web);
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = server.Throttle!.BaseAddress };

            var front = await http.GetAsync("/");
            Assert.That((front.StatusCode, front.Headers.Location?.ToString()), Is.EqualTo((HttpStatusCode.Redirect, "/drive")));
            foreach (var path in new[] { "/drive", "/sign-in" }) {
                var page = await http.GetAsync(path);
                Assert.That((page.StatusCode, await page.Content.ReadAsStringAsync()), Is.EqualTo((HttpStatusCode.OK, "<html>the app</html>")), path);
                Assert.That(page.Headers.CacheControl!.NoCache, Is.True, path);
            }
            foreach (var path in new[] { "/status", "/locos/gp9", "/settings" }) { // review I3: the full app's pages are not here
                var other = await http.GetAsync(path);
                Assert.That((other.StatusCode, other.Headers.Location?.ToString()), Is.EqualTo((HttpStatusCode.Redirect, "/drive")), path);
            }
            var auth = JsonNode.Parse(await (await http.GetAsync("/api/auth")).Content.ReadAsStringAsync())!;
            Assert.That((bool?)auth["driverOnly"], Is.True);
            var mainAuth = JsonNode.Parse(await (await server.Http.GetAsync("/api/auth")).Content.ReadAsStringAsync())!;
            Assert.That((bool?)mainAuth["driverOnly"], Is.False);
            var css = await http.GetAsync("/app.css");
            Assert.That((css.StatusCode, await css.Content.ReadAsStringAsync()), Is.EqualTo((HttpStatusCode.OK, "body{}")));
            var config = await http.GetAsync("/api/config");
            Assert.That((config.StatusCode, await ErrorAsync(config)), Is.EqualTo((HttpStatusCode.Forbidden, NotHere)), "still only a driver's API");
        } finally {
            Directory.Delete(web, true);
        }
    }

    [Test]
    public async Task With_no_web_root_the_throttle_port_serves_only_the_api() {
        var missing = Path.Combine(Path.GetTempPath(), "dcc-no-such-" + Guid.NewGuid().ToString("N"));
        await using var server = await ServerFixture.StartAsync(throttle: true, webRoot: missing);

        Assert.That((await server.Throttle!.GetAsync("/drive")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
