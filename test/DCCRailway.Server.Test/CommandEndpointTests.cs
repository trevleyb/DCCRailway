using System.Net.Http.Json;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DCCRailway.Common.Types;
using System.Text.Json;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Api;
using DCCRailway.Service;

namespace DCCRailway.Server.Test;

[TestFixture]
public class CommandEndpointTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    /// <summary>Waits (bounded) for state that arrives through the service's event queue.</summary>
    private static async Task UntilAsync(Func<bool> condition, string what) {
        using var cts = new CancellationTokenSource(Wait);
        while (!condition()) {
            if (cts.IsCancellationRequested) Assert.Fail($"timed out waiting for {what}");
            await Task.Delay(10);
        }
    }

    private static Task<HttpResponseMessage> Post(ServerFixture s, string path, string? body = null) =>
        s.Http.PostAsync(path, body is null ? null : Json(body));

    // ---- the request records (DCCRailway.Api) against the routes that take them

    /// <summary>The request records are documentation (the handlers read bodies by hand), so each one, written as the client writes it, must be accepted.</summary>
    [Test]
    public async Task Every_request_record_is_accepted_by_its_route() {
        await using var server = await ServerFixture.StartAsync();
        await server.Http.PostAsync("/api/lights", Json("""{"id":"lamp","connection":"sim","address":9}"""));
        var number = JsonSerializer.SerializeToElement(3);
        var label = JsonSerializer.SerializeToElement("bell");
        var cases = new (HttpMethod Method, string Path, object Body)[] {
            (HttpMethod.Post, "/api/power", new PowerRequest(true, "sim")),
            (HttpMethod.Post, "/api/estop", new EStopRequest(false)),
            (HttpMethod.Post, "/api/locos/gp9/speed", new LocoSpeedRequest(20, "fwd")),
            (HttpMethod.Post, "/api/locos/gp9/function", new LocoFunctionRequest(number, true)),
            (HttpMethod.Post, "/api/locos/gp9/function", new LocoFunctionRequest(label, true)),
            (HttpMethod.Post, "/api/turnouts/t1/position", new TurnoutPositionRequest("thrown")),
            (HttpMethod.Post, "/api/turnouts/reset", new ResetTurnoutsRequest("sim")),
            (HttpMethod.Post, "/api/lights/lamp/state", new LightStateRequest(true)),
            (HttpMethod.Post, "/api/signals/raw/sim:200/aspect", new RawAspectRequest(3)),
            (HttpMethod.Post, "/api/signals/before-A/hold", new SignalHoldRequest("Approach")),
            (HttpMethod.Post, "/api/blocks/A/tag", new BlockTagRequest("4472")),
            (HttpMethod.Post, "/api/sim/blocks/A", new SimBlockRequest(true)),
            (HttpMethod.Post, "/api/sim/sensors/1:9", new SimSensorRequest(true, "sim")),
            (HttpMethod.Post, "/api/sim/connections/simB/fault", new SimFaultRequest("cable pulled")),
            (HttpMethod.Put, "/api/config/settings", new SettingsRequest(Name: "renamed", RouteStepMs: 100)),
            (HttpMethod.Post, "/api/turnouts/t1/rename", new RenameRequest("t1b")),
            (HttpMethod.Post, "/api/config/edits", new List<EditRequest> { new("setSettings", null, null, JsonSerializer.SerializeToElement(new SettingsRequest(Name: "again")), null) }),
        };
        foreach (var (method, path, body) in cases) {
            var content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), ApiJson.Options), Encoding.UTF8, "application/json");
            var response = await server.Http.SendAsync(new HttpRequestMessage(method, path) { Content = content });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{method} {path}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    // ---- power, estop

    [Test]
    public async Task Power_On_And_Off_ForOneConnection() {
        await using var server = await ServerFixture.StartAsync();

        var on = await Post(server, "/api/power", """{"on":true,"connection":"sim"}""");
        Assert.That(on.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Power("sim") == true, "power on");
        Assert.That(server.Store.Service.State.Power("simB"), Is.Not.True);

        var off = await Post(server, "/api/power", """{"on":false}""");
        Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Power("sim") == false, "power off");
    }

    [Test]
    public async Task Power_UnknownConnection_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/power", """{"on":true,"connection":"nope"}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Power_FailsOnOneConnection_503ListingIt_OtherConnectionChanged() {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/sim/connections/simB/fault", """{"reason":"cable pulled"}""");
        await UntilAsync(() => server.Store.Service.State.ConnectionReason("simB")?.Contains("cable pulled") == true, "simB faulted");

        var response = await Post(server, "/api/power", """{"on":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(response.Headers.RetryAfter?.Delta, Is.EqualTo(TimeSpan.FromSeconds(2)));
        var errors = (await BodyAsync(response))["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.StartWith("connection 'simB': "));
        await UntilAsync(() => server.Store.Service.State.Power("sim") == true, "power on for the healthy connection");
    }

    [TestCase("""{"connection":"sim"}""")]
    [TestCase("""{"on":"yes"}""")]
    [TestCase("""[true]""")]
    [TestCase("""{"on":true""")]
    public async Task Power_BadBody_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/power", body)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Estop_StopsLocos_AndCutsPowerWhenAsked() {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/power", """{"on":true}""");
        await Post(server, "/api/locos/gp9/speed", """{"speed":40}""");
        await UntilAsync(() => Speed(server) == 40, "speed 40");

        var plain = await Post(server, "/api/estop", "{}");
        Assert.That(plain.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => Speed(server) == 0, "estop to zero");
        Assert.That(server.Store.Service.State.Power("sim"), Is.True);

        var cut = await Post(server, "/api/estop", """{"cutPower":true}""");
        Assert.That(cut.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Power("sim") == false, "power cut");
    }

    [Test]
    public async Task Estop_ReplyListsTheFailures_NoneWhenAllIsWell() {
        await using var server = await ServerFixture.StartAsync();
        var clean = await BodyAsync(await Post(server, "/api/estop", "{}"));
        Assert.That(clean["failures"]!.AsArray(), Is.Empty);

        await Post(server, "/api/sim/connections/simB/fault", """{"reason":"cable pulled"}""");
        await UntilAsync(() => server.Store.Service.State.ConnectionReason("simB")?.Contains("cable pulled") == true, "simB faulted");

        var response = await Post(server, "/api/estop", """{"cutPower":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var failures = (await BodyAsync(response))["failures"]!.AsArray();
        Assert.That(failures, Is.Not.Empty);
        Assert.That(failures.Select(f => (string)f!["connection"]!), Is.All.EqualTo("simB"));
        Assert.That(failures.Select(f => (string)f!["command"]!), Has.Some.EqualTo("estop").Or.Some.EqualTo("power off"));
        Assert.That(failures.Select(f => (string)f!["error"]!), Is.All.Not.Empty);
    }

    /// <summary>
    /// E-stop and power are always attempted, also while a restart runs: on the store's current service, which is not stopped
    /// yet. Other commands still answer 503 then.
    /// </summary>
    [Test]
    public async Task Estop_AndPower_DuringARestart_AreAttempted_OtherCommands503() {
        await using var server = await ServerFixture.StartAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Store.RestartHook = () => {
            entered.TrySetResult();
            return release.Task;
        };
        await Post(server, "/api/power", """{"on":true}""");
        await Post(server, "/api/locos/gp9/speed", """{"speed":40}""");
        await UntilAsync(() => Speed(server) == 40, "speed 40");
        var restart = server.Http.PostAsync("/api/config/restart", null);
        await entered.Task.WaitAsync(Wait);

        try {
            var estop = await Post(server, "/api/estop", "{}");
            await UntilAsync(() => Speed(server) == 0, "estop to zero");
            var power = await Post(server, "/api/power", """{"on":false,"connection":"sim"}""");
            await UntilAsync(() => server.Store.Service.State.Power("sim") == false, "power off");
            var route = await Post(server, "/api/routes/A-to-B/set");

            Assert.Multiple(() => {
                Assert.That(estop.StatusCode, Is.EqualTo(HttpStatusCode.OK), "e-stop is attempted during a restart");
                Assert.That(power.StatusCode, Is.EqualTo(HttpStatusCode.OK), "power is attempted during a restart");
                Assert.That(route.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable), "other commands wait for the restart");
            });
        } finally {
            release.TrySetResult();
        }
        Assert.That((await restart.WaitAsync(TimeSpan.FromSeconds(30))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // ---- locos

    private static int? Speed(ServerFixture s) => LocoState(s)?.Speed;

    private static DCCRailway.Controller.Connections.Events.LocoStateChanged? LocoState(ServerFixture s) =>
        s.Store.Service.State.Loco("sim", new DCCAddress(3204, DCCAddressType.Long));

    [Test]
    public async Task LocoSpeed_SetsSpeedAndDirection() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/locos/gp9/speed", """{"speed":55,"direction":"rev"}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => LocoState(server) is { Speed: 55, Direction: DCCDirection.Reverse }, "speed 55 reverse");
    }

    [Test]
    public async Task LocoSpeed_NoDirection_KeepsLast() {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/locos/gp9/speed", """{"speed":10,"direction":"rev"}""");
        await UntilAsync(() => LocoState(server) is { Direction: DCCDirection.Reverse }, "reverse");

        await Post(server, "/api/locos/gp9/speed", """{"speed":20}""");

        await UntilAsync(() => LocoState(server) is { Speed: 20, Direction: DCCDirection.Reverse }, "speed 20 still reverse");
    }

    [TestCase("""{"speed":127}""")]
    [TestCase("""{"speed":-1}""")]
    [TestCase("""{"speed":"fast"}""")]
    [TestCase("""{"speed":5.5}""")]
    [TestCase("""{"speed":5,"direction":"sideways"}""")]
    [TestCase("""{}""")]
    public async Task LocoSpeed_Invalid_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/locos/gp9/speed", body)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task LocoSpeed_UnknownLoco_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/locos/ghost/speed", """{"speed":5}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task LocoStop_SetsSpeedZero() {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/locos/gp9/speed", """{"speed":30}""");
        await UntilAsync(() => Speed(server) == 30, "speed 30");

        var response = await Post(server, "/api/locos/gp9/stop");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => Speed(server) == 0, "stopped");
    }

    [Test]
    public async Task LocoFunction_ByNumber() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/locos/gp9/function", """{"function":2,"on":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => LocoState(server)?.Functions.GetValueOrDefault(2) == true, "function 2 on");
    }

    [Test]
    public async Task LocoFunction_ByLabel() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/locos/gp9/function", """{"function":"bell","on":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => LocoState(server)?.Functions.GetValueOrDefault(1) == true, "bell (function 1) on");
    }

    [Test]
    public async Task LocoFunction_NumberAsString() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/locos/gp9/function", """{"function":"0","on":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => LocoState(server)?.Functions.GetValueOrDefault(0) == true, "function 0 on");
    }

    [TestCase("""{"function":29,"on":true}""")]
    [TestCase("""{"function":"29","on":true}""")]
    [TestCase("""{"function":-1,"on":true}""")]
    [TestCase("""{"function":99999999999,"on":true}""")]
    [TestCase("""{"function":1}""")]
    [TestCase("""{"function":true,"on":true}""")]
    [TestCase("""{"on":true}""")]
    public async Task LocoFunction_OutOfRangeOrIllShaped_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/locos/gp9/function", body)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task LocoFunction_UnknownLabel_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/locos/gp9/function", """{"function":"whistle","on":true}""")).StatusCode,
            Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ---- turnouts

    [Test]
    public async Task TurnoutPosition_Thrown_ThenNormal() {
        await using var server = await ServerFixture.StartAsync();

        var thrown = await Post(server, "/api/turnouts/t1/position", """{"position":"thrown"}""");
        Assert.That(thrown.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 1) == DCCTurnoutState.Thrown, "t1 thrown");

        var normal = await Post(server, "/api/turnouts/t1/position", """{"position":"normal"}""");
        Assert.That(normal.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 1) == DCCTurnoutState.Closed, "t1 normal");
    }

    [Test]
    public async Task TurnoutPosition_RawConnectionAddress() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/turnouts/simB:7/position", """{"position":"thrown"}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Turnout("simB", 7) == DCCTurnoutState.Thrown, "simB:7 thrown");
    }

    [TestCase("""{"position":"sideways"}""")]
    [TestCase("""{}""")]
    [TestCase("""{"position":3}""")]
    public async Task TurnoutPosition_Invalid_400(string body) {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/turnouts/t1/position", body)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TurnoutPosition_Unknown_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/turnouts/nope/position", """{"position":"thrown"}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task TurnoutsReset_SetsStartupPositions() {
        await using var server = await ServerFixture.StartAsync();
        await server.Http.PutAsync("/api/turnouts/t2", Json("""{"id":"t2","connection":"sim","address":2,"startup":"thrown"}"""));
        await Post(server, "/api/turnouts/t2/position", """{"position":"normal"}""");
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Closed, "t2 normal");

        var response = await Post(server, "/api/turnouts/reset");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Thrown, "t2 back to startup thrown");
    }

    /// <summary>
    /// A reset goes through the store, as <c>dcc run</c>'s does: never during an edit (which could give a startup position's id
    /// to other points). It waits for the edit in progress, then sets the startup positions of the config the edit made.
    /// </summary>
    [Test]
    public async Task TurnoutsReset_WaitsForAnEditInProgress_ThenUsesItsConfig() {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/turnouts/t2/position", """{"position":"normal"}""");
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Closed, "t2 normal");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var apply = server.Store.ApplyConfig;
        server.Store.ApplyConfig = async (service, config, renames, identity) => {
            entered.TrySetResult();
            await release.Task;
            await apply(service, config, renames, identity);
        };
        var edit = server.Http.PutAsync("/api/turnouts/t2", Json("""{"id":"t2","connection":"sim","address":2,"startup":"thrown"}"""));
        await entered.Task.WaitAsync(Wait);

        Task<HttpResponseMessage> reset;
        try {
            reset = Post(server, "/api/turnouts/reset");
            await Task.Delay(500);
            Assert.That(reset.IsCompleted, Is.False, "the reset waits for the edit");
        } finally {
            release.TrySetResult();
        }

        Assert.That((await edit.WaitAsync(Wait)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await reset.WaitAsync(Wait)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Thrown, "t2 set to the edit's startup thrown");
    }

    [Test]
    public async Task TurnoutsReset_ForOneConnection_UnknownConnection_404() {
        await using var server = await ServerFixture.StartAsync();

        var ok = await Post(server, "/api/turnouts/reset", """{"connection":"sim"}""");
        var unknown = await Post(server, "/api/turnouts/reset", """{"connection":"nope"}""");

        Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task TurnoutsReset_AfterStop_503() {
        await using var server = await ServerFixture.StartAsync();
        await server.Store.Service.StopAsync();

        var response = await Post(server, "/api/turnouts/reset");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That((await response.Content.ReadAsStringAsync()), Does.Contain("the service is stopped"));
    }

    // ---- lights

    [Test]
    public async Task LightState_TurnsLightOn() {
        await using var server = await ServerFixture.StartAsync();
        await server.Http.PostAsync("/api/lights", Json("""{"id":"lamp","connection":"sim","address":9}"""));

        var response = await Post(server, "/api/lights/lamp/state", """{"on":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Light("sim", 9) == true, "lamp on");
    }

    [Test]
    public async Task LightState_UnknownLight_404_AndBadBody_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/lights/ghost/state", """{"on":true}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/lights/ghost/state", """{"on":"maybe"}""")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // ---- routes

    [Test]
    public async Task RouteSet_SetsEveryTurnoutOfTheRoute() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/routes/A-to-B/set");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 1) == DCCTurnoutState.Closed
                               && server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Thrown, "A-to-B turnouts");
    }

    /// <summary>
    /// A client that goes away while its route is being set does not stop the route part-way: the run goes on to its end
    /// (each send bounded at 5 s), so the points are never left half set.
    /// </summary>
    [Test]
    public async Task RouteSet_ClientGoesAway_TheRouteIsStillSetToTheEnd() {
        await using var server = await ServerFixture.StartAsync();
        var created = await server.Http.PostAsync("/api/routes", Json("""
            {"id":"slow","turnouts":[{"turnout":"t1","position":"thrown"},{"turnout":"t2","position":"normal"}],"stepMs":1500}
            """));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        await Post(server, "/api/turnouts/t1/position", """{"position":"normal"}""");
        await Post(server, "/api/turnouts/t2/position", """{"position":"thrown"}""");
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 1) == DCCTurnoutState.Closed
                               && server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Thrown, "t1 normal, t2 thrown");

        using var leaving = new CancellationTokenSource();
        var set = server.Http.PostAsync("/api/routes/slow/set", null, leaving.Token);
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 1) == DCCTurnoutState.Thrown, "the route's first turnout sent");
        await leaving.CancelAsync(); // the client goes away during the step wait
        Assert.CatchAsync<OperationCanceledException>(async () => await set);

        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Closed, "the route's last turnout sent all the same");
        Assert.That(server.Store.Service.RouteStateOf("slow"), Is.Not.EqualTo(DCCRailway.Service.Routes.RouteState.Setting));
    }

    [Test]
    public async Task Rehearse_answers_and_sends_nothing() {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/turnouts/t1/position", """{"position":"normal"}""");
        await Post(server, "/api/turnouts/t2/position", """{"position":"normal"}""");
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 1) == DCCTurnoutState.Closed
                               && server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Closed, "t1 and t2 normal");

        var response = await Post(server, "/api/routes/A-to-B/set?rehearse=true");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var r = (await response.Content.ReadFromJsonAsync<DCCRailway.Service.Routes.RouteRehearsal>(DCCRailway.Service.Api.ApiJson.Options))!;
        Assert.Multiple(() => {
            Assert.That(r.Route, Is.EqualTo("A-to-B"));
            Assert.That(r.Moves.Select(m => (m.Turnout, m.Now, m.To)), Is.EqualTo(new (string, DCCTurnoutState?, DCCTurnoutState)[] { ("t2", DCCTurnoutState.Closed, DCCTurnoutState.Thrown) }));
            Assert.That(r.Stays.Select(m => m.Turnout), Is.EqualTo(new[] { "t1" }));
        });
        await Task.Delay(300);
        Assert.Multiple(() => {
            Assert.That(server.Store.Service.State.Turnout("sim", 2), Is.EqualTo(DCCTurnoutState.Closed), "nothing moved");
            Assert.That(server.Store.Service.RouteStateOf("A-to-B"), Is.EqualTo(DCCRailway.Service.Routes.RouteState.Inactive));
        });
    }

    [TestCase("rehearse")]
    [TestCase("rehearse=1")]
    [TestCase("rehearse=yes")]
    [TestCase("rehearse=TRUE")]
    public async Task Any_rehearse_but_false_moves_nothing(string query) {
        await using var server = await ServerFixture.StartAsync();
        await Post(server, "/api/turnouts/t2/position", """{"position":"normal"}""");
        await UntilAsync(() => server.Store.Service.State.Turnout("sim", 2) == DCCTurnoutState.Closed, "t2 normal");

        var response = await Post(server, $"/api/routes/A-to-B/set?{query}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await BodyAsync(response))["moves"], Is.Not.Null, "a rehearsal's reply");
        await Task.Delay(300);
        Assert.That(server.Store.Service.State.Turnout("sim", 2), Is.EqualTo(DCCTurnoutState.Closed), "nothing moved");
    }

    [Test]
    public async Task Rehearse_an_unknown_route_is_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/routes/nope/set?rehearse=true")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task RouteSet_Unknown_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/routes/nope/set")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ---- signals

    [Test]
    public async Task SignalHold_ThenWhy_ThenRelease() {
        await using var server = await ServerFixture.StartAsync();

        var hold = await Post(server, "/api/signals/A-end/hold", """{"aspect":"Medium to Clear"}""");
        Assert.That(hold.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var held = await BodyAsync(await server.Http.GetAsync("/api/signals/A-end/why"));
        Assert.Multiple(() => {
            Assert.That((string)held["mast"]!, Is.EqualTo("A-end"));
            Assert.That((string)held["aspect"]!, Is.EqualTo("Medium to Clear"));
            Assert.That((bool)held["held"]!, Is.True);
        });

        var release = await Post(server, "/api/signals/A-end/release");
        Assert.That(release.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var released = await BodyAsync(await server.Http.GetAsync("/api/signals/A-end/why"));
        Assert.That((bool)released["held"]!, Is.False);
    }

    [Test]
    public async Task Signal_UnknownMastOrAspect_404_BadBody_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/signals/ghost/hold", """{"aspect":"Stop"}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/signals/A-end/hold", """{"aspect":"Purple"}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/signals/ghost/release")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await server.Http.GetAsync("/api/signals/ghost/why")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/signals/A-end/hold", """{"aspect":4}""")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Post(server, "/api/signals/A-end/hold", "{}")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task SignalRawAspect_SendsToTheDecoder() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/signals/raw/sim:200/aspect", """{"aspect":3}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [TestCase("sim:200", """{"aspect":256}""", HttpStatusCode.BadRequest)]
    [TestCase("sim:200", """{"aspect":-1}""", HttpStatusCode.BadRequest)]
    [TestCase("sim:200", """{"aspect":"x"}""", HttpStatusCode.BadRequest)]
    [TestCase("nope:200", """{"aspect":3}""", HttpStatusCode.NotFound)]
    public async Task SignalRawAspect_Invalid(string target, string body, HttpStatusCode expected) {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, $"/api/signals/raw/{target}/aspect", body)).StatusCode, Is.EqualTo(expected));
    }

    // ---- simulator

    [Test]
    public async Task SimBlock_Occupied_ThenClear() {
        await using var server = await ServerFixture.StartAsync();

        var occupied = await Post(server, "/api/sim/blocks/A", """{"occupied":true}""");
        Assert.That(occupied.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Block("A") == true, "block A occupied");

        var clear = await Post(server, "/api/sim/blocks/A", """{"occupied":false}""");
        Assert.That(clear.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Block("A") == false, "block A clear");
    }

    [Test]
    public async Task SimBlock_UnknownBlock_404_BadBody_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/sim/blocks/ghost", """{"occupied":true}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/sim/blocks/A", """{"occupied":"yes"}""")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task SimSensor_ById() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/sim/sensors/C-occ", """{"on":true}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Block("C") == true, "block C occupied by its sensor");
    }

    [Test]
    public async Task SimSensor_CabPin_OnNamedConnection() {
        await using var server = await ServerFixture.StartAsync();

        // cab 1 pin 3 is sensor number 2.
        var response = await Post(server, "/api/sim/sensors/1:3", """{"on":true,"connection":"simB"}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.Sensor("simB", 2) == true, "simB sensor 2 active");
        Assert.That(server.Store.Service.State.Block("B"), Is.True);
    }

    [Test]
    public async Task SimSensor_Unknown_404_BadBody_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Post(server, "/api/sim/sensors/ghost", """{"on":true}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/sim/sensors/0:3", """{"on":true}""")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Post(server, "/api/sim/sensors/C-occ", """{"on":"x"}""")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task SimFault_FaultsTheConnection() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/sim/connections/simB/fault", """{"reason":"cable pulled"}""");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.ConnectionReason("simB")?.Contains("cable pulled") == true, "simB fault reason");
    }

    [Test]
    public async Task SimFault_NoBody_UsesTheDefaultReason() {
        await using var server = await ServerFixture.StartAsync();

        var response = await Post(server, "/api/sim/connections/simB/fault");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await UntilAsync(() => server.Store.Service.State.ConnectionReason("simB")?.Contains("fault injected") == true, "simB default fault reason");
    }

    [Test]
    public async Task Sim_NoSimulator_404() {
        await using var server = await ServerFixture.StartAsync();

        // No such connection.
        Assert.That((await Post(server, "/api/sim/connections/nope/fault")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/sim/sensors/1:1", """{"on":true,"connection":"nope"}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // A connection that is not a simulator: no simulator to drive.
        var added = await server.Http.PostAsync("/api/connections", Json("""{"id":"real","plugin":"NCEPowerCab","adapter":{"type":"NCEUSBSerial","port":"/dev/null"}}"""));
        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.Created), await added.Content.ReadAsStringAsync());
        Assert.That((await Post(server, "/api/sim/connections/real/fault")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await Post(server, "/api/sim/sensors/1:1", """{"on":true,"connection":"real"}""")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ---- images

    private static async Task<JsonObject> LocoAsync(ServerFixture s, string id) => (JsonObject)(await BodyAsync(await s.Http.GetAsync($"/api/locos/{id}")));

    private static async Task SetImageAsync(ServerFixture s, string id, string image) {
        var loco = await LocoAsync(s, id);
        loco["image"] = image;
        var response = await s.Http.PutAsync($"/api/locos/{id}", Json(loco.ToJsonString()));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Image_InsideFolder_ServesTheFile() {
        await using var server = await ServerFixture.StartAsync();
        Directory.CreateDirectory(Path.Combine(server.Folder, "images"));
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        await File.WriteAllBytesAsync(Path.Combine(server.Folder, "images", "gp9.png"), png);
        await SetImageAsync(server, "gp9", "images/gp9.png");

        var response = await server.Http.GetAsync("/api/locos/gp9/image");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(png));
    }

    [Test]
    public async Task Image_OutsideFolder_404() {
        await using var server = await ServerFixture.StartAsync();
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(server.Folder)!, "secret.png"), "secret");
        await SetImageAsync(server, "gp9", "../secret.png");

        var response = await server.Http.GetAsync("/api/locos/gp9/image");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Not.Contain("secret\""));
    }

    [Test]
    public async Task Image_SiblingFolderWithSamePrefix_404() {
        await using var server = await ServerFixture.StartAsync();
        var sibling = server.Folder + "-other";
        Directory.CreateDirectory(sibling);
        await File.WriteAllTextAsync(Path.Combine(sibling, "x.png"), "x");
        await SetImageAsync(server, "gp9", "../layout-other/x.png");

        Assert.That((await server.Http.GetAsync("/api/locos/gp9/image")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Image_NoneConfigured_MissingFile_UnknownLoco_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await server.Http.GetAsync("/api/locos/gp9/image")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        await SetImageAsync(server, "gp9", "missing.png");
        Assert.That((await server.Http.GetAsync("/api/locos/gp9/image")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await server.Http.GetAsync("/api/locos/ghost/image")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ---- timeouts, restart, token

    [Test]
    public void ServiceExceptions_MapToStatuses() {
        var timeout = CommandEndpoints.StatusOf(new DCCRailway.Service.Turnouts.TurnoutSendTimeoutException("t1"));
        Assert.Multiple(() => {
            Assert.That(timeout, Is.EqualTo((504, "turnout 't1' did not answer within 5 s")));
            Assert.That(CommandEndpoints.StatusOf(new UnknownEntityException("no")), Is.EqualTo((404, "no")));
            Assert.That(CommandEndpoints.StatusOf(new ArgumentOutOfRangeException("p", 1, "range"))!.Value.Status, Is.EqualTo(400));
            Assert.That(CommandEndpoints.StatusOf(new FormatException("bad")), Is.EqualTo((400, "bad")));
            Assert.That(CommandEndpoints.StatusOf(new InvalidCastException()), Is.Null);
        });
    }

    [Test]
    public async Task Commands_NeedTheToken() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        Assert.That((await Post(server, "/api/power", """{"on":true}""")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var client = server.HttpWithToken("s3cret");
        Assert.That((await client.PostAsync("/api/power", Json("""{"on":true}"""))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
