using System.Net;
using System.Text;
using System.Text.Json;
using DCCRailway.Cli.Control;
using DCCRailway.Cli.Shell;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Config;
using Spectre.Console.Testing;

namespace DCCRailway.Server.Test;

/// <summary>
/// The server as a user meets it: <c>curl</c> against a real <c>dcc-server</c> with a token, the OpenAPI document it serves, and
/// <c>dcc connect</c> watching the same server while <c>curl</c> edits it.
/// </summary>
[TestFixture]
public sealed class AcceptanceTests {
    private const string Token = "acceptance-token";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>One curl: the shell command it replaces, the request, and the status a working route answers.</summary>
    private sealed record Curl(Type Command, string Line, HttpMethod Method, string Path, string? Body, HttpStatusCode Status);

    private static Curl Get(Type command, string line, string path) => new(command, line, HttpMethod.Get, path, null, HttpStatusCode.OK);

    private static Curl Post(Type command, string line, string path, string? body = null, HttpStatusCode status = HttpStatusCode.OK) =>
        new(command, line, HttpMethod.Post, path, body, status);

    /// <summary>
    /// A request for every shell command, run in order on <c>layout-demo</c> (so a later one sees an earlier one's edit). The
    /// commands that only the prompt itself does (help, quit, watch) are checked apart.
    /// </summary>
    private static readonly Curl[] Table = [
        Get(typeof(StatusCommand), "status", "/api/state"),
        Get(typeof(BlocksCommand), "blocks", "/api/blocks"),
        Get(typeof(SensorsCommand), "sensors", "/api/sensors"),
        Get(typeof(RosterCommand), "roster", "/api/locos"),
        Get(typeof(RosterCommand), "roster gp9", "/api/locos/gp9"),
        Get(typeof(RoutesCommand), "routes", "/api/routes"),
        Get(typeof(RouteShowCommand), "route A-to-C", "/api/routes/A-to-C"),
        Get(typeof(SignalsCommand), "signals", "/api/signals"),
        Get(typeof(WhyCommand), "why before-A", "/api/signals/before-A/why"),
        Get(typeof(RulesTableCommand), "rules table demo block-signal", "/api/rules/demo/block-signal/table"),

        Post(typeof(PowerCommand), "power on sim", "/api/power", """{"on":true,"connection":"sim"}"""),
        Post(typeof(LocoSpeedCommand), "loco gp9 speed 40 fwd", "/api/locos/gp9/speed", """{"speed":40,"direction":"fwd"}"""),
        Post(typeof(LocoFunctionCommand), "loco gp9 fn bell on", "/api/locos/gp9/function", """{"function":"bell","on":true}"""),
        Post(typeof(LocoStopCommand), "loco gp9 stop", "/api/locos/gp9/stop"),
        Post(typeof(TurnoutCommand), "turnout t1 thrown", "/api/turnouts/t1/position", """{"position":"thrown"}"""),
        Post(typeof(LightCommand), "light sim:7 on", "/api/lights/sim:7/state", """{"on":true}"""),
        Post(typeof(RouteSetCommand), "route A-to-C set", "/api/routes/A-to-C/set"),
        Post(typeof(SignalCommand), "signal before-A Approach", "/api/signals/before-A/hold", """{"aspect":"Approach"}"""),
        Post(typeof(SignalReleaseCommand), "signal before-A release", "/api/signals/before-A/release"),
        Post(typeof(RawAspectCommand), "signal sim:200 aspect 3", "/api/signals/raw/sim:200/aspect", """{"aspect":3}"""),
        Post(typeof(SimBlockCommand), "sim block A occupied", "/api/sim/blocks/A", """{"occupied":true}"""),
        Post(typeof(SimSensorCommand), "sim sensor 1:9 on", "/api/sim/sensors/1:9", """{"on":true}"""),
        Post(typeof(SimFaultCommand), "sim fault simB", "/api/sim/connections/simB/fault", """{"reason":"cable pulled"}"""),

        Post(typeof(AddCommand), "add turnout t9", "/api/turnouts", """{"id":"t9","connection":"sim","address":9}""", HttpStatusCode.Created),
        new(typeof(UpdateCommand), "update turnout t9", HttpMethod.Put, "/api/turnouts/t9", """{"id":"t9","connection":"sim","address":10}""", HttpStatusCode.OK),
        Post(typeof(RenameCommand), "rename turnout t9 t10", "/api/turnouts/t9/rename", """{"id":"t10"}"""),
        new(typeof(RemoveCommand), "remove turnout t10", HttpMethod.Delete, "/api/turnouts/t10", null, HttpStatusCode.OK),
        new(typeof(RulesSetCommand), "rules set extra <file>", HttpMethod.Put, "/api/rules/extra", ExtraBook, HttpStatusCode.Created),
        new(typeof(RulesRemoveCommand), "rules remove extra", HttpMethod.Delete, "/api/rules/extra", null, HttpStatusCode.OK),
        Post(typeof(ResetTurnoutsCommand), "reset turnouts", "/api/turnouts/reset"),
        Post(typeof(ConfigSaveCommand), "config save", "/api/config/save"),
        Post(typeof(RestartCommand), "restart", "/api/config/restart"),
        Post(typeof(EStopCommand), "estop --power", "/api/estop", """{"cutPower":true}"""),
    ];

    /// <summary>The demo rule book under another name.</summary>
    private static string ExtraBook => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "layout-demo", "rules", "demo.rules"))
        .Replace("book \"demo\"", "book \"extra\"", StringComparison.Ordinal);

    /// <summary>The shell commands the prompt answers itself, with no server round trip.</summary>
    private static readonly Type[] PromptOnly = [typeof(HelpCommand), typeof(QuitCommand), typeof(WatchCommand)];

    [Test]
    public void Table_HasACurlForEveryShellCommand() {
        var every = typeof(ShellCommand).Assembly.GetTypes().Where(t => t.IsSealed && t.IsSubclassOf(typeof(ShellCommand)));
        var missing = every.Except(Table.Select(c => c.Command)).Except(PromptOnly).Select(t => t.Name).ToList();

        Assert.That(missing, Is.Empty, "a shell command with no curl in the table");
    }

    [Test]
    public async Task Curl_EverythingTheCliDoes() {
        await using var server = await ServerFixture.StartAsync(Token);
        using var http = server.HttpWithToken(Token);

        foreach (var curl in Table) {
            using var request = new HttpRequestMessage(curl.Method, curl.Path);
            if (curl.Body is not null) {
                var json = curl.Path.StartsWith("/api/rules/", StringComparison.Ordinal) ? "text/plain" : "application/json";
                request.Content = new StringContent(curl.Body, Encoding.UTF8, json);
            }
            using var response = await http.SendAsync(request).WaitAsync(Wait);
            var text = await response.Content.ReadAsStringAsync();

            Assert.That(response.StatusCode, Is.EqualTo(curl.Status), $"`{curl.Line}` = {curl.Method} {curl.Path}: {text}");
            Assert.That(response.Headers.Contains(EventSequence.Header), Is.True, $"`{curl.Line}` carries the event sequence header");

            if (curl.Command == typeof(TurnoutCommand)) {
                // The effect, read back before a later curl (reset, restart) puts the turnout back.
                var state = JsonDocument.Parse(await http.GetStringAsync("/api/state")).RootElement;
                var t1 = state.GetProperty("turnouts").EnumerateArray().Single(t => t.GetProperty("id").GetString() == "t1");
                Assert.That(t1.GetProperty("commanded").GetString(), Is.EqualTo("thrown"), "turnout t1 was thrown by the curl");
            }
        }
        await server.Store.Service.WhenSignalsIdleAsync().WaitAsync(Wait);

        // The edits made and unmade: the folder's layout is as it began.
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Does.Not.Contain("t9").And.Not.Contain("t10"), "the added turnout was removed again");
    }

    [Test]
    public async Task Curl_NeedsTheToken() {
        await using var server = await ServerFixture.StartAsync(Token);

        var none = await server.Http.GetAsync("/api/state");
        using var bad = server.HttpWithToken("not-it");
        var wrong = await bad.GetAsync("/api/state");
        using var good = server.HttpWithToken(Token);
        var ok = await good.GetAsync("/api/state");

        Assert.Multiple(() => {
            Assert.That(none.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task OpenApi_ListsEveryRoute() {
        await using var server = await ServerFixture.StartAsync();

        using var response = await server.Http.GetAsync("/openapi/v1.json");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = doc.RootElement.GetProperty("paths");

        var unlisted = new List<string>();
        foreach (var (method, template) in server.Routes) {
            if (!template.StartsWith("/api/", StringComparison.Ordinal)) continue; // the OpenAPI document itself
            // The event stream is a WebSocket upgrade, so any method; the document lists it as GET.
            var verb = method.Length == 0 ? "get" : method.ToLowerInvariant();
            if (!paths.TryGetProperty(template, out var path) || !path.TryGetProperty(verb, out _)) unlisted.Add($"{verb.ToUpperInvariant()} {template}");
        }

        Assert.That(unlisted, Is.Empty, "routes the OpenAPI document does not list");
        Assert.That(server.Routes.Count(r => r.Template.StartsWith("/api/", StringComparison.Ordinal)), Is.GreaterThan(30), "the server's routes were found");
    }

    [Test]
    public async Task EditThroughApi_ShowsInConnectedDcc() {
        await using var server = await ServerFixture.StartAsync(Token);
        await using var dcc = await RailwayApiClient.ConnectAsync(server.BaseAddress, Token, CancellationToken.None).WaitAsync(Wait);
        using var http = server.HttpWithToken(Token);
        using var stop = new CancellationTokenSource(Wait);
        var added = FirstAsync(dcc, e => e is ConfigChanged, stop.Token);

        var add = await http.PostAsync("/api/turnouts", new StringContent("""{"id":"t9","connection":"sim","address":9}""", Encoding.UTF8, "application/json"));
        Assert.That(add.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        await added;

        var console = new TestConsole();
        console.Profile.Width = 200;
        var shell = new ShellRunner(dcc, console);
        await shell.ExecuteAsync("status", CancellationToken.None).WaitAsync(Wait);
        Assert.That(console.Output, Does.Contain("t9"), "the edit made by curl is in the connected dcc's status");

        var thrown = FirstAsync(dcc, e => e is TurnoutPositionChanged { TurnoutId: "t9" }, stop.Token);
        var move = await http.PostAsync("/api/turnouts/t9/position", new StringContent("""{"position":"thrown"}""", Encoding.UTF8, "application/json"));
        Assert.That(move.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await thrown;
        Assert.That(await dcc.CatchUpAsync(CancellationToken.None).WaitAsync(Wait), Is.True);
        Assert.That(dcc.Snapshot().Turnouts.Single(t => t.Id == "t9").Position, Is.EqualTo(Common.Types.DCCTurnoutState.Thrown), "the command made by curl moved the mirror");

        var gone = FirstAsync(dcc, e => e is ConfigChanged, stop.Token);
        var remove = await http.DeleteAsync("/api/turnouts/t9");
        Assert.That(remove.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await gone;
        Assert.That(dcc.Config.Turnouts.Select(t => t.Id), Does.Not.Contain("t9"), "the removal shows too");
    }

    /// <summary>Completes with the first event of <paramref name="client"/> matching <paramref name="match"/>; subscribed at the call.</summary>
    private static Task<RailwayEvent> FirstAsync(IRailwayControl client, Func<RailwayEvent, bool> match, CancellationToken ct) {
        var events = client.ReadEventsAsync(ct);
        return Task.Run(async () => {
            await foreach (var e in events.WithCancellation(ct)) {
                if (match(e)) return e;
            }
            throw new InvalidOperationException("the event stream ended");
        }, CancellationToken.None);
    }
}
