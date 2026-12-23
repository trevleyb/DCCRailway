using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

[TestFixture]
public class HostTests {
    [Test]
    public async Task State_ReturnsSnapshot() {
        await using var server = await ServerFixture.StartAsync();

        var response = await server.Http.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var snapshot = JsonSerializer.Deserialize<RailwaySnapshot>(await response.Content.ReadAsStringAsync(), ApiJson.Options)!;
        Assert.That(snapshot.Connections.Select(c => c.Id), Is.EquivalentTo(new[] { "sim", "simB" }));
        Assert.That(snapshot.ConfigVersion, Is.EqualTo(server.Store.Version));
        Assert.That(snapshot.Turnouts, Is.Not.Empty);
    }

    [Test]
    public async Task Token_Missing_401() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        var response = await server.Http.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Token_Wrong_401() {
        await using var server = await ServerFixture.StartAsync("s3cret");
        using var client = server.HttpWithToken("s3cre");

        var response = await client.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Token_Right_200() {
        await using var server = await ServerFixture.StartAsync("s3cret");
        using var client = server.HttpWithToken("s3cret");

        var response = await client.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task NoToken_Open() {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.HttpWithToken("anything");

        Assert.That((await server.Http.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await client.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Token_WebSocketRequest_AcceptsQueryToken_RestDoesNot() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        // The query token is only for WebSocket upgrades; a plain REST call needs the header.
        var rest = await server.Http.GetAsync("/api/state?token=s3cret");
        Assert.That(rest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // An upgrade request without or with a wrong token is refused before any socket is accepted.
        using var noToken = server.CreateWebSocket();
        Assert.ThrowsAsync<WebSocketException>(async () => await noToken.ConnectAsync(server.WebSocketUri("/api/events"), CancellationToken.None));
        using var wrong = server.CreateWebSocket();
        Assert.ThrowsAsync<WebSocketException>(async () => await wrong.ConnectAsync(server.WebSocketUri("/api/events?token=nope"), CancellationToken.None));
    }

    /// <summary>A host that cannot start (its address is in use) stops the railway and disposes the store before it fails.</summary>
    [Test]
    public async Task StartFails_AddressInUse_StopsTheServiceAndDisposesTheStore() {
        using var taken = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;
        var root = ServerFixture.NewRoot();
        try {
            var folder = ServerFixture.CopySample(root);
            var (app, store) = await ServerHost.BuildAsync(new ServerOptions(folder, $"http://127.0.0.1:{port}", null), Serilog.Core.Logger.None);
            await using (app) {
                var failure = Assert.CatchAsync<Exception>(async () => await ServerHost.StartAsync(app, store));
                Assert.That(ServerHost.BindFailure(failure!, $"http://127.0.0.1:{port}"), Is.EqualTo(
                    $"error: cannot listen on port {port}: it is already in use. Choose another port with --port <n>, or \"port\" in railway.json."));

                Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.EditAsync([], CancellationToken.None), "the store is disposed");
                Assert.That(store.Service.Connections.Values.Select(c => c.State),
                    Is.All.Not.EqualTo(DCCRailway.Controller.Connections.ConnectionState.Connected), "the railway service is stopped");
            }
        } finally {
            Directory.Delete(root, true);
        }
    }

    /// <summary>The real server process, its port taken: the line naming the port is printed once, with no stack trace.</summary>
    [Test]
    public async Task A_port_in_use_is_reported_once() {
        using var taken = new System.Net.Sockets.TcpListener(IPAddress.Any, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;
        var root = ServerFixture.NewRoot();
        try {
            var folder = ServerFixture.CopySample(root);
            var start = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "dcc-server.dll"));
            start.ArgumentList.Add(folder);
            start.ArgumentList.Add("--port");
            start.ArgumentList.Add(port.ToString());
            using var process = System.Diagnostics.Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try {
                await process.WaitForExitAsync(limit.Token);
            } catch (OperationCanceledException) {
                process.Kill(true);
                Assert.Fail("the server did not stop: " + await output + await errors);
            }
            var all = await output + await errors;
            Assert.That(process.ExitCode, Is.EqualTo(1));
            Assert.That(all.Split('\n').Count(l => l.Contains($"cannot listen on port {port}")), Is.EqualTo(1), all);
            Assert.That(all, Does.Not.Contain("   at "), "no stack trace");
            var logged = Directory.GetFiles(Path.Combine(root, "logs"), "dcc-server-*.log").Select(File.ReadAllText);
            Assert.That(logged, Has.Some.Contain($"cannot listen on port {port}"), "the log file keeps it");
        } finally {
            Directory.Delete(root, true);
        }
    }

    /// <summary>The console keeps Debug lines (the file does too), and drops only an event marked as said on the console already.</summary>
    [Test]
    public async Task The_console_keeps_debug_lines_and_skips_events_already_said() {
        var root = ServerFixture.NewRoot();
        var original = Console.Out;
        var captured = new StringWriter();
        try {
            Console.SetOut(captured);
            var logger = ServerLogging.Create(Path.Combine(root, "logs"));
            logger.Debug("a debug line");
            logger.ForContext(ServerLogging.SaidOnConsole, true).Error("said already");
            await logger.DisposeAsync();
        } finally {
            Console.SetOut(original);
            captured.Dispose();
        }
        Assert.That(captured.ToString(), Does.Contain("a debug line").And.Not.Contain("said already"));
        var file = string.Concat(Directory.GetFiles(Path.Combine(root, "logs")).Select(File.ReadAllText));
        Assert.That(file, Does.Contain("a debug line").And.Contain("said already"));
        Directory.Delete(root, true);
    }

    [Test]
    public void A_port_needing_permission_is_said_in_one_line() {
        var refused = new IOException("Failed to bind to address http://0.0.0.0:80.", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.AccessDenied));
        Assert.That(ServerHost.BindFailure(refused, "http://0.0.0.0:80"), Is.EqualTo(
            "error: cannot listen on port 80: permission denied (on Linux a port below 1024 needs root or CAP_NET_BIND_SERVICE). "
            + "Choose another port with --port <n>, or \"port\" in railway.json."));
    }

    [Test]
    public void Any_other_start_failure_is_not_a_bind_failure() =>
        Assert.That(ServerHost.BindFailure(new InvalidOperationException("config"), "http://0.0.0.0:80"), Is.Null);

    [Test]
    public async Task Shutdown_DisposesStore() {
        var server = await ServerFixture.StartAsync();
        try {
            await server.StopAsync();

            // A disposed store refuses every operation, so nothing holds the folder any more.
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await server.Store.EditAsync([], CancellationToken.None));
            Assert.DoesNotThrow(() => File.Move(Path.Combine(server.Folder, "railway.json"), Path.Combine(server.Folder, "railway.moved")));
        } finally {
            await server.DisposeAsync();
        }
    }

    /// <summary>A temp web root holding index.html and app.css, deleted by the caller.</summary>
    private static string NewWebRoot() {
        var folder = Path.Combine(Path.GetTempPath(), "dcc-web-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "index.html"), "<html>app</html>");
        File.WriteAllText(Path.Combine(folder, "app.css"), "body{}");
        return folder;
    }

    [Test]
    public async Task Serves_index_at_the_root_without_a_token() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync("s3cret", webRoot: web);
            var response = await server.Http.GetAsync("/");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("app"));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task Serves_a_static_file_without_a_token() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync("s3cret", webRoot: web);
            Assert.That((await server.Http.GetAsync("/app.css")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task A_deep_link_gets_index() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync("s3cret", webRoot: web);
            var response = await server.Http.GetAsync("/status");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("app"));
            Assert.That(response.Headers.CacheControl?.NoCache, Is.True);
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task A_post_to_an_unknown_path_is_not_index() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync(webRoot: web);
            var response = await server.Http.PostAsync("/status", new StringContent(""));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task An_unknown_api_path_is_404_not_index() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync("s3cret", webRoot: web);
            using var client = server.HttpWithToken("s3cret");
            var response = await client.GetAsync("/api/nope");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Not.Contain("app"));
            Assert.That((await server.Http.GetAsync("/api/nope")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await client.GetAsync("/openapi/nope.json")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task The_api_still_needs_the_token() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync("s3cret", webRoot: web);
            Assert.That((await server.Http.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await server.Http.GetAsync("/openapi/v1.json")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task Auth_says_whether_a_token_is_needed() {
        await using var secured = await ServerFixture.StartAsync("s3cret");
        await using var open = await ServerFixture.StartAsync();
        Assert.That(await secured.Http.GetStringAsync("/api/auth"), Is.EqualTo("""{"tokenRequired":true,"driverOnly":false}"""));
        Assert.That(await open.Http.GetStringAsync("/api/auth"), Is.EqualTo("""{"tokenRequired":false,"driverOnly":false}"""));
    }

    [Test]
    public async Task Auth_is_in_the_openapi_document() {
        await using var server = await ServerFixture.StartAsync();
        Assert.That(await server.Http.GetStringAsync("/openapi/v1.json"), Does.Contain("\"/api/auth\""));
    }

    [Test]
    public async Task Every_api_route_describes_its_bodies() {
        await using var server = await ServerFixture.StartAsync();
        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;
        var bare = new List<string>();
        var noRequestBody = new List<string>();
        var bareErrors = new List<string>();
        // The POSTs that read no body at all: every other POST and PUT on /api takes one (or an optional one) and must say so.
        var bodyless = new HashSet<string> {
            "POST /api/locos/{id}/stop", "POST /api/signals/{id}/release", "POST /api/routes/{id}/set",
            "POST /api/config/save", "POST /api/config/restart",
            "POST /api/throttles/{session}/heartbeat", "POST /api/throttles/{session}/locos/{loco}", "POST /api/throttles/{session}/locos/{loco}/stop"
        };
        foreach (var (path, item) in doc["paths"]!.AsObject()) {
            // /api/events is a WebSocket upgrade, described by hand in ServerHost.
            if (!path.StartsWith("/api/", StringComparison.Ordinal) || path == "/api/events") continue;
            foreach (var (verb, op) in item!.AsObject()) {
                var ok = op!["responses"]!.AsObject().Where(r => r.Key.StartsWith('2')).ToList();
                var described = ok.Count > 0 && ok.All(r => r.Key == "204" || r.Value!["content"] is not null);
                var route = $"{verb.ToUpperInvariant()} {path}";
                if (!described) bare.Add(route);
                if (verb is "post" or "put" && !bodyless.Contains(route) && op["requestBody"] is null) noRequestBody.Add(route);
                foreach (var (status, response) in op["responses"]!.AsObject().Where(r => !r.Key.StartsWith('2'))) {
                    var schema = response!["content"]?["application/json"]?["schema"];
                    if (schema is null) bareErrors.Add($"{route} {status}");
                }
            }
        }
        Assert.That(bare, Is.Empty);
        Assert.That(noRequestBody, Is.Empty);
        Assert.That(bareErrors, Is.Empty);
        // The brief asked for EditResult here: that type is not what any route writes (an applied edit answers
        // { version, warnings } and a refusal { errors, warnings }), so the schemas are those two.
        var schemas = doc["components"]!["schemas"]!;
        foreach (var name in new[] { "RailwaySnapshot", "EditApplied", "ApiProblem", "AuthStatus", "PowerFailedProblem", "TurnoutTimeoutProblem" }) Assert.That(schemas[name], Is.Not.Null, name);
    }

    [Test]
    public async Task Runs_api_only_when_the_web_root_is_missing() {
        await using var server = await ServerFixture.StartAsync(webRoot: Path.Combine(Path.GetTempPath(), "dcc-no-such-" + Guid.NewGuid().ToString("N")));
        Assert.That((await server.Http.GetAsync("/")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await server.Http.GetAsync("/api/state")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Blazor_files_get_their_content_types() {
        var web = NewWebRoot();
        try {
            Directory.CreateDirectory(Path.Combine(web, "_framework"));
            foreach (var name in new[] { "a.wasm", "a.dat", "a.blat", "a.br" }) File.WriteAllBytes(Path.Combine(web, "_framework", name), [0, 1]);
            await using var server = await ServerFixture.StartAsync(webRoot: web);
            foreach (var name in new[] { "a.wasm", "a.dat", "a.blat", "a.br" }) {
                var response = await server.Http.GetAsync("/_framework/" + name);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), name);
                Assert.That(response.Content.Headers.ContentType, Is.Not.Null, name);
            }
            Assert.That((await server.Http.GetAsync("/_framework/a.wasm")).Content.Headers.ContentType!.MediaType, Is.EqualTo("application/wasm"));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task The_token_never_reaches_the_log() {
        var events = new List<string>();
        var logger = new Serilog.LoggerConfiguration().MinimumLevel.Verbose()
            .WriteTo.Sink(new RenderSink(events)).CreateLogger();
        await using var server = await ServerFixture.StartAsync("s3cret", logger);
        using var socket = server.CreateWebSocket();
        await socket.ConnectAsync(server.WebSocketUri("/api/events?token=s3cret"), CancellationToken.None);
        using var wrong = server.CreateWebSocket();
        Assert.ThrowsAsync<WebSocketException>(() => wrong.ConnectAsync(server.WebSocketUri("/api/events?token=s3cret2"), CancellationToken.None));
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        string[] copy;
        lock (events) copy = [.. events];
        Assert.That(copy, Has.None.Contain("s3cret"));
    }

    [Test]
    public async Task The_api_keeps_its_405_when_the_web_app_is_served() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync(webRoot: web);
            Assert.That((await server.Http.GetAsync("/api/locos/x/speed")).StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            var missing = await server.Http.GetAsync("/api/nope");
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await missing.Content.ReadAsStringAsync(), Does.Not.Contain("app"));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task A_deep_link_with_a_dot_gets_index_but_a_missing_framework_file_is_404() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync(webRoot: web);
            var link = await server.Http.GetAsync("/locos/GP38.2");
            Assert.That(link.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await link.Content.ReadAsStringAsync(), Does.Contain("app"));
            var missing = await server.Http.GetAsync("/_framework/missing.wasm");
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task A_websocket_upgrade_to_a_page_is_refused() {
        var web = NewWebRoot();
        try {
            await using var server = await ServerFixture.StartAsync(webRoot: web);
            using var socket = server.CreateWebSocket();
            Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(server.WebSocketUri("/status"), CancellationToken.None));
        } finally { Directory.Delete(web, true); }
    }

    [Test]
    public async Task A_missing_web_root_is_logged_once() {
        var events = new List<string>();
        var logger = new Serilog.LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(new RenderSink(events)).CreateLogger();
        await using var server = await ServerFixture.StartAsync(logger: logger, webRoot: Path.Combine(Path.GetTempPath(), "dcc-no-such-" + Guid.NewGuid().ToString("N")));
        string[] copy;
        lock (events) copy = [.. events];
        Assert.That(copy.Count(e => e.Contains("No web root")), Is.EqualTo(1));
    }

    private sealed class RenderSink(List<string> events) : Serilog.Core.ILogEventSink {
        public void Emit(Serilog.Events.LogEvent logEvent) {
            lock (events) events.Add(logEvent.RenderMessage() + logEvent.Exception);
        }
    }
}
